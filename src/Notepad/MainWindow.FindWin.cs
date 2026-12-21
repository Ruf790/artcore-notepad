using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The window of Notepad++ for finding: it works with the same search as the bar.
    sealed partial class MainWindow
    {
        FindWindow? _findWin;
        string? _ffRoot;
        bool _ffExt, _ffDot;

        internal FindWindow ShowFindWindow(string tab)
        {
            if (_findRow.Visibility == Visibility.Visible) HideFind();
            var sel = Cur != null && Sci.HasSelection ? Sci.Selected : "";
            bool lines = sel.Contains("\n") || sel.Contains("\r");
            var w = _findWin;
            if (w == null)
            {
                w = _findWin = new FindWindow(this, S);
                w.Take(_q, false);
                w.Closed += (s, e) => { _findWin = null; WinClearMarks(); _view.FocusEditor(); };
            }
            if (sel.Length > 0 && sel.Length < 500 && !lines) w.What.Text = sel;
            w.Show(tab);
            if (!w.IsVisible) w.Show(); else w.Activate();
            Dispatcher.BeginInvoke(new Action(() => { w.What.Focus(); w.What.SelectAll(); }), DispatcherPriority.Input);
            return w;
        }

        void Apply(SearchQuery q) { (_q.Text, _q.Case, _q.Word, _q.Regex, _q.Extended, _q.Dot) = (q.Text, q.Case, q.Word, q.Regex, q.Extended, q.Dot); }

        /// <summary>The regular expression, or "!" and what is wrong with it.</summary>
        Regex? Build(SearchQuery q, out string error)
        {
            error = "";
            if (q.Text.Length == 0) { error = "!"; return null; }
            try { return q.Build(); }
            catch (ArgumentException ex) { error = "!" + Loc.T("find.badRegex") + ": " + ex.Message; return null; }
        }

        List<(int a, int b)>? Hits(SearchQuery q, bool inSelection, out string error)
        {
            Apply(q);
            _scopeA = _scopeB = -1;
            if (inSelection) TakeScope(true);
            var rx = Build(q, out error);
            if (rx == null || Cur == null) return null;
            try { return Matches(Cur, rx, MaxMarks); }
            catch (RegexMatchTimeoutException) { error = "!" + Loc.T("find.tooLong"); return null; }
            finally { _scopeA = _scopeB = -1; }
        }

        /// <summary>To the next match; without "wrap" it stops at the end, as Notepad++ does.</summary>
        (int a, int b)? _found;

        /// <summary>Selects a match and outlines it: a selection is hardly seen while the focus is in the find window.</summary>
        internal void ShowFound(int a, int b)
        {
            ClearFound();
            Sci.Select(a, b);
            Sci.Center();
            Sci.Call(M.SetIndicatorCurrent, EditorStyle.IndFound);
            Sci.Call(M.IndicatorFillRange, a, b - a);
            _found = (a, b);
        }

        void ClearFound()
        {
            if (_found == null) return;
            _found = null;
            Sci.Call(M.SetIndicatorCurrent, EditorStyle.IndFound);
            Sci.Call(M.IndicatorClearRange, 0, Sci.Length);
        }

        internal string WinStep(SearchQuery q, int dir, bool wrap, bool inSelection)
        {
            var h = Hits(q, false, out var error);
            if (h == null) return error;
            _hits = h;
            if (h.Count == 0) return "!" + Loc.T("fw.notFound", q.Text);
            int a = Sci.SelStart, b = Sci.SelEnd, i;
            string note = "";
            if (dir > 0) i = h.FindIndex(x => x.a >= b && (x.a > a || a == b));
            else i = h.FindLastIndex(x => x.b <= a);
            if (i < 0)
            {
                if (!wrap) return "!" + Loc.T(dir > 0 ? "fw.end" : "fw.start", q.Text);
                i = dir > 0 ? 0 : h.Count - 1;
                note = Loc.T(dir > 0 ? "find.fromTop" : "find.fromEnd");
            }
            ShowFound(h[i].a, h[i].b);
            return note;
        }

        internal string WinCount(SearchQuery q, bool inSelection)
        {
            var h = Hits(q, inSelection, out var error);
            return h == null ? error : h.Count == 0 ? "!" + Loc.T("fw.notFound", q.Text) : Loc.T("fw.counted", h.Count >= MaxMarks ? MaxMarks + "+" : h.Count.ToString());
        }

        internal void WinFindAll(SearchQuery q, bool tabs)
        {
            Apply(q);
            var rx = Build(q, out var error);
            if (rx == null) { if (error.Length > 1) _findWin?.Say(error); return; }
            var hits = new List<FileHit>();
            var docs = tabs ? _docs.ToList() : new List<Doc> { Cur! };
            try { foreach (var d in docs) FolderSearch.FindIn(d.Path.Length > 0 ? d.Path : d.Title, TextOf(d), rx, hits); }
            catch (RegexMatchTimeoutException) { _findWin?.Say("!" + Loc.T("find.tooLong")); return; }
            ShowResults(hits.Count == 0 ? Loc.T("ff.none", q.Text, docs.Count) : Loc.T("ff.found", q.Text, hits.Count, hits.Select(x => x.Path).Distinct().Count()), hits);
            _findWin?.Say(hits.Count == 0 ? "!" + Loc.T("fw.notFound", q.Text) : Loc.T("fw.counted", hits.Count));
        }

        internal string WinReplace(SearchQuery q, string with, bool inSelection, bool wrap)
        {
            if (!Editable()) return "";
            Apply(q);
            _replace.Text = with;
            _scopeA = _scopeB = -1;
            if (Build(q, out var error) == null) return error;
            int a = Sci.SelStart, b = Sci.SelEnd;
            var h = Hits(q, false, out error);
            if (h == null) return error;
            if (h.Count == 0) return "!" + Loc.T("fw.notFound", q.Text);
            // the match that is selected is replaced; otherwise only the next one is found
            if (!h.Any(x => x.a == a && x.b == b)) return WinStep(q, 1, wrap, false);
            ReplaceOne();
            foreach (var v in new[] { _ed1, _ed2 }) ClearMarks(v.Sci);
            return Loc.Plural("find.replaced", 1);
        }

        internal string WinReplaceAll(SearchQuery q, string with, bool inSelection, bool tabs)
        {
            Apply(q);
            _replace.Text = with;
            if (Build(q, out var error) == null) return error;
            if (tabs) { ReplaceInTabs(); foreach (var v in new[] { _ed1, _ed2 }) ClearMarks(v.Sci); return ""; }
            _scopeA = _scopeB = -1;
            if (inSelection) TakeScope(true);
            int n = ReplaceAll();
            foreach (var v in new[] { _ed1, _ed2 }) ClearMarks(v.Sci);
            return n == 0 ? "!" + Loc.T("fw.notFound", q.Text) : Loc.Plural("find.replaced", n);
        }

        /// <summary>Marks every match, and its line with a bookmark when asked.</summary>
        internal string WinMark(SearchQuery q, bool inSelection, bool bookmarks, bool purge)
        {
            if (purge) ClearMarks(Sci);
            var h = Hits(q, inSelection, out var error);
            if (h == null) return error;
            Sci.Call(M.SetIndicatorCurrent, EditorStyle.IndFind);
            foreach (var x in h) Sci.Call(M.IndicatorFillRange, x.a, x.b - x.a);
            if (bookmarks && h.Count > 0)
            {
                foreach (var l in h.Select(x => Sci.LineOf(x.a)).Distinct()) Sci.Call(M.MarkerAdd, l, EditorStyle.MarkBookmark);
                ShowMarks();
                _backupTimer.Start();
            }
            return h.Count == 0 ? "!" + Loc.T("fw.notFound", q.Text) : Loc.T("fw.marked", h.Count);
        }

        internal void WinClearMarks() { foreach (var v in new[] { _ed1, _ed2 }) if (v.Doc != null) ClearMarks(v.Sci); }

        /// <summary>The marked pieces, one per line.</summary>
        internal string WinCopyMarked()
        {
            var parts = new List<string>();
            for (int p = 0; p < Sci.Length;)
            {
                int e = Sci.Int(M.IndicatorEnd, EditorStyle.IndFind, p);
                if (Sci.Int(M.IndicatorValueAt, EditorStyle.IndFind, p) != 0) parts.Add(Sci.Range(p, e));
                if (e <= p) break;
                p = e;
            }
            if (parts.Count == 0) return "!" + Loc.T("fw.noMarks");
            try { Clipboard.SetText(string.Join("\r\n", parts)); }
            catch (System.Runtime.InteropServices.ExternalException ex) { return "!" + ex.Message; }
            return Loc.T("fw.copied", parts.Count);
        }

        /// <summary>Find (with = null) or replace in the files of a folder that the window names.</summary>
        internal async Task WinFiles(SearchQuery q, string masks, string dir, bool sub, string? with)
        {
            _ffText.Text = q.Text;
            _ffCase.IsChecked = q.Case;
            _ffWord.IsChecked = q.Word;
            _ffRegex.IsChecked = q.Regex;
            _ffMasks.Text = masks.Trim().Length > 0 ? masks.Trim() : "*.*";
            _ffSub.IsChecked = sub;
            _ffTabs.IsChecked = false;
            _ffWhere.SelectedIndex = 0;
            _ffWith.Text = with ?? "";
            (_ffRoot, _ffExt, _ffDot) = (dir, q.Extended, q.Dot);
            try { if (with == null) await FindFiles(); else await ReplaceFiles(); }
            finally { (_ffRoot, _ffExt, _ffDot) = (null, false, false); }
        }
    }
}
