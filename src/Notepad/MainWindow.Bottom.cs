using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A line of the list of problems: a file, or a mistake in it.</summary>
    sealed class ProblemRow
    {
        public Doc Doc = null!;
        public Problem? Problem;
    }

    sealed class ProblemLine : DockPanel
    {
        readonly TextBlock _icon = new TextBlock { FontFamily = Ui.Icons, FontSize = 11.5, Width = 22, VerticalAlignment = VerticalAlignment.Center }, _text = Ui.Label(""), _more = Ui.Label("", "muted", 12);

        public ProblemLine()
        {
            Height = 20;
            Children.Add(_icon.DockTo(Dock.Left));
            Children.Add(_more.DockTo(Dock.Right));
            Children.Add(_text);
            DataContextChanged += (s, e) =>
            {
                if (!(DataContext is ProblemRow r)) return;
                var p = r.Problem;
                DockPanel.SetDock(_more, p == null ? Dock.Left : Dock.Right);
                Children.Remove(_text);
                Children.Remove(_more);
                if (p == null) { Children.Add(_text.DockTo(Dock.Left)); Children.Add(_more); } else { Children.Add(_more); Children.Add(_text); }
                _more.Margin = new Thickness(10, 0, 0, 0);
                _text.FontWeight = p == null ? FontWeights.SemiBold : FontWeights.Normal;
                Margin = new Thickness(p == null ? 0 : 14, 0, 0, 0);
                if (p == null)
                {
                    Ui.SetFileIcon(_icon, r.Doc.Lang.IconKey);
                    _text.Text = r.Doc.Name;
                    _more.Text = (r.Doc.Remote == null && r.Doc.Path.Length > 0 ? Path.GetDirectoryName(r.Doc.Path) : r.Doc.Remote?.Path) ?? "";
                    ToolTip = null;
                    return;
                }
                _icon.FontFamily = Ui.Icons;
                _icon.Text = p.Warning ? Fa.TriangleExclamation : Fa.CircleXmark;
                _icon.Fg(p.Warning ? "changed" : "error");
                _text.Text = p.Message.Replace("\r", "").Replace('\n', ' ');
                _more.Text = Loc.T("pal.line", p.Line);
                ToolTip = p.Message;
            };
        }
    }

    // The panel under the text (or beside it): problems, output, terminal, results of a search, SQL, the log of errors.
    sealed partial class MainWindow
    {
        StackPanel _botTabs = null!, _botTools = null!;
        string _bottom = "problems";
        /// <summary>There are results that the user has not closed.</summary>
        bool _resOpen;
        ListBox _problems = null!;
        TextBox _output = null!;
        DockPanel _resHost = null!;
        Border _botHint = null!;
        static readonly string[] BottomIds = { "problems", "output", "terminal", "results", "db", "log" };

        UIElement BuildResults()
        {
            var p = new DockPanel();
            var head = new DockPanel { Height = 34, Margin = new Thickness(6, 0, 6, 0) };
            head.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("bot.hide"), HideBottom, 13, 28, 26).DockTo(Dock.Right));
            _botTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(_botTools.DockTo(Dock.Right));
            _botTabs = new StackPanel { Orientation = Orientation.Horizontal };
            var scroll = new ScrollViewer { Content = _botTabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            scroll.PreviewMouseWheel += (s, e) => { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta / 2.0); e.Handled = true; };
            head.Children.Add(scroll);
            p.Children.Add(new Border { Child = head }.Line(new Thickness(0, 0, 0, 1)).DockTo(Dock.Top));

            _resTitle = Ui.Label("", "muted");
            _resTitle.Margin = new Thickness(14, 5, 10, 5);
            _resList = new ListBox { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5 };
            _resList.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(HitLine)) };
            _resList.SelectionChanged += (s, e) => { if (_resList.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed) OpenHit(_resList.SelectedItem as FileHit, false); };
            _resList.MouseDoubleClick += (s, e) => OpenHit(_resList.SelectedItem as FileHit, true);
            _resList.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { OpenHit(_resList.SelectedItem as FileHit, true); e.Handled = true; } };
            _resList.PreviewMouseRightButtonUp += (s, e) => { if (ItemsControl.ContainerFromElement(_resList, (DependencyObject)e.OriginalSource) is ListBoxItem i && i.DataContext is FileHit h) { _resList.SelectedItem = h; HitMenu(h); e.Handled = true; } };
            _resHost = new DockPanel();
            _resHost.Children.Add(_resTitle.DockTo(Dock.Top));
            _resHost.Children.Add(_resList);

            _problems = new ListBox { Margin = new Thickness(0, 4, 0, 4), ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(ProblemLine)) } };
            _problems.PreviewMouseLeftButtonUp += (s, e) => { if (ItemsControl.ContainerFromElement(_problems, (DependencyObject)e.OriginalSource) is ListBoxItem i && i.DataContext is ProblemRow r) Dispatcher.BeginInvoke(new Action(() => OpenProblem(r))); };
            _problems.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && _problems.SelectedItem is ProblemRow r) { OpenProblem(r); e.Handled = true; } };

            _output = new TextBox { IsReadOnly = true, Height = double.NaN, AcceptsReturn = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, Background = System.Windows.Media.Brushes.Transparent, BorderBrush = System.Windows.Media.Brushes.Transparent, Padding = new Thickness(8, 6, 4, 4), Text = _out.ToString() };
            _output.TextChanged += (s, e) => _output.ScrollToEnd();
            _botHint = new Border { Padding = new Thickness(20, 16, 20, 16), VerticalAlignment = VerticalAlignment.Top };
            BuildGrid();
            BuildLog();
            var g = new Grid();
            foreach (var x in new FrameworkElement[] { _problems, _output, _resHost, _termHost, _dbHost, _logHost, _botHint })
            {
                if (x.Parent is Panel old) old.Children.Remove(x);
                x.Visibility = Visibility.Collapsed;
                g.Children.Add(x);
            }
            p.Children.Add(g);
            if (_results.Visibility == Visibility.Visible) Dispatcher.BeginInvoke(new Action(() => ShowBottom(_bottom)));
            BottomTabs();
            return p;
        }

        bool HasBottom(string id) => id == "terminal" ? _terms.Count > 0 : id == "db" ? _dbOpen : id == "log" ? _logOpen : id != "results" || _resOpen;

        /// <summary>One of the tabs of the panel; an empty one says how to fill it.</summary>
        void ShowBottom(string what, bool focus = false)
        {
            if (_zen) Zen();
            _bottom = what;
            Visibility on(string id) => _bottom == id && HasBottom(id) ? Visibility.Visible : Visibility.Collapsed;
            _problems.Visibility = on("problems");
            _output.Visibility = on("output");
            _resHost.Visibility = on("results");
            _termHost.Visibility = on("terminal");
            _dbHost.Visibility = on("db");
            _logHost.Visibility = on("log");
            Hint();
            if (_bottom == "log") _logNew = 0;
            foreach (var x in _terms) x.Visibility = x == _term ? Visibility.Visible : Visibility.Collapsed;
            BottomTabs();
            if (_results.Visibility != Visibility.Visible) { _results.Visibility = Visibility.Visible; PlacePanel(); }
            if (what == "problems") { FillProblems(); StartCheck(); }
            if (_bottom == "terminal" && focus) Dispatcher.BeginInvoke(new Action(() => _term?.TakeFocus()), DispatcherPriority.Input);
        }

        void Hint()
        {
            _botHint.Visibility = HasBottom(_bottom) ? Visibility.Collapsed : Visibility.Visible;
            if (HasBottom(_bottom)) return;
            var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var t = Ui.Label(Loc.T("bot.none." + _bottom), "muted");
            t.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(t);
            void button(string key, Action a) { var b = Ui.TextButton(Loc.T(key), a); b.Margin = new Thickness(0, 10, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(b); }
            if (_bottom == "terminal") button("term.new", () => NewTerminal());
            if (_bottom == "results") button("cmd.findFiles", () => Run("findFiles"));
            if (_bottom == "db") button(DbSites.Count > 0 ? "side.db" : "db.add", () => { if (DbSites.Count == 0) EditDb(null); else { S.SidePanel = true; S.SideView = "db"; ShowSide(); } });
            if (_bottom == "log") button("log.choose", () => LogPanel());
            _botHint.Child = p;
        }

        void BottomTabs()
        {
            _botTabs.Children.Clear();
            _botTools.Children.Clear();
            int bad = _docs.Sum(d => d.Problems.Count);
            foreach (var id in BottomIds)
            {
                bool on = _bottom == id;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var t = Ui.Label(Loc.T("bot." + id), on ? "text" : "muted", 12.5);
                if (on) t.FontWeight = FontWeights.SemiBold;
                row.Children.Add(t);
                int n = id == "problems" ? bad : id == "log" ? _logNew : id == "terminal" && _terms.Count > 1 ? _terms.Count : 0;
                if (n > 0)
                {
                    var c = new TextBlock { Text = n > 999 ? "999+" : n.ToString(), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                    row.Children.Add(new Border { Child = c.Fg(id == "terminal" ? "muted" : "accentText"), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Bg(id == "terminal" ? "hover" : "accent"));
                }
                var b = new Button { Content = row, Style = Ui.Find("Flat"), Padding = new Thickness(10, 0, 10, 0), Height = 31, Focusable = false, Tag = id };
                b.Click += (s, e) => BottomClick(id);
                _botTabs.Children.Add(new Border { Child = b, BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = System.Windows.Media.Brushes.Transparent, Margin = new Thickness(0, 0, 2, 0) });
                if (on) ((Border)_botTabs.Children[_botTabs.Children.Count - 1]).SetResourceReference(Border.BorderBrushProperty, "c.accent");
            }
            // what belongs to the open tab
            void chip(string title, string icon, bool on, Action click, Action close)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Ui.Icon(icon, on ? "accent" : "muted", 11));
                var l = Ui.Label(title, on ? "text" : "muted", 12);
                l.MaxWidth = 130;
                l.Margin = new Thickness(6, 0, 4, 0);
                row.Children.Add(l);
                row.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("close"), close, 9.5, 18, 18));
                var b = new Button { Content = row, Style = Ui.Find("Flat"), Padding = new Thickness(8, 0, 4, 0), Height = 25, Focusable = false, ToolTip = title };
                if (on) b.Bg("selected");
                b.Click += (s, e) => { if (e.OriginalSource == b) click(); };
                _botTools.Children.Add(b);
            }
            if (_bottom == "terminal")
            {
                foreach (var t in _terms.ToList()) chip(t.Title, t.Kind == "site" ? Fa.Globe : t.Kind == "ssh" ? Fa.Server : Fa.Terminal, t == _term, () => { _term = t; ShowBottom("terminal", true); }, () => CloseTerminal(t));
                var plus = Ui.IconButton(Fa.Plus, Loc.T("term.new"), () => { }, 12, 28, 26);
                plus.Click += (s, e) => OpenMenu(MenuOf(ShellItems()), plus);
                _botTools.Children.Add(plus);
            }
            else if (_bottom == "db" && _dbOpen) _botTools.Children.Add(Ui.IconButton(Fa.TrashCan, Loc.T("bot.clear"), () => { if (!KeepChanges()) return; _dbOpen = false; _gridData = null; _gridTable = ""; _gridRows.Clear(); _grid.ItemsSource = null; ShowBottom("db"); }, 12, 28, 26));
            else if (_bottom == "log" && _logOpen) _botTools.Children.Add(Ui.IconButton(Fa.Stop, Loc.T("bot.logStop"), () => { StopLog(); ShowBottom("log"); }, 12, 28, 26));
            else if (_bottom == "results" && _resOpen) _botTools.Children.Add(Ui.IconButton(Fa.TrashCan, Loc.T("bot.clear"), () => { _resOpen = false; _ffHits = _resAll = new List<FileHit>(); _resList.ItemsSource = null; ShowBottom("results"); }, 12, 28, 26));
            else if (_bottom == "output") _botTools.Children.Add(Ui.IconButton(Fa.TrashCan, Loc.T("bot.clear"), () => { _out.Clear(); _output.Text = ""; }, 12, 28, 26));
        }

        void BottomClick(string id)
        {
            if (id == "terminal" && _terms.Count == 0) { ShowBottom(id); NewTerminal(); return; }
            if (id == "log" && !_logOpen && S.LogPath.Length > 0) { StartLog(); return; }
            ShowBottom(id, id == "terminal");
        }

        void HideResults()
        {
            _resOpen = false;
            HideBottom();
        }

        void HideBottom()
        {
            if (_results.Visibility != Visibility.Visible) return;
            _results.Visibility = Visibility.Collapsed;
            PlacePanel();
            _view.FocusEditor();
        }

        /// <summary>What a tab of the panel showed has gone: another one takes its place, or the panel goes too.</summary>
        void AfterClose()
        {
            var next = new[] { _bottom, "terminal", "db", "log", "results" }.FirstOrDefault(HasBottom);
            if (next == null) HideBottom(); else ShowBottom(next);
        }

        // ------------------------------------------------------------------ problems

        void FillProblems()
        {
            if (_problems == null) return;
            var rows = new List<ProblemRow>();
            foreach (var d in _docs.OrderBy(d => d != Cur))
            {
                if (d.Problems.Count == 0) continue;
                rows.Add(new ProblemRow { Doc = d });
                rows.AddRange(d.Problems.OrderBy(p => p.Line).ThenBy(p => p.Start).Take(500).Select(p => new ProblemRow { Doc = d, Problem = p }));
            }
            _problems.ItemsSource = rows;
        }

        /// <summary>The list and its number, when the panel is on the screen.</summary>
        void ProblemsChanged()
        {
            if (_botTabs == null || _results.Visibility != Visibility.Visible) return;
            BottomTabs();
            if (_bottom == "problems") FillProblems();
        }

        void OpenProblem(ProblemRow r)
        {
            if (!_docs.Contains(r.Doc)) return;
            Show(r.Doc);
            var p = r.Problem;
            if (p != null)
            {
                Remember_Place();
                Sci.GoToLine(p.Line - 1);
                if (r.Doc.CheckedVersion == r.Doc.Version) Sci.Call(M.GotoPos, new Utf8Map(Sci.Text).ToByte(p.Start));
            }
            _view.FocusEditor();
        }

        /// <summary>A text whose mistakes nobody has looked for yet; only while the list of problems is on the screen.</summary>
        Doc? NextToCheck() => _results.Visibility == Visibility.Visible && _bottom == "problems" && S.CheckErrors
            ? _docs.FirstOrDefault(d => d.Page.Length == 0 && !d.Huge && d.CheckedVersion != d.Version && d.TriedVersion != d.Version && Checks.Can(d.Lang, d.Path) && (d.Loaded || Small(d))) : null;

        static bool Small(Doc d) { try { return d.Path.Length == 0 || new FileInfo(d.Path) is var f && f.Exists && f.Length < 2 << 20; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; } }

        static string ErrorText(Doc d) => d.Problems.Count == 0 ? Loc.T("check.none") : string.Join(", ", new[] { d.Problems.Count(p => !p.Warning) is var e && e > 0 ? Loc.Plural("check.count", e) : "", d.Problems.Count(p => p.Warning) is var w && w > 0 ? Loc.Plural("check.warnings", w) : "" }.Where(x => x.Length > 0));

        // ------------------------------------------------------------------ output

        readonly System.Text.StringBuilder _out = new System.Text.StringBuilder();

        /// <summary>What the program did and said, with the time.</summary>
        internal void Out(string text)
        {
            if (text.Length == 0) return;
            var line = DateTime.Now.ToString("HH:mm:ss") + "  " + text.TrimEnd() + "\r\n";
            _out.Append(line);
            if (_out.Length > 400000) { _out.Remove(0, 200000); if (_output != null) _output.Text = _out.ToString(); return; }
            _output?.AppendText(line);
        }
    }
}
