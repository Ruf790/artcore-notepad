using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // What is drawn over and beside the lines: the headers that stay at the top, pairs of brackets in colours, the author of the line, what a local model proposes.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ the headers of the blocks that the top line is in

        readonly EditorView _sticky = new EditorView(true);
        bool _stickyReady;
        List<int> _stickyLines = new List<int>();
        string _stickyKey = "";
        const int MaxSticky = 3;

        void StickyReady()
        {
            EditorStyle.Init(_sticky.Sci, true);
            _sticky.Sci.Call(M.SetMarginTypeN, EditorStyle.MarginLines, C.SC_MARGIN_RTEXT);
            _sticky.MiniDrag = y =>
            {
                int i = y / Math.Max(1, _sticky.Sci.Int(M.TextHeight, 0));
                if (i < 0 || i >= _stickyLines.Count) return;
                Sci.GoToLine(_stickyLines[i], false);
                Sci.Call(M.SetFirstVisibleLine, Math.Max(0, Sci.Int(M.VisibleFromDocLine, _stickyLines[i]) - i));
                _view.FocusEditor();
            };
            _sticky.MiniWheel = w => Native.SendMessage(_view.Sci.Handle, Native.WM_MOUSEWHEEL, w, IntPtr.Zero);
            _stickyReady = true;
        }

        static string Trimmed(SciWindow s, int line) => s.LineText(line).Trim();

        /// <summary>The lines with "function …", "if (…)" whose block goes on at the top of the window.</summary>
        static List<int> Headers(SciWindow s, int first)
        {
            var r = new List<int>();
            int covered = 0;
            for (int turn = 0; turn <= MaxSticky; turn++)
            {
                r.Clear();
                int top = first + covered;
                for (int l = s.Int(M.GetFoldParent, top); l >= 0; l = s.Int(M.GetFoldParent, l))
                {
                    var t = Trimmed(s, l);
                    int h = l;
                    if ((t == "{" || t == "(") && l > 0) t = Trimmed(s, --h);
                    if (t.Length == 0 || t.StartsWith("<?") || t.StartsWith("/*") || t.StartsWith("//") || t.StartsWith("*") || t.StartsWith("#") || h >= top || r.Contains(h)) continue;
                    r.Insert(0, h);
                }
                if (r.Count > MaxSticky) r.RemoveRange(0, r.Count - MaxSticky);
                if (r.Count <= covered) break;
                covered = r.Count;
            }
            return r;
        }

        void UpdateSticky()
        {
            if (!_stickyReady) return;
            var d = Cur;
            var s = Sci;
            int first = s.Int(M.DocLineFromVisible, s.Int(M.GetFirstVisibleLine));
            var l = S.Sticky && d != null && !d.Huge && d.Lang.Lexer.Length > 0 && d.Lang.Id != "markdown" && !S.WordWrap && first > 0 && s.Int(M.LinesOnScreen) > 10 ? Headers(s, first) : new List<int>();
            var key = l.Count == 0 ? "" : string.Join(",", l) + "|" + d!.Version + "|" + d.Path + d.Title + "|" + Ui.Theme.Id + S.Zoom + S.FontSize + S.Font + "|" + s.Int(M.GetXOffset) + "|" + s.Int(M.GetMarginWidthN, 0) + "|" + (_view == _ed1);
            if (key == _stickyKey) return;
            _stickyKey = key;
            _stickyLines = l;
            if (l.Count == 0) { _sticky.Visibility = Visibility.Collapsed; return; }
            var k = _sticky.Sci;
            k.Call(M.SetReadOnly, 0);
            EditorStyle.Apply(k, Ui.Theme, d!.Lang, S, false);
            k.Call(M.SetHScrollBar, 0);
            k.Call(M.SetVScrollBar, 0);
            k.Call(M.SetIndentationGuides, 0);
            k.Call(M.SetViewWS, 0);
            k.Call(M.SetViewEOL, 0);
            k.Call(M.SetCaretLineVisibleAlways, 0);
            k.Call(M.SetCaretStyle, 0);
            k.Call(M.SetTabWidth, d.TabSize);
            for (int i = 0; i < 256; i++) k.Call(M.StyleSetBack, i, SciWindow.Bgr(Ui.Theme["hover"]));
            for (int m = 0; m < 4; m++) k.Call(M.SetMarginWidthN, m, s.Int(M.GetMarginWidthN, m));
            k.Call(M.SetFoldMarginColour, 1, SciWindow.Bgr(Ui.Theme["hover"]));
            k.Call(M.SetFoldMarginHiColour, 1, SciWindow.Bgr(Ui.Theme["hover"]));
            k.Call(M.SetMarginTypeN, EditorStyle.MarginMarks, C.SC_MARGIN_BACK);
            // the letters with the styles that they have in the text
            var text = new List<byte>();
            var style = new List<byte>();
            foreach (var line in l)
            {
                if (text.Count > 0) { text.Add((byte)'\n'); style.Add(0); }
                int a = s.LineStart(line), b = Math.Min(s.LineEnd(line), a + 600);
                for (int p = a; p < b; p++) { text.Add(s.ByteAt(p)); style.Add((byte)s.Int(M.GetStyleIndexAt, p)); }
            }
            k.Call(M.ClearAll);
            k.StrLen(M.AppendText, new UTF8Encoding(false).GetString(text.ToArray()));
            k.Call(M.StartStyling, 0);
            var h = GCHandle.Alloc(style.ToArray(), GCHandleType.Pinned);
            try { k.Call(M.SetStylingEx, Math.Min(style.Count, k.Length), h.AddrOfPinnedObject().ToInt64()); } finally { h.Free(); }
            for (int i = 0; i < l.Count; i++) { k.Str(M.MarginSetText, i, (l[i] + 1).ToString()); k.Call(M.MarginSetStyle, i, C.STYLE_LINENUMBER); }
            k.Call(M.SetXOffset, s.Int(M.GetXOffset));
            k.Call(M.SetFirstVisibleLine, 0);
            k.Call(M.SetReadOnly, 1);
            var dpi = PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice.M22 ?? 1;
            _sticky.Height = l.Count * s.Int(M.TextHeight, 0) * dpi;
            System.Windows.Controls.Grid.SetColumn(_sticky, _view == _ed1 ? 0 : 2);
            _sticky.Margin = new Thickness(_view.Margin.Left, 0, _view.Margin.Right + SystemParameters.VerticalScrollBarWidth, 0);
            _sticky.Visibility = Visibility.Visible;
            Native.SetWindowPos(k.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x13 /* only the order */);
            Native.InvalidateRect(k.Handle, IntPtr.Zero, false);
        }

        // ------------------------------------------------------------------ brackets

        void MarkBrackets(Doc d)
        {
            var s = Sci;
            for (int i = 0; i < 3; i++) { s.Call(M.SetIndicatorCurrent, EditorStyle.IndBracket + i); s.Call(M.IndicatorClearRange, 0, s.Length); }
            if (!S.BracketColors || d.Lang.Lexer.Length == 0 || d.Lang.Id == "markdown" || d.Lang.Id == "txt" || d.Lang.Id == "diff" || s.Length > 400000) return;
            s.Call(M.Colourise, s.Int(M.GetEndStyled), -1);
            var t = Encoding.UTF8.GetBytes(s.Text);
            bool page = d.Lang.Lexer == "hypertext";
            var open = new Stack<(byte close, int pos)>();
            for (int i = 0; i < t.Length; i++)
            {
                byte c = t[i];
                if (c != '(' && c != ')' && c != '[' && c != ']' && c != '{' && c != '}') continue;
                int st = s.Int(M.GetStyleIndexAt, i);
                if (page && !(st >= 40 && st < 54 || st >= 104)) continue;                                   // the text of a page
                if (d.Lang.Styles.TryGetValue(st, out var tok) && (tok == Tok.String || tok == Tok.Comment)) continue;
                if (c == '(' || c == '[' || c == '{') { open.Push((c == '(' ? (byte)')' : c == '[' ? (byte)']' : (byte)'}', i)); continue; }
                if (open.Count == 0 || open.Peek().close != c) continue;
                var o = open.Pop();
                s.Call(M.SetIndicatorCurrent, EditorStyle.IndBracket + open.Count % 3);
                s.Call(M.IndicatorFillRange, o.pos, 1);
                s.Call(M.IndicatorFillRange, i, 1);
            }
        }

        public void LinesAgain()
        {
            if (Cur == null || !_ready) return;
            MarkBrackets(Cur);
            CheckSpelling(Cur);
            _stickyKey = "?";
            UpdateSticky();
            ClearLineNote();
            ShowBlame();
            _hintsRoot = "";
            ShowHints();
        }

        // ------------------------------------------------------------------ the author of the line

        Doc? _noteDoc;
        int _noteLine = -1;
        bool _blameBusy;
        readonly HashSet<string> _noRepo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ClearLineNote()
        {
            if (_noteLine < 0) return;
            if (_noteDoc != null && _docs.Contains(_noteDoc) && _noteDoc.Loaded) With(_noteDoc, s => { s.Call(M.EOLAnnotationClearAll); if (_noteDoc.HintsVersion == _noteDoc.Version) foreach (var x in _noteDoc.Hints) SetHint(s, x.Key, x.Value); });
            _noteLine = -1;
            _noteDoc = null;
        }

        void LineNote(Doc d, int line, string text)
        {
            ClearLineNote();
            if (text.Length == 0) return;
            if (_ghost == null && d.HintsVersion == d.Version && d.Hints.TryGetValue(line, out var hint)) text = "    " + hint + "   ·" + text;
            With(d, s => { s.Str(M.EOLAnnotationSetText, line, text); s.Call(M.EOLAnnotationSetStyle, line, EditorStyle.StyleNote); });
            _noteDoc = d;
            _noteLine = line;
        }

        async void ShowBlame()
        {
            var d = Cur;
            if (_ghost != null || !_ready) return;
            if (!S.Blame || d == null || d.Path.Length == 0 || d.Remote != null || d.Huge || Sci.Length > 2 << 20 || Git.Exe.Length == 0 || Sci.HasSelection) { ClearLineNote(); return; }
            int line = Sci.CaretLine;
            if (d.Blame != null && d.BlameVersion == d.Version) { if (_noteDoc != d || _noteLine != line) LineNote(d, line, line < d.Blame.Count && Sci.LineEnd(line) > Sci.LineStart(line) ? BlameText(d.Blame[line]) : ""); return; }
            ClearLineNote();
            if (_blameBusy || _noRepo.Contains(d.Path)) return;
            _blameBusy = true;
            try
            {
                var dir = Path.GetDirectoryName(d.Path)!;
                int version = d.Version;
                if (RepoOf(dir).Length == 0) { _noRepo.Add(d.Path); return; }
                // the text as it would be in the file: the lines must have the same letters
                var data = d.Encoding.Encode(TextOf(d));
                var a = await Git.Run(dir, data, "blame", "--porcelain", "--contents", "-", "--", Path.GetFileName(d.Path));
                if (a.Code != 0) { _noRepo.Add(d.Path); return; }          // a file that git does not know
                d.Blame = BlameLine.Parse(a.Out);
                d.BlameVersion = version;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException || ex is InvalidOperationException) { _noRepo.Add(d.Path); return; }
            finally { _blameBusy = false; }
            if (Cur == d && d.BlameVersion == d.Version && _ready) ShowBlame();
        }

        static string BlameText(BlameLine b)
        {
            if (b.Own) return "    " + Loc.T("blame.own");
            var days = (int)(DateTime.UtcNow.Date - b.Time.Date).TotalDays;
            var when = days <= 0 ? Loc.T("blame.today") : days == 1 ? Loc.T("blame.yesterday") : days < 31 ? Loc.Plural("blame.days", days) : b.Time.ToLocalTime().ToString("d", Loc.Culture);
            return "    " + b.Author + ", " + when + "  ·  " + (b.Subject.Length > 90 ? b.Subject.Substring(0, 90) + "…" : b.Subject);
        }

        // ------------------------------------------------------------------ the local model

        sealed class Ghost { public Doc Doc = null!; public int Version, Pos, Line; public string Text = "", First = ""; }
        Ghost? _ghost;
        CancellationTokenSource? _aiStop;
        readonly DispatcherTimer _aiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };

        async Task<AiClient?> Ai(bool quiet)
        {
            if (S.AiUrl.Length == 0)
            {
                if (quiet) return null;
                Say(Loc.T("ai.looking"));
                var found = await AiFind();
                _stMsg.Text = "";
                if (found.Count == 0) { Info(Loc.T("ai.none"), (Loc.T("cmd.settings"), () => ShowSettings("AiUrl"))); return null; }
                S.AiUrl = found[0].url;
            }
            var c = new AiClient { Url = S.AiUrl, Key = ServerLink.Open(S.AiKey), Model = S.AiModel };
            if (c.Model.Length > 0) return c;
            try { c.Model = (await Task.Run(() => c.Models())).FirstOrDefault() ?? ""; }
            catch (IOException ex) { if (!quiet) Info(Loc.T("ai.failed", ex.Message), (Loc.T("cmd.settings"), () => ShowSettings("AiUrl"))); return null; }
            if (c.Model.Length == 0) { if (!quiet) Info(Loc.T("ai.noModel")); return null; }
            S.AiModel = c.Model;
            return c;
        }

        /// <summary>Asks the usual addresses of the programs that run models here.</summary>
        public static async Task<List<(string name, string url)>> AiFind()
        {
            var r = await Task.WhenAll(AiClient.Known.Select(k => Task.Run(() =>
            {
                try { new AiClient { Url = k.url }.Models(1500); return (k, ok: true); }
                catch (IOException ex) { return (k, ok: ex.Message == Loc.T("ai.key")); }
            })));
            return r.Where(x => x.ok).Select(x => x.k).ToList();
        }

        async Task AiComplete(bool asked)
        {
            var d = Cur;
            if (d == null || d.ReadOnly || d.Huge || asked && !Editable()) return;
            if (!asked)
            {
                // by itself only where a thought goes on: the end of a line with something in it
                var line = Sci.LineText(Sci.CaretLine);
                var rest = Sci.Range(Sci.Caret, Sci.LineEnd(Sci.CaretLine));
                if (line.Trim().Length < 3 || rest.Trim().Trim(')', ']', '}', ';', ',', '"', '\'').Length > 0 || Sci.Int(M.AutoCActive) != 0 || _fields != null || Sci.HasSelection) return;
            }
            DropGhost();
            _aiStop?.Cancel();
            var stop = _aiStop = new CancellationTokenSource();
            var c = await Ai(!asked);
            if (c == null || stop.IsCancellationRequested || Cur != d) return;
            int version = d.Version, pos = Sci.Caret;
            string before = Sci.Range(Math.Max(0, pos - 12000), pos), after = Sci.Range(pos, Math.Min(Sci.Length, pos + 4000));
            if (asked) Say(Loc.T("ai.thinking"));
            string t;
            try { t = await Task.Run(() => c.Complete(before, after, d.Lang.Title, stop.Token)); }
            catch (OperationCanceledException) { return; }
            catch (IOException ex) { if (asked) Info(Loc.T("ai.failed", ex.Message), (Loc.T("cmd.settings"), () => ShowSettings("AiUrl"))); return; }
            if (stop.IsCancellationRequested || Cur != d || d.Version != version || Sci.Caret != pos) return;
            _stMsg.Text = "";
            if (t.Length == 0) { if (asked) Say(Loc.T("ai.nothing")); return; }
            t = string.Join(TextFile.EolString(d.Eol), LineOps.Split(t));
            var g = new Ghost { Doc = d, Version = version, Pos = pos, Line = Sci.CaretLine, Text = t };
            var lines = LineOps.Split(t);
            g.First = (pos == Sci.LineEnd(g.Line) ? "" : "  ⇥ ") + lines[0].Replace("\t", new string(' ', d.TabSize));
            LineNote(d, g.Line, g.First);
            if (lines.Count > 1)
            {
                Sci.Str(M.AnnotationSetText, g.Line, string.Join("\n", lines.Skip(1)).Replace("\t", new string(' ', d.TabSize)));
                Sci.Call(M.AnnotationSetStyle, g.Line, EditorStyle.StyleNote);
            }
            _ghost = g;
            Say(Loc.T("ai.keys"));
        }

        bool DropGhost()
        {
            var g = _ghost;
            if (g == null) return false;
            _ghost = null;
            FreeUnder(g.Doc, g.Line);
            ClearLineNote();
            return true;
        }

        bool TakeGhost()
        {
            var g = _ghost;
            if (g == null || g.Doc != Cur || g.Version != g.Doc.Version || Sci.Caret != g.Pos) { DropGhost(); return false; }
            DropGhost();
            Sci.Call(M.BeginUndoAction);
            Sci.Replace(g.Pos, g.Pos, g.Text);
            Sci.Call(M.EndUndoAction);
            int end = g.Pos + Encoding.UTF8.GetByteCount(g.Text);
            Sci.Call(M.SetSel, end, end);
            return true;
        }

        /// <summary>After every movement of the cursor.</summary>
        void LinesMoved()
        {
            if (_ghost != null && (_ghost.Doc != Cur || _ghost.Version != _ghost.Doc.Version || Sci.Caret != _ghost.Pos)) DropGhost();
            if (_ghost == null && _noteLine >= 0 && (_noteDoc != Cur || _noteLine != Sci.CaretLine)) ClearLineNote();
        }

        async Task AiAsk()
        {
            var d = Cur!;
            var part = Sci.HasSelection ? Sci.Selected : TextOf(d);
            if (part.Length > 24000) { Info(Loc.T("ai.long")); return; }
            var q = AutoName != null ? AutoName("ai") : InputWindow.Ask(this, Loc.T(Sci.HasSelection ? "ai.askSelected" : "ai.askFile"), Loc.T("ai.question"));
            if (q == null) return;
            var c = await Ai(false);
            if (c == null) return;
            _aiStop?.Cancel();
            var stop = _aiStop = new CancellationTokenSource();
            var a = NewDoc("# " + q + "\n\n", Loc.T("ai.answer"), Languages.Get("markdown"));
            void put(string t)
            {
                // the tab was closed: the model need not go on
                if (!_docs.Contains(a)) { stop.Cancel(); return; }
                With(a, s =>
                {
                    bool end = s.Int(M.GetFirstVisibleLine) + s.Int(M.LinesOnScreen) >= s.LineCount - 2;
                    s.StrLen(M.AppendText, t);
                    if (end && a == Cur) s.Call(M.SetFirstVisibleLine, s.LineCount);
                });
                a.Version++;
            }
            Say(Loc.T("ai.thinking"));
            try
            {
                var lang = Loc.Lang == "en" ? "English" : "Russian";
                await Task.Run(() => c.Chat("You help a programmer. Answer briefly and to the point in " + lang + ", in Markdown.", q + "\n\n" + d.Name + " (" + d.Lang.Title + "):\n```\n" + part + "\n```", 4000, 0.3,
                    t => Dispatcher.BeginInvoke(new Action(() => put(t))), stop.Token, 600000));
                Say(Loc.T("ai.done"));
            }
            catch (OperationCanceledException) { }
            catch (IOException ex) { Info(Loc.T("ai.failed", ex.Message), (Loc.T("cmd.settings"), () => ShowSettings("AiUrl"))); }
        }
    }
}
