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
    /// <summary>A page of the program in a tab.</summary>
    abstract class PageView : Border
    {
        /// <summary>Something that the page shows has changed.</summary>
        public abstract void Refresh();
        public virtual void TakeFocus() { }
    }

    // Tabs with pages of the program: welcome, settings.
    sealed partial class MainWindow
    {
        /// <summary>One for each half of the window. A Scintilla window is always in front, so it is hidden while a page is there.</summary>
        readonly Border[] _pageHost = { new Border(), new Border() };

        Doc ShowPage(string page)
        {
            var d = _docs.FirstOrDefault(x => x.Page == page);
            if (d == null)
            {
                var empty = _docs.Count == 1 && _docs[0].Path.Length == 0 && !_docs[0].IsDirty && _docs[0].Page.Length == 0 && _started ? _docs[0] : null;
                d = new Doc { Page = page, Title = Loc.T("page." + page), ReadOnly = true };
                AddTab(d, Cur != null && _started ? Math.Max(_docs.IndexOf(Cur) + 1, _docs.Count(x => x.Pinned)) : _docs.Count);
                Materialise(d, "");
                Show(d);
                if (empty != null) Remove(empty, false);
            }
            else Show(d);
            Dispatcher.BeginInvoke(new Action(() => (d.PageView as PageView)?.TakeFocus()), System.Windows.Threading.DispatcherPriority.Input);
            return d;
        }

        internal WelcomePage ShowWelcome(string guide = "")
        {
            var p = (WelcomePage)ShowPage("welcome").PageView!;
            p.Go(guide);
            return p;
        }

        /// <summary>The settings; with a name of one, at its place.</summary>
        internal SettingsPage ShowSettings(string find = "")
        {
            var p = (SettingsPage)ShowPage("settings").PageView!;
            if (find.Length > 0) p.GoTo(find);
            return p;
        }

        void ShowPages()
        {
            if (!_ready) return;
            foreach (var v in new[] { _ed1, _ed2 })
            {
                var host = _pageHost[v == _ed1 ? 0 : 1];
                var d = v.Doc;
                if (d != null && d.Page.Length > 0 && (v == _ed1 || _split))
                {
                    d.PageView ??= d.Page == "settings" ? new SettingsPage(this) : (FrameworkElement)new WelcomePage(this);
                    if (host.Child != d.PageView)
                    {
                        if (d.PageView.Parent is Border b) b.Child = null;
                        host.Child = d.PageView;
                        (d.PageView as PageView)?.Refresh();
                    }
                    host.Bg("editor").Visibility = Visibility.Visible;
                    v.Visibility = Visibility.Hidden;
                    if (v == _view) _sticky.Visibility = Visibility.Collapsed;
                }
                else if (host.Visibility == Visibility.Visible)
                {
                    host.Visibility = Visibility.Collapsed;
                    host.Child = null;
                    bool picture = _pic.Visibility == Visibility.Visible && Grid.GetColumn(_pic) == (v == _ed1 ? 0 : 2);
                    if (!picture) v.Visibility = v == _ed1 || _split ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }

        /// <summary>Settings, databases or files changed: the open pages show it.</summary>
        void RefreshPages()
        {
            foreach (var h in _pageHost) (h.Child as PageView)?.Refresh();
        }

        /// <summary>Another language: the pages are made anew.</summary>
        void RebuildPages()
        {
            foreach (var d in _docs.Where(x => x.Page.Length > 0)) { d.PageView = null; d.Title = Loc.T("page." + d.Page); UpdateTab(d); }
            foreach (var h in _pageHost) h.Child = null;
            ShowPages();
        }

        // what the pages need of the window
        internal string PageDb => DbTitle();

        bool _phpAsked;

        /// <summary>What the program knows about a step of the walkthroughs; "" = it is not so.</summary>
        internal string GuideFact(string step)
        {
            switch (step)
            {
                case "dbAdd": return DbSites.Count == 0 ? "" : DbTitle() is var t && t.Length > 0 ? t : DbSites[0].Title;
                case "folder": return S.Folder.Length > 0 && Directory.Exists(S.Folder) ? S.Folder : "";
                case "serverAdd": return string.Join(", ", Sites.Take(3).Select(x => x.Title));
                case "phpExe":
                    if (_tools.TryGetValue("php", out var exe)) return exe;
                    if (!_phpAsked) { _phpAsked = true; var _ = LookForPhp(); }
                    return "";
            }
            return "";
        }

        async Task LookForPhp()
        {
            var exe = await Task.Run(() => Checks.Find("php", S.PhpPath));
            if (!_tools.ContainsKey("php")) _tools["php"] = exe;
            RefreshPages();
        }

        /// <summary>A step was really done, from wherever it was started.</summary>
        internal void StepDone(string step) { if (Guide.Used(S, s => s.Id == step)) RefreshPages(); }
        internal void OpenRecentFile(string p) { if (File.Exists(p)) Open(p); else { S.Recent.Remove(p); Info(Loc.T("open.gone", p)); RefreshPages(); } }
        internal void OpenRecentFolder(string p)
        {
            if (!Directory.Exists(p)) { S.RecentFolders.Remove(p); Info(Loc.T("open.gone", p)); RefreshPages(); return; }
            if (S.Projects.Any(x => Same(x, p))) SwitchProject(p); else SetFolder(p);
        }
        internal string KeysFor(string command) => _cmd[command].Keys;
    }

    /// <summary>The first page: begin, recent folders and files, walkthroughs, what is new.</summary>
    sealed class WelcomePage : PageView
    {
        readonly MainWindow _w;
        static Settings S => App.Settings;
        readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        string _at = "", _php = "?";
        /// <summary>The walkthrough that is open, "news", or "" for the first page.</summary>
        public string At => _at;
        public TextBlock? Line;

        public WelcomePage(MainWindow w)
        {
            _w = w;
            Child = _scroll;
            this.Bg("editor");
        }

        public void Go(string at) { _at = at; Refresh(); _scroll.ScrollToTop(); }

        static TextBlock Text(string s, string color = "text", double size = 13.5) { var t = Ui.Label(s, color, size); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }

        static Button Row(UIElement content, Action click)
        {
            var b = new Button { Content = content, Style = Ui.Find("Flat"), Padding = new Thickness(8, 0, 8, 0), Height = 32, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(-8, 0, -8, 0), Cursor = Cursors.Hand, Focusable = false };
            b.Click += (s, e) => click();
            return b;
        }

        static TextBlock Section(string key, double top = 0)
        {
            var t = Ui.Label(Loc.T(key), "text", 17);
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, top, 0, 8);
            return t;
        }

        public override void Refresh()
        {
            var p = new StackPanel { MaxWidth = 1000, Margin = new Thickness(36, 34, 36, 24) };
            if (_at == "news") ShowNews(p);
            else if (Guide.All.FirstOrDefault(g => g.Id == _at) is Guide open) Steps(p, open);
            else First(p);
            _scroll.Content = p;
        }

        void First(StackPanel p)
        {
            // the name, the version, PHP, the database
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
            top.Children.Add(new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 18, 0), Child = Ui.Icon(Fa.PenNib, "accentText", 28) }.Bg("accent").DockTo(Dock.Left));
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Ui.Label(AppInfo.Name, "text", 32);
            name.FontWeight = FontWeights.Bold;
            names.Children.Add(name);
            Line = Ui.Label("", "muted", 13.5);
            names.Children.Add(Line);
            top.Children.Add(names);
            p.Children.Add(top);
            Versions();

            // what is new
            var card = new DockPanel();
            card.Children.Add(Picture().DockTo(Dock.Right));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            var h = Text(Loc.T("wel.news", AppInfo.Version), "text", 18);
            h.FontWeight = FontWeights.SemiBold;
            text.Children.Add(h);
            var about = Text(News.Short, "muted");
            about.Margin = new Thickness(0, 6, 0, 14);
            text.Children.Add(about);
            var go = Ui.TextButton(Loc.T("wel.newsOpen"), () => Go("news"), true);
            go.Margin = new Thickness(0);
            go.HorizontalAlignment = HorizontalAlignment.Left;
            text.Children.Add(go);
            card.Children.Add(text);
            p.Children.Add(new Border { Child = card, CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 18, 22, 18), Margin = new Thickness(0, 0, 0, 28) }.Bg("panel").Line(new Thickness(1)));

            var two = new UniformGrid { Columns = 2 };
            var left = new StackPanel { Margin = new Thickness(0, 0, 26, 0) };
            var right = new StackPanel { Margin = new Thickness(26, 0, 0, 0) };
            two.Children.Add(left);
            two.Children.Add(right);
            two.SizeChanged += (s, e) =>
            {
                // a narrow window (or half of it): one under the other
                bool one = two.ActualWidth < 620;
                if (one == (two.Columns == 1)) return;
                two.Columns = one ? 1 : 2;
                left.Margin = new Thickness(0, 0, one ? 0 : 26, one ? 24 : 0);
                right.Margin = new Thickness(one ? 0 : 26, 0, 0, 0);
            };
            p.Children.Add(two);

            left.Children.Add(Section("wel.start"));
            void act(string key, string icon, string command, bool keys = true)
            {
                var d = new DockPanel();
                var i = Ui.Icon(icon, "accent", 14);
                i.Width = 26;
                d.Children.Add(i.DockTo(Dock.Left));
                if (keys && _w.KeysFor(command).Length > 0) d.Children.Add(Ui.KeyCap(_w.KeysFor(command)).DockTo(Dock.Right));
                var t = Ui.Label(Loc.T(key), "text", 13.5);
                t.Margin = new Thickness(6, 0, 0, 0);
                d.Children.Add(t);
                left.Children.Add(Row(d, () => _w.Run(command)));
            }
            act("wel.new", Fa.FileCirclePlus, "new");
            act("wel.open", Fa.FolderOpen, "open");
            act("wel.folder", Fa.FolderTree, "openFolder");
            act("wel.clone", Fa.Download, "clone");
            act("wel.server", Fa.Server, "serverAdd");
            act("wel.db", Fa.Database, "dbAdd");

            left.Children.Add(Section("wel.recent", 22));
            void recent(string path, bool dir)
            {
                var d = new DockPanel();
                var i = new TextBlock { FontSize = 13, Width = 26, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Ui.SetFileIcon(i, dir ? "dir" : Ui.IconKey(path));
                d.Children.Add(i.DockTo(Dock.Left));
                var full = path.TrimEnd('\\');
                var n = Ui.Label(Path.GetFileName(full) is var f && f.Length > 0 ? f : path, "text", 13.5);
                n.Margin = new Thickness(6, 0, 14, 0);
                d.Children.Add(n.DockTo(Dock.Left));
                var where = Ui.Label(dir ? path : Path.GetDirectoryName(path) ?? "", "muted", 12.5);
                where.HorizontalAlignment = HorizontalAlignment.Right;
                d.Children.Add(where);
                var b = Row(d, () => { if (dir) _w.OpenRecentFolder(path); else _w.OpenRecentFile(path); });
                b.ToolTip = path;
                left.Children.Add(b);
            }
            var folders = S.RecentFolders.Concat(S.Projects).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
            foreach (var f in folders) recent(f, true);
            foreach (var f in S.Recent.Take(7)) recent(f, false);
            if (folders.Count + S.Recent.Count == 0) left.Children.Add(Text(Loc.T("wel.noRecent"), "muted"));

            right.Children.Add(Section("wel.guides"));
            foreach (var g in Guide.All) right.Children.Add(Card(g));

            var tick = new CheckBox { Content = Loc.T("wel.atStart"), IsChecked = S.Welcome, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0), Focusable = false };
            tick.Click += (s, e) => S.Welcome = tick.IsChecked == true;
            p.Children.Add(tick);
        }

        /// <summary>The version of PHP is asked from php.exe once, in the background.</summary>
        async void Versions()
        {
            void show() { if (Line != null) Line.Text = string.Join("  ·  ", new[] { AppInfo.Version, _php.Length > 0 ? (_php == "?" ? "PHP …" : _php) : Loc.T("check.noPhp"), _w.PageDb.Length > 0 ? Loc.T("wel.dbNow", _w.PageDb) : Loc.T("wel.noDb") }); }
            show();
            if (_php != "?") return;
            var chosen = S.PhpPath;
            var v = await Task.Run(() => { var e = Checks.Find("php", chosen); return e.Length > 0 ? Checks.VersionOf(e) : ""; });
            _php = v.Length == 0 || v.StartsWith("PHP") ? v : "PHP " + v;
            show();
        }

        /// <summary>A small drawing of the window: the title with its field, the panels, the text.</summary>
        static FrameworkElement Picture()
        {
            var c = new Canvas { Width = 270, Height = 150, ClipToBounds = true };
            void box(double x, double y, double w, double h, string color, double r = 0, double opacity = 1)
            {
                var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(r), Opacity = opacity }.Bg(color);
                Canvas.SetLeft(b, x);
                Canvas.SetTop(b, y);
                c.Children.Add(b);
            }
            box(0, 0, 270, 150, "editor");
            box(0, 0, 270, 17, "chrome");
            box(5, 4, 9, 9, "accent", 3);
            for (int i = 0; i < 4; i++) box(20 + i * 14, 7, 10, 3, "muted", 1.5, 0.6);
            box(88, 4, 96, 9, "field", 4);
            box(118, 7, 36, 3, "muted", 1.5, 0.6);
            box(0, 17, 14, 125, "chrome");
            for (int i = 0; i < 5; i++) box(4, 22 + i * 12, 6, 6, i == 0 ? "accent" : "muted", 2, i == 0 ? 1 : 0.5);
            box(14, 17, 54, 125, "panel");
            for (int i = 0; i < 9; i++) box(20 + (i > 3 ? 6 : 0), 24 + i * 12, new[] { 30, 26, 34, 28, 24, 32, 22, 30, 26 }[i], 3, "muted", 1.5, 0.55);
            box(68, 17, 202, 12, "chrome");
            box(68, 17, 46, 12, "editor");
            box(68, 17, 46, 2, "accent");
            var colors = new[] { "comment", "keyword", "variable", "string", "function", "variable", "keyword" };
            for (int i = 0; i < 7; i++) { box(78 + (i % 3) * 8, 37 + i * 9, 26 + i * 7 % 30, 3, colors[i], 1.5); box(112 + (i % 3) * 8 + i * 7 % 30, 37 + i * 9, 34, 3, "muted", 1.5, 0.5); }
            box(68, 104, 202, 1, "border");
            box(74, 109, 30, 3, "accent", 1.5);
            for (int i = 0; i < 3; i++) box(112 + i * 32, 109, 24, 3, "muted", 1.5, 0.5);
            for (int i = 0; i < 3; i++) { box(76, 119 + i * 8, 4, 4, i == 0 ? "error" : "changed", 2); box(86, 120 + i * 8, 110 - i * 22, 3, "muted", 1.5, 0.6); }
            box(0, 142, 270, 8, "accent");
            return new Border { Child = c, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center }.Line(new Thickness(1));
        }

        static FrameworkElement Progress(int n, int of)
        {
            var g = new Grid { Height = 4 };
            for (int i = 0; i < 2; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? n : of - n, GridUnitType.Star) });
            g.Children.Add(Span(new Border { CornerRadius = new CornerRadius(2) }.Bg("border")));
            g.Children.Add(new Border { CornerRadius = new CornerRadius(2) }.Bg("accent"));
            return g;
        }

        static UIElement Span(UIElement e) { Grid.SetColumnSpan(e, 2); return e; }

        static readonly Dictionary<string, string> Icons = new Dictionary<string, string> { ["first"] = Fa.Rocket, ["php"] = Fa.Bug, ["mysql"] = Fa.Database, ["server"] = Fa.CloudArrowUp };

        Button Card(Guide g)
        {
            var p = new StackPanel();
            var row = new DockPanel();
            var i = Ui.Icon(Icons[g.Id], "accent", 17);
            i.Width = 34;
            i.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(i.DockTo(Dock.Left));
            int n = g.Count(S, Fact);
            if (n > 0) { var c = Ui.Label(n + " / " + g.Steps.Count, "muted", 12); c.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(c.DockTo(Dock.Right)); }
            var t = new StackPanel();
            var title = Text(Loc.T(g.TitleKey), "text", 13.5);
            title.FontWeight = FontWeights.SemiBold;
            t.Children.Add(title);
            var about = Text(Loc.T(g.TextKey), "muted", 12.5);
            about.Margin = new Thickness(0, 2, 0, 0);
            t.Children.Add(about);
            row.Children.Add(t);
            p.Children.Add(row);
            var bar = Progress(n, g.Steps.Count);
            bar.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(bar);
            var b = new Button { Content = p, Style = Ui.Find("Card"), Margin = new Thickness(0, 0, 0, 10), Cursor = Cursors.Hand, Focusable = false };
            b.Click += (s, e) => Go(g.Id);
            return b;
        }

        void Back(StackPanel p)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(Fa.ArrowLeft, "accent", 12));
            var l = Ui.Label(Loc.T("wel.back"), "accent", 13);
            l.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(l);
            var b = Row(row, () => Go(""));
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(-8, 0, 0, 14);
            p.Children.Add(b);
        }

        static TextBlock Big(string text, double size = 26, double top = 0)
        {
            var t = Text(text, "text", size);
            t.FontWeight = FontWeights.Bold;
            t.Margin = new Thickness(0, top, 0, 0);
            return t;
        }

        bool Fact(string step) => _w.GuideFact(step).Length > 0;

        void Steps(StackPanel p, Guide g)
        {
            Back(p);
            p.Children.Add(Big(Loc.T(g.TitleKey)));
            var about = Text(Loc.T(g.TextKey), "muted", 14);
            about.Margin = new Thickness(0, 6, 0, 14);
            p.Children.Add(about);
            var bar = Progress(g.Count(S, Fact), g.Steps.Count);
            bar.Margin = new Thickness(0, 0, 0, 18);
            p.Children.Add(bar);
            foreach (var s in g.Steps)
            {
                bool done = g.Done(S, s, Fact), fact = Guide.Facts.Contains(s.Id);
                var row = new DockPanel();
                var tick = new CheckBox { IsChecked = done, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0), Focusable = false, ToolTip = Loc.T("wel.done") };
                tick.Click += (o, e) => { g.Mark(S, s, tick.IsChecked == true); Refresh(); };
                if (fact) { tick.IsHitTestVisible = false; row.Background = System.Windows.Media.Brushes.Transparent; row.ToolTip = Loc.T("wel.itself"); }
                row.Children.Add(tick.DockTo(Dock.Left));
                var t = new StackPanel();
                var title = Text(Loc.T(s.TitleKey), "text", 14);
                title.FontWeight = FontWeights.SemiBold;
                t.Children.Add(title);
                var text = Text(Loc.T(s.TextKey), "muted", 13);
                text.LineHeight = 19;
                text.Margin = new Thickness(0, 3, 0, 0);
                t.Children.Add(text);
                if (fact && done) { var now = Text(Loc.T("wel.now", _w.GuideFact(s.Id)), "accent", 13); now.Margin = new Thickness(0, 5, 0, 0); t.Children.Add(now); }
                if (s.Command.Length > 0)
                {
                    var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
                    var b = Ui.TextButton(_w.CommandTitle(s.Command), () => { if (!fact && !Guide.Results.Contains(s.Id)) { g.Mark(S, s, true); Refresh(); } _w.Run(s.Command); }, !done);
                    b.Margin = new Thickness(0, 0, 10, 0);
                    line.Children.Add(b);
                    if (_w.KeysFor(s.Command).Length > 0) line.Children.Add(Ui.KeyCap(_w.KeysFor(s.Command)));
                    t.Children.Add(line);
                }
                row.Children.Add(t);
                p.Children.Add(new Border { Child = row, CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 13, 16, 14), Margin = new Thickness(0, 0, 0, 10) }.Bg("panel").Line(new Thickness(1)));
            }
        }

        static readonly Dictionary<string, string> NewsIcons = new Dictionary<string, string>
        {
            ["follow"] = Fa.FolderTree, ["switchFolder"] = Fa.RightLeft, ["twins"] = Fa.CodeCompare, ["gitFile"] = Fa.CodeBranch, ["hubSign"] = Fa.User, ["clone"] = Fa.Download, ["publish"] = Fa.CloudArrowUp, ["newPull"] = Fa.CodeMerge, ["issues"] = Fa.CircleExclamation, ["release"] = Fa.Rocket,
            ["lens"] = Fa.Hashtag, ["tags"] = Fa.Code, ["breaks"] = Fa.Bug, ["aiEdit"] = Fa.WandMagicSparkles, ["gitHub"] = Fa.CodeBranch,
            ["web"] = Fa.Code, ["gitLog"] = Fa.ClockRotateLeft, ["refactor"] = Fa.WandMagicSparkles, ["phpVersion"] = Fa.ListCheck, ["folders"] = Fa.FolderTree, ["small"] = Fa.ListOl,
            ["scratch"] = Fa.Code, ["dead"] = Fa.TrashCan, ["strings"] = Fa.Language, ["review"] = Fa.Check,
            ["cursors"] = Fa.Pen, ["piece"] = Fa.CodeBranch, ["own"] = Fa.PuzzlePiece,
            ["hover"] = Fa.CircleInfo, ["peek"] = Fa.Eye, ["changes"] = Fa.CodeBranch,
            ["search"] = Fa.MagnifyingGlass, ["layout"] = Fa.TableColumns, ["zen"] = Fa.Expand, ["tabs"] = Fa.Thumbtack, ["editors"] = Fa.ListUl,
            ["panel"] = Fa.CircleExclamation, ["status"] = Fa.Keyboard, ["settings"] = Fa.Sliders, ["guides"] = Fa.GraduationCap,
        };

        void ShowNews(StackPanel p)
        {
            Back(p);
            p.Children.Add(Big(Loc.T("wel.news", AppInfo.Version)));
            foreach (var v in News.All)
            {
                if (v != News.All[0]) p.Children.Add(Big(Loc.T("wel.version", v.Version), 20, 34));
                foreach (var f in News.FixesOf(v.Version)) p.Children.Add(NewsRow(Fa.Wrench, Loc.T("wel.fixed", f), Loc.T("fix." + f), ""));
                foreach (var t in v.Things) p.Children.Add(NewsRow(NewsIcons.TryGetValue(t.Id, out var icon) ? icon : Fa.Check, Loc.T(t.TitleKey), Loc.T(t.TextKey), t.Command));
            }
        }

        DockPanel NewsRow(string icon, string title, string text, string command)
        {
            var row = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
            var i = Ui.Icon(icon, "accent", 17);
            i.Width = 40;
            i.VerticalAlignment = VerticalAlignment.Top;
            i.Margin = new Thickness(0, 3, 0, 0);
            row.Children.Add(i.DockTo(Dock.Left));
            if (command.Length > 0) { var b = Ui.TextButton(Loc.T("wel.try"), () => _w.Run(command)); b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(20, 0, 0, 0); row.Children.Add(b.DockTo(Dock.Right)); }
            var t = new StackPanel();
            var h = Text(title, "text", 14);
            h.FontWeight = FontWeights.SemiBold;
            t.Children.Add(h);
            var x = Text(text, "muted", 13);
            x.Margin = new Thickness(0, 3, 0, 0);
            t.Children.Add(x);
            row.Children.Add(t);
            return row;
        }

        /// <summary>All the texts on the page now, for the self-test.</summary>
        internal string AllText()
        {
            var b = new System.Text.StringBuilder();
            void walk(DependencyObject o)
            {
                if (o is TextBlock t) b.Append(t.Text).Append('\n');
                foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) walk(c);
            }
            walk(_scroll);
            return b.ToString();
        }
    }
}
