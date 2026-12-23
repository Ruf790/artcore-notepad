using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The site started with one key; PHP stopped at a line and looked into (Xdebug).
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ the site

        TerminalView? _site;
        string _siteUrl = "", _siteRoot = "";
        bool _siteDebug;

        async Task<string> PhpExe()
        {
            if (!_tools.TryGetValue("php", out var php)) _tools["php"] = php = await Task.Run(() => Checks.Find("php", S.PhpPath));
            if (php.Length == 0) Info(Loc.T("check.noPhp"), (Loc.T("cmd.settings"), () => ShowSettings("PhpPath")));
            return php;
        }

        /// <summary>Starts PHP's own web server in the folder of the project (or takes the user's one) and opens the page.</summary>
        async Task<bool> RunSite(bool debug, bool open = true)
        {
            var d = Cur!;
            if (d.Remote != null) { Info(Loc.T("site.remote")); return false; }
            if (d.IsDirty && d.Path.Length > 0) Save(d);
            // a page is opened itself; from a style or a script one goes to the front page
            var page = d.Path.Length > 0 && (d.Lang.Id == "php" || d.Lang.Id == "html") ? d.Path : "";
            if (S.Folder.Length == 0 && d.Path.Length == 0) { Info(Loc.T("prev.save")); return false; }
            var root = SiteRun.Root(S.Folder, page.Length > 0 ? page : S.Folder.Length > 0 ? "" : d.Path);
            string url;
            if (S.SiteUrl.Length > 0) url = SiteRun.Address(S.SiteUrl, root, page);
            else
            {
                if (_site == null || !_site.Running || !Same(_siteRoot, root) || _siteDebug != debug)
                {
                    var php = await PhpExe();
                    if (php.Length == 0) return false;
                    if (_site != null) CloseTerminal(_site);
                    int port = SiteRun.FreePort(8000);
                    var cmd = "\"" + php + "\"" + (debug ? SiteRun.XdebugFlags + _dbgPort : "") + " -S 127.0.0.1:" + port + " -t \"" + root.TrimEnd('\\') + "\"";
                    var t = StartTerminal(Loc.T("site.title") + " :" + port, "site", cmd, root, false);
                    if (t == null) return false;
                    _site = t;
                    _siteUrl = "http://127.0.0.1:" + port;
                    _siteRoot = root;
                    _siteDebug = debug;
                    if (!await Answers(t)) { Info(Loc.T("site.failed")); return false; }
                }
                url = SiteRun.Address(_siteUrl, root, page);
            }
            LastUrl = url;
            if (!open || App.SelfTestMode) return true;
            var b = ArtCoreBrowser();
            if (b.Length > 0) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(b, "\"" + url + "\"") { UseShellExecute = false });
            else Shell(url);
            Say(Loc.T("site.opened", url));
            return true;
        }

        public string LastUrl = "";

        /// <summary>PHP says "Development Server (…) started" when it is ready.</summary>
        static async Task<bool> Answers(TerminalView t)
        {
            for (int i = 0; i < 160 && !t.Ended; i++)
            {
                if (t.Screen.ScreenText().Contains("started")) return true;
                await Task.Delay(50);
            }
            return !t.Ended;
        }

        void StopSite() { if (_site != null) CloseTerminal(_site); else Say(Loc.T("site.none")); }

        // ------------------------------------------------------------------ breakpoints

        static string PhpPath(Doc d) => d.Remote != null ? d.Remote.Path : d.Path;

        void ToggleBreak(Doc d, int line)
        {
            if (d.Lang.Id != "php" || d.Path.Length == 0) { Say(Loc.T("dbg.onlyPhp")); return; }
            bool on = With(d, s =>
            {
                if ((s.Int(M.MarkerGet, line) & 1 << EditorStyle.MarkBreak) != 0) { d.NoteOf.Remove(BreakHandle(s, line)); s.Call(M.MarkerDelete, line, EditorStyle.MarkBreak); PaintNotes(d, s); return false; }
                s.Call(M.MarkerAdd, line, EditorStyle.MarkBreak);
                return true;
            });
            _backupTimer.Start();
            if (_dbg != null && _dbg.Active) { var _ = Quiet(on ? _dbg.AddBreakpoint(PhpPath(d), line + 1) : _dbg.RemoveBreakpoint(PhpPath(d), line + 1)); }
            ShowBreaks();
        }

        /// <summary>The marker of the breakpoint in this line, -1 = none.</summary>
        static int BreakHandle(SciWindow s, int line)
        {
            for (int i = 0; i < 20; i++)
            {
                int h = s.Int(M.MarkerHandleFromLine, line, i);
                if (h < 0) return -1;
                if (s.Int(M.MarkerNumberFromLine, line, i) == EditorStyle.MarkBreak) return h;
            }
            return -1;
        }

        static string NoteAt(Doc d, SciWindow s, int line) => d.NoteOf.Count > 0 && d.NoteOf.TryGetValue(BreakHandle(s, line), out var n) ? n : "";

        /// <summary>"?" in the red mark: only when a condition is true; "!": it writes and goes on.</summary>
        static void PaintNotes(Doc d, SciWindow s)
        {
            s.Call(M.MarkerDeleteAll, EditorStyle.MarkBreakIf);
            s.Call(M.MarkerDeleteAll, EditorStyle.MarkBreakLog);
            foreach (var x in d.NoteOf.ToList())
            {
                int l = s.Int(M.MarkerLineFromHandle, x.Key);
                if (l < 0) d.NoteOf.Remove(x.Key); else s.Call(M.MarkerAdd, l, x.Value.StartsWith("!") ? EditorStyle.MarkBreakLog : EditorStyle.MarkBreakIf);
            }
        }

        /// <summary>note = "?condition", "!text" or "" for a plain one; the breakpoint is set when there is none yet.</summary>
        internal void SetBreak(Doc d, int line, string note)
        {
            if (d.Lang.Id != "php" || d.Path.Length == 0) { Say(Loc.T("dbg.onlyPhp")); return; }
            With(d, s =>
            {
                int h = BreakHandle(s, line);
                if (h < 0) h = s.Int(M.MarkerAdd, line, EditorStyle.MarkBreak);
                if (note.Length > 1) d.NoteOf[h] = note; else d.NoteOf.Remove(h);
                PaintNotes(d, s);
            });
            _backupTimer.Start();
            if (_dbg != null && _dbg.Active) { var _ = Quiet(Again(_dbg, new DebugBreak { Path = PhpPath(d), Line = line + 1, Note = note })); }
            ShowBreaks();
        }

        static async Task Again(PhpDebugger g, DebugBreak b) { await g.RemoveBreakpoint(b.Path, b.Line); await g.AddBreakpoint(b); }

        List<object> BreakItems(Doc d, int line)
        {
            var (has, note) = With(d, s => (BreakHandle(s, line) >= 0, NoteAt(d, s, line)));
            void ask(string sign, string key)
            {
                var was = note.StartsWith(sign) ? note.Substring(1) : "";
                var t = AutoName != null ? AutoName(key) : InputWindow.Ask(this, Loc.T(key), was);
                if (t != null) SetBreak(d, line, sign + t);
            }
            var l = new List<object>
            {
                Item(Loc.T(has ? "dbg.remove" : "dbg.set"), Fa.Circle, () => ToggleBreak(d, line), _cmd["breakpoint"].Keys),
                new Separator(),
                Item(Loc.T("dbg.if"), Fa.CircleQuestion, () => ask("?", "dbg.ifAsk"), null, true, note.StartsWith("?")),
                Item(Loc.T("dbg.log"), Fa.Pen, () => ask("!", "dbg.logAsk"), null, true, note.StartsWith("!")),
            };
            if (note.Length > 0) l.Add(Item(Loc.T("dbg.plain"), Fa.RotateLeft, () => SetBreak(d, line, "")));
            return l;
        }

        /// <summary>The right button beside the text: what to do with the breakpoint of this line.</summary>
        bool BreakMenu(EditorView v)
        {
            var d = v.Doc;
            if (d == null || d.Lang.Id != "php" || d.Path.Length == 0) return false;
            Native.GetCursorPos(out var p);
            if (!Native.GetWindowRect(v.Sci.Handle, out var r)) return false;
            int x = p.X - r.Left, y = p.Y - r.Top;
            if (x < 0 || y < 0 || p.Y > r.Bottom || x > v.Sci.Int(M.GetMarginWidthN, EditorStyle.MarginLines) + v.Sci.Int(M.GetMarginWidthN, EditorStyle.MarginMarks)) return false;
            int line = v.Sci.LineOf(v.Sci.Int(M.PositionFromPoint, x, y));
            var m = MenuOf(BreakItems(d, line));
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
            return true;
        }

        static async Task Quiet(Task t) { try { await t; } catch (IOException) { } }

        List<int> BreaksOf(Doc d) => d.Loaded ? With(d, s => MarksOf(s, EditorStyle.MarkBreak)) : d.Breaks;

        string NoteOfBreak(Doc d, int line) => d.Loaded ? With(d, s => NoteAt(d, s, line)) : d.Breaks.IndexOf(line) is var i && i >= 0 && i < d.BreakNotes.Count ? d.BreakNotes[i] : "";

        List<DebugBreak> AllBreaks() => _docs.Where(d => d.Path.Length > 0 && d.Lang.Id == "php").SelectMany(d => BreaksOf(d).Select(l => new DebugBreak { Path = PhpPath(d), Line = l + 1, Note = NoteOfBreak(d, l) })).ToList();

        // ------------------------------------------------------------------ the debugger

        PhpDebugger? _dbg;
        int _dbgPort = 9003;
        TreeView _dbgVars = null!;
        ListBox _dbgStack = null!, _dbgBreaks = null!;
        TextBlock _dbgState = null!;
        TextBox _dbgWatch = null!;
        Grid _dbgPanel = null!;
        StackPanel _dbgStart = null!;
        WrapPanel _dbgButtons = null!;
        int _dbgLevel;
        List<DebugFrame> _frames = new List<DebugFrame>();
        List<DebugValue> _locals = new List<DebugValue>();
        Doc? _stopDoc;

        UIElement BuildDebug()
        {
            var g = _dbgPanel = new Grid();
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(3, GridUnitType.Star), GridLength.Auto, new GridLength(1.2, GridUnitType.Star), GridLength.Auto, new GridLength(1, GridUnitType.Star) }) g.RowDefinitions.Add(new RowDefinition { Height = h });
            _dbgState = Ui.Label("", "muted", 12);
            _dbgState.TextWrapping = TextWrapping.Wrap;
            _dbgState.Margin = new Thickness(14, 2, 10, 8);
            g.Children.Add(_dbgState.At(0));
            _dbgStart = new StackPanel { Margin = new Thickness(12, 0, 12, 10) };
            void start(string key, string mode)
            {
                var b = Ui.TextButton(Loc.T(key), () => { var _ = StartDebug(mode); }, mode == S.DebugMode);
                b.Margin = new Thickness(0, 0, 0, 6);
                b.ToolTip = Loc.T(key + "Tip");
                _dbgStart.Children.Add(b);
            }
            start("dbg.page", "page");
            start("dbg.script", "script");
            start("dbg.wait", "wait");
            var er = new CheckBox { Content = Loc.T("dbg.errors"), IsChecked = S.DebugErrors, Margin = new Thickness(0, 4, 0, 0) };
            er.Click += (s, e) => S.DebugErrors = er.IsChecked == true;
            _dbgStart.Children.Add(er);
            g.Children.Add(_dbgStart.At(1));
            _dbgButtons = new WrapPanel { Margin = new Thickness(8, 0, 8, 6) };
            foreach (var id in "debug stepOver stepInto stepOut debugStop".Split(' '))
            {
                var c = _cmd[id];
                _dbgButtons.Children.Add(Ui.IconButton(id == "debug" ? Fa.Play : c.Icon, (id == "debug" ? Loc.T("dbg.continue") : c.Title) + " (" + c.Keys + ")", c.Run, 14, 34, 30));
            }
            g.Children.Add(_dbgButtons.At(2));

            var vars = new DockPanel();
            _dbgWatch = new TextBox { Margin = new Thickness(10, 2, 10, 4), ToolTip = Loc.T("dbg.watchTip") };
            _dbgWatch.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || _dbgWatch.Text.Trim().Length == 0) return;
                e.Handled = true;
                S.Watches.Remove(_dbgWatch.Text.Trim());
                S.Watches.Insert(0, _dbgWatch.Text.Trim());
                _dbgWatch.Text = "";
                var _ = ShowVariables();
            };
            var wl = Ui.Label(Loc.T("dbg.watch"), "muted", 11.5);
            wl.Margin = new Thickness(12, 2, 0, 2);
            vars.Children.Add(wl.DockTo(Dock.Top));
            vars.Children.Add(_dbgWatch.DockTo(Dock.Top));
            _dbgVars = new TreeView { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12 };
            vars.Children.Add(_dbgVars);
            g.Children.Add(vars.At(3));
            FrameworkElement head(string key) { var t = Ui.Label(Loc.T(key), "accent", 12); t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(12, 8, 0, 3); return t; }
            g.Children.Add(head("dbg.stack").At(4));
            _dbgStack = new ListBox();
            _dbgStack.PreviewMouseLeftButtonUp += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (_dbgStack.SelectedItem is ListBoxItem i && i.Tag is DebugFrame f) { _dbgLevel = f.Level; GoToFrame(f); var _ = ShowVariables(); } }));
            g.Children.Add(_dbgStack.At(5));
            g.Children.Add(head("dbg.breaks").At(6));
            _dbgBreaks = new ListBox();
            _dbgBreaks.PreviewMouseLeftButtonUp += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (_dbgBreaks.SelectedItem is ListBoxItem i && i.Tag is ValueTuple<Doc, int> b && _docs.Contains(b.Item1)) { Show(b.Item1); Sci.GoToLine(b.Item2); _view.FocusEditor(); } }));
            g.Children.Add(_dbgBreaks.At(7));
            return g;
        }

        void ShowDebug()
        {
            if (_dbgPanel == null) return;
            bool on = _dbg != null, stop = _dbg?.Waiting == true;
            _dbgStart.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            _dbgButtons.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < 4; i++) _dbgButtons.Children[i].IsEnabled = stop;
            if (!on) _dbgState.Text = Loc.T("dbg.off");
            else if (!stop) _dbgState.Text = Loc.T(_dbg!.Active ? "dbg.running" : S.DebugMode == "wait" ? "dbg.waitingAny" : "dbg.waiting", _dbgPort);
            if (!stop)
            {
                _dbgVars.Items.Clear();
                _dbgStack.Items.Clear();
                foreach (var w in S.Watches) _dbgVars.Items.Add(WatchNode(w, "", false));
            }
            ShowBreaks();
        }

        void ShowBreaks()
        {
            if (_dbgBreaks == null || S.SideView != "debug") return;
            _dbgBreaks.Items.Clear();
            foreach (var d in _docs.Where(d => d.Lang.Id == "php"))
                foreach (var l in BreaksOf(d)) 
                {
                    var row = new DockPanel();
                    row.Children.Add(Ui.Label(d.Name + ":" + (l + 1)).DockTo(Dock.Left));
                    var note = NoteOfBreak(d, l);
                    if (note.Length > 0) { var t = Ui.Label((note[0] == '?' ? Loc.T("dbg.when") : Loc.T("dbg.writes")) + " " + note.Substring(1), "muted", 11.5); t.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(t); }
                    var i = new ListBoxItem { Content = row, Tag = (d, l), ToolTip = d.Path + (note.Length > 0 ? "\n" + note.Substring(1) : "") };
                    i.MouseRightButtonUp += (s, e) => { e.Handled = true; if (_docs.Contains(d)) OpenMenu(MenuOf(BreakItems(d, l)), i, System.Windows.Controls.Primitives.PlacementMode.MousePoint); };
                    _dbgBreaks.Items.Add(i);
                }
            if (_dbgBreaks.Items.Count == 0) { var t = Ui.Label(Loc.T("dbg.noBreaks"), "muted", 12); t.TextWrapping = TextWrapping.Wrap; _dbgBreaks.Items.Add(new ListBoxItem { Content = t, IsHitTestVisible = false }); }
        }

        async Task StartDebug(string mode)
        {
            if (_dbg != null) return;
            S.DebugMode = mode;
            var d = Cur!;
            if (mode != "wait")
            {
                if (d.Remote != null) { Info(Loc.T("site.remote")); return; }
                if (mode == "script" && (d.Lang.Id != "php" || d.Path.Length == 0)) { Info(Loc.T("dbg.onlyPhp")); return; }
                if (d.IsDirty && d.Path.Length > 0) Save(d);
                var php = await PhpExe();
                if (php.Length == 0) return;
                var has = await Task.Run(() => { try { return Checks.Ask(php, "-v", "").Contains("Xdebug"); } catch (Exception ex) when (ex is IOException || ex is System.ComponentModel.Win32Exception || ex is TimeoutException || ex is InvalidOperationException) { return false; } });
                if (!has && (mode == "script" || S.SiteUrl.Length == 0)) { Info(Loc.T("dbg.noXdebug"), (Loc.T("dbg.how"), () => Shell("https://xdebug.org/wizard"))); return; }
            }
            if (_dbg != null) return;
            PhpDebugger g;
            _dbgPort = 9003;
            try { g = new PhpDebugger(_dbgPort); }
            catch (SocketException)
            {
                // another editor listens: only who waits for a foreign server needs this very port
                if (mode == "wait") { Info(Loc.T("dbg.busy", _dbgPort)); return; }
                _dbgPort = SiteRun.FreePort(9004);
                g = new PhpDebugger(_dbgPort);
            }
            _dbg = g;
            g.StopOnErrors = S.DebugErrors;
            g.Breakpoints = () => (List<DebugBreak>)Dispatcher.Invoke(new Func<List<DebugBreak>>(AllBreaks));
            g.Logged = (b, t) => Dispatcher.BeginInvoke(new Action(() => { if (_dbg != g) return; Out(Path.GetFileName(b.Path) + ":" + b.Line + "  " + t); if (_results.Visibility != Visibility.Visible || _bottom != "output" && _bottom != "terminal") ShowBottom("output"); }));
            void ui(Action a) => Dispatcher.BeginInvoke(new Action(() => { if (_dbg == g) a(); }));
            g.Started = f => ui(ShowDebug);
            g.Stopped = (f, l, e) => ui(() => OnStopped(f, l, e));
            g.Finished = () => ui(() => { ClearStop(); ShowDebug(); if (mode == "script") StopDebug(); });
            S.SidePanel = true;
            S.SideView = "debug";
            ShowSide();
            if (mode == "page") { if (!await RunSite(S.SiteUrl.Length == 0)) StopDebug(); }
            else if (mode == "script") StartTerminal(d.Name, "run", "\"" + await PhpExe() + "\"" + SiteRun.XdebugFlags + _dbgPort + " \"" + d.Path + "\"", Path.GetDirectoryName(d.Path)!, false);
        }

        void StopDebug()
        {
            var g = _dbg;
            if (g == null) { Say(Loc.T("dbg.off")); return; }
            _dbg = null;
            ClearStop();
            ShowDebug();
            Task.Run(async () => { if (g.Active) await Task.WhenAny(g.Stop(), Task.Delay(1000)); g.Dispose(); });
        }

        void ClearStop()
        {
            _frames.Clear();
            _locals.Clear();
            if (_stopDoc != null && _docs.Contains(_stopDoc)) With(_stopDoc, s => { s.Call(M.MarkerDeleteAll, EditorStyle.MarkStop); s.Call(M.MarkerDeleteAll, EditorStyle.MarkStopBack); });
            _stopDoc = null;
        }

        async void Step(string how)
        {
            if (_dbg?.Waiting != true) return;
            var g = _dbg;
            ClearStop();
            var go = Quiet(g.Go(how));
            // a step is quick: the variables do not blink while it is made
            await Task.WhenAny(go, Task.Delay(200));
            if (_dbg == g && !g.Waiting) ShowDebug();
        }

        async void OnStopped(string file, int line, string error)
        {
            ClearStop();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (S.SideView != "debug" || !S.SidePanel) { S.SidePanel = true; S.SideView = "debug"; ShowSide(); }
            ShowDebug();
            _dbgState.Text = error.Length > 0 ? error : Loc.T("dbg.stopped", Path.GetFileName(file), line);
            _dbgState.Fg(error.Length > 0 ? "error" : "muted");
            _dbgLevel = 0;
            try { _frames = await _dbg!.Stack(); } catch (IOException) { return; }
            if (_frames.Count == 0) _frames.Add(new DebugFrame { File = file, Line = line });
            _dbgStack.Items.Clear();
            foreach (var f in _frames)
            {
                var row = new DockPanel();
                row.Children.Add(Ui.Label(Path.GetFileName(f.File) + ":" + f.Line, "muted", 11.5).DockTo(Dock.Right));
                row.Children.Add(Ui.Label(f.Where == "{main}" ? Loc.T("dbg.main") : f.Where));
                _dbgStack.Items.Add(new ListBoxItem { Content = row, Tag = f, IsSelected = f.Level == 0, ToolTip = f.File });
            }
            GoToFrame(_frames[0]);
            await ShowVariables();
        }

        void GoToFrame(DebugFrame f)
        {
            var d = _docs.FirstOrDefault(x => Same(PhpPath(x), f.File)) ?? (File.Exists(f.File) ? Open(f.File) : null);
            if (d == null) { Say(Loc.T("open.gone", f.File)); return; }
            Show(d);
            if (_stopDoc != null) With(_stopDoc, s => { s.Call(M.MarkerDeleteAll, EditorStyle.MarkStop); s.Call(M.MarkerDeleteAll, EditorStyle.MarkStopBack); });
            _stopDoc = d;
            Sci.GoToLine(f.Line - 1);
            Sci.Call(M.MarkerAdd, f.Line - 1, EditorStyle.MarkStop);
            Sci.Call(M.MarkerAdd, f.Line - 1, EditorStyle.MarkStopBack);
            _view.FocusEditor();
        }

        TreeViewItem ValueNode(string name, string value, int level, Func<Task<List<DebugValue>>>? children, bool bad = false)
        {
            var t = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
            var n = new System.Windows.Documents.Run(name);
            n.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "c.variable");
            t.Inlines.Add(n);
            if (value.Length > 0)
            {
                t.Inlines.Add(new System.Windows.Documents.Run(" = "));
                var v = new System.Windows.Documents.Run(LineOps.Split(value).Count > 1 ? value.Replace("\r", "").Replace("\n", "↵") : value);
                v.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "c." + (bad ? "error" : value[0] == '"' ? "string" : "number"));
                t.Inlines.Add(v);
            }
            var i = new TreeViewItem { Header = t, Padding = new Thickness(2 + level * 12, 0, 4, 0), ToolTip = value.Length > 30 ? new TextBlock { Text = value.Length > 3000 ? value.Substring(0, 3000) + "…" : value, TextWrapping = TextWrapping.Wrap, MaxWidth = 700 } : null, Tag = value };
            if (children == null) return i;
            i.Items.Add(null);
            i.Expanded += async (s, e) =>
            {
                if (e.OriginalSource != i || i.Items.Count != 1 || i.Items[0] != null) return;
                try { var l = await children(); i.Items.Clear(); foreach (var x in l) i.Items.Add(ValueNode(x, level + 1, 0)); }
                catch (IOException) { i.Items.Clear(); }
            };
            return i;
        }

        TreeViewItem ValueNode(DebugValue v, int level, int context)
        {
            int at = _dbgLevel;
            var n = ValueNode(v.Name, v.Show, level, v.Children == 0 ? null : async () =>
            {
                if (v.Items.Count > 0) return v.Items;
                var p = _dbg == null ? null : await _dbg.Property(v.FullName, at, context);
                return p?.Items ?? new List<DebugValue>();
            });
            n.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                OpenMenu(MenuOf(new object[] { Item(Loc.T("dbg.copy"), Fa.Copy, () => Copy(v.Type == "string" ? v.Text : v.Show)), Item(Loc.T("dbg.watchIt"), Fa.Eye, () => { if (!S.Watches.Contains(v.FullName)) S.Watches.Insert(0, v.FullName); var _ = ShowVariables(); }) }), n, System.Windows.Controls.Primitives.PlacementMode.MousePoint);
            };
            return n;
        }

        TreeViewItem WatchNode(string w, string value, bool bad, Func<Task<List<DebugValue>>>? children = null)
        {
            var n = ValueNode(w, value, 0, children, bad);
            n.FontWeight = FontWeights.SemiBold;
            n.MouseRightButtonUp += (s, e) => { e.Handled = true; OpenMenu(MenuOf(new object[] { Item(Loc.T("dbg.unwatch"), Fa.TrashCan, () => { S.Watches.Remove(w); if (_dbg?.Waiting == true) { var _ = ShowVariables(); } else ShowDebug(); }) }), n, System.Windows.Controls.Primitives.PlacementMode.MousePoint); };
            return n;
        }

        async Task ShowVariables()
        {
            var g = _dbg;
            if (g == null || !g.Waiting) { ShowDebug(); return; }
            int level = _dbgLevel;
            try
            {
                var nodes = new List<TreeViewItem>();
                foreach (var w in S.Watches.ToList())
                {
                    // the expression is counted in the function where PHP stands
                    var (v, error) = await g.Eval(w);
                    nodes.Add(v == null ? WatchNode(w, error.Length > 0 ? error : Loc.T("dbg.cannot"), true) : WatchNode(w, v.Show, false, v.Items.Count > 0 ? () => Task.FromResult(v.Items) : (Func<Task<List<DebugValue>>>?)null));
                }
                var l = await g.Variables(level, 0);
                if (_dbg != g || !g.Waiting || level != _dbgLevel) return;
                _locals = l;
                nodes.AddRange(l.OrderBy(v => v.Type == "uninitialized").Select(v => ValueNode(v, 0, 0)));
                nodes.Add(ValueNode(Loc.T("dbg.globals"), "", 0, async () => _dbg == null ? new List<DebugValue>() : await _dbg.Variables(level, 1)));
                _dbgVars.Items.Clear();
                foreach (var n in nodes) _dbgVars.Items.Add(n);
            }
            catch (IOException) { }
        }

        /// <summary>The pointer rests on a variable while PHP is stopped.</summary>
        bool ValueTip(EditorView v, int pos)
        {
            if (_dbg?.Waiting != true || pos < 0 || v.Doc != _stopDoc) return false;
            var s = v.Sci;
            int a = s.Int(M.WordStartPosition, pos, 1), b = s.Int(M.WordEndPosition, pos, 1);
            if (a == b) return false;
            var w = "$" + s.Range(a, b).TrimStart('$');
            var x = _locals.FirstOrDefault(l => l.Name == w);
            if (x == null) return false;
            var t = x.Name + " = " + x.Show + string.Concat(x.Items.Take(12).Select(i => "\n    " + i.Name + " = " + i.Show)) + (x.Children > 12 ? "\n    …" : "");
            s.Str(M.CallTipShow, a, t.Length > 2000 ? t.Substring(0, 2000) + "…" : t);
            return true;
        }

        void DebugKey()
        {
            if (_dbg == null) { var _ = StartDebug(S.DebugMode); }
            else if (_dbg.Waiting) Step("run");
            else if (S.DebugMode == "page") { var _ = RunSite(S.SiteUrl.Length == 0); }
        }
    }
}
