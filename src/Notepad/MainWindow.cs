using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The window: title bar with tabs, toolbar, side panel, the editor with its minimap, search results, status bar.</summary>
    sealed partial class MainWindow : Window
    {
        static Settings S => App.Settings;

        readonly Grid _root = new Grid();
        readonly StackPanel _tabs = new StackPanel { Orientation = Orientation.Horizontal };
        readonly ScrollViewer _tabScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        readonly TextBlock _maxIcon = Ui.Icon(Fa.Square, "muted", 11);
        readonly Border _menuRow = new Border(), _bar = new Border();
        readonly StackPanel _crumbs = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Border _side = new Border(), _results = new Border();
        readonly StackPanel _infos = new StackPanel();
        readonly Border _findRow = new Border { Visibility = Visibility.Collapsed };
        readonly Grid _editors = new Grid(), _body = new Grid();
        readonly Grid _center = new Grid();
        readonly DockPanel _status = new DockPanel { LastChildFill = false };
        readonly TextBlock _stLang = Ui.Label("", "muted", 12), _stPos = Ui.Label("", "muted", 12), _stLines = Ui.Label("", "muted", 12), _stTab = Ui.Label("", "muted", 12),
                           _stEol = Ui.Label("", "muted", 12), _stEnc = Ui.Label("", "muted", 12), _stZoom = Ui.Label("", "muted", 12), _stMsg = Ui.Label("", "muted", 12), _stErr = Ui.Label("", "muted", 12);
        Button _errButton = null!;

        readonly EditorView _ed1 = new EditorView(false), _ed2 = new EditorView(false), _map = new EditorView(true);
        /// <summary>A hidden Scintilla that opens the documents of the tabs that are not on the screen.</summary>
        SciWindow _scratch = null!;
        Doc? _scratchDoc;
        EditorView _view;
        bool _split, _ready, _closing, _started;
        public IntPtr Hwnd;
        List<string> _startArgs = new List<string>();

        readonly DispatcherTimer _backupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer _analyseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DispatcherTimer _wordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        readonly DispatcherTimer _msgTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

        SciWindow Sci => _view.Sci;
        Doc? Cur => _view.Doc;

        public MainWindow()
        {
            _view = _ed1;
            Title = AppInfo.Name;
            Width = Math.Max(640, S.W);
            Height = Math.Max(420, S.H);
            MinWidth = 520;
            MinHeight = 360;
            if (S.X != int.MinValue && OnScreen(S.X, S.Y)) { WindowStartupLocation = WindowStartupLocation.Manual; Left = S.X; Top = S.Y; }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (S.Maximized && !App.SelfTestMode) WindowState = WindowState.Maximized;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 42, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0),
            });
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12.5;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            AllowDrop = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(BackgroundProperty, "c.window");
            SetResourceReference(ForegroundProperty, "c.text");

            BuildCommands();
            BuildLayout();
            Content = _root;

            SourceInitialized += (s, e) =>
            {
                Hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(Hwnd)!.AddHook(Hook);
                Native.Frame(Hwnd, Ui.Theme.Dark);
                _scratch = new SciWindow(Hwnd, false);
                _scratch.Call(M.SetModEventMask, 0);
            };
            int wait = 4;
            void ready() { if (--wait == 0) EditorsReady(); }
            _ed1.Ready += ready;
            _ed2.Ready += ready;
            _map.Ready += ready;
            _sticky.Ready += ready;
            StateChanged += (s, e) => OnState();
            Activated += (s, e) => { if (_ready) Dispatcher.BeginInvoke(new Action(() => { if (_editorFocus) _view.FocusEditor(); CheckDisk(); if (S.SidePanel && S.SideView == "git") { var _ = LoadGit(); } })); };
            Closing += OnClosing;
            PreviewGotKeyboardFocus += (s, e) => { if (e.NewFocus is TextBox || e.NewFocus is ListBox || e.NewFocus is TreeView || e.NewFocus is TreeViewItem || e.NewFocus is ListBoxItem) _editorFocus = false; };
            PreviewDragOver += OnDragOver;
            Drop += OnDrop;
            _backupTimer.Tick += (s, e) => { _backupTimer.Stop(); SaveSession(false); };
            _analyseTimer.Tick += (s, e) => { _analyseTimer.Stop(); Analyse(); };
            _wordTimer.Tick += (s, e) => { _wordTimer.Stop(); HighlightWord(); ShowBlame(); };
            _logTimer.Tick += (s, e) => { var _ = ReadLog(); };
            _aiTimer.Tick += (s, e) => { _aiTimer.Stop(); var _ = AiComplete(false); };
            _msgTimer.Tick += (s, e) => { _msgTimer.Stop(); _stMsg.Text = ""; };
            ComponentDispatcher.ThreadFilterMessage += OnMessage;
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/assets/icon.ico"));
        }

        bool _editorFocus = true;

        static bool OnScreen(int x, int y) =>
            x > SystemParameters.VirtualScreenLeft - 200 && y >= SystemParameters.VirtualScreenTop - 10 &&
            x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 200 && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100;

        // ------------------------------------------------------------------ layout

        void BuildLayout()
        {
            foreach (var h in new[] { new GridLength(44), GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), new GridLength(26) })
                _root.RowDefinitions.Add(new RowDefinition { Height = h });
            _root.Children.Add(BuildTitle().At(0));
            _menuRow.Bg("editor");
            _root.Children.Add(_menuRow.At(1));
            _bar.Bg("editor").Line(new Thickness(0, 0, 0, 1));
            _root.Children.Add(_bar.At(2));

            _body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(S.SideWidth), MinWidth = 150 });
            _body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });
            _body.Children.Add(BuildRail().At(0, 0));
            _side.Bg("panel");
            _side.Child = BuildSide();
            _body.Children.Add(_side.At(0, 1));
            var split = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false }.Bg("border");
            split.DragCompleted += (s, e) => S.SideWidth = (int)_body.ColumnDefinitions[1].ActualWidth;
            split.Width = 3;
            _sideSplit = split;
            _body.Children.Add(split.At(0, 2));
            _body.Children.Add(_center.At(0, 3));
            _root.Children.Add(_body.At(3));

            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                _center.RowDefinitions.Add(new RowDefinition { Height = h });
            _center.Children.Add(_infos.At(0));
            _findRow.Bg("panel").Line(new Thickness(0, 0, 0, 1));
            _findRow.Child = BuildFind();
            _center.Children.Add(_findRow.At(1));
            _editors.Bg("editor");
            _editors.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _editors.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            _editors.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            _editors.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _editors.Children.Add(_ed1.At(0, 0));
            var es = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false }.Bg("border");
            _editors.Children.Add(es.At(0, 1));
            _editors.Children.Add(_ed2.At(0, 2));
            _mapBox.Child = _map;
            _mapBox.Line(new Thickness(1, 0, 0, 0));
            _editors.Children.Add(_mapBox.At(0, 3));
            _sticky.VerticalAlignment = VerticalAlignment.Top;
            _sticky.Height = 1;
            _editors.Children.Add(_sticky.At(0, 0));
            _editors.Children.Add(_pic.At(0, 0));
            _center.Children.Add(_editors.At(2));
            _resSplit = new GridSplitter { Height = 3, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false, Visibility = Visibility.Collapsed }.Bg("border");
            _resSplit.DragCompleted += (s, e) => S.ResultsHeight = (int)_center.RowDefinitions[4].ActualHeight;
            _center.Children.Add(_resSplit.At(3));
            _results.Bg("panel");
            _results.Visibility = Visibility.Collapsed;
            _results.Child = BuildResults();
            _center.Children.Add(_results.At(4));

            var st = new Border { Child = _status }.Bg("chrome").Line(new Thickness(0, 1, 0, 0));
            BuildStatus();
            _root.Children.Add(st.At(4));
            BuildBars();
            ShowSide();
        }

        readonly Border _mapBox = new Border { Width = 112 };
        GridSplitter _resSplit = null!, _sideSplit = null!;

        UIElement BuildTitle()
        {
            var bar = new DockPanel().Bg("chrome");
            var logo = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Margin = new Thickness(11, 0, 10, 0), Child = Ui.Icon(Fa.PenNib, "accentText", 12), ToolTip = AppInfo.Name }.Bg("accent").InChrome();
            logo.MouseLeftButtonUp += (s, e) => new AboutWindow(this).ShowDialog();
            bar.Children.Add(logo.DockTo(Dock.Left));

            var cap = new StackPanel { Orientation = Orientation.Horizontal }.InChrome();
            Button c(TextBlock icon, string style, string tip, Action click)
            {
                var b = new Button { Content = icon, Width = 46, Height = 44, Focusable = false, Style = Ui.Find(style), ToolTip = tip };
                b.Click += (s, e) => click();
                return b;
            }
            cap.Children.Add(c(Ui.Icon(Fa.Minus, "muted", 11), "Caption", Loc.T("win.min"), () => WindowState = WindowState.Minimized));
            cap.Children.Add(c(_maxIcon, "Caption", Loc.T("win.max"), () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            cap.Children.Add(c(Ui.Icon(Fa.Xmark, "muted", 14), "CaptionClose", Loc.T("win.close"), Close));
            bar.Children.Add(cap.DockTo(Dock.Right));

            var list = Ui.IconButton(Fa.ChevronDown, Loc.T("tabs.all"), () => { }, 11, 30, 30).InChrome();
            list.Click += (s, e) => ShowTabList(list);
            bar.Children.Add(list.DockTo(Dock.Right));

            var strip = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Bottom };
            var plus = Ui.IconButton(Fa.Plus, Loc.T("cmd.new") + " (Ctrl+N)", () => Run("new"), 12, 34, 32).InChrome();
            plus.Margin = new Thickness(4, 0, 0, 2);
            _tabScroll.Content = _tabs;
            _tabScroll.PreviewMouseWheel += (s, e) => { _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset - e.Delta / 2.0); e.Handled = true; };
            strip.Children.Add(_tabScroll);
            strip.Children.Add(plus);
            bar.Children.Add(strip);
            // the strip gives way to the plus button when there are many tabs
            bar.SizeChanged += (s, e) => _tabScroll.MaxWidth = Math.Max(60, bar.ActualWidth - 24 - 21 - 138 - 30 - 38 - 60);
            return bar;
        }

        void BuildStatus()
        {
            _status.Children.Clear();
            void left(UIElement e) => _status.Children.Add(e.DockTo(Dock.Left));
            void right(UIElement e) => _status.Children.Add(e.DockTo(Dock.Right));
            Button b(TextBlock t, string tip, Action<Button> click)
            {
                var x = new Button { Content = t, Style = Ui.Find("Flat"), Padding = new Thickness(10, 0, 10, 0), Focusable = false, ToolTip = tip, Height = 24 };
                x.Click += (s, e) => click(x);
                return x;
            }
            foreach (var t in new[] { _stLang, _stErr, _stMsg, _stZoom, _stEnc, _stEol, _stTab, _stLines, _stPos })
                if (t.Parent is ContentControl p) p.Content = null;
                else if (t.Parent is Panel q) q.Children.Remove(t);
            left(b(_stLang, Loc.T("st.lang"), x => OpenMenu(LanguageMenu(), x)));
            _errButton = b(_stErr, "", x => OnErrorButton());
            left(_errButton);
            _stMsg.Margin = new Thickness(10, 0, 10, 0);
            left(_stMsg);
            right(b(_stZoom, Loc.T("st.zoom"), x => Run("zoom0")));
            right(b(_stEnc, Loc.T("st.enc"), x => OpenMenu(EncodingMenu(), x)));
            right(b(_stEol, Loc.T("st.eol"), x => OpenMenu(EolMenu(), x)));
            right(b(_stTab, Loc.T("st.tab"), x => OpenMenu(TabMenu(), x)));
            right(b(_stLines, Loc.T("st.lines"), x => Run("goto")));
            right(b(_stPos, Loc.T("st.pos"), x => Run("goto")));
        }

        void OpenMenu(ContextMenu m, UIElement at, PlacementMode mode = PlacementMode.Top)
        {
            m.PlacementTarget = at;
            m.Placement = mode;
            m.IsOpen = true;
        }

        void OnState()
        {
            bool max = WindowState == WindowState.Maximized;
            var b = SystemParameters.WindowResizeBorderThickness;
            _root.Margin = max && WindowStyle != WindowStyle.None ? new Thickness(b.Left + 4, b.Top + 4, b.Right + 4, b.Bottom + 4) : new Thickness(0);
            _maxIcon.Text = max ? Fa.WindowRestore : Fa.Square;
        }

        bool _full;
        WindowState _before;

        void FullScreen()
        {
            _full = !_full;
            if (_full) { _before = WindowState; WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; WindowState = WindowState.Maximized; }
            else { WindowState = WindowState.Normal; WindowStyle = WindowStyle.SingleBorderWindow; WindowState = _before; }
            _root.RowDefinitions[0].Height = new GridLength(_full ? 0 : 44);
            _root.RowDefinitions[4].Height = new GridLength(_full ? 0 : 26);
            BuildBars();
            OnState();
        }

        // ------------------------------------------------------------------ messages of Windows

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Native.WM_NOTIFY && _ready)
            {
                var from = Marshal.ReadIntPtr(l);
                if (from == _ed1.Sci.Handle || from == _ed2.Sci.Handle)
                {
                    var n = Marshal.PtrToStructure<SCNotification>(l);
                    OnNotify(from == _ed1.Sci.Handle ? _ed1 : _ed2, ref n);
                    handled = true;
                }
            }
            else if (msg == Native.WM_SETTINGCHANGE && S.Theme == "system" && l != IntPtr.Zero && Marshal.PtrToStringUni(l) == "ImmersiveColorSet")
                Dispatcher.BeginInvoke(new Action(ApplyTheme), DispatcherPriority.Background);
            return IntPtr.Zero;
        }

        /// <summary>Shortcuts work wherever the focus is; the other keys go to Scintilla past WPF, which would take Tab and the arrows for itself.</summary>
        void OnMessage(ref MSG m, ref bool handled)
        {
            if (handled || !_ready || m.message < Native.WM_KEYDOWN || m.message > 0x109) return;
            if (Native.GetAncestor(m.hwnd, 2) != Hwnd) return;
            if (_term?.HasFocus == true && (m.message == Native.WM_KEYDOWN || m.message == Native.WM_SYSKEYDOWN) && !ForWindow((int)(long)m.wParam, Mods())) return;
            bool ed = m.hwnd == _ed1.Sci.Handle || m.hwnd == _ed2.Sci.Handle;
            if (m.message == Native.WM_KEYDOWN || m.message == Native.WM_SYSKEYDOWN)
            {
                int vk = (int)(long)m.wParam;
                if (OnKey(vk, Mods(), ed)) { handled = true; return; }
            }
            if (!ed) return;
            if (m.message == Native.WM_CHAR && ((long)m.wParam < 32 || (long)m.wParam == 127)) { handled = true; return; }      // Ctrl+letter is not a character
            if (m.message == Native.WM_KEYDOWN || m.message == Native.WM_KEYUP || m.message == Native.WM_CHAR ||
                m.message == Native.WM_SYSKEYDOWN && Mods() == (ModAlt | ModShift))
            {
                Native.TranslateMessage(ref m);
                Native.DispatchMessage(ref m);
                handled = true;
            }
        }

        /// <summary>A terminal takes nearly every key for itself; these stay with the window.</summary>
        bool ForWindow(int vk, int mods) => _cmd["terminal"].Vk == vk && _cmd["terminal"].Mods == mods || vk == 0x09 && (mods & ModCtrl) != 0 || mods == (ModCtrl | ModShift) && vk >= 'A' && vk <= 'Z' && vk != 'C' && vk != 'V' || vk >= 0x74 && vk <= 0x7B && _dbg != null;

        const int ModCtrl = 1, ModShift = 2, ModAlt = 4;
        static int Mods() => (Native.GetKeyState(0x11) < 0 ? ModCtrl : 0) | (Native.GetKeyState(0x10) < 0 ? ModShift : 0) | (Native.GetKeyState(0x12) < 0 ? ModAlt : 0)
                          | (Native.GetKeyState(0xA5) < 0 && Native.GetKeyState(0x11) < 0 ? 8 : 0);      // AltGr types letters (ś, €): never a shortcut

        // ------------------------------------------------------------------ start

        void EditorsReady()
        {
            foreach (var e in new[] { _ed1, _ed2, _map })
            {
                EditorStyle.Init(e.Sci, e.Mini);
                e.Menu = EditorMenu;
            }
            StickyReady();
            _sticky.Visibility = Visibility.Collapsed;
            _map.MiniDrag = MapDrag;
            _map.MiniWheel = w => Native.SendMessage(_view.Sci.Handle, Native.WM_MOUSEWHEEL, w, IntPtr.Zero);
            _ed2.Visibility = Visibility.Collapsed;
            _mapBox.Visibility = S.MiniMap ? Visibility.Visible : Visibility.Collapsed;
            _ready = true;
            LoadSnippets();
            RestoreSession();
            OpenArgs(_startArgs);
            if (_docs.Count == 0) NewDoc();
            if (_view.Doc == null) Show(_docs[Math.Min(_docs.Count - 1, Math.Max(0, _activeAtStart))]);
            _view.FocusEditor();
            StartMs = (long)(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            _started = true;
            if (!App.SelfTestMode) Dispatcher.BeginInvoke(new Action(() => { LoadTree(); if (S.SideView == "git" && S.SidePanel) { var _ = LoadGit(); } AutoUpdate(); }), DispatcherPriority.ApplicationIdle);
        }

        public long StartMs;
        public bool IsStarted => _started;

        public void Started(List<string> args) => _startArgs = args;

        /// <summary>Files from a second start of the program.</summary>
        public void FromOutside(List<string> args)
        {
            if (WindowState == WindowState.Minimized) WindowState = S.Maximized ? WindowState.Maximized : WindowState.Normal;
            Activate();
            Native.SetForegroundWindow(Hwnd);
            if (_ready) OpenArgs(args); else _startArgs.AddRange(args);
        }

        void OpenArgs(List<string> args)
        {
            int line = 0;
            foreach (var a in args)
            {
                if (a.StartsWith("-n", StringComparison.Ordinal) && int.TryParse(a.Substring(2), out var n)) line = n;
                else if (a.StartsWith("-")) continue;
                else if (Directory.Exists(a)) SetFolder(a);
                else
                {
                    var d = Open(a);
                    if (d != null && line > 0) _view.Sci.GoToLine(line - 1);
                }
            }
        }

        // ------------------------------------------------------------------ theme, language

        public void ApplyTheme()
        {
            Ui.SetTheme(ThemeDef.Pick(S.Theme, App.SystemDark()));
            Native.Frame(Hwnd, Ui.Theme.Dark);
            Restyle();
        }

        public void Restyle()
        {
            if (!_ready) return;
            foreach (var e in new[] { _ed1, _ed2, _map })
                EditorStyle.Apply(e.Sci, Ui.Theme, e.Doc?.Lang ?? Languages.Plain, S, e.Mini);
            _mapBox.Visibility = S.MiniMap ? Visibility.Visible : Visibility.Collapsed;
            foreach (var t in _terms) t.Restyle();
            _stickyKey = "?";
            UpdateMap();
            UpdateSticky();
            UpdateStatus();
        }

        /// <summary>Everything that has text in it is built again.</summary>
        public void ApplyLanguage()
        {
            Loc.SetLanguage(S.Language);
            _root.Children.RemoveAt(0);
            _tabScroll.Content = null;
            if (_tabScroll.Parent is Panel p) p.Children.Remove(_tabScroll);
            if (_maxIcon.Parent is ContentControl cc) cc.Content = null;
            _root.Children.Insert(0, BuildTitle().At(0));
            BuildCommands();
            BuildStatus();
            BuildBars();
            var rail = _body.Children[0];
            _body.Children.RemoveAt(0);
            _body.Children.Insert(0, BuildRail().At(0, 0));
            _side.Child = BuildSide();
            _findRow.Child = BuildFind();
            _results.Child = BuildResults();
            LoadTree();
            ShowSide();
            UpdateStatus();
        }

        // ------------------------------------------------------------------ information bar

        /// <summary>A line above the text with buttons instead of a window that stops the work.</summary>
        public Border Info(string text, params (string title, Action act)[] buttons)
        {
            var row = new DockPanel { Margin = new Thickness(12, 5, 6, 5) };
            var box = new Border { Child = row }.Bg("selected").Line(new Thickness(0, 0, 0, 1));
            void close() => _infos.Children.Remove(box);
            row.Children.Add(Ui.Icon(Fa.CircleInfo, "accent", 14).DockTo(Dock.Left));
            row.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("close"), close, 12, 28, 26).DockTo(Dock.Right));
            foreach (var b in buttons.Reverse())
            {
                var x = Ui.TextButton(b.title, () => { close(); b.act(); });
                x.Height = 26;
                row.Children.Add(x.DockTo(Dock.Right));
            }
            var t = Ui.Label(text);
            t.Margin = new Thickness(10, 0, 0, 0);
            t.TextWrapping = TextWrapping.Wrap;
            row.Children.Add(t);
            while (_infos.Children.Count >= 3) _infos.Children.RemoveAt(0);
            _infos.Children.Add(box);
            return box;
        }

        /// <summary>A short message in the status bar.</summary>
        public void Say(string text)
        {
            _stMsg.Text = text;
            _msgTimer.Stop();
            _msgTimer.Start();
        }

        // ------------------------------------------------------------------ files and text dropped on the window

        void OnDragOver(object s, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy
                      : e.Data.GetDataPresent(DataFormats.UnicodeText) && _ready && OverEditor() != null ? ((e.KeyStates & DragDropKeyStates.ControlKey) != 0 ? DragDropEffects.Copy : DragDropEffects.Move)
                      : e.Data.GetDataPresent(typeof(Doc)) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }

        EditorView? OverEditor()
        {
            Native.GetCursorPos(out var p);
            foreach (var v in new[] { _ed1, _ed2 })
                if (v.IsVisible && Native.GetWindowRect(v.Sci.Handle, out var r) && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return v;
            return null;
        }

        void OnDrop(object s, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                Dispatcher.BeginInvoke(new Action(() => { Activate(); OpenArgs(files.Where(f => !f.StartsWith("-")).ToList()); }));
                return;
            }
            var v = OverEditor();
            if (v == null || !(e.Data.GetData(DataFormats.UnicodeText) is string text) || v.Doc == null || v.Doc.ReadOnly) return;
            Native.GetCursorPos(out var p);
            Native.ScreenToClient(v.Sci.Handle, ref p);
            int pos = v.Sci.Int(M.PositionFromPoint, p.X, p.Y);
            // dropped into the selection that is being dragged: nothing moves
            if (v.Sci.HasSelection && pos >= v.Sci.SelStart && pos <= v.Sci.SelEnd) { e.Effects = DragDropEffects.None; return; }
            v.Sci.Str(M.InsertText, pos, text.Replace("\0", ""));
        }
    }
}
