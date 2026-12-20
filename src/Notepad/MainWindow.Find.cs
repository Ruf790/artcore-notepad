using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Find and replace in the text, in the open tabs, in a folder.
    sealed partial class MainWindow
    {
        TextBox _find = null!, _replace = null!;
        TextBlock _findCount = null!;
        ToggleButton _fCase = null!, _fWord = null!, _fRegex = null!, _fExt = null!, _fSel = null!;
        DockPanel _replaceRow = null!;
        readonly SearchQuery _q = new SearchQuery();
        DispatcherTimer? _findTimer;
        /// <summary>The bytes of every match of the current text.</summary>
        List<(int a, int b)> _hits = new List<(int, int)>();
        int _scopeA = -1, _scopeB = -1;

        UIElement BuildFind()
        {
            var all = new StackPanel { Margin = new Thickness(10, 7, 8, 7) };
            TextBox field(string tip, string text)
            {
                var t = new TextBox { Text = text, ToolTip = tip, FontFamily = new System.Windows.Media.FontFamily(S.Font), AllowDrop = false };
                return t;
            }
            var row = new DockPanel();
            _find = field(Loc.T("find.what"), _q.Text);
            _find.TextChanged += (s, e) => { _q.Text = _find.Text; _scopeA = -1; FindSoon(); };
            _find.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { FindNow(); FindNext((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); Remember(); e.Handled = true; }
                else if (e.Key == Key.Down || e.Key == Key.Up) { History(_find, S.FindHistory, e.Key == Key.Down ? 1 : -1); e.Handled = true; }
            };
            row.Children.Add(new Border { Width = 24, Child = Ui.Icon(Fa.MagnifyingGlass, "muted", 13) }.DockTo(Dock.Left));
            row.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("close") + " (Esc)", HideFind, 13, 30, 28).DockTo(Dock.Right));
            row.Children.Add(Ui.IconButton(Fa.ArrowDown, _cmd["findNext"].Title + " (F3)", () => FindNext(1), 13, 30, 28).DockTo(Dock.Right));
            row.Children.Add(Ui.IconButton(Fa.ArrowUp, _cmd["findPrev"].Title + " (Shift+F3)", () => FindNext(-1), 13, 30, 28).DockTo(Dock.Right));
            _findCount = Ui.Label("", "muted", 12);
            _findCount.MinWidth = 96;
            _findCount.TextAlignment = TextAlignment.Center;
            row.Children.Add(_findCount.DockTo(Dock.Right));
            var opts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
            _fCase = Ui.Toggle("Aa", Loc.T("find.case"), _q.Case, on => { _q.Case = on; FindNow(); });
            _fWord = Ui.Toggle("ab|", Loc.T("find.word"), _q.Word, on => { _q.Word = on; FindNow(); });
            _fRegex = Ui.Toggle(".*", Loc.T("find.regex"), _q.Regex, on => { _q.Regex = on; if (on) { _q.Extended = false; _fExt.IsChecked = false; } FindNow(); });
            _fExt = Ui.Toggle("\\n", Loc.T("find.extended"), _q.Extended, on => { _q.Extended = on; if (on) { _q.Regex = false; _fRegex.IsChecked = false; } FindNow(); });
            _fSel = Ui.Toggle(Glyph(Fa.AlignLeft), Loc.T("find.inSelection"), false, on => { TakeScope(on); FindNow(); });
            foreach (var t in new[] { _fCase, _fWord, _fRegex, _fExt, _fSel }) opts.Children.Add(t);
            row.Children.Add(opts.DockTo(Dock.Right));
            row.Children.Add(_find);
            all.Children.Add(row);

            _replaceRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
            _replace = field(Loc.T("find.with"), "");
            _replace.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { ReplaceOne(); e.Handled = true; }
                else if (e.Key == Key.Down || e.Key == Key.Up) { History(_replace, S.ReplaceHistory, e.Key == Key.Down ? 1 : -1); e.Handled = true; }
            };
            _replaceRow.Children.Add(new Border { Width = 24, Child = Ui.Icon(Fa.RightLeft, "muted", 13) }.DockTo(Dock.Left));
            _replaceRow.Children.Add(Ui.TextButton(Loc.T("find.replaceTabs"), ReplaceInTabs).DockTo(Dock.Right));
            _replaceRow.Children.Add(Ui.TextButton(Loc.T("find.replaceAll"), () => ReplaceAll()).DockTo(Dock.Right));
            _replaceRow.Children.Add(Ui.TextButton(Loc.T("find.replace"), ReplaceOne).DockTo(Dock.Right));
            foreach (var b in _replaceRow.Children.OfType<Button>()) b.Height = 28;
            _replaceRow.Children.Add(_replace);
            all.Children.Add(_replaceRow);
            return all;
        }

        /// <summary>An icon that takes the colour of its button.</summary>
        static TextBlock Glyph(string g, double size = 12) => new TextBlock { Text = g, FontFamily = Ui.Icons, FontSize = size };

        static void History(TextBox t, List<string> list, int dir)
        {
            if (list.Count == 0) return;
            int i = list.IndexOf(t.Text) + dir;
            if (i < 0 || i >= list.Count) return;
            t.Text = list[i];
            t.SelectAll();
        }

        void Remember()
        {
            Settings.Push(S.FindHistory, _q.Text, 30);
            Settings.Push(S.ReplaceHistory, _replace.Text, 30);
        }

        void ShowFind(bool replace)
        {
            var sel = Sci.HasSelection ? Sci.Selected : "";
            bool lines = sel.Contains("\n") || sel.Contains("\r");
            _findRow.Visibility = Visibility.Visible;
            _replaceRow.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
            if (sel.Length > 0 && sel.Length < 500 && !lines && !_q.Regex) _find.Text = sel;
            TakeScope(lines);
            _fSel.IsChecked = lines;
            FindNow();
            Dispatcher.BeginInvoke(new Action(() => { _find.Focus(); _find.SelectAll(); }), DispatcherPriority.Input);
        }

        void TakeScope(bool on)
        {
            _scopeA = on && Sci.HasSelection ? Sci.SelStart : -1;
            _scopeB = on && Sci.HasSelection ? Sci.SelEnd : -1;
            if (on && _scopeA < 0) _fSel.IsChecked = false;
        }

        void HideFind()
        {
            _findRow.Visibility = Visibility.Collapsed;
            _hits.Clear();
            foreach (var v in new[] { _ed1, _ed2 }) ClearMarks(v.Sci);
            _view.FocusEditor();
        }

        static void ClearMarks(SciWindow s)
        {
            s.Call(M.SetIndicatorCurrent, EditorStyle.IndFind);
            s.Call(M.IndicatorClearRange, 0, s.Length);
        }

        void FindSoon()
        {
            if (_findTimer == null)
            {
                _findTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _findTimer.Tick += (s, e) => { _findTimer!.Stop(); FindNow(); JumpFromCaret(); };
            }
            _findTimer.Stop();
            _findTimer.Start();
        }

        /// <summary>Finds everything again and shows how many there are.</summary>
        void FindNow()
        {
            _findTimer?.Stop();
            MarkAll();
            ShowCount();
        }

        Regex? Rx(bool say)
        {
            if (_q.Text.Length == 0) return null;
            try { return _q.Build(); }
            catch (ArgumentException ex)
            {
                if (say) { _findCount.Text = Loc.T("find.badRegex"); _findCount.ToolTip = ex.Message; _findCount.Fg("error"); }
                return null;
            }
        }

        List<(int a, int b)> Matches(Doc d, Regex rx, int max)
        {
            var r = new List<(int, int)>();
            var t = TextOf(d);
            var map = new Utf8Map(t);
            for (var m = rx.Match(t); m.Success && r.Count < max; m = m.NextMatch())
            {
                if (m.Length == 0) continue;
                int a = map.ToByte(m.Index), b = map.ToByte(m.Index + m.Length);
                if (_scopeA >= 0 && (a < _scopeA || b > _scopeB)) continue;
                r.Add((a, b));
            }
            return r;
        }

        const int MaxMarks = 50000;

        void MarkAll()
        {
            var d = Cur;
            if (d == null || !_ready) return;
            ClearMarks(Sci);
            _hits = new List<(int, int)>();
            _findCount.ToolTip = null;
            _findCount.Fg("muted");
            var rx = Rx(true);
            if (rx == null) { if (_q.Text.Length == 0) _findCount.Text = ""; return; }
            try { _hits = Matches(d, rx, MaxMarks); }
            catch (RegexMatchTimeoutException) { _findCount.Text = Loc.T("find.tooLong"); _findCount.Fg("error"); return; }
            Sci.Call(M.SetIndicatorCurrent, EditorStyle.IndFind);
            foreach (var h in _hits) Sci.Call(M.IndicatorFillRange, h.a, h.b - h.a);
            ShowCount();
        }

        void ShowCount()
        {
            if (_q.Text.Length == 0 || Rx(false) == null) return;
            if (_hits.Count == 0) { _findCount.Text = Loc.T("find.none"); _findCount.Fg("error"); return; }
            int i = _hits.FindIndex(h => h.a == Sci.SelStart && h.b == Sci.SelEnd);
            var total = _hits.Count >= MaxMarks ? MaxMarks + "+" : _hits.Count.ToString();
            _findCount.Text = i >= 0 ? Loc.T("find.nOfM", i + 1, total) : Loc.T("find.total", total);
        }

        /// <summary>While typing: to the first match from the start of the selection on.</summary>
        void JumpFromCaret()
        {
            if (_hits.Count == 0) return;
            int from = Sci.SelStart;
            var h = _hits.FirstOrDefault(x => x.a >= from);
            if (h.b == 0) h = _hits[0];
            Sci.Select(h.a, h.b);
            Sci.Center();
            ShowCount();
        }

        void FindNext(int dir)
        {
            if (_q.Text.Length == 0) { ShowFind(false); return; }
            if (_findRow.Visibility != Visibility.Visible || _hits.Count == 0) { var rx = Rx(true); if (rx != null) try { _hits = Matches(Cur!, rx, MaxMarks); } catch (RegexMatchTimeoutException) { } }
            if (_hits.Count == 0) { ShowCount(); Say(Loc.T("find.none")); return; }
            int a = Sci.SelStart, b = Sci.SelEnd, i;
            if (dir > 0) { i = _hits.FindIndex(h => h.a >= b && (h.a > a || a == b)); if (i < 0) { i = 0; Say(Loc.T("find.fromTop")); } }
            else { i = _hits.FindLastIndex(h => h.b <= a); if (i < 0) { i = _hits.Count - 1; Say(Loc.T("find.fromEnd")); } }
            // "wrap around" off in the window of Notepad++: F3 stops at the end too
            if (!S.FindWrap && (dir > 0 ? _hits[i].a < b : _hits[i].b > a) && !(dir > 0 ? _hits.Any(h => h.a >= b && h.a > a) : _hits.Any(h => h.b <= a))) { Say(Loc.T(dir > 0 ? "fw.end" : "fw.start", _q.Text)); return; }
            Sci.Select(_hits[i].a, _hits[i].b);
            Sci.Center();
            ShowCount();
        }

        void ReplaceOne()
        {
            if (!Editable()) return;
            FindNow();
            Remember();
            var rx = Rx(true);
            if (rx == null || _hits.Count == 0) return;
            int i = _hits.FindIndex(h => h.a == Sci.SelStart && h.b == Sci.SelEnd);
            if (i < 0) { FindNext(1); return; }
            var t = TextOf(Cur!);
            var m = rx.Match(t, Utf8Map.ToChar(t, _hits[i].a));
            if (!m.Success) return;
            string with;
            try { with = _q.Replacement(m, _replace.Text); }
            catch (ArgumentException ex) { Info(ex.Message); return; }
            int len = Encoding.UTF8.GetByteCount(with);
            Sci.Call(M.BeginUndoAction);
            Sci.Replace(_hits[i].a, _hits[i].b, with);
            Sci.Call(M.EndUndoAction);
            if (_scopeB >= 0) _scopeB += len - (_hits[i].b - _hits[i].a);
            int at = _hits[i].a + len;
            Sci.Call(M.SetSel, at, at);
            MarkAll();
            if (_hits.Count > 0) FindNext(1);
        }

        int ReplaceIn(Doc d, Regex rx)
        {
            if (d.ReadOnly) return 0;
            var t = TextOf(d);
            var map = new Utf8Map(t);
            var list = new List<(int a, int b, string s)>();
            for (var m = rx.Match(t); m.Success; m = m.NextMatch())
            {
                int a = map.ToByte(m.Index), b = map.ToByte(m.Index + m.Length);
                if (_scopeA >= 0 && d == Cur && (a < _scopeA || b > _scopeB)) continue;
                list.Add((a, b, _q.Replacement(m, _replace.Text)));
            }
            if (list.Count == 0) return 0;
            With(d, s =>
            {
                Native.SendMessage(s.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                s.Call(M.BeginUndoAction);
                for (int i = list.Count - 1; i >= 0; i--) s.Replace(list[i].a, list[i].b, list[i].s);
                s.Call(M.EndUndoAction);
                if (s != _scratch) { Native.SendMessage(s.Handle, Native.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero); Native.InvalidateRect(s.Handle, IntPtr.Zero, true); }
            });
            if (_scratchDoc == d) { d.Version++; d.Dirty = true; UpdateTab(d); }
            return list.Count;
        }

        int ReplaceAll()
        {
            if (!Editable()) return 0;
            Remember();
            var rx = Rx(true);
            if (rx == null) return 0;
            int n = 0;
            try { n = ReplaceIn(Cur!, rx); }
            catch (Exception ex) when (ex is ArgumentException || ex is RegexMatchTimeoutException) { Info(ex.Message); }
            _scopeA = _scopeB = -1;
            _fSel.IsChecked = false;
            MarkAll();
            Say(Loc.Plural("find.replaced", n));
            return n;
        }

        void ReplaceInTabs()
        {
            Remember();
            var rx = Rx(true);
            if (rx == null) return;
            _scopeA = _scopeB = -1;
            int n = 0, files = 0;
            try
            {
                foreach (var d in _docs) { int k = ReplaceIn(d, rx); n += k; if (k > 0) files++; }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is RegexMatchTimeoutException) { Info(ex.Message); }
            MarkAll();
            _backupTimer.Start();
            Info(Loc.T("find.replacedTabs", n, files));
        }

        void GoTo()
        {
            var t = InputWindow.Ask(this, Loc.T("goto.title", Sci.LineCount), (Sci.CaretLine + 1).ToString());
            if (t == null) return;
            // "120" or "120:15"
            var m = Regex.Match(t, @"(\d{1,9})(?:\D+(\d{1,9}))?");
            if (!m.Success) return;
            Sci.GoToLine(int.Parse(m.Groups[1].Value) - 1);
            if (m.Groups[2].Success) Sci.Call(M.GotoPos, Sci.Int(M.FindColumn, Sci.CaretLine, int.Parse(m.Groups[2].Value) - 1));
            _view.FocusEditor();
        }

        // ------------------------------------------------------------------ find in files: the form in the side panel

        TextBox _ffText = null!, _ffWith = null!, _ffMasks = null!;
        CheckBox _ffCase = null!, _ffWord = null!, _ffRegex = null!, _ffSub = null!, _ffTabs = null!;
        TextBlock _ffFolder = null!;
        Button _ffGo = null!;
        CancellationTokenSource? _ffStop;
        List<FileHit> _ffHits = new List<FileHit>();

        UIElement BuildFindFiles()
        {
            var p = new StackPanel { Margin = new Thickness(12, 2, 12, 12) };
            TextBox box(string label, string text)
            {
                var l = Ui.Label(label, "muted", 11.5);
                l.Margin = new Thickness(0, 8, 0, 3);
                p.Children.Add(l);
                var t = new TextBox { Text = text };
                t.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { var _ = FindFiles(); e.Handled = true; } };
                t.Tag = l;
                p.Children.Add(t);
                return t;
            }
            CheckBox check(string key, bool on)
            {
                var c = new CheckBox { Content = Loc.T(key), IsChecked = on, Margin = new Thickness(0, 6, 0, 0) };
                p.Children.Add(c);
                return c;
            }
            _ffText = box(Loc.T("find.what"), "");
            _ffWith = box(Loc.T("find.with"), "");
            _ffMasks = box(Loc.T("ff.masks"), S.FindMasks);
            _ffMasks.ToolTip = Loc.T("ff.masksTip");
            var fl = Ui.Label(Loc.T("ff.folder"), "muted", 11.5);
            fl.Margin = new Thickness(0, 8, 0, 3);
            p.Children.Add(fl);
            _ffWhere = new ComboBox { Margin = new Thickness(0, 0, 0, 5), ToolTip = Loc.T("ff.whereTip") };
            _ffWhere.SelectionChanged += (s, e) => { if (!_whereFilling) { _ffRemote.Text = FindSite?.Folder ?? ""; WhereChanged(); } };
            p.Children.Add(_ffWhere);
            _ffRemote = new TextBox { ToolTip = Loc.T("server.folder") };
            _ffRemote.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { var _ = FindFiles(); e.Handled = true; } };
            p.Children.Add(_ffRemote);
            var fr = _ffLocal = new DockPanel();
            fr.Children.Add(Ui.IconButton(Fa.FolderOpen, Loc.T("cmd.openFolder"), PickFolder, 12, 28, 26).DockTo(Dock.Right));
            _ffFolder = Ui.Label("");
            fr.Children.Add(_ffFolder);
            p.Children.Add(fr);
            _ffCase = check("find.case", false);
            _ffWord = check("find.word", false);
            _ffRegex = check("find.regex", false);
            _ffSub = check("ff.sub", true);
            _ffTabs = check("ff.tabs", false);
            _ffGo = Ui.TextButton(Loc.T("ff.find"), () => { var _ = FindFiles(); }, true);
            _ffGo.Margin = new Thickness(0, 12, 0, 0);
            p.Children.Add(_ffGo);
            var r = _ffReplace = Ui.TextButton(Loc.T("ff.replace"), () => { var _ = ReplaceFiles(); });
            r.Margin = new Thickness(0, 6, 0, 0);
            p.Children.Add(r);
            ShowFolderName();
            FillWhere();
            return new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        }

        ComboBox _ffWhere = null!;
        TextBox _ffRemote = null!;
        DockPanel _ffLocal = null!;
        Button _ffReplace = null!;
        bool _whereFilling;

        /// <summary>The server that is searched, null = this computer.</summary>
        RemoteSite? FindSite => (_ffWhere.SelectedItem as ComboBoxItem)?.Tag as RemoteSite;

        /// <summary>This computer and the servers with SSH: grep runs there, nothing is downloaded.</summary>
        void FillWhere()
        {
            var was = FindSite?.Id;
            _whereFilling = true;
            _ffWhere.Items.Clear();
            _ffWhere.Items.Add(new ComboBoxItem { Content = Loc.T("ff.here") });
            foreach (var s in Sites.Where(s => s.Protocol == "sftp")) _ffWhere.Items.Add(new ComboBoxItem { Content = Loc.T("ff.onServer", s.Title), Tag = s, IsSelected = s.Id == was });
            if (_ffWhere.SelectedIndex < 0) _ffWhere.SelectedIndex = 0;
            _whereFilling = false;
            WhereChanged();
        }

        void WhereChanged()
        {
            bool far = FindSite != null;
            Visibility vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            _ffWhere.Visibility = vis(_ffWhere.Items.Count > 1);
            _ffRemote.Visibility = vis(far);
            _ffLocal.Visibility = _ffTabs.Visibility = _ffReplace.Visibility = _ffWith.Visibility = ((UIElement)_ffWith.Tag).Visibility = vis(!far);
        }

        internal void FindOnServer(RemoteSite s, string folder)
        {
            ShowFindFiles();
            FillWhere();
            _ffWhere.SelectedItem = _ffWhere.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag == s);
            _ffRemote.Text = folder;
        }

        async Task FindRemote(RemoteSite s, SearchQuery q)
        {
            string folder = _ffRemote.Text.Trim(), command;
            Regex rx;
            try { rx = q.Build(); command = Grep.Command(folder.Length > 0 ? folder : ".", q, _ffMasks.Text, _ffSub.IsChecked == true); }
            catch (ArgumentException ex) { Info(ex.Message); return; }
            Settings.Push(S.FindHistory, q.Text, 30);
            var stop = _ffStop = new CancellationTokenSource();
            _ffGo.Content = Loc.T("ff.stop");
            ShowResults(Loc.T("ff.searchingOn", s.Title), new List<FileHit>());
            try
            {
                List<FileHit> hits; string error; int code;
                using (var l = await SshOf(s.Id))
                    (hits, error, code) = await Task.Run(() => { var r = l.Run(command, stop.Token); return (Grep.Parse(r.data, folder.Length > 0 ? folder : ".", rx), r.error, r.code); });
                if (code == 3 || hits.Count == 0 && error.Length > 0) { var e = error.Trim().Split('\n'); ShowResults(Loc.T("ff.serverSaid", s.Title, e[e.Length - 1]), hits, e.ToList()); return; }
                foreach (var h in hits) h.Site = s.Id;
                var title = s.Title + ":  " + (hits.Count == 0 ? Loc.T("ff.noneOn", q.Text) : Loc.T(hits.Count >= Grep.MaxLines ? "ff.foundMax" : "ff.found", q.Text, hits.Count, hits.Select(h => h.Path).Distinct().Count()));
                var bad = error.Split('\n').Where(x => x.Trim().Length > 0).ToList();
                if (bad.Count > 0) title += "  ·  " + Loc.T("ff.errors", bad.Count);
                ShowResults(title, hits, bad);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            catch (IOException ex) { ShowResults(ex.Message, new List<FileHit>()); }
            finally { _ffStop = null; _ffGo.Content = Loc.T("ff.find"); }
        }

        void ShowFolderName()
        {
            if (_ffFolder == null) return;
            _ffFolder.Text = S.Folder.Length > 0 ? Path.GetFileName(S.Folder.TrimEnd('\\')) : Loc.T("side.noFolder");
            if (_ffFolder.Text.Length == 0) _ffFolder.Text = S.Folder;
            _ffFolder.ToolTip = S.Folder.Length > 0 ? S.Folder : null;
        }

        void ShowFindFiles()
        {
            S.SidePanel = true;
            S.SideView = "search";
            ShowSide();
            if (Sci.HasSelection && !Sci.Selected.Contains("\n")) _ffText.Text = Sci.Selected;
            Dispatcher.BeginInvoke(new Action(() => { _ffText.Focus(); _ffText.SelectAll(); }), DispatcherPriority.Input);
        }

        void FindInFiles(string text, bool openTabs, bool word = false)
        {
            S.SidePanel = true;
            S.SideView = "search";
            ShowSide();
            _ffText.Text = text;
            _ffRegex.IsChecked = false;
            _ffTabs.IsChecked = openTabs;
            _ffWhere.SelectedIndex = 0;
            _ffWord.IsChecked = word;
            if (word) { _ffCase.IsChecked = false; _ffMasks.Text = "*.php;*.inc;*.phtml;*.tpl;*.html;*.js"; }
            var _ = FindFiles();
        }

        SearchQuery FileQuery() => new SearchQuery { Text = _ffText.Text, Case = _ffCase.IsChecked == true, Word = _ffWord.IsChecked == true, Regex = _ffRegex.IsChecked == true, Extended = _ffExt, Dot = _ffDot };

        public async Task FindFiles()
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }        // the button says "Stop" now
            var q = FileQuery();
            if (q.Text.Length == 0) return;
            if (FindSite is RemoteSite far) { await FindRemote(far, q); return; }
            bool tabs = _ffTabs.IsChecked == true;
            if (_ffRoot == null && !tabs && !Directory.Exists(S.Folder)) { PickFolder(); if (!Directory.Exists(S.Folder)) return; }
            var root = _ffRoot ?? S.Folder;
            Regex rx;
            try { rx = q.Build(); }
            catch (ArgumentException ex) { Info(Loc.T("find.badRegex") + ": " + ex.Message); return; }
            Settings.Push(S.FindHistory, q.Text, 30);
            S.FindMasks = _ffMasks.Text.Trim().Length > 0 ? _ffMasks.Text.Trim() : "*.*";
            var fs = new FolderSearch { Root = root, Masks = S.FindMasks, Subfolders = _ffSub.IsChecked == true };
            // texts that are not saved yet are searched as they are in the tabs
            var open = _docs.Where(d => d.IsDirty && d.Path.Length > 0).ToDictionary(d => d.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            var stop = _ffStop = new CancellationTokenSource();
            _ffGo.Content = Loc.T("ff.stop");
            ShowResults(Loc.T("ff.searching"), new List<FileHit>());
            try
            {
                List<FileHit> hits;
                if (tabs)
                {
                    hits = new List<FileHit>();
                    foreach (var d in _docs) { FolderSearch.FindIn(d.Path.Length > 0 ? d.Path : d.Title, TextOf(d), rx, hits); fs.Files++; }
                }
                else hits = await Task.Run(() => fs.Find(q, p => open.TryGetValue(p, out var t) ? t : null, stop.Token));
                var title = hits.Count == 0 ? Loc.T("ff.none", q.Text, fs.Files)
                    : Loc.T(hits.Count >= FolderSearch.MaxHits ? "ff.foundMax" : "ff.found", q.Text, hits.Count, hits.Select(h => h.Path).Distinct().Count());
                if (fs.Errors.Count > 0) title += "  ·  " + Loc.T("ff.errors", fs.Errors.Count);
                ShowResults(title, hits, fs.Errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            catch (RegexMatchTimeoutException) { ShowResults(Loc.T("find.tooLong"), new List<FileHit>()); }
            finally { _ffStop = null; _ffGo.Content = Loc.T("ff.find"); }
        }

        async Task ReplaceFiles()
        {
            var q = FileQuery();
            var with = _ffWith.Text;
            if (q.Text.Length == 0 || _ffStop != null || FindSite != null) return;
            await FindFiles();
            var files = _ffHits.Select(h => h.Path).Distinct().ToList();
            if (files.Count == 0) return;
            if (Msg.Ask(this, Loc.T("ff.ask", _ffHits.Count, files.Count, q.Text, with), Loc.T("ff.replace"), Loc.T("cancel")) != 0) return;
            int n = 0, done = 0;
            var errors = new List<string>();
            Regex rx = q.Build();
            var keep = (_q.Text, _q.Case, _q.Word, _q.Regex, _q.Extended, _q.Dot, _replace.Text);
            foreach (var f in files)
            {
                try
                {
                    // an open file changes in its tab (with undo), the others on the disk
                    var d = _docs.FirstOrDefault(x => Same(x.Path, f) || x.Path.Length == 0 && x.Title == f);
                    int k;
                    if (d != null)
                    {
                        _scopeA = _scopeB = -1;
                        (_q.Text, _q.Case, _q.Word, _q.Regex, _q.Extended, _q.Dot) = (q.Text, q.Case, q.Word, q.Regex, q.Extended, q.Dot);
                        _replace.Text = with;
                        k = ReplaceIn(d, rx);
                    }
                    else k = await Task.Run(() => FolderSearch.ReplaceInFile(f, q, with));
                    n += k;
                    if (k > 0) done++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is RegexMatchTimeoutException) { errors.Add(f + ": " + ex.Message); }
            }
            (_q.Text, _q.Case, _q.Word, _q.Regex, _q.Extended, _q.Dot, _replace.Text) = keep;
            _backupTimer.Start();
            ShowResults(Loc.T("ff.replaced", n, done) + (errors.Count > 0 ? "  ·  " + Loc.T("ff.errors", errors.Count) : ""), new List<FileHit>(), errors);
        }

        // ------------------------------------------------------------------ results

        TextBlock _resTitle = null!;
        ListBox _resList = null!;

        UIElement BuildResults()
        {
            var p = new DockPanel();
            var head = new DockPanel { Height = 32, Margin = new Thickness(6, 0, 6, 0) };
            head.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("close"), HideResults, 13, 30, 26).DockTo(Dock.Right));
            _botTools = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(_botTools.DockTo(Dock.Right));
            _botTabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(_botTabs.DockTo(Dock.Left));
            _resTitle = Ui.Label("");
            _resTitle.Margin = new Thickness(10, 0, 10, 0);
            head.Children.Add(_resTitle);
            p.Children.Add(head.DockTo(Dock.Top));
            _resList = new ListBox { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5 };
            _resList.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(HitLine)) };
            _resList.SelectionChanged += (s, e) => { if (_resList.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed) OpenHit(_resList.SelectedItem as FileHit, false); };
            _resList.MouseDoubleClick += (s, e) => OpenHit(_resList.SelectedItem as FileHit, true);
            _resList.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { OpenHit(_resList.SelectedItem as FileHit, true); e.Handled = true; } };
            BuildGrid();
            BuildLog();
            var g = new Grid();
            g.Children.Add(_resList);
            foreach (var x in new FrameworkElement[] { _termHost, _dbHost, _logHost })
            {
                if (x.Parent is Panel old) old.Children.Remove(x);
                x.Visibility = Visibility.Collapsed;
                g.Children.Add(x);
            }
            p.Children.Add(g);
            BottomTabs();
            return p;
        }

        void ShowResults(string title, List<FileHit> hits, List<string>? errors = null)
        {
            _ffHits = hits;
            HitLine.Root = S.Folder;
            _resTitle.Text = title;
            _resTitle.ToolTip = errors != null && errors.Count > 0 ? string.Join("\n", errors.Take(30)) : null;
            _resList.ItemsSource = hits;
            _resOpen = true;
            ShowBottom("results");
        }

        void HideResults()
        {
            _resOpen = false;
            HideBottom();
        }

        void HideBottom()
        {
            _results.Visibility = _resSplit.Visibility = Visibility.Collapsed;
            _center.RowDefinitions[4].MinHeight = 0;
            _center.RowDefinitions[4].Height = GridLength.Auto;
            _view.FocusEditor();
        }

        async Task OpenRemoteHit(FileHit h)
        {
            var s = Sites.FirstOrDefault(x => x.Id == h.Site);
            if (s == null) return;
            // "./inc/a.php" of a server without a folder counts from the home folder, like SFTP does
            await OpenRemote(s, new RemoteItem { Name = h.Path.Substring(h.Path.LastIndexOf('/') + 1), Path = h.Path });
            if (Cur?.Remote?.Path != h.Path) return;
            int line = Math.Min(h.Line - 1, Sci.LineCount - 1);
            var t = Sci.LineText(line);
            int i = Math.Min(h.Index, t.Length), e = Math.Min(t.Length, h.Index + h.MatchLength);
            var m = new Utf8Map(t);
            int from = Sci.LineStart(line), a = m.ToByte(i), b = m.ToByte(e);
            Sci.Select(from + a, from + b);
            Sci.Center();
            _view.FocusEditor();
        }

        void OpenHit(FileHit? h, bool focus)
        {
            if (h == null) return;
            if (h.Site.Length > 0) { var _ = OpenRemoteHit(h); return; }
            var d = _docs.FirstOrDefault(x => Same(x.Path, h.Path) || x.Path.Length == 0 && x.Title == h.Path);
            if (d != null) Show(d); else d = Open(h.Path);
            if (d == null) return;
            var t = TextOf(d);
            int i = Math.Min(h.Index, t.Length), e = Math.Min(t.Length, h.Index + h.MatchLength);
            var m = new Utf8Map(t);
            int a = m.ToByte(i), b = m.ToByte(e);
            Sci.Select(a, b);
            Sci.Center();
            if (h.Tag is SecurityHit danger) ShowDanger(d, danger);
            if (focus) _view.FocusEditor(); else Dispatcher.BeginInvoke(new Action(() => _resList.Focus()), DispatcherPriority.Input);
        }
    }

    /// <summary>One line of the results: file, line number, the text with the match marked.</summary>
    sealed class HitLine : DockPanel
    {
        public static string Root = "";
        readonly TextBlock _file = Ui.Label("", "text", 12.5), _line = Ui.Label("", "muted", 12.5), _text = Ui.Label("", "text", 12.5);

        public HitLine()
        {
            _file.Width = 220;
            _line.Width = 56;
            _file.FontFamily = _line.FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            Children.Add(_file.DockTo(Dock.Left));
            Children.Add(_line.DockTo(Dock.Left));
            Children.Add(_text);
            DataContextChanged += (s, e) => Fill(DataContext as FileHit);
        }

        void Fill(FileHit? h)
        {
            if (h == null) return;
            _file.Text = h.Shown.Length > 0 ? h.Shown : Root.Length > 0 && h.Path.StartsWith(Root, StringComparison.OrdinalIgnoreCase) ? h.Path.Substring(Root.Length).TrimStart('\\') : Path.GetFileName(h.Path);
            _file.ToolTip = h.Path;
            _line.Text = h.Line.ToString();
            _text.Inlines.Clear();
            _text.ToolTip = (h.Tag as SecurityHit)?.Message;
            if (h.Note.Length > 0) { var n = new Run(h.Note + "    "); n.SetResourceReference(TextElement.ForegroundProperty, "c.error"); _text.Inlines.Add(n); }
            _text.Inlines.Add(new Run(h.Text.Substring(0, h.Start)));
            var hit = new Run(h.Text.Substring(h.Start, h.Length)) { FontWeight = FontWeights.Bold };
            hit.SetResourceReference(TextElement.ForegroundProperty, "c.accent");
            _text.Inlines.Add(hit);
            _text.Inlines.Add(new Run(h.Text.Substring(h.Start + h.Length)));
        }
    }
}
