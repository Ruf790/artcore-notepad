using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The title bar with the search field, where the panels are, the popup "Layout", the Zen mode.
    sealed partial class MainWindow
    {
        const int TitleHeight = 40, TabHeight = 34;

        readonly Border _tabRow = new Border(), _pathRow = new Border { Height = 26, Padding = new Thickness(14, 0, 14, 0), ClipToBounds = true }, _railBox = new Border();
        readonly Grid _work = new Grid();
        readonly Border _titleMenu = new Border { VerticalAlignment = VerticalAlignment.Center };
        readonly ColumnDefinition _colSide = new ColumnDefinition();
        StackPanel _tabTools = null!;
        Button _center_ = null!;
        TextBlock _centerText = null!;
        Button _btnSide = null!, _btnPanel = null!, _btnLayout = null!;
        Popup? _layoutPopup;

        // ------------------------------------------------------------------ the title bar

        UIElement BuildTitle()
        {
            var bar = new Grid().Bg("chrome");
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            var logo = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Margin = new Thickness(11, 0, 6, 0), Child = Ui.Icon(Fa.PenNib, "accentText", 12), ToolTip = AppInfo.Name }.Bg("accent").InChrome();
            logo.MouseLeftButtonUp += (s, e) => new AboutWindow(this).ShowDialog();
            left.Children.Add(logo);
            if (_titleMenu.Parent is Panel old) old.Children.Remove(_titleMenu);
            left.Children.Add(_titleMenu.InChrome());
            bar.Children.Add(left);

            // the search field of the window: files, commands, lines, functions
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(Ui.Icon(Fa.MagnifyingGlass, "muted", 12));
            _centerText = Ui.Label("", "muted", 12.5);
            _centerText.Margin = new Thickness(8, 0, 8, 0);
            row.Children.Add(_centerText);
            row.Children.Add(Ui.KeyCap("Ctrl+P"));
            _center_ = new Button { Content = row, Height = 28, Style = Ui.Find("Search"), Focusable = false, ToolTip = Loc.T("cc.tip"), HorizontalAlignment = HorizontalAlignment.Center }.InChrome();
            _center_.Click += (s, e) => ShowPalette("");
            var middle = new Grid { Margin = new Thickness(10, 0, 10, 0), ClipToBounds = true };
            middle.Children.Add(_center_);
            middle.SizeChanged += (s, e) =>
            {
                _center_.Width = Math.Max(0, Math.Min(520, middle.ActualWidth));
                _center_.Visibility = middle.ActualWidth < 60 ? Visibility.Collapsed : Visibility.Visible;
                row.Children[2].Visibility = middle.ActualWidth < 220 ? Visibility.Collapsed : Visibility.Visible;
                _centerText.Visibility = middle.ActualWidth < 130 ? Visibility.Collapsed : Visibility.Visible;
            };
            bar.Children.Add(middle.At(0, 1));

            var cap = new StackPanel { Orientation = Orientation.Horizontal }.InChrome();
            Button lay(string shape, string tip, Action click)
            {
                var b = new Button { Content = Ui.Shape(shape), Width = 30, Height = 28, Focusable = false, Style = Ui.Find("Flat"), ToolTip = tip };
                b.Click += (s, e) => click();
                cap.Children.Add(b);
                return b;
            }
            _btnSide = lay("side", Loc.T("cmd.side") + " (Ctrl+E)", () => Run("side"));
            _btnPanel = lay("panel", Loc.T("cmd.panel"), () => Run("panel"));
            _btnLayout = lay("layout", Loc.T("lay.title"), ShowLayout);
            Button c(TextBlock icon, string style, string tip, Action click)
            {
                var b = new Button { Content = icon, Width = 46, Height = TitleHeight, Focusable = false, Style = Ui.Find(style), ToolTip = tip };
                b.Click += (s, e) => click();
                return b;
            }
            var min = c(Ui.Icon(Fa.Minus, "muted", 11), "Caption", Loc.T("win.min"), () => WindowState = WindowState.Minimized);
            min.Margin = new Thickness(6, 0, 0, 0);
            cap.Children.Add(min);
            if (_maxIcon.Parent is ContentControl was) was.Content = null;
            cap.Children.Add(c(_maxIcon, "Caption", Loc.T("win.max"), () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            cap.Children.Add(c(Ui.Icon(Fa.Xmark, "muted", 14), "CaptionClose", Loc.T("win.close"), Close));
            bar.Children.Add(cap.At(0, 2));
            CenterName();
            return bar;
        }

        /// <summary>"web: files, commands, line".</summary>
        void CenterName()
        {
            if (_centerText == null) return;
            var n = S.Folder.TrimEnd('\\');
            n = n.Substring(n.LastIndexOf('\\') + 1);
            _centerText.Text = n.Length > 0 ? n + "  ·  " + Loc.T("cc.hint") : Loc.T("cc.hint");
        }

        // ------------------------------------------------------------------ the row of tabs

        UIElement BuildTabRow()
        {
            if (_tabScroll.Parent is Panel p) p.Children.Remove(_tabScroll);
            var row = new DockPanel { MinHeight = TabHeight };
            _tabTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Height = TabHeight, Margin = new Thickness(0, 0, 4, 0) };
            row.Children.Add(_tabTools.DockTo(Dock.Right));
            _tabScroll.Content = _tabs;
            _tabScroll.PreviewMouseWheel -= TabWheel;
            _tabScroll.PreviewMouseWheel += TabWheel;
            row.Children.Add(_tabScroll);
            row.Background = Brushes.Transparent;
            // a double click beside the tabs: a new text
            row.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { e.Handled = true; Dispatcher.BeginInvoke(new Action(() => NewDoc())); } };
            return row;
        }

        void TabWheel(object s, MouseWheelEventArgs e)
        {
            if (S.TabRows) return;
            _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        }

        void BuildTabTools()
        {
            _tabTools.Children.Clear();
            Button add(string icon, string tip, Action click, double size = 12.5)
            {
                var b = Ui.IconButton(icon, tip, click, size, 30, 28);
                _tabTools.Children.Add(b);
                return b;
            }
            add(Fa.Plus, Loc.T("cmd.new") + " (Ctrl+N)", () => Run("new"), 12);
            if (!S.ClassicBars)
            {
                foreach (var id in ("find replace run terminal compare split theme settings" + (_barPreview ? " preview" : "") + (_recording != null ? " macroRecord" : "")).Split(' '))
                {
                    var c = _cmd[id];
                    var b = add(c.Icon, c.Title + (c.Keys.Length > 0 ? " (" + c.Keys + ")" : ""), c.Run);
                    if (c.Checked?.Invoke() == true) b.Bg("selected");
                    if (id == "macroRecord") ((TextBlock)b.Content).Foreground = Ui.Brush(0xd4453c);
                }
            }
            var list = add(Fa.ChevronDown, Loc.T("tabs.all"), () => { }, 11);
            list.Click += (s, e) => ShowTabList(list);
        }

        // ------------------------------------------------------------------ where everything stands

        /// <summary>The panels at their places, as the settings (and the Zen mode) say.</summary>
        public void ApplyLayout()
        {
            Visibility vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            bool right = S.SidePlace == "right";
            _body.ColumnDefinitions.Clear();
            var auto = new[] { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } };
            var main = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 };
            foreach (var c in right ? new[] { main, auto[0], _colSide, auto[1] } : new[] { auto[0], _colSide, auto[1], main }) _body.ColumnDefinitions.Add(c);
            Grid.SetColumn(_railBox, right ? 3 : 0);
            Grid.SetColumn(_side, right ? 2 : 1);
            Grid.SetColumn(_sideSplit, right ? 1 : 2);
            Grid.SetColumn(_center, right ? 0 : 3);
            _railBox.Visibility = vis(S.ShowRail && !_zen);
            _tabRow.Visibility = vis(!_zen);
            _pathRow.Visibility = vis(S.ShowPath && !_zen && !(Cur?.Page.Length > 0));
            _tabScroll.HorizontalScrollBarVisibility = S.TabRows ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
            _tabScroll.VerticalScrollBarVisibility = S.TabRows ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            _tabScroll.MaxHeight = S.TabRows ? TabHeight * 4 : TabHeight;
            _zenTop.Visibility = _zenBottom.Visibility = vis(_zen);
            ZenWidth();
            ShowMap();
            PlacePanel();
            ShowSide();
        }

        void ShowMap() => _mapBox.Visibility = S.MiniMap && !_zen && !(Cur?.Page.Length > 0) ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>The panel with the terminal under the text or beside it.</summary>
        void PlacePanel()
        {
            bool on = _results.Visibility == Visibility.Visible, right = S.PanelPlace == "right";
            _resSplit.Visibility = _results.Visibility;
            _work.RowDefinitions.Clear();
            _work.ColumnDefinitions.Clear();
            var star = new GridLength(1, GridUnitType.Star);
            foreach (var x in new UIElement[] { _editors, _resSplit, _results }) { Grid.SetRow(x, 0); Grid.SetColumn(x, 0); }
            if (right)
            {
                _work.ColumnDefinitions.Add(new ColumnDefinition { Width = star, MinWidth = 160 });
                _work.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _work.ColumnDefinitions.Add(new ColumnDefinition { Width = on ? new GridLength(S.PanelWidth) : new GridLength(0), MinWidth = on ? 200 : 0 });
                Grid.SetColumn(_resSplit, 1);
                Grid.SetColumn(_results, 2);
                _resSplit.Width = 3; _resSplit.Height = double.NaN;
                _resSplit.ResizeDirection = GridResizeDirection.Columns;
            }
            else
            {
                _work.RowDefinitions.Add(new RowDefinition { Height = star, MinHeight = 60 });
                _work.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _work.RowDefinitions.Add(new RowDefinition { Height = on ? new GridLength(S.ResultsHeight) : new GridLength(0), MinHeight = on ? 60 : 0 });
                Grid.SetRow(_resSplit, 1);
                Grid.SetRow(_results, 2);
                _resSplit.Height = 3; _resSplit.Width = double.NaN;
                _resSplit.ResizeDirection = GridResizeDirection.Rows;
            }
            _resSplit.HorizontalAlignment = HorizontalAlignment.Stretch;
            _resSplit.VerticalAlignment = VerticalAlignment.Stretch;
            LayoutButtons();
        }

        void LayoutButtons()
        {
            if (_btnSide == null) return;
            void on(Button b, bool v) { if (v) b.Bg("hover"); else b.Background = Brushes.Transparent; }
            on(_btnSide, S.SidePanel);
            on(_btnPanel, _results.Visibility == Visibility.Visible);
            ((FrameworkElement)_btnSide.Content).LayoutTransform = S.SidePlace == "right" ? new ScaleTransform(-1, 1) : Transform.Identity;
            _btnPanel.Content = Ui.Shape(S.PanelPlace == "right" ? "panelRight" : "panel");
        }

        void TogglePanel()
        {
            if (_results.Visibility == Visibility.Visible) HideBottom(); else ShowBottom(_bottom);
        }

        /// <summary>A change of the layout, from the popup, the menu or the settings.</summary>
        void Lay(Action change) { change(); BuildBars(); ApplyLayout(); RefreshPages(); }

        void MenuToTitle(bool on)
        {
            S.MenuInTitle = on;
            if (on) S.ClassicBars = true;           // the menu in a row belongs to the classic look
        }

        IEnumerable<object> LayoutItems()
        {
            MenuItem i(string key, bool on, Action a) => Item(Loc.T(key), "", () => Lay(a), null, true, on);
            yield return i("lay.sideLeft", S.SidePlace != "right", () => S.SidePlace = "left");
            yield return i("lay.sideRight", S.SidePlace == "right", () => S.SidePlace = "right");
            yield return new Separator();
            bool shown = _results.Visibility == Visibility.Visible;
            yield return i("lay.panelBottom", shown && S.PanelPlace != "right", () => { S.PanelPlace = "bottom"; ShowBottom(_bottom); });
            yield return i("lay.panelRight", shown && S.PanelPlace == "right", () => { S.PanelPlace = "right"; ShowBottom(_bottom); });
            yield return i("lay.panelOff", !shown, HideBottom);
            yield return new Separator();
            yield return i("lay.rail", S.ShowRail, () => S.ShowRail = !S.ShowRail);
            yield return i("lay.path", S.ShowPath, () => S.ShowPath = !S.ShowPath);
            yield return i("cmd.minimap", S.MiniMap, () => S.MiniMap = !S.MiniMap);
            yield return i("lay.menu", S.ClassicBars && S.MenuInTitle, () => MenuToTitle(!(S.ClassicBars && S.MenuInTitle)));
            yield return i("lay.rows", S.TabRows, () => S.TabRows = !S.TabRows);
            yield return new Separator();
            yield return Cmd("zen");
        }

        /// <summary>The popup of the third button of the title bar.</summary>
        void ShowLayout()
        {
            if (_layoutPopup?.IsOpen == true) { _layoutPopup.IsOpen = false; return; }
            var box = new Border { Width = 340, CornerRadius = new CornerRadius(10), Padding = new Thickness(10) }.Bg("panel").Line(new Thickness(1));
            TextElement.SetFontSize(box, 12.5);
            _layoutPopup = new Popup { Child = box, PlacementTarget = _btnLayout, Placement = PlacementMode.Bottom, VerticalOffset = 6, HorizontalOffset = -250, StaysOpen = false, AllowsTransparency = true };
            void fill()
            {
                var p = new StackPanel();
                box.Child = p;
                var h = Ui.Head(Loc.T("lay.title"));
                h.Margin = new Thickness(8, 2, 8, 8);
                p.Children.Add(h);
                void seg(string key, params (string title, bool on, Action act)[] parts)
                {
                    var row = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
                    row.Children.Add(Ui.Segments(parts.Select(x => (Loc.T(x.title), x.on, (Action)(() => { Lay(x.act); fill(); }))).ToArray()).DockTo(Dock.Right));
                    row.Children.Add(Ui.Label(Loc.T(key)));
                    p.Children.Add(row);
                }
                bool shown = _results.Visibility == Visibility.Visible;
                seg("lay.side", ("lay.left", S.SidePlace != "right", () => S.SidePlace = "left"), ("lay.right", S.SidePlace == "right", () => S.SidePlace = "right"));
                seg("lay.panel", ("lay.bottom", shown && S.PanelPlace != "right", () => { S.PanelPlace = "bottom"; ShowBottom(_bottom); }), ("lay.right", shown && S.PanelPlace == "right", () => { S.PanelPlace = "right"; ShowBottom(_bottom); }), ("lay.off", !shown, HideBottom));
                void tick(string key, bool on, Action<bool> set)
                {
                    var c = new CheckBox { Content = Loc.T(key), IsChecked = on, Margin = new Thickness(8, 6, 8, 6), Focusable = false };
                    c.Click += (s, e) => { Lay(() => set(c.IsChecked == true)); fill(); };
                    p.Children.Add(c);
                }
                tick("lay.rail", S.ShowRail, v => S.ShowRail = v);
                tick("lay.path", S.ShowPath, v => S.ShowPath = v);
                tick("cmd.minimap", S.MiniMap, v => S.MiniMap = v);
                tick("lay.menu", S.ClassicBars && S.MenuInTitle, MenuToTitle);
                tick("lay.rows", S.TabRows, v => S.TabRows = v);
                p.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 6, 8, 6) }.Bg("border"));
                var zen = new DockPanel();
                zen.Children.Add(Ui.KeyCap(_cmd["zen"].Keys).DockTo(Dock.Right));
                zen.Children.Add(Ui.Label(Loc.T("cmd.zen")));
                var b = new Button { Content = zen, Style = Ui.Find("Flat"), Height = 30, Padding = new Thickness(8, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Focusable = false };
                b.Click += (s, e) => { _layoutPopup.IsOpen = false; Zen(); };
                p.Children.Add(b);
            }
            fill();
            _layoutPopup.IsOpen = true;
        }

        // ------------------------------------------------------------------ the whole screen, Zen

        bool _full, _zen, _zenFull, _zenPanel;
        WindowState _before;

        void FullScreen()
        {
            if (_zen) { Zen(); return; }
            Full();
            BuildBars();
        }

        void Full()
        {
            _full = !_full;
            if (_full) { _before = WindowState; WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; WindowState = WindowState.Maximized; }
            else { WindowState = WindowState.Normal; WindowStyle = WindowStyle.SingleBorderWindow; WindowState = _before; }
            _root.RowDefinitions[0].Height = new GridLength(_full ? 0 : TitleHeight);
            _root.RowDefinitions[4].Height = new GridLength(_full ? 0 : 26);
            OnState();
        }

        readonly Border _zenTop = new Border { Height = 58, Visibility = Visibility.Collapsed }, _zenBottom = new Border { Height = 34, Visibility = Visibility.Collapsed };
        readonly TextBlock _zenName = new TextBlock { VerticalAlignment = VerticalAlignment.Center }, _zenPos = Ui.Label("", "muted", 12);
        readonly DispatcherTimer _zenTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        DateTime _zenEsc;

        UIElement BuildZenTop()
        {
            var chip = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 7, 14, 7), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Bg("text");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_zenName.Fg("editor"));
            var cap = Ui.KeyCap("Esc Esc");
            cap.Margin = new Thickness(10, 0, 8, 0);
            row.Children.Add(cap);
            row.Children.Add(Ui.Label(Loc.T("zen.leave"), "editor"));
            chip.Child = row;
            _zenTop.Bg("editor").Child = chip;
            _zenTimer.Tick += (s, e) => { _zenTimer.Stop(); chip.Visibility = Visibility.Hidden; };
            return _zenTop;
        }

        UIElement BuildZenBottom()
        {
            _zenPos.HorizontalAlignment = HorizontalAlignment.Right;
            _zenPos.Margin = new Thickness(0, 0, 24, 0);
            _zenBottom.Bg("editor").Child = _zenPos;
            return _zenBottom;
        }

        /// <summary>Only the text, in the middle of the screen.</summary>
        void Zen()
        {
            _zen = !_zen;
            if (_zen)
            {
                _zenFull = _full;
                _zenPanel = _results.Visibility == Visibility.Visible;
                if (_zenPanel) _results.Visibility = Visibility.Collapsed;
                if (!_full) Full();
                _zenName.Text = Loc.T("cmd.zen") + "  ·  " + Cur?.Name;
                _zenTop.Child.Visibility = Visibility.Visible;
                _zenTimer.Stop();
                _zenTimer.Start();
            }
            else
            {
                if (!_zenFull && _full) Full();
                if (_zenPanel) _results.Visibility = Visibility.Visible;
            }
            BuildBars();
            ApplyLayout();
            UpdatePosition();
            _view.FocusEditor();
        }

        /// <summary>Esc twice within a second leaves the mode; the first one only says so.</summary>
        bool ZenEsc()
        {
            if ((DateTime.UtcNow - _zenEsc).TotalSeconds < 1.2) { _zenEsc = default; Dispatcher.BeginInvoke(new Action(Zen)); return true; }
            _zenEsc = DateTime.UtcNow;
            _zenTop.Child.Visibility = Visibility.Visible;
            _zenTimer.Stop();
            _zenTimer.Start();
            return true;
        }

        void ZenWidth()
        {
            double w = _zen && !_split && _md == null ? Math.Max(0, (_work.ActualWidth - 940) / 2) : 0;
            _ed1.Margin = new Thickness(w, 0, w, 0);
            _stickyKey = "?";
            if (_ready) { UpdateSticky(); PlacePeek(); }
        }

        // ------------------------------------------------------------------ the menu and the buttons

        void BuildBars()
        {
            if (_tabTools == null) return;
            // modern: ☰ and a few buttons in the title bar, the others beside the tabs; classic: the menu in a row (or in the title bar) and all the buttons
            _menuRow.Child = null;
            _titleMenu.Child = null;
            bool inTitle = S.ClassicBars && S.MenuInTitle;
            _menuRow.Visibility = S.ClassicBars && !inTitle && !_full ? Visibility.Visible : Visibility.Collapsed;
            _bar.Visibility = S.ClassicBars && !_full ? Visibility.Visible : Visibility.Collapsed;
            _bar.Child = null;
            BuildTabTools();
            CenterName();
            Button btn(string id, int color = -1)
            {
                var c = _cmd[id];
                var b = Ui.IconButton(c.Icon, c.Title + (c.Keys.Length > 0 ? " (" + c.Keys + ")" : ""), c.Run);
                if (color >= 0) ((TextBlock)b.Content).Foreground = Ui.Brush(color);
                if (c.Checked?.Invoke() == true) b.Bg("selected");
                return b;
            }
            if (S.ClassicBars)
            {
                var menu = new Menu { Background = Brushes.Transparent, Margin = inTitle ? new Thickness(0) : new Thickness(6, 4, 6, 0) };
                var more = new List<object>();
                // in the title bar the menu is short: what is used less goes under "More"
                foreach (var m in MainMenu()) if (inTitle && "menu.encoding menu.language menu.ai menu.own menu.macro".Split(' ').Contains(m.Tag)) more.Add(m); else { m.Icon = null; menu.Items.Add(m); }
                if (more.Count > 0) more.Add(new Separator());
                var titles = more;
                menu.Items.Add(Sub("menu.more", "", () => { foreach (var m in titles.OfType<MenuItem>()) (m.Parent as ItemsControl)?.Items.Remove(m); return titles.Select(m => m is Separator ? new Separator() : m).Concat(List("welcome settings keys update about")); }));
                if (inTitle) _titleMenu.Child = menu; else _menuRow.Child = menu;
                var row = new WrapPanel { Margin = new Thickness(8, 4, 8, 4) };
                const int blue = 0x2f7fd1, green = 0x2e9e5b, orange = 0xd98a1f, red = 0xd4453c, violet = 0x8a5cc4, grey = 0x7d8794;
                var groups = new (string id, int color)[][]
                {
                    new[] { ("new", green), ("open", orange), ("save", blue), ("saveAll", blue) },
                    new[] { ("cut", red), ("copy", blue), ("paste", orange) },
                    new[] { ("undo", blue), ("redo", blue) },
                    new[] { ("find", blue), ("replace", violet), ("findFiles", orange) },
                    new[] { ("zoomIn", green), ("zoomOut", red) },
                    new[] { ("wrap", grey), ("spaces", violet), ("guides", grey), ("split", blue), ("minimap", green) },
                    new[] { ("run", green), ("debug", red), ("terminal", grey) },
                    new[] { ("comment", grey), ("compare", violet), ("macroRecord", red), ("macroPlay", green), ("mark", red), ("theme", violet), ("settings", grey) },
                };
                for (int i = 0; i < groups.Length; i++)
                {
                    if (i > 0) row.Children.Add(new Border { Width = 1, Height = 20, Margin = new Thickness(6, 0, 6, 0) }.Bg("border"));
                    foreach (var g in groups[i]) row.Children.Add(btn(g.id, g.color));
                }
                _bar.Child = row;
            }
            else
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var more = Ui.IconButton(Fa.Bars, Loc.T("menu"), () => { });
                more.Click += (s, e) => OpenMenu(MenuOf(MainMenu().Cast<object>().Concat(List("- welcome settings keys update about exit"))), more, PlacementMode.Bottom);
                row.Children.Add(more);
                foreach (var id in "new open save undo redo".Split(' ')) row.Children.Add(btn(id));
                _titleMenu.Child = row;
            }
        }

        // ------------------------------------------------------------------ the status bar

        void BuildStatus()
        {
            _status.Children.Clear();
            Button b(TextBlock t, string tip, Action<Button> click, Dock side)
            {
                if (t.Parent is ContentControl p) p.Content = null;
                t.Fg("accentText");
                var x = new Button { Content = t, Style = Ui.Find("Status"), Padding = new Thickness(9, 0, 9, 0), Focusable = false, ToolTip = tip, Height = 26 };
                x.Click += (s, e) => click(x);
                _status.Children.Add(x.DockTo(side));
                return x;
            }
            _gitButton = b(_stGit, Loc.T("st.git"), x => { S.SidePanel = true; S.SideView = "git"; ShowSide(); }, Dock.Left);
            _errButton = b(_stErr, "", x => OnErrorButton(), Dock.Left);
            _dbButton = b(_stDb, Loc.T("st.db"), DbStatusMenu, Dock.Left);
            if (_stMsg.Parent is Panel q) q.Children.Remove(_stMsg);
            _stMsg.Margin = new Thickness(10, 0, 10, 0);
            _status.Children.Add(_stMsg.Fg("accentText").DockTo(Dock.Left));
            _docButtons.Clear();
            void doc(TextBlock t, string key, Action<Button> click) => _docButtons.Add(b(t, Loc.T(key), click, Dock.Right));
            doc(_stZoom, "st.zoomPick", x => OpenMenu(MenuOf(ZoomItems()), x));
            doc(_stLang, "st.lang", x => OpenMenu(LanguageMenu(), x));
            doc(_stEol, "st.eol", x => OpenMenu(EolMenu(), x));
            doc(_stEnc, "st.enc", x => OpenMenu(MenuOf(EncodingPick()), x));
            doc(_stTab, "st.tab", x => OpenMenu(TabMenu(), x));
            doc(_stLines, "st.lines", x => Run("goto"));
            doc(_stPos, "st.pos", x => Run("goto"));
            GitStatusText();
            DbStatusText();
        }

        Button _gitButton = null!, _dbButton = null!;
        readonly List<Button> _docButtons = new List<Button>();

        void GitStatusText()
        {
            _stGit.Inlines.Clear();
            _gitButton.Visibility = _git.Branch.Length > 0 && _repo.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _stGit.Inlines.Add(new Run(Fa.CodeBranch) { FontFamily = Ui.Icons, FontSize = 10.5 });
            _stGit.Inlines.Add(new Run("  " + _git.Branch + (_git.Files.Count > 0 ? "*" : "") + (_git.Ahead > 0 ? "  ↑" + _git.Ahead : "") + (_git.Behind > 0 ? "  ↓" + _git.Behind : "")));
        }

        /// <summary>The database that the hints and SQL use: the open one, or the one that was open last.</summary>
        (DbSite? site, string database) DbNow()
        {
            if (_db != null) return (_db.Site, _db.Database);
            int cut = S.NamesDb.IndexOf('/');
            return cut < 0 ? (null, "") : (DbSites.FirstOrDefault(x => x.Id == S.NamesDb.Substring(0, cut)), S.NamesDb.Substring(cut + 1));
        }

        string DbTitle()
        {
            var (site, name) = DbNow();
            return site == null ? "" : name.Length > 0 ? name + " @ " + site.Title : site.Title;
        }

        void DbStatusText()
        {
            if (_dbButton == null) return;
            _dbButton.Visibility = DbSites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _stDb.Inlines.Clear();
            _stDb.Inlines.Add(new Run(Fa.Database) { FontFamily = Ui.Icons, FontSize = 10.5 });
            _stDb.Inlines.Add(new Run("  " + (DbTitle() is var t && t.Length > 0 ? t : Loc.T("st.noDb"))));
        }

        /// <summary>The databases of the connection that is used now; the other connections below.</summary>
        async void DbStatusMenu(Button at)
        {
            var (now, database) = DbNow();
            now ??= DbSites.FirstOrDefault();
            if (now == null) { EditDb(null); return; }
            var l = DbOf(now);
            var items = new List<object>();
            try
            {
                Say(Loc.T("server.loading"));
                var r = (await l.Query("SHOW DATABASES", 5000))[0];
                _stMsg.Text = "";
                var names = Enumerable.Range(0, r.Rows.Count).Select(k => Cell(r, k, 0)).OrderBy(x => SystemDbs.Contains(x)).ThenBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var n in names) items.Add(Item(n, Fa.Database, async () => { try { await UseDb(l, n); Say(DbTitle()); } catch (System.IO.IOException ex) { Info(ex.Message); } }, null, true, n == database));
            }
            catch (System.IO.IOException ex) { Info(ex.Message, (Loc.T("server.edit"), () => EditDb(now))); }
            if (items.Count > 0) items.Add(new Separator());
            foreach (var s in DbSites.Where(x => x != now)) items.Add(Item(s.Title, Fa.Server, () => { _db = DbOf(s); NamesFrom(_db, _db.Database); DbStatusText(); DbStatusMenu(at); }));
            items.Add(Item(Loc.T("db.add"), Fa.Plus, () => EditDb(null)));
            items.Add(Item(Loc.T("side.db"), Fa.Table, () => { S.SidePanel = true; S.SideView = "db"; ShowSide(); }));
            OpenMenu(MenuOf(items), at);
        }

        IEnumerable<object> ZoomItems()
        {
            yield return Cmd("zoomIn");
            yield return Cmd("zoomOut");
            yield return new Separator();
            int now = (int)Sci.Call(M.GetZoom);
            // Scintilla's zoom is in points: the nearest whole point is taken
            foreach (var p in new[] { 75, 100, 125, 150, 200, 300 })
            {
                int z = Math.Max(-8, (int)Math.Round(S.FontSize * p / 100.0) - S.FontSize);
                yield return Item(p + "%", "", () => Sci.Call(M.SetZoom, z), p == 100 ? _cmd["zoom0"].Keys : null, true, z == now);
            }
        }

        /// <summary>Two questions at once: how to save the text, and how to read the file again when it was read wrongly.</summary>
        IEnumerable<object> EncodingPick()
        {
            var d = Cur!;
            MenuItem head(string text) => new MenuItem { Header = Ui.Head(text), IsHitTestVisible = false, Focusable = false };
            var near = TextEnc.All.Where(x => x.Group.Length == 0 || x == d.Encoding || x.Id == "windows-1251").ToList();
            yield return head(Loc.T("enc.saveAs"));
            foreach (var e in near) yield return Item(e.Title, "", () => SetEncoding(d, e), null, !d.ReadOnly, d.Encoding == e);
            yield return SubOf(Loc.T("enc.more"), () => TextEnc.All.Except(near).Select(e => (object)Item(e.Title, "", () => SetEncoding(d, e))));
            if (d.Path.Length == 0) yield break;
            yield return new Separator();
            void again(TextEnc e)
            {
                if (d.IsDirty && Msg.Ask(this, Loc.T("reload.ask", d.Name), Loc.T("disk.reload"), Loc.T("cancel")) != 0) return;
                Reload(d, e);
            }
            yield return head(Loc.T("enc.reopen"));
            foreach (var e in TextEnc.All.Where(x => x.Id == "utf-8" || x.Id == "windows-1251")) yield return Item(e.Title, Fa.Rotate, () => again(e));
            yield return SubOf(Loc.T("enc.more"), () => TextEnc.All.Where(x => x.Id != "utf-8" && x.Id != "windows-1251").Select(e => (object)Item(e.Title, "", () => again(e))));
        }

        // ------------------------------------------------------------------ "Open editors" over the folder

        ListBox _openList = null!;
        FrameworkElement _openBox = null!, _folderHead = null!;
        TextBlock _folderName = null!;
        bool _openWait;

        UIElement BuildOpenEditors()
        {
            var p = new StackPanel();
            var top = new StackPanel();
            var h = Ui.Head(Loc.T("side.open"));
            h.Margin = new Thickness(14, 2, 8, 4);
            top.Children.Add(h);
            _openList = new ListBox { MaxHeight = 190, Margin = new Thickness(6, 0, 6, 6) };
            _openList.PreviewMouseDown += (s, e) =>
            {
                if (!(ItemsControl.ContainerFromElement(_openList, (DependencyObject)e.OriginalSource) is ListBoxItem i) || !(i.Tag is Doc d)) return;
                if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; Dispatcher.BeginInvoke(new Action(() => CloseDoc(d))); }
            };
            _openList.PreviewMouseLeftButtonUp += (s, e) =>
            {
                for (var x = e.OriginalSource as DependencyObject; x != null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x)) if (x is Button) return;
                if (ItemsControl.ContainerFromElement(_openList, (DependencyObject)e.OriginalSource) is ListBoxItem i && i.Tag is Doc d) Dispatcher.BeginInvoke(new Action(() => { if (_docs.Contains(d)) { Show(d); _view.FocusEditor(); } }));
            };
            _openList.MouseDoubleClick += (s, e) => { if (_openList.SelectedItem is ListBoxItem i && i.Tag is Doc d) Keep(d); };
            top.Children.Add(_openList);
            _openBox = top;
            p.Children.Add(top);
            _folderName = Ui.Head("");
            _folderName.Margin = new Thickness(14, 7, 8, 5);
            _folderHead = new Border { Child = _folderName }.Line(new Thickness(0, 1, 0, 0));
            p.Children.Add(_folderHead);
            ShowOpenEditors();
            return p;
        }

        /// <summary>The list again, once for many changes.</summary>
        void ShowOpenEditors()
        {
            if (_openWait || _openList == null) return;
            _openWait = true;
            Dispatcher.BeginInvoke(new Action(() => { _openWait = false; FillOpenEditors(); }), DispatcherPriority.Background);
        }

        void FillOpenEditors()
        {
            _openList.Items.Clear();
            if (!S.OpenEditors) return;
            foreach (var d in _docs)
            {
                var row = new DockPanel { Height = 20 };
                var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0), Visibility = d.IsDirty ? Visibility.Visible : Visibility.Hidden };
                dot.SetResourceReference(Shape.FillProperty, "c.changed");
                row.Children.Add(dot.DockTo(Dock.Left));
                var icon = new TextBlock { FontSize = 12, Width = 18, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (d.Page.Length > 0) { icon.FontFamily = Ui.Icons; icon.Text = d.Page == "settings" ? Fa.Gear : Fa.PenNib; icon.Fg("accent"); } else Ui.SetFileIcon(icon, d.Lang.IconKey);
                row.Children.Add(icon.DockTo(Dock.Left));
                var x = Ui.IconButton(d.Pinned ? Fa.Thumbtack : Fa.Xmark, Loc.T(d.Pinned ? "tab.unpin" : "tab.close"), () => { if (d.Pinned) Pin(d); else CloseDoc(d); }, 10, 20, 18);
                x.Visibility = d.Pinned ? Visibility.Visible : Visibility.Hidden;
                row.Children.Add(x.DockTo(Dock.Right));
                var name = Ui.Label(d.Name, d.Preview ? "muted" : "text");
                name.FontStyle = d.Preview ? FontStyles.Italic : FontStyles.Normal;
                name.Margin = new Thickness(4, 0, 0, 0);
                row.Children.Add(name);
                var i = new ListBoxItem { Content = row, Tag = d, ToolTip = d.Tab?.ToolTip, IsSelected = d == Cur, Focusable = false };
                i.MouseEnter += (s, e) => x.Visibility = Visibility.Visible;
                i.MouseLeave += (s, e) => { if (!d.Pinned) x.Visibility = Visibility.Hidden; };
                _openList.Items.Add(i);
                if (d == Cur) Dispatcher.BeginInvoke(new Action(() => i.BringIntoView()), DispatcherPriority.Background);
            }
        }

        // ------------------------------------------------------------------ settings of a folder

        string _gitFolder = "?";

        /// <summary>The folder has changed: its own values of the settings take effect.</summary>
        void FolderEntered()
        {
            CenterName();
            if (S.Folder.Length > 0) { S.RecentFolders.RemoveAll(x => Same(x, S.Folder)); Settings.Push(S.RecentFolders, S.Folder, 12); }
            if (_started && !Same(_gitFolder, S.Folder)) { _gitFolder = S.Folder; var _ = LoadGit(); }
            if (!S.EnterFolder(S.Folder)) { RefreshPages(); return; }
            SettingsChanged();
        }

        /// <summary>Everything that settings touch, again.</summary>
        internal void SettingsChanged()
        {
            Restyle();
            BuildBars();
            ApplyLayout();
            CheckAgain();
            LinesAgain();
            ColorsAgain();
            ChangesAgain();
        }
    }
}
