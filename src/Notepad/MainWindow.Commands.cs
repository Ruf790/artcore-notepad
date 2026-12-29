using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    sealed class Command
    {
        public string Id = "", Title = "", Icon = "", Keys = "";
        public int Vk, Mods;
        /// <summary>Keys pressed one after another (Ctrl+K Z).</summary>
        public ((int vk, int mods) first, (int vk, int mods) second) Chord;
        /// <summary>Scintilla or a text field does it itself (Ctrl+C): the keys are only shown in the menu.</summary>
        public bool Native;
        /// <summary>Works on the text: its keys are free for a text field when the focus is there.</summary>
        public bool Editor;
        public Action Run = () => { };
        public Func<bool>? Checked;
    }

    // Commands, shortcuts (as in Notepad++ where there is one), menus, the toolbar.
    sealed partial class MainWindow
    {
        readonly Dictionary<string, Command> _cmd = new Dictionary<string, Command>();

        void Add(string id, string icon, string keys, Action run, bool editor = false, bool native = false, Func<bool>? check = null)
        {
            var go = run;
            if (!native)
                run = () =>
                {
                    if (_recording != null && _mute == 0 && !id.StartsWith("macro")) _recording.Add(new MacroStep { Command = id });
                    Muted(go);
                };
            if (!native) keys = OwnKeys(id, keys);
            var c = new Command { Id = id, Title = Loc.T("cmd." + id), Icon = icon, Keys = keys, Run = Guide.All.Any(g => g.Steps.Any(s => s.Command == id && !Guide.Facts.Contains(s.Id) && !Guide.Results.Contains(s.Id))) ? () => { run(); if (Guide.Used(S, s => s.Command == id && !Guide.Results.Contains(s.Id))) RefreshPages(); } : run, Editor = editor, Native = native, Checked = check };
            (c.Vk, c.Mods) = Hotkey.Parse(keys);
            c.Chord = Hotkey.Chord(keys);
            _cmd[id] = c;
        }

        public void Run(string id) => _cmd[id].Run();

        public void RefreshBars() { Restyle(); BuildBars(); }

        void Set(Action change) { change(); Restyle(); BuildBars(); RefreshPages(); }

        void BuildCommands()
        {
            _cmd.Clear();
            void ed(string id, string icon, string keys, Action run) => Add(id, icon, keys, run, editor: true);
            void sci(string id, string icon, string keys, int msg) => Add(id, icon, keys, () => Sci.Call(msg), native: true);
            Add("new", Fa.FileCirclePlus, "Ctrl+N", () => NewDoc());
            Add("open", Fa.FolderOpen, "Ctrl+O", OpenDialog);
            Add("openFolder", Fa.FolderTree, "Ctrl+Shift+O", PickFolder);
            Add("save", Fa.FloppyDisk, "Ctrl+S", () => Save(Cur!));
            Add("saveAs", "", "Ctrl+Alt+S", () => SaveAs(Cur!));
            Add("saveAll", Fa.Copy, "Ctrl+Shift+S", SaveAll);
            Add("reload", Fa.Rotate, "Ctrl+R", () => { if (Cur!.Remote != null) { if (!Cur.IsDirty || Msg.Ask(this, Loc.T("reload.ask", Cur.Name), Loc.T("disk.reload"), Loc.T("cancel")) == 0) { var _ = ReloadRemote(Cur); } return; } if (Cur.Path.Length > 0 && (!Cur.IsDirty || Msg.Ask(this, Loc.T("reload.ask", Cur.Name), Loc.T("disk.reload"), Loc.T("cancel")) == 0)) Reload(Cur, Cur.Encoding); });
            Add("close", Fa.Xmark, "Ctrl+W", () => CloseDoc(Cur!));
            Add("closeAll", "", "Ctrl+Shift+W", () => CloseMany(_docs.Where(d => !d.Pinned)));
            Add("reopen", Fa.ClockRotateLeft, "Ctrl+Shift+T", Reopen);
            Add("exit", "", "Alt+F4", Close, native: true);

            sci("undo", Fa.RotateLeft, "Ctrl+Z", M.Undo);
            sci("redo", Fa.RotateRight, "Ctrl+Y", M.Redo);
            sci("cut", Fa.Scissors, "Ctrl+X", M.Cut);
            sci("copy", Fa.Copy, "Ctrl+C", M.Copy);
            sci("paste", Fa.Paste, "Ctrl+V", M.Paste);
            sci("delete", "", "Del", M.Clear);
            sci("selectAll", "", "Ctrl+A", M.SelectAll);
            ed("duplicate", Fa.Clone, "Ctrl+D", () => { if (Editable()) Sci.Call(Sci.HasSelection ? M.SelectionDuplicate : M.LineDuplicate); });
            ed("deleteLine", "", "Ctrl+Shift+L", () => { if (Editable()) Sci.Call(M.LineDelete); });
            ed("lineUp", "", "Ctrl+Shift+Up", () => { if (Editable()) Sci.Call(M.MoveSelectedLinesUp); });
            ed("lineDown", "", "Ctrl+Shift+Down", () => { if (Editable()) Sci.Call(M.MoveSelectedLinesDown); });
            ed("join", "", "Ctrl+J", () => { if (Sci.LineOf(Sci.SelStart) == Sci.LineOf(Sci.SelEnd)) { int l = Sci.CaretLine; if (l + 1 < Sci.LineCount) Sci.Call(M.SetSel, Sci.LineStart(l), Sci.LineEnd(l + 1)); } OnLines(LineOps.Join, false); });
            ed("sortAsc", Fa.ArrowDownAZ, "", () => OnLines(LineOps.SortAsc, true));
            ed("sortDesc", Fa.ArrowDownZA, "", () => OnLines(LineOps.SortDesc, true));
            ed("sortNum", Fa.ArrowDown19, "", () => OnLines(LineOps.SortNumeric, true));
            ed("reverse", "", "", () => OnLines(LineOps.Reverse, true));
            ed("unique", "", "", () => OnLines(LineOps.Unique, true));
            ed("removeEmpty", "", "", () => OnLines(LineOps.RemoveEmpty, true));
            ed("trimEnd", "", "", () => OnLines(LineOps.TrimEnd, true));
            ed("trimBoth", "", "", () => OnLines(LineOps.TrimBoth, true));
            ed("tabsToSpaces", "", "", () => { OnLines(t => LineOps.TabsToSpaces(t, Cur!.TabSize), true); SetTabs(false, Cur!.TabSize); });
            ed("spacesToTabs", "", "", () => { OnLines(t => LineOps.SpacesToTabs(t, Cur!.TabSize), true); SetTabs(true, Cur!.TabSize); });
            ed("upper", "", "Ctrl+Shift+U", () => OnSelection(t => t.ToUpper()));
            ed("lower", "", "Ctrl+U", () => OnSelection(t => t.ToLower()));
            ed("title", "", "", () => OnSelection(LineOps.TitleCase));
            ed("invert", "", "", () => OnSelection(LineOps.InvertCase));
            ed("comment", Fa.Comment, "Ctrl+Q", () => { if (Editable()) Comment(); });
            ed("blockComment", "", "Ctrl+Shift+Q", () => { if (Editable()) BlockComment(); });
            ed("complete", "", "Ctrl+Space", () => Complete(true));
            ed("addNext", "", "Ctrl+Alt+D", AddNext);
            ed("addAll", "", "Ctrl+Alt+Shift+D", AddAll);
            ed("cursorUp", "", "Ctrl+Alt+Up", () => AddCursor(-1));
            ed("cursorDown", "", "Ctrl+Alt+Down", () => AddCursor(1));
            ed("cursorEnds", "", "Alt+Shift+I", CursorsAtEnds);
            ed("date", Fa.Calendar, "", () => { if (Editable()) Sci.Str(M.ReplaceSel, 0, DateTime.Now.ToString("g", Loc.Culture)); });

            Add("find", Fa.MagnifyingGlass, "Ctrl+F", () => { if (S.FindWindow) ShowFindWindow("find"); else ShowFind(false); });
            Add("replace", Fa.RightLeft, "Ctrl+H", () => { if (S.FindWindow) ShowFindWindow("replace"); else ShowFind(true); });
            Add("markText", Fa.Highlighter, "", () => ShowFindWindow("mark"));
            Add("findFiles", Fa.FileCircleQuestion, "Ctrl+Shift+F", () => { if (S.FindWindow) ShowFindWindow("files"); else ShowFindFiles(); });
            Add("findNext", Fa.ArrowDown, "F3", () => FindNext(1));
            Add("findPrev", Fa.ArrowUp, "Shift+F3", () => FindNext(-1));
            Add("goto", Fa.ArrowRightLong, "Ctrl+G", GoTo);
            ed("brace", "", "Ctrl+B", () => MatchingBrace(false));
            ed("braceSelect", "", "Ctrl+Alt+B", () => MatchingBrace(true));
            Add("nextError", Fa.CircleExclamation, "F8", () => NextProblem(1));
            Add("prevError", "", "Shift+F8", () => NextProblem(-1));
            Add("mark", Fa.Bookmark, "Ctrl+F2", () => ToggleMark(Sci.CaretLine));
            Add("markNext", "", "F2", () => NextMark(1));
            Add("markPrev", "", "Shift+F2", () => NextMark(-1));
            Add("markClear", "", "", () => { Sci.Call(M.MarkerDeleteAll, EditorStyle.MarkBookmark); ShowMarks(); });

            Add("wrap", Fa.TextWidth, "Alt+Z", () => Set(() => S.WordWrap = !S.WordWrap), check: () => S.WordWrap);
            Add("phpTint", Fa.FillDrip, "", () => Set(() => S.PhpTint = !S.PhpTint), check: () => S.PhpTint);
            Add("spaces", Fa.Paragraph, "", () => Set(() => S.ShowSpaces = S.ShowEol = !S.ShowSpaces), check: () => S.ShowSpaces);
            Add("guides", Fa.Indent, "", () => Set(() => S.IndentGuides = !S.IndentGuides), check: () => S.IndentGuides);
            Add("numbers", Fa.ListOl, "", () => Set(() => S.LineNumbers = !S.LineNumbers), check: () => S.LineNumbers);
            Add("minimap", Fa.Map, "", () => Set(() => S.MiniMap = !S.MiniMap), check: () => S.MiniMap);
            Add("side", Fa.TableColumns, "Ctrl+E", () => { S.SidePanel = !S.SidePanel; ShowSide(); }, check: () => S.SidePanel);
            Add("split", Fa.TableColumns, "Ctrl+\\", Split, check: () => _split);
            Add("classic", Fa.Bars, "", () => Set(() => S.ClassicBars = !S.ClassicBars), check: () => S.ClassicBars);
            Add("full", Fa.Expand, "F11", FullScreen, check: () => _full);
            Add("panel", Fa.TableColumns, "", TogglePanel, check: () => _results.Visibility == Visibility.Visible);
            Add("problems", Fa.CircleExclamation, "", () => ShowBottom("problems"));
            Add("output", Fa.FileLines, "", () => ShowBottom("output"));
            Add("layout", Fa.TableColumns, "", ShowLayout);
            Add("zen", Fa.Expand, "Ctrl+K Z", Zen, check: () => _zen);
            Add("keepTab", "", "", () => Keep(Cur!));
            Add("pinTab", Fa.Thumbtack, "", () => Pin(Cur!), check: () => Cur?.Pinned == true);
            Add("welcome", Fa.House, "", () => ShowWelcome());
            Add("dbAdd", Fa.Database, "", () => EditDb(null));
            Add("serverAdd", Fa.Server, "", () => EditSite(null));
            Add("zoomIn", Fa.MagnifyingGlassPlus, "Ctrl+Num +", () => Sci.Call(M.ZoomIn), native: true);
            Add("zoomOut", Fa.MagnifyingGlassMinus, "Ctrl+Num -", () => Sci.Call(M.ZoomOut), native: true);
            Add("zoom0", "", "Ctrl+0", () => Sci.Call(M.SetZoom, 0));
            Add("foldAll", "", "Alt+0", () => Sci.Call(M.FoldAll, C.SC_FOLDACTION_CONTRACT));
            Add("unfoldAll", "", "Alt+Shift+0", () => Sci.Call(M.FoldAll, C.SC_FOLDACTION_EXPAND));

            ed("jsonFormat", Fa.Code, "", () => Tool(t => Json.Format(t).Replace("\n", TextFile.EolString(Cur!.Eol)), true));
            ed("base64", "", "", () => Tool(TextTools.Base64Encode));
            ed("unbase64", "", "", () => Tool(TextTools.Base64Decode));
            ed("url", "", "", () => Tool(TextTools.UrlEncode));
            ed("unurl", "", "", () => Tool(TextTools.UrlDecode));
            ed("html", "", "", () => Tool(TextTools.HtmlEncode));
            ed("unhtml", "", "", () => Tool(TextTools.HtmlDecode));
            ed("md5", "", "", () => Hash("MD5", TextTools.Md5));
            ed("sha1", "", "", () => Hash("SHA-1", TextTools.Sha1));
            ed("sha256", "", "", () => Hash("SHA-256", TextTools.Sha256));
            Add("compare", Fa.CodeCompare, "Ctrl+Alt+C", () => OpenMenu(MenuOf(CompareItems()), _tabTools, PlacementMode.Bottom));
            Add("project", Fa.FolderTree, "Ctrl+Alt+O", () => ShowPalette(">" + Loc.T("menu.projects") + ": "));
            ed("sqlRun", Fa.Play, "Ctrl+Enter", () => { if (IsScratch(Cur)) { var a = RunPhp(); } else { var _ = SqlKey(false); } });
            ed("sqlAll", "", "Ctrl+Shift+Enter", () => { var _ = SqlKey(true); });
            ed("sqlExplain", Fa.Stopwatch, "Ctrl+Alt+E", () => { var _ = Explain(); });
            Add("dbBackup", Fa.Download, "", Backup);
            Add("dbLoad", Fa.Upload, "", LoadSql);
            Add("http", Fa.Globe, "Ctrl+Alt+H", HttpDialog);
            Add("secCheck", Fa.ShieldHalved, "", () => { var _ = CheckSecurity(); });
            Add("keys", Fa.Keyboard, "", () => new KeysWindow(this).ShowDialog());
            Add("defaultApps", Fa.FileLines, "", DefaultApps);
            Add("deploy", Fa.CloudArrowUp, "Ctrl+Alt+U", DeployDialog);
            Add("ssh", Fa.Server, "", () => SshTerminal());
            Add("log", Fa.TriangleExclamation, "", LogPanel);
            Add("logPick", "", "", () => { if (Sites.Count > 0) OpenMenu(MenuOf(new object[] { Item(Loc.T("log.open"), Fa.FolderOpen, PickLog), Item(Loc.T("log.server"), Fa.Server, PickServerLog) }), _tabTools, PlacementMode.Bottom); else PickLog(); });
            Add("deadCode", Fa.TrashCan, "", () => { var _ = FindDeadCode(); });
            Add("scratch", Fa.Code, "Ctrl+Alt+N", OpenScratch);
            ed("phpRun", Fa.Play, "Ctrl+Alt+Enter", () => { var _ = RunPhp(); });
            Add("extractFunction", Fa.Code, "Ctrl+Alt+M", () => { var _ = Extract(true); }, editor: true);
            Add("extractVariable", Fa.DollarSign, "Ctrl+Alt+V", () => { var _ = Extract(false); }, editor: true);
            Add("phpDoc", Fa.Comment, "Ctrl+Alt+J", MakeDoc, editor: true);
            Add("phpVersion", Fa.ListCheck, "", AskVersion);
            Add("cssUnused", Fa.Palette, "", () => { var _ = UnusedStyles(); });
            Add("gitLog", Fa.ClockRotateLeft, "Ctrl+Shift+H", ShowGitLog);
            Add("gitHub", Fa.CodeBranch, "Ctrl+Shift+J", ShowGitHub);
            Add("hubSign", Fa.User, "", SignHere);
            Add("clone", Fa.Download, "", CloneDialog);
            Add("publish", Fa.CloudArrowUp, "", PublishDialog);
            Add("newPull", Fa.CodeMerge, "", () => Begin("pulls"));
            Add("newIssue", Fa.CircleExclamation, "", () => Begin("issues"));
            Add("newRelease", Fa.Rocket, "", () => Begin("releases"));
            Add("aiEdit", Fa.WandMagicSparkles, "Ctrl+Shift+I", () => { var _ = AiEdit(); }, editor: true);
            Add("breakIf", Fa.CircleQuestion, "", () => { var d = Cur!; int l = Sci.CaretLine; OpenMenu(MenuOf(BreakItems(d, l)), _tabTools, PlacementMode.Bottom); });
            ed("numbersIn", Fa.ListOl, "Alt+C", Numbers);
            ed("clipHistory", Fa.Paste, "Ctrl+Shift+V", ClipMenu);
            Add("hex", Fa.Hashtag, "", HexHere);
            Add("folders", Fa.FolderTree, "", () => CompareFolders());
            ed("quickFix", Fa.WandMagicSparkles, "Ctrl+.", () => { if (!FixHere()) Say(Loc.T("fix.none")); });
            Add("langCheck", Fa.Language, "", LangCheck);
            Add("regex", Fa.Asterisk, "Ctrl+Alt+R", () => { var s = Sci.HasSelection && Sci.SelEnd - Sci.SelStart < 20000 ? Sci.Selected : ""; bool rx = s.Length > 0 && s.Length < 300 && !s.Contains("\n"); new RegexWindow(this, rx ? s.Trim('\'', '"') : "", rx || s.Length == 0 ? TextOf(Cur!).Substring(0, Math.Min(4000, TextOf(Cur!).Length)) : s, PhpPath_()).Show(); });
            Add("spell", Fa.SpellCheck, "", () => { S.Spell = !S.Spell; CheckSpelling(Cur!); }, check: () => S.Spell);
            Add("palette", Fa.Terminal, "F1", () => ShowPalette(">"));
            Add("quickOpen", Fa.FileCircleQuestion, "Ctrl+P", () => ShowPalette(""));
            Add("quickText", Fa.Hashtag, "", () => ShowPalette("#"));
            Add("quickHelp", Fa.CircleQuestion, "", () => ShowPalette("?"));
            Add("quickFunction", "", "Ctrl+Shift+G", () => ShowPalette("@"));
            Add("terminal", Fa.Terminal, "Ctrl+`", ToggleTerminal, check: () => _results.Visibility == Visibility.Visible && _bottom == "terminal");
            Add("terminalNew", "", "Ctrl+Shift+N", () => NewTerminal());
            Add("run", Fa.Globe, "Ctrl+F5", () => { var _ = RunSite(_dbg != null && S.SiteUrl.Length == 0); });
            Add("runStop", Fa.Stop, "", StopSite);
            Add("debug", Fa.Bug, "F5", DebugKey);
            Add("debugStop", Fa.Stop, "Shift+F5", StopDebug);
            Add("stepOver", Fa.ArrowRight, "F10", () => Step("step_over"));
            Add("stepInto", Fa.ArrowDown, "F11", () => Step("step_into"));
            Add("stepOut", Fa.ArrowUp, "Shift+F11", () => Step("step_out"));
            Add("breakpoint", Fa.Circle, "F9", () => ToggleBreak(Cur!, Sci.CaretLine));
            ed("rename", Fa.Pen, "Shift+F6", () => { var _ = RenameSymbol(); });
            ed("format", Fa.AlignLeft, "Alt+Shift+F", FormatText);
            ed("aiComplete", Fa.WandMagicSparkles, "Alt+\\", () => { var _ = AiComplete(true); });
            Add("aiAsk", Fa.Robot, "Ctrl+Alt+A", () => { var _ = AiAsk(); });
            Add("aiAuto", "", "", () => { S.AiAuto = !S.AiAuto; DropGhost(); }, check: () => S.AiAuto);
            Add("sticky", "", "", () => { S.Sticky = !S.Sticky; LinesAgain(); }, check: () => S.Sticky);
            Add("bracketColors", "", "", () => { S.BracketColors = !S.BracketColors; LinesAgain(); }, check: () => S.BracketColors);
            Add("blame", Fa.CodeBranch, "", () => { S.Blame = !S.Blame; LinesAgain(); }, check: () => S.Blame);
            Add("print", Fa.Print, "Ctrl+Alt+P", Print);
            Add("exportHtml", Fa.FileExport, "", ExportHtml);
            Add("preview", Fa.Eye, "Ctrl+Shift+M", Preview, check: () => _md != null);
            Add("definition", Fa.ArrowRightLong, "F12", GoToDefinition);
            Add("peek", Fa.Eye, "Alt+F12", Peek);
            Add("hover", Fa.CircleInfo, "Ctrl+K Ctrl+I", HoverHere);
            Add("nextChange", Fa.ArrowDown, "Alt+F5", () => NextChange(1));
            Add("prevChange", Fa.ArrowUp, "Alt+Shift+F5", () => NextChange(-1));
            Add("gitMarks", Fa.CodeBranch, "", () => { S.GitMarks = !S.GitMarks; ChangesAgain(); RefreshPages(); }, check: () => S.GitMarks);
            Add("usages", "", "Shift+F12", Usages);
            Add("back", Fa.ArrowLeft, "Alt+Left", GoBack);
            Add("manual", Fa.Book, "Ctrl+F1", Manual);
            Add("checkFolder", Fa.ListCheck, "", () => { var _ = CheckFolder(); });
            Add("ownCommands", Fa.PuzzlePiece, "", EditOwn);
            Add("snippets", Fa.Pen, "", EditSnippets);
            ed("color", Fa.Palette, "", PickColor);
            Add("macroRecord", Fa.Circle, "Ctrl+Shift+R", RecordMacro, check: () => _recording != null);
            Add("macroPlay", Fa.Play, "Ctrl+Shift+P", () => PlayMacro());
            Add("macroTimes", "", "", PlayTimes);
            Add("macroEnd", "", "", () => PlayMacro(0));
            Add("macroSave", Fa.FloppyDisk, "", SaveMacro);
            Add("settings", Fa.Gear, "Ctrl+,", () => ShowSettings());
            Add("theme", Fa.Palette, "", NextTheme);
            Add("update", Fa.Download, "", () => { var _ = CheckUpdate(false); });
            Add("about", Fa.CircleInfo, "", () => new AboutWindow(this).ShowDialog());
            AddOwn();
            _fixKeys = KeysOf("quickFix");
        }

        string PhpPath_() { if (!_tools.TryGetValue("php", out var p)) _tools["php"] = p = Checks.Find("php", S.PhpPath); return p; }
        public void CopyText(string t) { Copy(t); Say(Loc.T("tool.copied")); }

        void NextTheme()
        {
            int i = ThemeDef.All.FindIndex(t => t.Id == Ui.Theme.Id);
            SetTheme(ThemeDef.All[(i + 1) % ThemeDef.All.Count].Id);
            Say(Loc.T("theme") + ": " + Ui.Theme.Title);
        }

        public void SetTheme(string id) { S.Theme = id; ApplyTheme(); }

        // ------------------------------------------------------------------ keys

        (int vk, int mods) _chord;
        DateTime _chordAt;

        /// <summary>The second half of Ctrl+K Z. Ctrl may stay pressed for it.</summary>
        bool SecondKey(int vk, int mods)
        {
            if (_chord.vk == 0) return false;
            if (vk >= 0x10 && vk <= 0x12 || vk >= 0xA0 && vk <= 0xA5 || vk == 0x5B || vk == 0x5C) return true;       // Shift, Ctrl, Alt, Win alone
            var first = _chord;
            _chord = default;
            _stMsg.Text = "";
            if ((DateTime.UtcNow - _chordAt).TotalSeconds > 5) return false;
            var all = _cmd.Values.Where(c => c.Chord.first == first && c.Chord.second.vk == vk).ToList();
            var x = all.FirstOrDefault(c => c.Chord.second.mods == mods) ?? all.FirstOrDefault(c => c.Chord.second.mods == 0 && mods == first.mods);
            if (x != null) Dispatcher.BeginInvoke(x.Run);
            return true;
        }

        bool OnKey(int vk, int mods, bool editor)
        {
            if (SecondKey(vk, mods)) return true;
            if (vk == 0x09 && (mods & ModCtrl) != 0 && (mods & ModAlt) == 0) { SwitchTab((mods & ModShift) != 0 ? -1 : 1); return true; }
            if (vk == 0x09 && mods == 0 && editor) { bool done = false; Muted(() => done = SnippetKey()); return done; }
            if (vk == 0x1B && mods == 0)
            {
                if (_card != null) { CloseCard(); return true; }
                if (editor && DropGhost()) return true;
                if (editor && _fields != null) { _fields = null; return false; }
                if (editor && Sci.Int(M.CallTipActive) != 0) { _tip = false; return false; }
                if (editor && (Sci.Int(M.AutoCActive) != 0 || Sci.Int(M.GetSelections) > 1)) return false;
                if (_peekAt != null) { ClosePeek(); return true; }
                if (_findRow.Visibility == Visibility.Visible) { HideFind(); return true; }
                if (_zen) return ZenEsc();
                if (_full) { FullScreen(); return true; }
                if (!editor) { _view.FocusEditor(); return true; }
                return false;
            }
            if (vk >= '1' && vk <= '9' && mods == ModCtrl)
            {
                int i = vk == '9' ? _docs.Count - 1 : vk - '1';
                if (i < _docs.Count) Show(_docs[i]);
                return true;
            }
            // F5 in the tree reads the folder again
            if (vk == 0x74 && mods == 0 && _tree.IsKeyboardFocusWithin) return false;
            foreach (var c in _cmd.Values)
            {
                if (c.Native || c.Vk != vk || c.Mods != mods || c.Vk == 0) continue;
                // F11 is the full screen until there is something to step through
                if ((c.Id == "full" || c.Id == "stepInto") && (c.Id == "full") == (_dbg?.Waiting == true) && Hotkey.Same(_cmd["full"].Keys, _cmd["stepInto"].Keys)) continue;
                if (c.Editor && !editor) return false;
                // after this message: a command may open a window
                Dispatcher.BeginInvoke(c.Run);
                return true;
            }
            if (_cmd.Values.FirstOrDefault(c => c.Chord.first == (vk, mods) && vk != 0) is Command two)
            {
                _chord = (vk, mods);
                _chordAt = DateTime.UtcNow;
                Say(two.Keys.Split(' ')[0] + " …");
                return true;
            }
            return false;
        }

        /// <summary>Ctrl+Tab goes back to the tab used before; pressed again at once it goes further down the list.</summary>
        void SwitchTab(int dir)
        {
            if (_docs.Count < 2) return;
            var now = DateTime.UtcNow;
            if ((now - _lastSwitch).TotalSeconds > 1.2 || _switchList.Count != _docs.Count) { _switchList = _mru.Concat(_docs.Where(d => !_mru.Contains(d))).ToList(); _switchAt = 0; }
            _lastSwitch = now;
            _switchAt = (_switchAt + dir + _switchList.Count) % _switchList.Count;
            Show(_switchList[_switchAt]);
            _view.FocusEditor();
        }

        DateTime _lastSwitch;
        List<Doc> _switchList = new List<Doc>();
        int _switchAt;

        // ------------------------------------------------------------------ menus

        internal static MenuItem Item(string title, string icon, Action run, string? keys = null, bool on = true, bool check = false)
        {
            var i = new MenuItem { Header = Plain(title), InputGestureText = keys ?? "", IsEnabled = on, IsChecked = check };
            if (icon.Length > 0) i.Icon = Ui.Icon(icon, "muted", 13);
            i.Click += (s, e) => { e.Handled = true; run(); };
            return i;
        }

        MenuItem Cmd(string id)
        {
            var c = _cmd[id];
            return Item(c.Title, c.Icon, c.Run, c.Keys, true, c.Checked?.Invoke() ?? false);
        }

        /// <summary>The items are made when the submenu opens: ticks and lists are always right, the start is quick.</summary>
        MenuItem Sub(string key, string icon, Func<IEnumerable<object>> items) { var m = SubOf(Loc.T(key), items, icon); m.Tag = key; return m; }

        MenuItem SubOf(string title, Func<IEnumerable<object>> items, string icon = "")
        {
            var m = new MenuItem { Header = Plain(title) };
            if (icon.Length > 0) m.Icon = Ui.Icon(icon, "muted", 13);
            m.Items.Add(new MenuItem());
            m.SubmenuOpened += (s, e) =>
            {
                if (e.OriginalSource != m) return;
                m.Items.Clear();
                foreach (var i in items()) m.Items.Add(i);
            };
            return m;
        }

        IEnumerable<object> List(string ids) => ids.Split(' ').Select(x => x == "-" ? new Separator() : (object)Cmd(x));

        IEnumerable<MenuItem> MainMenu()
        {
            yield return Sub("menu.file", Fa.File, () => List("new open openFolder quickOpen").Concat(new object[] { Sub("menu.recent", Fa.ClockRotateLeft, Recent), Sub("menu.projects", Fa.FolderTree, ProjectItems) }).Concat(List("- save saveAs saveAll reload - print exportHtml - close closeAll reopen - exit")));
            yield return Sub("menu.edit", Fa.Pen, () => List("undo redo - cut copy paste clipHistory delete selectAll - duplicate deleteLine lineUp lineDown join -").Concat(new object[]
            {
                Sub("menu.lines", Fa.ArrowDownAZ, () => List("sortAsc sortDesc sortNum reverse - unique removeEmpty trimEnd trimBoth - tabsToSpaces spacesToTabs")),
                Sub("menu.case", Fa.Font, () => List("upper lower title invert")),
                Cmd("numbersIn"),
                Cmd("quickFix"),
                Sub("menu.php", Fa.Code, () => List("extractFunction extractVariable phpDoc rename")),
                Sub("menu.cursors", Fa.Pen, () => List("addNext addAll cursorUp cursorDown cursorEnds")),
            }).Concat(List("comment blockComment - complete date color")).Concat(new object[] { Sub("menu.snippets", Fa.PuzzlePiece, SnippetItems) }).Concat(List("- format")));
            yield return Sub("menu.search", Fa.MagnifyingGlass, () => List("quickOpen palette quickFunction quickText - find findNext findPrev replace findFiles markText - definition peek hover usages back - goto brace braceSelect - nextError prevError - nextChange prevChange - mark markNext markPrev markClear"));
            yield return Sub("menu.view", Fa.Eye, () => List("wrap spaces guides numbers minimap phpTint sticky bracketColors blame gitMarks spell - side panel problems output terminal split preview").Concat(new object[] { new Separator(), Sub("lay.title", Fa.TableColumns, LayoutItems) }).Concat(List("classic full zen - zoomIn zoomOut zoom0 - foldAll unfoldAll - welcome")).Concat(new object[] { Sub("theme", Fa.Palette, Themes) }));
            yield return Sub("menu.encoding", Fa.Language, EncodingItems);
            yield return Sub("menu.language", Fa.Code, LanguageItems);
            yield return Sub("menu.run", Fa.Play, () => List("scratch phpRun - run runStop log logPick - debug debugStop - stepOver stepInto stepOut - breakpoint breakIf -").Concat(new object[] { Cmd("terminal"), SubOf(Loc.T("term.new"), ShellItems) }));
            yield return Sub("menu.server", Fa.Server, () => List("deploy ssh logPick http - sqlRun sqlAll sqlExplain - dbBackup dbLoad"));
            yield return Sub("menu.ai", Fa.WandMagicSparkles, () => List("aiEdit aiComplete aiAsk aiAuto"));
            yield return Sub("menu.tools", Fa.Wrench, () => new object[] { Sub("cmd.compare", Fa.CodeCompare, CompareItems), Cmd("folders"), Cmd("gitLog"), HubMenu() }.Concat(List("- checkFolder secCheck deadCode cssUnused langCheck")).Concat(new object[] { Sub("cmd.phpVersion", Fa.ListCheck, VersionItems) }).Concat(List("- regex http hex manual - jsonFormat - base64 unbase64 url unurl html unhtml - md5 sha1 sha256")));
            yield return Sub("menu.own", Fa.PuzzlePiece, OwnItems);
            yield return Sub("menu.macro", Fa.Play, MacroItems);
        }

        MenuItem HubMenu() => SubOf("GitHub", () => List("gitHub - newPull newIssue newRelease - clone publish - hubSign"), Fa.CodeBranch);

        IEnumerable<object> Recent()
        {
            var files = S.Recent.Where(p => !_docs.Any(d => Same(d.Path, p))).Take(15).ToList();
            foreach (var p in files)
            {
                var i = Item(Path.GetFileName(p) + "   " + Short(Path.GetDirectoryName(p) ?? ""), "", () => { if (File.Exists(p)) Open(p); else { S.Recent.Remove(p); Info(Loc.T("open.gone", p)); } });
                i.ToolTip = p;
                yield return i;
            }
            if (files.Count == 0) { yield return Item(Loc.T("recent.none"), "", () => { }, null, false); yield break; }
            yield return new Separator();
            yield return Item(Loc.T("recent.clear"), Fa.TrashCan, () => S.Recent.Clear());
        }

        static string Short(string dir) => dir.Length <= 50 ? dir : dir.Substring(0, 3) + "…" + dir.Substring(dir.Length - 44);

        IEnumerable<object> Themes()
        {
            yield return Item(Loc.T("theme.system"), Fa.Desktop, () => SetTheme("system"), null, true, S.Theme == "system");
            yield return new Separator();
            foreach (var t in ThemeDef.All) yield return Item(t.Title, "", () => SetTheme(t.Id), null, true, S.Theme == t.Id);
        }

        IEnumerable<object> LanguageItems()
        {
            var d = Cur!;
            MenuItem li(Language l) => Item(l.Id == "txt" ? Loc.T("lang.text") : l.Title, "", () => SetLanguage(d, l, true), null, true, d.Lang == l);
            yield return li(Languages.Plain);
            yield return new Separator();
            var top = new[] { "php", "html", "css", "js", "ts", "json", "sql", "python", "cs", "cpp", "xml", "ini", "bat", "powershell", "bash", "markdown", "yaml" };
            foreach (var id in top) yield return li(Languages.Get(id));
            yield return Sub("lang.more", "", () => Languages.All.Skip(1).Where(l => !top.Contains(l.Id)).OrderBy(l => l.Title).Select(l => (object)li(l)));
        }

        IEnumerable<object> EncodingItems()
        {
            var d = Cur!;
            foreach (var e in TextEnc.All.Where(x => x.Group.Length == 0)) yield return Item(e.Title, "", () => SetEncoding(d, e), null, true, d.Encoding == e);
            foreach (var g in TextEnc.All.Where(x => x.Group.Length > 0).GroupBy(x => x.Group))
                yield return Sub(g.Key, "", () => g.Select(e => (object)Item(e.Title, "", () => SetEncoding(d, e), null, true, d.Encoding == e)));
            yield return new Separator();
            if (d.Path.Length > 0)
                yield return Sub("enc.reopen", Fa.Rotate, () => TextEnc.All.Select(e => (object)Item(e.Title, "", () =>
                {
                    if (d.IsDirty && Msg.Ask(this, Loc.T("reload.ask", d.Name), Loc.T("disk.reload"), Loc.T("cancel")) != 0) return;
                    Reload(d, e);
                }, null, true, d.Encoding == e)));
            yield return Sub("st.eol", Fa.TurnDown, EolItems);
        }

        IEnumerable<object> EolItems() => new[] { Eol.CrLf, Eol.Lf, Eol.Cr }.Select(e => (object)Item(TextFile.EolTitle(e), "", () => SetEol(Cur!, e), null, true, Cur!.Eol == e));

        static ContextMenu MenuOf(IEnumerable<object> items)
        {
            var m = new ContextMenu();
            foreach (var i in items) m.Items.Add(i);
            return m;
        }

        ContextMenu LanguageMenu() => MenuOf(LanguageItems());
        ContextMenu EncodingMenu() => MenuOf(EncodingItems());
        ContextMenu EolMenu() => MenuOf(EolItems());

        ContextMenu TabMenu()
        {
            var d = Cur!;
            var l = new List<object> { Item(Loc.T("tabs.useSpaces"), "", () => SetTabs(false, d.TabSize), null, true, !d.UseTabs), Item(Loc.T("tabs.useTabs"), "", () => SetTabs(true, d.TabSize), null, true, d.UseTabs), new Separator() };
            foreach (var n in new[] { 2, 3, 4, 8 }) l.Add(Item(Loc.T("tabs.width", n), "", () => SetTabs(d.UseTabs, n), null, true, d.TabSize == n));
            l.Add(new Separator());
            l.AddRange(List("tabsToSpaces spacesToTabs"));
            return MenuOf(l);
        }

        void SetTabs(bool tabs, int size)
        {
            var d = Cur!;
            d.UseTabs = tabs;
            d.TabSize = size;
            Sci.Call(M.SetUseTabs, tabs ? 1 : 0);
            Sci.Call(M.SetTabWidth, size);
            UpdateStatus();
        }

        void EditorMenu(EditorView v)
        {
            UseView(v);
            if (BreakMenu(v)) return;
            var l = new List<object>();
            l.AddRange(SpellItems());
            if (FixOf() != null) { l.Add(Cmd("quickFix")); l.Add(new Separator()); }
            var word = Sci.HasSelection ? Sci.Selected : "";
            l.AddRange(List("undo redo - cut copy paste selectAll -"));
            if (word.Length > 0 && word.Length < 200 && !word.Contains("\n"))
            {
                l.Add(Item(Loc.T("ctx.findAll"), Fa.MagnifyingGlass, () => FindInFiles(word, openTabs: true)));
                if (S.Folder.Length > 0) l.Add(Item(Loc.T("ctx.findFolder"), Fa.FolderTree, () => FindInFiles(word, openTabs: false)));
                l.Add(new Separator());
            }
            if (word.Length > 0 && Cur!.Lang.Id == "php") { l.AddRange(List("extractFunction extractVariable -")); }
            if (word.Length == 0 && Cur!.Lang.Id == "php") l.Add(Cmd("phpDoc"));
            if (word.Length == 0 && Cur!.Lang.Id != "php" && !JsCode.IsJs(Cur.Lang.Id) && MayStyle(Cur)) { l.AddRange(List("definition usages -")); }
            if (word.Length == 0 && Cur!.Lang.Id == "php" || JsCode.IsJs(Cur!.Lang.Id)) { l.AddRange(List("definition peek usages rename")); if (Cur.Lang.Id == "php") l.Add(Cmd("manual")); l.Add(new Separator()); }
            if (Cur.Lang.Id == "sql" || Sci.HasSelection && Cur.Lang.Id == "php" && _db != null) { l.Add(Cmd("sqlRun")); l.Add(Cmd("sqlExplain")); }
            else if (Cur.Lang.Id == "php" && SqlExplain.FromPhp(TextOf(Cur), Utf8Map.ToChar(TextOf(Cur), Sci.Caret)).Length > 0) l.Add(Cmd("sqlExplain"));
            if (Cur.Lang.Id == "php" && (Sci.HasSelection || IsScratch(Cur))) l.Add(Cmd("phpRun"));
            if (ColorHere() != null) l.Add(Cmd("color"));
            if (Cur.Lang.Id == "php" && Cur.Path.Length > 0) l.Add(Cmd("breakpoint"));
            if (S.AiUrl.Length > 0) { l.Add(Cmd("aiEdit")); l.Add(Cmd("aiAsk")); }
            l.AddRange(List("comment duplicate mark"));
            var m = MenuOf(l);
            m.Placement = PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
