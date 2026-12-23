using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The commits of all the branches with their picture, what one of them changed, and what can be done with it.</summary>
    sealed class GitLogWindow : ToolWindow
    {
        readonly MainWindow _w;
        readonly string _repo;
        public readonly ListBox List = new ListBox { BorderThickness = new Thickness(0) }, FileList = new ListBox { BorderThickness = new Thickness(0) };
        readonly StackPanel _head = new StackPanel { Margin = new Thickness(16, 12, 16, 10) };
        readonly TextBlock _count = Ui.Label("", "muted", 12);
        readonly TextBox _find;
        public List<LogCommit> All = new List<LogCommit>();
        public List<GitFile> Changed = new List<GitFile>();
        int _max = 1000, _run;

        public GitLogWindow(MainWindow w, string repo) : base(w, Loc.T("cmd.gitLog").TrimEnd('…'), 1180, 720)
        {
            _w = w;
            _repo = repo;
            Tools.Children.Add(Search(out _find, Loc.T("log.find"), 260));
            _find.TextChanged += (s, e) => Filter();
            Tools.Children.Add(Ui.IconButton(Fa.Rotate, Loc.T("tree.refresh"), () => { var _ = Load(); }, 12).InChrome());
            _count.Margin = new Thickness(8, 0, 0, 0);
            Tools.Children.Add(_count);
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.1, GridUnitType.Star), MinWidth = 260 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            g.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 220 });
            List.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(CommitLine)) };
            // the lines of the picture must touch
            var st = new Style(typeof(ListBoxItem));
            st.Setters.Add(new Setter(FocusVisualStyleProperty, null));
            st.Setters.Add(new Setter(TemplateProperty, System.Windows.Markup.XamlReader.Parse(@"<ControlTemplate TargetType='ListBoxItem' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                <Border x:Name='b' Background='Transparent' Padding='6,0,6,0'><ContentPresenter/></Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource c.hover}'/></Trigger>
                  <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource c.selected}'/></Trigger>
                </ControlTemplate.Triggers></ControlTemplate>")));
            List.ItemContainerStyle = st;
            VirtualizingPanel.SetScrollUnit(List, ScrollUnit.Item);
            List.SelectionChanged += (s, e) => { var _ = Pick(List.SelectedItem as LogCommit); };
            List.PreviewMouseRightButtonUp += (s, e) => { if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem i && i.DataContext is LogCommit c) { List.SelectedItem = c; e.Handled = true; Menu(c, PlacementMode.MousePoint, i); } };
            g.Children.Add(List.At(0, 0));
            g.Children.Add(new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, Focusable = false }.Bg("border").At(0, 1));
            var right = new DockPanel().Bg("panel");
            right.Children.Add(_head.DockTo(Dock.Top));
            FileList.PreviewMouseLeftButtonUp += (s, e) => { if (MainWindow.Up<ListBoxItem>(e.OriginalSource as DependencyObject)?.Tag is GitFile f && List.SelectedItem is LogCommit c) { var _ = Show(c, f); } };
            right.Children.Add(FileList);
            g.Children.Add(right.At(0, 2));
            Root.Children.Add(g);
            Loaded += (s, e) => { var _ = Load(); };
        }

        static string When(DateTime t) => t.ToLocalTime().ToString("g", Loc.Culture);

        public async Task Load()
        {
            var a = await Git.Run(_repo, "", "log", "--branches", "--remotes", "--tags", "HEAD", "--date-order", "-n", _max.ToString(), "--format=" + LogCommit.Format);
            if (a.Code != 0) { _count.Text = a.Err.Contains("does not have any commits") || a.Err.Contains("unknown revision") ? Loc.T("log.empty") : a.Text; All = new List<LogCommit>(); List.ItemsSource = null; return; }
            var id = (List.SelectedItem as LogCommit)?.Id;
            All = await Task.Run(() => LogCommit.Parse(a.Out));
            Filter();
            List.SelectedItem = All.FirstOrDefault(c => c.Id == id) ?? All.FirstOrDefault(c => c.Head) ?? All.FirstOrDefault();
            if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
        }

        void Filter()
        {
            var l = _find.Text.Trim().Length == 0 ? All : All.Where(c => c.Fits(_find.Text)).ToList();
            // without its neighbours the picture means nothing
            CommitLine.Picture = l.Count == All.Count;
            List.ItemsSource = l;
            _count.Text = l.Count == All.Count ? Loc.Plural("log.count", l.Count) + (All.Count >= _max ? "+" : "") : l.Count + " / " + All.Count;
        }

        async Task Pick(LogCommit? c)
        {
            int run = ++_run;
            _head.Children.Clear();
            FileList.Items.Clear();
            Changed = new List<GitFile>();
            if (c == null) return;
            // a text field, so that a part can be copied
            var t = new TextBox { Style = null, Text = c.Subject + (c.Body.Length > 0 ? "\n\n" + c.Body : ""), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), FontSize = 13.5, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            t.SetResourceReference(ForegroundProperty, "c.text");
            _head.Children.Add(t);
            var by = Ui.Label(c.Author + "  ·  " + When(c.Time) + "  ·  " + c.Short, "muted", 12);
            by.Margin = new Thickness(0, 8, 0, 10);
            _head.Children.Add(by);
            var row = new WrapPanel();
            void button(string key, Action a, bool main = false) { var b = Ui.TextButton(Loc.T(key), a, main); b.Height = 28; b.Margin = new Thickness(0, 0, 8, 6); row.Children.Add(b); }
            button(c.Head ? "log.undo" : "log.revert", () => { var _ = c.Head ? Do(() => _w.UndoCommit()) : Do(() => _w.Revert(c)); });
            var more = Ui.TextButton(Loc.T("menu.more") + "…", () => { });
            more.Height = 28;
            more.Click += (s, e) => Menu(c, PlacementMode.Bottom, more);
            row.Children.Add(more);
            _head.Children.Add(row);
            var a1 = c.Parents.Length > 1 ? await Git.Run(_repo, "", "diff-tree", "-r", "-z", "--name-status", "-M", c.Parents[0], c.Id) : await Git.Run(_repo, "", "diff-tree", "-r", "-z", "--name-status", "-M", "--root", "--no-commit-id", c.Id);
            if (run != _run) return;
            Changed = LogCommit.Files(a1.Out);
            foreach (var f in Changed.Take(3000))
            {
                var p = new DockPanel();
                var st = Ui.Label(f.State.ToString(), f.State == 'D' ? "error" : f.State == 'A' ? "saved" : "changed", 12);
                st.FontWeight = FontWeights.Bold;
                st.Width = 18;
                p.Children.Add(st.DockTo(Dock.Left));
                var n = Ui.Label(Path.GetFileName(f.Path));
                n.Margin = new Thickness(0, 0, 8, 0);
                p.Children.Add(n.DockTo(Dock.Left));
                p.Children.Add(Ui.Label(Path.GetDirectoryName(f.Path) ?? "", "muted", 11.5));
                FileList.Items.Add(new ListBoxItem { Content = p, Tag = f, ToolTip = f.From.Length > 0 ? f.From + " → " + f.Path : f.Path, Cursor = Cursors.Hand });
            }
        }

        /// <summary>One file before and after the commit.</summary>
        public async Task Show(LogCommit c, GitFile f)
        {
            async Task<string> text(string id, string path) { var a = await Git.Run(_repo, "", "show", id + ":" + path); return a.Code == 0 ? TextFile.FromBytes(a.Raw).Text : ""; }
            var lang = Languages.Detect(f.Path);
            var old = f.State == 'A' || c.Parents.Length == 0 ? "" : await text(c.Parents[0], f.From.Length > 0 ? f.From : f.Path);
            var now = f.State == 'D' ? "" : await text(c.Id, f.Path);
            _w.ShowCompare(new CompareSide((c.Parents.Length > 0 ? c.Parents[0].Substring(0, 8) : "—") + "  " + f.Path, old, lang), new CompareSide(c.Short + "  " + c.Subject, now, lang));
        }

        async Task Do(Func<Task<bool>> a) { if (await a()) await Load(); }

        void Menu(LogCommit c, PlacementMode mode, UIElement at)
        {
            var m = new ContextMenu();
            foreach (var x in Items(c)) m.Items.Add(x);
            m.Placement = mode;
            m.PlacementTarget = at;
            m.IsOpen = true;
        }

        public List<object> Items(LogCommit c)
        {
            var l = new List<object>();
            foreach (var b in c.Refs.Where(r => !r.StartsWith("tag: ") && r != _w.BranchNow && !_w.IsRemote(r)).Take(6)) l.Add(MainWindow.Item(Loc.T("log.switch", b), Fa.CodeBranch, () => { var _ = Do(() => _w.GitDo("git.switched", "switch", b)); }));
            l.Add(MainWindow.Item(Loc.T("log.branch"), Fa.Plus, () => { var n = InputWindow.Ask(this, Loc.T("git.newBranch"), ""); if (n != null && n[0] != '-') { var _ = Do(() => _w.GitDo("git.switched", "switch", "-c", n, c.Id)); } }));
            l.Add(MainWindow.Item(Loc.T("log.tag"), Fa.Bookmark, () => { var n = InputWindow.Ask(this, Loc.T("log.tag"), ""); if (n != null && n[0] != '-') { var _ = Do(() => _w.GitDo("log.tagged", "tag", n, c.Id)); } }));
            l.Add(new Separator());
            if (c.Head) l.Add(MainWindow.Item(Loc.T("log.undo"), Fa.RotateLeft, () => { var _ = Do(() => _w.UndoCommit()); }));
            l.Add(MainWindow.Item(Loc.T("log.revert"), Fa.RotateLeft, () => { var _ = Do(() => _w.Revert(c)); }));
            if (!c.Head) l.Add(MainWindow.Item(Loc.T("log.pick"), Fa.Download, () => { var _ = Do(() => _w.Pick(c)); }));
            l.Add(new Separator());
            l.Add(MainWindow.Item(Loc.T("log.copyId"), Fa.Copy, () => _w.CopyText(c.Id)));
            l.Add(MainWindow.Item(Loc.T("log.copyText"), Fa.Copy, () => _w.CopyText(c.Subject + (c.Body.Length > 0 ? "\r\n\r\n" + c.Body : ""))));
            return l;
        }
    }

    /// <summary>One commit: the lines of the branches, their names, what was done, who and when.</summary>
    sealed class CommitLine : FrameworkElement
    {
        public static bool Picture = true;
        const double Row = 28, Step = 14;
        static readonly int[] Colors = { 0x4C9AFF, 0xF2A33A, 0x3FB97F, 0xE5677B, 0xA98BF5, 0x35BFC9, 0xD98BD0, 0x9AAB3F };

        public CommitLine() { Height = Row; ClipToBounds = true; DataContextChanged += (s, e) => InvalidateVisual(); SnapsToDevicePixels = true; }

        protected override Size MeasureOverride(Size s) => new Size(double.IsInfinity(s.Width) ? 400 : 0, Row);

        FormattedText Text(string s, double size, string color, double max, bool bold = false)
        {
            var f = new FormattedText(s, Loc.Culture, FlowDirection.LeftToRight, new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, (Brush)FindResource("c." + color), null, TextFormattingMode.Display, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Math.Max(1, max), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            return f;
        }

        protected override void OnRender(DrawingContext g)
        {
            if (!(DataContext is LogCommit c)) return;
            g.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, Row));
            double x = 6;
            if (Picture)
            {
                Pen pen(int color) { var p = new Pen(Ui.Brush(Colors[color % Colors.Length]), 2); p.Freeze(); return p; }
                double at(int lane) => 9 + Math.Min(lane, 14) * Step;
                // the half above comes from the row before: the same lines, moved up by a row
                var list = ItemsControl.ItemsControlFromItemContainer(Container());
                var all = list?.ItemsSource as List<LogCommit>;
                int me = all == null || list == null ? -1 : list.ItemContainerGenerator.IndexFromContainer(Container());
                void draw(LogCommit k, double top)
                {
                    foreach (var l in k.Lines)
                    {
                        var p = new StreamGeometry();
                        using (var o = p.Open())
                        {
                            o.BeginFigure(new Point(at(l.from), top + Row / 2), false, false);
                            if (l.from == l.to) o.LineTo(new Point(at(l.to), top + Row * 1.5), true, false);
                            else o.BezierTo(new Point(at(l.from), top + Row * 1.1), new Point(at(l.to), top + Row * 0.9), new Point(at(l.to), top + Row * 1.5), true, false);
                        }
                        p.Freeze();
                        g.DrawGeometry(null, pen(l.color), p);
                    }
                }
                if (me > 0) draw(all![me - 1], -Row);
                draw(c, 0);
                var fill = Ui.Brush(Colors[c.Color % Colors.Length]);
                g.DrawEllipse(c.Head ? (Brush)FindResource("c.window") : fill, new Pen(fill, 2), new Point(at(c.Lane), Row / 2), c.Head ? 5 : 4, c.Head ? 5 : 4);
                int wide = Math.Max(c.Width, me > 0 ? all![me - 1].Width : 0);
                x = at(Math.Max(0, wide - 1)) + 14;
            }
            double right = ActualWidth;
            var when = Text(c.Time.ToLocalTime().ToString("g", Loc.Culture), 11.5, "muted", 140);
            bool roomy = ActualWidth > 520;
            if (roomy) { g.DrawText(when, new Point(right - when.Width - 4, (Row - when.Height) / 2)); right -= 134; var who = Text(c.Author, 11.5, "muted", 110); g.DrawText(who, new Point(right - 116, (Row - who.Height) / 2)); right -= 126; }
            foreach (var r in c.Refs.Take(4))
            {
                bool tag = r.StartsWith("tag: ");
                var f = Text(tag ? r.Substring(5) : r, 11, tag ? "muted" : "accent", 170, !tag);
                if (x + f.Width + 60 > right) break;
                var box = new Rect(x, 5, f.Width + 12, Row - 10);
                g.DrawRoundedRectangle((Brush)FindResource("c.panel"), new Pen((Brush)FindResource("c." + (tag ? "border" : "accent")), 1), box, 4, 4);
                g.DrawText(f, new Point(x + 6, (Row - f.Height) / 2));
                x += box.Width + 6;
            }
            var sub = Text(c.Subject, 12.5, "text", right - x - 6);
            g.DrawText(sub, new Point(x, (Row - sub.Height) / 2));
        }

        ListBoxItem Container() { DependencyObject d = this; while (d != null && !(d is ListBoxItem)) d = VisualTreeHelper.GetParent(d); return (ListBoxItem)d!; }
    }
}
