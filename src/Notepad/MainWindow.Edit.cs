using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // What happens while typing; operations on the text; the minimap; the status bar.
    sealed partial class MainWindow
    {
        void OnNotify(EditorView v, ref SCNotification n)
        {
            var d = v.Doc;
            if (d == null) return;
            switch (n.code)
            {
                case C.SCN_SAVEPOINTREACHED: d.Dirty = false; UpdateTab(d); break;
                case C.SCN_SAVEPOINTLEFT: d.Dirty = true; d.Preview = false; UpdateTab(d); break;
                case C.SCN_FOCUSIN: _editorFocus = true; if (v != _view) UseView(v); break;
                case C.SCN_MACRORECORD: OnMacro(ref n); break;
                case C.SCN_MODIFIED:
                    d.Version++;
                    if (v == _view) { CloseCard(); if (_peekAt != null) Dispatcher.BeginInvoke(new Action(ClosePeek)); }
                    if (v == _view) TagsModified(d, (int)(long)n.position, (int)(long)n.length, (n.modificationType & C.SC_MOD_INSERTTEXT) != 0, n.modificationType);
                    if (v == _view) MoveFields((int)(long)n.position, (int)(long)n.length, (n.modificationType & C.SC_MOD_INSERTTEXT) != 0);
                    if (v == _view && S.AiAuto && S.AiUrl.Length > 0 && _ready && (n.modificationType & C.SC_MOD_INSERTTEXT) != 0 && (long)n.length < 50) { _aiTimer.Stop(); _aiTimer.Start(); }
                    _backupTimer.Stop(); _backupTimer.Start();
                    _analyseTimer.Stop(); _analyseTimer.Start();
                    if ((long)n.linesAdded != 0) EditorStyle.LineNumberWidth(v.Sci, S);
                    break;
                case C.SCN_CHARADDED: { int ch = n.ch; if (v == _view) Muted(() => OnChar(v.Sci, d, ch)); break; }
                case C.SCN_UPDATEUI:
                    if (v != _view) break;
                    if ((n.updated & (C.SC_UPDATE_SELECTION | C.SC_UPDATE_CONTENT)) != 0)
                    {
                        // the outline of a found match goes once the cursor leaves it
                        if (_found != null && (v.Sci.SelStart != _found.Value.a || v.Sci.SelEnd != _found.Value.b)) ClearFound();
                        TagsMoved(v.Sci, d);
                        Braces(v.Sci);
                        UpdatePosition();
                        CheckFields();
                        LinesMoved();
                        if (_tip) Signature();
                        _wordTimer.Stop(); _wordTimer.Start();
                    }
                    CardOff();
                    if (_peekAt != null) PlacePeek();
                    if (_md != null && (n.updated & C.SC_UPDATE_V_SCROLL) != 0) SyncPreview();
                    if (_wordScreen && (n.updated & C.SC_UPDATE_V_SCROLL) != 0) { _wordTimer.Stop(); _wordTimer.Start(); }
                    UpdateMap();
                    UpdateSticky();
                    break;
                case C.SCN_ZOOM:
                    S.Zoom = v.Sci.Int(M.GetZoom);
                    EditorStyle.LineNumberWidth(v.Sci, S);
                    var o = v == _ed1 ? _ed2 : _ed1;
                    if (o.Doc != null && o.Sci.Int(M.GetZoom) != S.Zoom) o.Sci.Call(M.SetZoom, S.Zoom);
                    UpdateStatus();
                    if (_peekAt != null) PlacePeek();
                    break;
                case C.SCN_MARGINCLICK:
                    if (n.margin == EditorStyle.MarginChanges) { int line = v.Sci.LineOf((int)(long)n.position); Dispatcher.BeginInvoke(new Action(() => { if (v == _view) ChangeAt(line); })); }
                    else if (n.margin == EditorStyle.MarginMarks) ToggleMark(v.Sci.LineOf((int)(long)n.position));
                    else if (n.margin == EditorStyle.MarginLines && d.Lang.Id == "php" && d.Path.Length > 0) ToggleBreak(d, v.Sci.LineOf((int)(long)n.position));
                    break;
                case C.SCN_DWELLSTART: if (!_tip && v.Sci.Int(M.CallTipActive) == 0 && !ValueTip(v, (int)(long)n.position) && !ProblemTip(v, (int)(long)n.position) && (long)n.position >= 0) NameTip(v, (int)(long)n.position); break;
                case C.SCN_DWELLEND: if (!_tip) v.Sci.Call(M.CallTipCancel); LeaveCard(); break;
                case C.SCN_AUTOCCOMPLETED: if (v == _view) Muted(MemberChosen); break;
                case C.SCN_MODIFYATTEMPTRO: Say(Loc.T("edit.readonly")); break;
            }
        }

        // ------------------------------------------------------------------ typing

        static int Indent(SciWindow s, int line) => s.Int(M.GetLineIndentation, line);

        void OnChar(SciWindow s, Doc d, int ch)
        {
            if (s.Int(M.GetSelections) > 1) return;
            if ((ch == '>' || ch == '/') && TagTyped(s, d, (char)ch)) return;
            if (S.AutoComplete && S.SqlNames && (ch == ' ' || ch == '.' || ch == '(' || ch == ',') && (d.Lang.Id == "sql" || d.Lang.Id == "php")) SqlNames(false, (char)ch);
            if (ch == '(' || ch == ',') { if (S.AutoBrackets && d.Lang.Lexer.Length > 0) Pair(s, (char)ch); Signature(); return; }
            if (ch == '\n' || ch == '\r' && d.Eol == Eol.Cr)
            {
                if (S.AutoIndent) NewLine(s, d);
                return;
            }
            if (S.AutoComplete && d.Lang.Id == "php" && (ch == '>' || ch == ':')) { Members(false); return; }
            if (S.AutoComplete && (ch == '.' || ch == '-') && MayStyle(d)) { ScriptWords(false); return; }
            if (ch == '}' && S.AutoIndent) CloseBlock(s);
            if (S.AutoBrackets && d.Lang.Lexer.Length > 0) Pair(s, (char)ch);
            if (S.AutoComplete && d.Lang.Lexer.Length > 0 && (ch == '_' || ch > 127 || char.IsLetterOrDigit((char)ch))) Complete(false);
        }

        static void NewLine(SciWindow s, Doc d)
        {
            int line = s.CaretLine;
            if (line == 0) return;
            int ind = Indent(s, line - 1);
            var prev = s.LineText(line - 1).TrimEnd();
            char last = prev.Length > 0 ? prev[prev.Length - 1] : ' ';
            bool open = d.Lang.Lexer.Length > 0 && (last == '{' || last == '(' || last == '[' || last == ':' && d.Lang.IndentAfterColon);
            if (open)
            {
                byte next = s.ByteAt(s.Caret);
                if (next == '}' || next == ')' || next == ']')
                {
                    // the cursor between two brackets: the closing one goes to its own line
                    int pos = s.Caret;
                    s.Str(M.InsertText, pos, TextFile.EolString(d.Eol));
                    s.Call(M.SetLineIndentation, line + 1, ind);
                }
                ind += d.TabSize;
            }
            if (ind <= 0) return;
            s.Call(M.SetLineIndentation, line, ind);
            s.Call(M.GotoPos, s.Int(M.GetLineIndentPosition, line));
        }

        /// <summary>A "}" typed first on its line goes under the line of its "{".</summary>
        static void CloseBlock(SciWindow s)
        {
            int pos = s.Caret - 1, line = s.CaretLine;
            if (s.Range(s.LineStart(line), pos).Trim().Length > 0) return;
            int m = s.Int(M.BraceMatch, pos);
            if (m < 0) return;
            s.Call(M.SetLineIndentation, line, Indent(s, s.LineOf(m)));
            s.Call(M.GotoPos, s.Int(M.GetLineIndentPosition, line) + 1);
        }

        static void Pair(SciWindow s, char ch)
        {
            int pos = s.Caret;
            char next = (char)s.ByteAt(pos), before = pos >= 2 ? (char)s.ByteAt(pos - 2) : ' ';
            int i = "([{".IndexOf(ch);
            if (i >= 0)
            {
                if (next == 0 || next <= ' ' || ")]};,".IndexOf(next) >= 0) s.Str(M.InsertText, pos, ")]}"[i].ToString());
                return;
            }
            i = ")]}".IndexOf(ch);
            if (i >= 0)
            {
                // typed over the bracket that was added by itself: only when the line has one too many
                if (next != ch) return;
                var t = s.LineText(s.CaretLine);
                if (t.Count(c => c == ch) > t.Count(c => c == "([{"[i])) s.Call(M.DeleteRange, pos, 1);
                return;
            }
            if (ch != '"' && ch != '\'') return;
            if (next == ch && before != '\\')
            {
                var t = s.LineText(s.CaretLine);
                if (t.Count(c => c == ch) % 2 == 1) { s.Call(M.DeleteRange, pos, 1); return; }
            }
            if ((next == 0 || next <= ' ' || ")]};,>".IndexOf(next) >= 0) && !char.IsLetterOrDigit(before) && before < 128 && before != '\\' && before != ch
                && s.LineText(s.CaretLine).Count(c => c == ch) % 2 == 1)
                s.Str(M.InsertText, pos, ch.ToString());
        }

        /// <summary>Words of the text and of the language that begin like the one being typed.</summary>
        void Complete(bool asked)
        {
            var s = Sci;
            var d = Cur!;
            if (d.Lang.Id == "php" && Members(asked)) return;
            if (ScriptWords(asked)) return;
            if (S.SqlNames && SqlNames(asked)) return;
            int pos = s.Caret, start = s.Int(M.WordStartPosition, pos, 1);
            var pre = s.Range(start, pos);
            if (!asked && (pre.Length < 2 || char.IsDigit(pre[0])) || pos < s.Length && (char.IsLetterOrDigit((char)s.ByteAt(pos)) || s.ByteAt(pos) == '_')) { if (!asked && s.Int(M.AutoCActive) != 0) s.Call(M.AutoCCancel); return; }
            if (!asked)
            {
                int st = s.Int(M.GetStyleIndexAt, Math.Max(0, start - 1));
                if (d.Lang.Styles.TryGetValue(st, out var tok) && tok == Tok.Comment) return;
            }
            var more = pre.Length > 1 && MayStyle(d) && InScript(s, pos) ? _index.Js.Where(x => x.Class.Length == 0).Select(x => x.Name) : d.Lang.Id == "php" && pre.Length > 2 ? Php.Names.Concat(_index.Names) : d.Lang.Id == "sql" ? _dbWords : Enumerable.Empty<string>();
            var words = d.Words.Concat(KeywordsOf(d.Lang)).Concat(more).Where(w => w.Length > pre.Length && w.StartsWith(pre, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal).Take(200).ToList();
            if (words.Count == 0) { if (s.Int(M.AutoCActive) != 0) s.Call(M.AutoCCancel); return; }
            s.Str(M.AutoCShow, Encoding.UTF8.GetByteCount(pre), string.Join(" ", words));
        }

        static readonly Dictionary<string, string[]> KeywordCache = new Dictionary<string, string[]>();

        static string[] KeywordsOf(Language l)
        {
            if (!KeywordCache.TryGetValue(l.Id, out var w))
                KeywordCache[l.Id] = w = l.Keywords.SelectMany(k => k.Split(' ')).Where(x => x.Length > 2).Distinct().ToArray();
            return w;
        }

        /// <summary>Half a second after the last change: the words for completion and the list of functions.</summary>
        void Analyse()
        {
            var d = Cur;
            if (d == null || !_ready || d.AnalysedVersion == d.Version) return;
            d.AnalysedVersion = d.Version;
            if (_view.Sci.Length > 3 << 20) { d.Words = new string[0]; d.Outline = new List<OutlineItem>(); }
            else
            {
                var t = TextOf(d);
                d.Words = d.Lang.Lexer.Length == 0 ? new string[0] : Regex.Matches(t, @"[\p{L}_][\p{L}\p{N}_]{3,60}").Cast<Match>().Select(m => m.Value).Distinct().Take(20000).ToArray();
                d.Outline = Languages.Outline(d.Lang, t);
            }
            ShowOutline();
            UpdateCrumbs();
            MarkColors(d);
            MarkBrackets(d);
            ShowConflicts(d);
            CheckSpelling(d);
            UpdateSticky();
            ShowBlame();
            ShowChanges();
            ShowHints();
            UpdatePreview();
            StartCheck();
            if (_findRow.Visibility == Visibility.Visible) MarkAll();
        }

        static void Braces(SciWindow s)
        {
            int pos = s.Caret, at = -1;
            if ("()[]{}".IndexOf((char)s.ByteAt(pos - 1)) >= 0 && pos > 0) at = pos - 1;
            else if (s.ByteAt(pos) != 0 && "()[]{}".IndexOf((char)s.ByteAt(pos)) >= 0) at = pos;
            if (at < 0) { s.Call(M.BraceHighlight, -1, -1); return; }
            int m = s.Int(M.BraceMatch, at);
            if (m < 0) s.Call(M.BraceBadLight, at); else s.Call(M.BraceHighlight, at, m);
        }

        string _wordHits = "";
        /// <summary>Only the lines on the screen were marked: scrolling marks the others.</summary>
        bool _wordScreen;
        const int WordWhole = 4 << 20;

        /// <summary>
        /// What is selected is marked everywhere: a word as a whole word, anything else on one line (a $variable, ->query) as it is.
        /// In a big file only the lines on the screen, again after every scroll.
        /// </summary>
        void HighlightWord()
        {
            if (!_ready || Cur == null) return;
            var s = Sci;
            string w = "";
            bool word = false;
            if (S.HighlightWord && s.HasSelection && s.SelEnd - s.SelStart < 200 && s.Int(M.GetSelections) == 1)
            {
                int a = s.SelStart, b = s.SelEnd;
                var t = s.Range(a, b);
                // a name, also with its $; the word search of Scintilla would miss "($row" (two signs in a row are one "word" for it)
                word = System.Text.RegularExpressions.Regex.IsMatch(t, @"^\$?[\p{L}\p{N}_]+$") && s.Int(M.IsRangeWord, t[0] == '$' ? a + 1 : a, b) != 0;
                // a whole line or a piece with a line break is a selection for copying, not a name
                if (word || t.Trim().Length >= 2 && t.IndexOf('\n') < 0 && t.IndexOf('\r') < 0) w = t;
            }
            var key = (word ? "w:" : "t:") + w;
            if (w.Length == 0 && _wordHits.Length == 0) return;
            bool screen = s.Length > WordWhole;
            _wordHits = w.Length == 0 ? "" : key;
            _wordScreen = screen && w.Length > 0;
            s.Call(M.SetIndicatorCurrent, EditorStyle.IndWord);
            s.Call(M.IndicatorClearRange, 0, s.Length);
            if (w.Trim().Length == 0) return;
            int first = 0, end = s.Length;
            if (screen)
            {
                first = s.LineStart(s.Int(M.DocLineFromVisible, s.Int(M.GetFirstVisibleLine)));
                int lastLine = s.Int(M.DocLineFromVisible, s.Int(M.GetFirstVisibleLine) + s.Int(M.LinesOnScreen) + 1);
                end = lastLine + 1 >= s.LineCount ? s.Length : s.LineStart(lastLine + 1);
            }
            s.Call(M.SetSearchFlags, C.SCFIND_MATCHCASE);
            bool letter(int at) { int c = s.ByteAt(at); return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c >= 0x80; }
            int pos = first;
            for (int k = 0; k < 5000; k++)
            {
                s.Call(M.SetTargetRange, pos, end);
                int at = (int)s.StrLen(M.SearchInTarget, w);
                if (at < 0) break;
                int to = s.Int(M.GetTargetEnd);
                // whole names only: "row" not in "rows", "$row" not in "$rows"
                if (!word || (to >= s.Length || !letter(to)) && (w[0] == '$' || at == 0 || !letter(at - 1))) s.Call(M.IndicatorFillRange, at, to - at);
                pos = Math.Max(to, at + 1);
            }
        }

        // ------------------------------------------------------------------ operations

        bool Editable()
        {
            if (Cur == null || Cur.ReadOnly) { Say(Loc.T("edit.readonly")); return false; }
            return true;
        }

        /// <summary>Changes the selected text; a rectangular selection is left alone.</summary>
        void OnSelection(Func<string, string> f, bool allWhenEmpty = false)
        {
            if (!Editable()) return;
            var s = Sci;
            if (!s.HasSelection)
            {
                if (!allWhenEmpty) { Say(Loc.T("edit.select")); return; }
                s.ReplaceAllText(f(s.Text));
                return;
            }
            int n = s.Int(M.GetSelections);
            s.Call(M.BeginUndoAction);
            // from the last one to the first: the positions of the others do not move
            var sel = Enumerable.Range(0, n).Select(i => (a: s.Int(M.GetSelectionNStart, i), b: s.Int(M.GetSelectionNEnd, i))).OrderByDescending(x => x.a).ToList();
            foreach (var r in sel)
            {
                var t = f(s.Range(r.a, r.b));
                s.Replace(r.a, r.b, t);
                if (n == 1) s.Call(M.SetSel, r.a, r.a + Encoding.UTF8.GetByteCount(t));
            }
            s.Call(M.EndUndoAction);
        }

        /// <summary>The lines that the selection touches; all = the whole text when nothing is selected.</summary>
        void OnLines(Func<string, string> f, bool all)
        {
            if (!Editable()) return;
            var s = Sci;
            if (!s.HasSelection && all) { int line = s.CaretLine; s.ReplaceAllText(f(s.Text)); s.Call(M.GotoLine, Math.Min(line, s.LineCount - 1)); return; }
            bool had = s.HasSelection;
            int a = s.LineOf(s.SelStart), b = s.LineOf(s.SelEnd);
            if (b > a && s.SelEnd == s.LineStart(b)) b--;
            int from = s.LineStart(a), to = s.LineEnd(b);
            int line0 = s.CaretLine, col = s.Caret - s.LineStart(line0), len0 = s.LineEnd(line0) - s.LineStart(line0);
            var t = f(s.Range(from, to));
            s.Call(M.BeginUndoAction);
            s.Replace(from, to, t);
            s.Call(M.EndUndoAction);
            if (had) s.Call(M.SetSel, from, from + Encoding.UTF8.GetByteCount(t));
            else
            {
                int grown = s.LineEnd(line0) - s.LineStart(line0) - len0;
                s.Call(M.GotoPos, s.LineStart(line0) + Math.Max(0, Math.Min(s.LineEnd(line0) - s.LineStart(line0), col + grown)));
            }
        }

        void Comment()
        {
            var l = Cur!.Lang;
            // inside PHP and HTML pages the comment depends on the place
            string line = l.LineComment, open = l.BlockOpen, close = l.BlockClose;
            if (l.Lexer == "hypertext")
            {
                int st = Sci.Int(M.GetStyleIndexAt, Sci.Int(M.GetLineIndentPosition, Sci.LineOf(Sci.SelStart)));
                bool code = st >= 40 && st < 54 || st >= 104;
                line = code ? "//" : "";
                open = code ? "/*" : "<!--";
                close = code ? "*/" : "-->";
            }
            if (line.Length > 0) OnLines(t => LineOps.ToggleComment(t, line), false);
            else if (open.Length > 0) BlockComment();
            else Say(Loc.T("edit.noComment"));
        }

        void BlockComment()
        {
            var l = Cur!.Lang;
            string open = l.BlockOpen, close = l.BlockClose;
            if (l.Lexer == "hypertext")
            {
                int st = Sci.Int(M.GetStyleIndexAt, Sci.Int(M.GetLineIndentPosition, Sci.LineOf(Sci.SelStart)));
                bool code = st >= 40 && st < 54 || st >= 104;
                open = code ? "/*" : "<!--";
                close = code ? "*/" : "-->";
            }
            if (open.Length == 0) { Say(Loc.T("edit.noComment")); return; }
            if (Sci.HasSelection) OnSelection(t => LineOps.ToggleBlockComment(t, open, close));
            else OnLines(t => LineOps.ToggleBlockComment(t, open, close), false);
        }

        void Tool(Func<string, string> f, bool whole = false)
        {
            try { OnSelection(f, whole); }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException) { Sci.Call(M.EndUndoAction); Info(Loc.T("tool.failed", ex.Message)); }
        }

        void Hash(string name, Func<string, string> f)
        {
            var h = f(Sci.HasSelection ? Sci.Selected : Sci.Text);
            Copy(h);
            Info(name + ": " + h + "  (" + Loc.T("tool.copied") + ")");
        }

        /// <summary>One more cursor at the next place with the same text.</summary>
        void AddNext()
        {
            var s = Sci;
            s.Call(M.SetSearchFlags, C.SCFIND_MATCHCASE);
            s.Call(M.TargetWholeDocument);
            s.Call(M.MultipleSelectAddNext);
            s.Call(M.ScrollCaret);
        }

        /// <summary>A cursor at every place with the selected text; without a selection, at every such word.</summary>
        void AddAll()
        {
            var s = Sci;
            int a = s.SelStart, b = s.SelEnd;
            bool word = a == b;
            if (word) { int p = s.Caret; a = s.Int(M.WordStartPosition, p, 1); b = s.Int(M.WordEndPosition, p, 1); }
            if (a == b) { Say(Loc.T("goto.noWord")); return; }
            var what = s.Range(a, b);
            var text = s.Text;
            var l = Regex.Matches(text, word ? @"(?<![\p{L}\p{N}_])" + Regex.Escape(what) + @"(?![\p{L}\p{N}_])" : Regex.Escape(what), RegexOptions.CultureInvariant).Cast<Match>().Take(MaxCursors + 1).ToList();
            var map = new Utf8Map(text);
            int main = 0, n = 0, first = s.Int(M.GetFirstVisibleLine);
            foreach (var m in l.Take(MaxCursors))
            {
                int x = map.ToByte(m.Index), y = map.ToByte(m.Index + m.Length);
                if (x == a) main = n;
                s.Call(n++ == 0 ? M.SetSelection : M.AddSelection, y, x);
            }
            s.Call(M.SetMainSelection, main);
            s.Call(M.SetFirstVisibleLine, first);
            Say(l.Count > MaxCursors ? Loc.T("cur.max", MaxCursors) : Loc.T("st.cursors", n));
        }

        const int MaxCursors = 5000;

        /// <summary>One more cursor in the line above the first one or below the last one, in the same column.</summary>
        void AddCursor(int dir)
        {
            var s = Sci;
            var l = Enumerable.Range(0, s.Int(M.GetSelections)).Select(i => s.Int(M.GetSelectionNCaret, i)).OrderBy(p => p).ToList();
            if (l.Count >= MaxCursors) return;
            int from = dir < 0 ? l[0] : l[l.Count - 1], line = s.LineOf(from) + dir;
            if (line < 0 || line >= s.LineCount) return;
            // the column of the cursor that all began with: a short line on the way does not pull the next ones to the left
            int col = l.Max(p => s.Int(M.GetColumn, p));
            int to = s.Int(M.FindColumn, line, col);
            s.Call(M.AddSelection, to, to);
            s.Call(M.ScrollCaret);
        }

        /// <summary>A cursor at the end of every selected line.</summary>
        void CursorsAtEnds()
        {
            var s = Sci;
            int a = s.LineOf(s.SelStart), b = s.LineOf(s.SelEnd);
            if (b > a && s.SelEnd == s.LineStart(b)) b--;
            for (int i = a; i <= b && i - a < MaxCursors; i++) s.Call(i == a ? M.SetSelection : M.AddSelection, s.LineEnd(i), s.LineEnd(i));
        }

        void MatchingBrace(bool select)
        {
            var s = Sci;
            int pos = s.Caret, m = s.Int(M.BraceMatch, pos);
            int from = pos;
            if (m < 0 && pos > 0) { from = pos - 1; m = s.Int(M.BraceMatch, from); }
            if (m < 0) { Say(Loc.T("edit.noBrace")); return; }
            if (select) s.Select(Math.Min(from, m), Math.Max(from, m) + 1);
            else s.Select(m, m);
        }

        // ------------------------------------------------------------------ bookmarks

        void ToggleMark(int line)
        {
            int bit = 1 << EditorStyle.MarkBookmark;
            if ((Sci.Int(M.MarkerGet, line) & bit) != 0) Sci.Call(M.MarkerDelete, line, EditorStyle.MarkBookmark);
            else Sci.Call(M.MarkerAdd, line, EditorStyle.MarkBookmark);
            ShowMarks();
            _backupTimer.Start();
        }

        void NextMark(int dir)
        {
            int bit = 1 << EditorStyle.MarkBookmark, l = Sci.CaretLine;
            int n = dir > 0 ? Sci.Int(M.MarkerNext, l + 1, bit) : l > 0 ? Sci.Int(M.MarkerPrevious, l - 1, bit) : -1;
            if (n < 0) n = dir > 0 ? Sci.Int(M.MarkerNext, 0, bit) : Sci.Int(M.MarkerPrevious, Sci.LineCount - 1, bit);
            if (n >= 0) Sci.GoToLine(n); else Say(Loc.T("marks.none"));
        }

        // ------------------------------------------------------------------ minimap

        bool _mapBusy;

        void UpdateMap()
        {
            if (!S.MiniMap || _map.Doc == null || _mapBusy || _map.Doc != Cur) return;
            _mapBusy = true;
            try
            {
                var s = Sci;
                var m = _map.Sci;
                int a = s.Int(M.DocLineFromVisible, s.Int(M.GetFirstVisibleLine));
                int b = s.Int(M.DocLineFromVisible, s.Int(M.GetFirstVisibleLine) + s.Int(M.LinesOnScreen) - 1);
                int total = s.LineCount, page = Math.Max(1, m.Int(M.LinesOnScreen));
                b = Math.Min(b, total - 1);
                if (a != _mapA || b != _mapB || _mapDoc != _map.Doc)
                {
                    m.Call(M.MarkerDeleteAll, EditorStyle.MarkView);
                    for (int l = a; l <= b && l < a + 400; l++) m.Call(M.MarkerAdd, l, EditorStyle.MarkView);
                    _mapA = a; _mapB = b; _mapDoc = _map.Doc;
                }
                int top = total <= page ? 0 : (int)((long)a * (total - page) / Math.Max(1, total - (b - a + 1)));
                m.Call(M.SetFirstVisibleLine, Math.Max(0, Math.Min(total - page, top)));
                m.Call(M.SetXOffset, 0);
            }
            finally { _mapBusy = false; }
        }

        int _mapA = -1, _mapB = -1;
        Doc? _mapDoc;

        void MapDrag(int y)
        {
            if (Cur == null) return;
            int h = Math.Max(1, _map.Sci.Int(M.TextHeight, 0));
            int line = _map.Sci.Int(M.DocLineFromVisible, _map.Sci.Int(M.GetFirstVisibleLine) + y / h);
            int vis = Sci.Int(M.VisibleFromDocLine, Math.Min(line, Sci.LineCount - 1));
            Sci.Call(M.SetFirstVisibleLine, Math.Max(0, vis - Sci.Int(M.LinesOnScreen) / 2));
        }

        // ------------------------------------------------------------------ status bar and the path above the text

        void UpdatePosition()
        {
            if (Cur == null) return;
            var s = Sci;
            int line = s.CaretLine, col = s.Int(M.GetColumn, s.Caret) + 1;
            string t = Loc.T("st.lineCol", line + 1, col);
            int sels = s.Int(M.GetSelections);
            if (sels > 1) t += "  ·  " + Loc.T("st.cursors", sels);
            else if (s.HasSelection)
            {
                int a = s.SelStart, b = s.SelEnd;
                t += "  ·  " + (b - a <= 4 << 20 ? Loc.T("st.sel", s.Int(M.CountCharacters, a, b), s.LineOf(b) - s.LineOf(a) + 1) : "…");
            }
            _stPos.Text = t;
            _stLines.Text = Loc.Plural("st.lineCount", s.LineCount);
            if (_zen) _zenPos.Text = Loc.T("zen.pos", line + 1, Cur.Lang.Title) + (_errButton.Visibility == Visibility.Visible ? "  ·  " + ErrorText(Cur) : "");
            UpdateCrumbs();
        }

        void UpdateStatus()
        {
            var d = Cur;
            if (d == null || !_ready) return;
            // the toolbar has a button that is only for some languages
            bool see = d.Lang.Id == "markdown" || d.Lang.Id == "html";
            if (see != _barPreview) { _barPreview = see; BuildBars(); }
            foreach (var b in _docButtons) b.Visibility = d.Page.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            _pathRow.Visibility = S.ShowPath && !_zen && d.Page.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowMap();
            _stLang.Text = d.Lang.Title + (d.ReadOnly ? "  ·  " + Loc.T("tab.readonly") : "") + (d.Huge ? "  ·  " + Loc.T("st.huge") : "");
            _stTab.Text = Loc.T(d.UseTabs ? "st.tabs" : "st.spaces", d.TabSize);
            _stEol.Text = TextFile.EolTitle(d.Eol);
            _stEnc.Text = d.Encoding.Title;
            _stZoom.Text = Math.Round(100.0 * (S.FontSize + S.Zoom) / S.FontSize) + "%";
            UpdatePosition();
            DbStatusText();
            ShowProblems();
        }

        bool _barPreview;
        string _crumbKey = "";

        void UpdateCrumbs(bool again = false)
        {
            var d = Cur;
            if (d == null) return;
            if (again) _crumbKey = "";
            int line = Sci.CaretLine + 1;
            OutlineItem? fn = null;
            foreach (var o in d.Outline) { if (o.Line > line) break; fn = o; }
            var key = d.Path + "|" + d.Name + "|" + fn?.Name;
            if (key == _crumbKey && _crumbs.Children.Count > 0) return;
            _crumbKey = key;
            _crumbs.Children.Clear();
            void sep() { var a = Ui.Icon(Fa.AngleRight, "muted", 9); a.Margin = new Thickness(8, 0, 8, 0); _crumbs.Children.Add(a); }
            void part(string text, string color, Action? click, string? tip = null)
            {
                var l = Ui.Label(text, color, 12.5);
                l.ToolTip = tip;
                if (click != null) { l.Cursor = System.Windows.Input.Cursors.Hand; l.MouseLeftButtonUp += (s, e) => click(); }
                _crumbs.Children.Add(l);
            }
            _crumbs.Children.Add(Ui.Icon(Fa.Folder, "muted", 12));
            if (d.Remote != null)
            {
                ((TextBlock)_crumbs.Children[0]).Text = Fa.Server;
                ((FrameworkElement)_crumbs.Children[0]).Margin = new Thickness(0, 0, 8, 0);
                part(Sites.FirstOrDefault(x => x.Id == d.Remote.Site)?.Title ?? "?", "muted", () => { S.SidePanel = true; S.SideView = "server"; ShowSide(); });
                sep();
                part(RemoteSite.Parent(d.Remote.Path), "muted", null);
                sep();
            }
            else if (d.Path.Length > 0)
            {
                var dir = System.IO.Path.GetDirectoryName(d.Path) ?? "";
                var parts = dir.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                var last = parts.Skip(Math.Max(0, parts.Length - 2)).ToList();
                for (int i = 0; i < last.Count; i++)
                {
                    if (i > 0) sep(); else ((FrameworkElement)_crumbs.Children[0]).Margin = new Thickness(0, 0, 8, 0);
                    var full = dir;
                    for (int k = last.Count - 1; k > i; k--) full = System.IO.Path.GetDirectoryName(full) ?? full;
                    part(last[i], "muted", () => SetFolder(full), full);
                }
                sep();
            }
            else ((FrameworkElement)_crumbs.Children[0]).Margin = new Thickness(0, 0, 8, 0);
            part(d.Name, fn == null ? "text" : "muted", null, d.Remote?.Path ?? (d.Path.Length > 0 ? d.Path : null));
            if (fn != null) { sep(); var f = fn; part(f.Name, "text", () => Sci.GoToLine(f.Line - 1)); }
        }
    }
}
