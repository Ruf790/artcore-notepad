using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    sealed class CompareSide
    {
        public string Title, Text;
        public Language Lang;
        /// <summary>Null = this side cannot be changed (a version from the past, a file on a server).</summary>
        public Action<string>? Set;
        public CompareSide(string title, string text, Language lang, Action<string>? set = null) { Title = title; Text = text; Lang = lang; Set = set; }
    }

    /// <summary>Two texts side by side: the same lines stand opposite each other, empty places are filled.</summary>
    sealed class CompareWindow : Window
    {
        readonly CompareSide[] _side;
        readonly EditorView[] _ed = { new EditorView(false), new EditorView(false) };
        readonly TextBlock _count = Ui.Label("", "muted");
        readonly StackPanel _take = new StackPanel { Orientation = Orientation.Horizontal };
        bool _space, _sync, _ready;
        /// <summary>First row and number of rows of every difference, and the difference itself.</summary>
        readonly List<(int row, int rows, Hunk h)> _blocks = new List<(int, int, Hunk)>();
        List<string>[] _lines = new List<string>[2];
        int _at = -1;
        IntPtr _hwnd;
        const int Changed = 5, Only = 6, Fill = 7, Word = 13;

        /// <summary>accept = the right side is a proposal: taken as a whole (true = done) or left.</summary>
        public CompareWindow(Window owner, CompareSide left, CompareSide right, Func<bool>? accept = null)
        {
            _side = new[] { left, right };
            Title = Loc.T("cmp.title", left.Title, right.Title);
            Width = Math.Min(1400, SystemParameters.WorkArea.Width - 60);
            Height = Math.Min(860, SystemParameters.WorkArea.Height - 60);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Owner = owner;
            ShowInTaskbar = true;
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
            Icon = owner.Icon;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(BackgroundProperty, "c.window");
            SetResourceReference(ForegroundProperty, "c.text");
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 42, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });

            var root = new DockPanel();
            var bar = new DockPanel { Height = 44, LastChildFill = true }.Bg("chrome");
            var close = new Button { Content = Ui.Icon(Fa.Xmark, "muted", 14), Width = 46, Height = 44, Focusable = false, Style = Ui.Find("CaptionClose") }.InChrome();
            close.Click += (s, e) => Close();
            bar.Children.Add(close.DockTo(Dock.Right));
            var max = new Button { Content = Ui.Icon(Fa.Square, "muted", 11), Width = 46, Height = 44, Focusable = false, Style = Ui.Find("Caption") }.InChrome();
            max.Click += (s, e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            bar.Children.Add(max.DockTo(Dock.Right));
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) }.InChrome();
            tools.Children.Add(Ui.IconButton(Fa.ArrowUp, Loc.T("cmp.prev") + " (F7)", () => Go(-1)));
            tools.Children.Add(Ui.IconButton(Fa.ArrowDown, Loc.T("cmp.next") + " (F8)", () => Go(1)));
            if (accept != null)
            {
                Accept = () => { if (accept()) Close(); };
                var yes = Ui.TextButton(Loc.T("cmp.accept"), () => Accept(), true);
                var no = Ui.TextButton(Loc.T("cmp.reject"), Close);
                foreach (var b in new[] { yes, no }) { b.Height = 28; b.Margin = new Thickness(8, 0, 0, 0); b.Focusable = false; tools.Children.Add(b); }
                yes.ToolTip = "Ctrl+Enter";
                no.ToolTip = "Esc";
            }
            _count.Margin = new Thickness(10, 0, 14, 0);
            tools.Children.Add(_count);
            tools.Children.Add(_take);
            tools.Children.Add(Ui.Toggle(Loc.T("cmp.space"), Loc.T("cmp.spaceTip"), false, on => { _space = on; Fill_(); }, 170, 28));
            bar.Children.Add(tools);
            root.Children.Add(bar.DockTo(Dock.Top));

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 2; i++)
            {
                var p = new DockPanel();
                var t = Ui.Label(_side[i].Title, "text", 12.5);
                t.Margin = new Thickness(14, 0, 8, 0);
                t.ToolTip = _side[i].Title;
                p.Children.Add(new Border { Height = 30, Child = t }.Bg("panel").Line(new Thickness(0, 0, 0, 1)).DockTo(Dock.Top));
                p.Children.Add(_ed[i]);
                g.Children.Add(p.At(0, i * 2));
            }
            g.Children.Add(new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, Focusable = false }.Bg("border").At(0, 1));
            root.Children.Add(g);
            Content = root;

            if (_side.Any(s => s.Set != null))
            {
                if (_side[1].Set != null) _take.Children.Add(Button(Fa.ArrowRight, "cmp.right", () => Take(0)));
                if (_side[0].Set != null) _take.Children.Add(Button(Fa.ArrowLeft, "cmp.left", () => Take(1)));
                if (_side[1].Set != null && _side[0].Set == null) _take.Children.Add(Button(Fa.ClockRotateLeft, "cmp.allRight", () => { _side[1].Text = _side[0].Text; _side[1].Set!(_side[1].Text); Fill_(); }));
            }
            SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(_hwnd)!.AddHook(Hook);
                Native.Frame(_hwnd, Ui.Theme.Dark);
            };
            int wait = 2;
            foreach (var v in _ed) v.Ready += () => { if (--wait == 0) Start(); };
            StateChanged += (s, e) => root.Margin = WindowState == WindowState.Maximized ? new Thickness(8) : new Thickness(0);
            ComponentDispatcher.ThreadFilterMessage += OnMessage;
            Closed += (s, e) => { ComponentDispatcher.ThreadFilterMessage -= OnMessage; owner.Activate(); };
        }

        public Action? Accept;

        static Button Button(string icon, string key, Action a)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(icon, "accent", 12));
            row.Children.Add(new TextBlock { Text = Loc.T(key), Margin = new Thickness(7, 0, 0, 0) });
            var b = new Button { Content = row, Style = Ui.Find("Flat"), Padding = new Thickness(9, 0, 9, 0), Height = 30, Focusable = false, ToolTip = Loc.T(key + "Tip") };
            b.Click += (s, e) => a();
            return b;
        }

        void OnMessage(ref MSG m, ref bool handled)
        {
            if (handled || !_ready || m.message != Native.WM_KEYDOWN && m.message != Native.WM_CHAR && m.message != Native.WM_KEYUP || Native.GetAncestor(m.hwnd, 2) != _hwnd) return;
            if (m.message == Native.WM_KEYDOWN)
            {
                int vk = (int)(long)m.wParam;
                if (vk == 0x1B) { handled = true; Dispatcher.BeginInvoke(new Action(Close)); return; }
                if (vk == 0x0D && Accept != null && Native.GetKeyState(0x11) < 0) { handled = true; Dispatcher.BeginInvoke(Accept); return; }
                if (vk == 0x76 || vk == 0x77) { handled = true; Go(vk == 0x76 ? -1 : 1); return; }
            }
            if (m.hwnd != _ed[0].Sci.Handle && m.hwnd != _ed[1].Sci.Handle) return;
            Native.TranslateMessage(ref m);
            Native.DispatchMessage(ref m);
            handled = true;
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != Native.WM_NOTIFY || !_ready) return IntPtr.Zero;
            var from = Marshal.ReadIntPtr(l);
            int i = from == _ed[0].Sci.Handle ? 0 : from == _ed[1].Sci.Handle ? 1 : -1;
            if (i < 0) return IntPtr.Zero;
            var n = Marshal.PtrToStructure<SCNotification>(l);
            handled = true;
            if (n.code == C.SCN_UPDATEUI && !_sync && (n.updated & (C.SC_UPDATE_V_SCROLL | C.SC_UPDATE_H_SCROLL)) != 0)
            {
                _sync = true;
                var a = _ed[i].Sci;
                var b = _ed[1 - i].Sci;
                // setting the same offset is reported as a scroll too: without the check both sides answer each other for ever
                int line = a.Int(M.GetFirstVisibleLine), x = a.Int(M.GetXOffset);
                if (b.Int(M.GetFirstVisibleLine) != line) b.Call(M.SetFirstVisibleLine, line);
                if (b.Int(M.GetXOffset) != x) b.Call(M.SetXOffset, x);
                _sync = false;
            }
            return IntPtr.Zero;
        }

        void Start()
        {
            var o = App.Settings;
            foreach (var v in _ed)
            {
                int i = Array.IndexOf(_ed, v);
                var s = v.Sci;
                var t = Ui.Theme;
                EditorStyle.Init(s, false);
                EditorStyle.Document(s, new Doc { Lang = _side[i].Lang, TabSize = o.TabSize }, o, _side[i].Text.Length > 4 << 20);
                EditorStyle.Apply(s, t, _side[i].Lang, o, false);
                s.Call(M.SetWrapMode, C.SC_WRAP_NONE);
                s.Call(M.SetMarginWidthN, EditorStyle.MarginMarks, 0);
                s.Call(M.SetMarginWidthN, EditorStyle.MarginChanges, 0);
                s.Call(M.SetMarginWidthN, EditorStyle.MarginFold, 0);
                s.Call(M.SetMarginTypeN, EditorStyle.MarginLines, C.SC_MARGIN_RTEXT);
                s.Call(M.SetMultipleSelection, 0);
                int tint(string key, double k)
                {
                    int e = t["editor"], x = t[key], r = 0;
                    for (int sh = 0; sh <= 16; sh += 8) r |= (int)((e >> sh & 255) * (1 - k) + (x >> sh & 255) * k) << sh;
                    return SciWindow.Bgr(r);
                }
                s.Call(M.MarkerDefine, Changed, C.SC_MARK_BACKGROUND);
                s.Call(M.MarkerSetBack, Changed, tint("changed", 0.16));
                s.Call(M.MarkerDefine, Only, C.SC_MARK_BACKGROUND);
                s.Call(M.MarkerSetBack, Only, tint(i == 0 ? "error" : "saved", 0.2));
                s.Call(M.MarkerDefine, Fill, C.SC_MARK_BACKGROUND);
                s.Call(M.MarkerSetBack, Fill, tint("muted", 0.12));
                s.Call(M.IndicSetStyle, Word, C.INDIC_STRAIGHTBOX);
                s.Call(M.IndicSetUnder, Word, 1);
                s.Call(M.IndicSetFore, Word, SciWindow.Bgr(t["changed"]));
                s.Call(M.IndicSetAlpha, Word, 90);
                s.Call(M.IndicSetOutlineAlpha, Word, 0);
            }
            _ready = true;
            Fill_();
            Go(1);
            _ed[1].FocusEditor();
        }

        void Fill_()
        {
            for (int i = 0; i < 2; i++) _lines[i] = LineOps.Split(_side[i].Text);
            var hunks = Diff.Lines(_lines[0], _lines[1], _space);
            var text = new[] { new StringBuilder(), new StringBuilder() };
            var no = new[] { new List<int>(), new List<int>() };
            _blocks.Clear();
            int pa = 0;
            int pb = 0, row = 0;
            void same(int to) { for (; pa < to; pa++, pb++, row++) { text[0].Append(_lines[0][pa]).Append('\n'); text[1].Append(_lines[1][pb]).Append('\n'); no[0].Add(pa + 1); no[1].Add(pb + 1); } }
            foreach (var h in hunks)
            {
                same(h.A);
                int n = Math.Max(h.CountA, h.CountB);
                _blocks.Add((row, n, h));
                for (int k = 0; k < n; k++, row++)
                {
                    if (k < h.CountA) { text[0].Append(_lines[0][h.A + k]); no[0].Add(h.A + k + 1); } else no[0].Add(0);
                    if (k < h.CountB) { text[1].Append(_lines[1][h.B + k]); no[1].Add(h.B + k + 1); } else no[1].Add(0);
                    text[0].Append('\n');
                    text[1].Append('\n');
                }
                pa = h.A + h.CountA;
                pb = h.B + h.CountB;
            }
            same(_lines[0].Count);
            int first = _ed[0].Sci.Int(M.GetFirstVisibleLine);
            _sync = true;
            for (int i = 0; i < 2; i++)
            {
                var s = _ed[i].Sci;
                s.Call(M.SetReadOnly, 0);
                s.Call(M.MarkerDeleteAll, -1);
                s.Load(text[i].ToString().TrimEnd('\n'));
                for (int l = 0; l < no[i].Count; l++)
                {
                    if (no[i][l] > 0) s.Str(M.MarginSetText, l, no[i][l] + " ");
                    s.Call(M.MarginSetStyle, l, C.STYLE_LINENUMBER);
                }
                s.Call(M.SetMarginWidthN, EditorStyle.MarginLines, s.Str(M.TextWidth, C.STYLE_LINENUMBER, new string('9', Math.Max(4, _lines[i].Count.ToString().Length + 1)) + " "));
            }
            foreach (var b in _blocks)
                for (int k = 0; k < b.rows; k++)
                {
                    bool l = k < b.h.CountA, r = k < b.h.CountB;
                    _ed[0].Sci.Call(M.MarkerAdd, b.row + k, l ? r ? Changed : Only : Fill);
                    _ed[1].Sci.Call(M.MarkerAdd, b.row + k, r ? l ? Changed : Only : Fill);
                    if (!l || !r) continue;
                    string x = _lines[0][b.h.A + k], y = _lines[1][b.h.B + k];
                    var d = Diff.Inside(x, y);
                    foreach (var q in new[] { (0, x, d.lenA), (1, y, d.lenB) })
                    {
                        var s = _ed[q.Item1].Sci;
                        int at = s.LineStart(b.row + k) + Encoding.UTF8.GetByteCount(x.Substring(0, d.start));
                        s.Call(M.SetIndicatorCurrent, Word);
                        if (q.Item3 > 0) s.Call(M.IndicatorFillRange, at, Encoding.UTF8.GetByteCount(q.Item2.Substring(d.start, q.Item3)));
                    }
                }
            foreach (var v in _ed) { v.Sci.Call(M.SetReadOnly, 1); v.Sci.Call(M.SetFirstVisibleLine, first); }
            _sync = false;
            if (_at >= _blocks.Count) _at = _blocks.Count - 1;
            Count();
        }

        void Count()
        {
            _count.Text = _blocks.Count == 0 ? Loc.T("cmp.same") : _at < 0 ? Loc.Plural("cmp.count", _blocks.Count) : Loc.T("cmp.nOfM", _at + 1, _blocks.Count);
            _take.IsEnabled = _blocks.Count > 0;
            _take.Opacity = _blocks.Count > 0 ? 1 : 0.4;
        }

        public int Differences => _blocks.Count;

        public void Go(int dir)
        {
            if (_blocks.Count == 0) return;
            _at = _at < 0 ? (dir > 0 ? 0 : _blocks.Count - 1) : Math.Max(0, Math.Min(_blocks.Count - 1, _at + dir));
            var b = _blocks[_at];
            int page = _ed[0].Sci.Int(M.LinesOnScreen);
            foreach (var v in _ed)
            {
                v.Sci.Call(M.GotoLine, b.row);
                v.Sci.Call(M.SetFirstVisibleLine, Math.Max(0, b.row - Math.Max(2, (page - b.rows) / 3)));
            }
            Count();
        }

        /// <summary>The current difference is taken from this side into the other one.</summary>
        public void Take(int from)
        {
            if (_blocks.Count == 0) return;
            if (_at < 0) _at = 0;
            var h = _blocks[_at].h;
            int to = 1 - from;
            if (_side[to].Set == null) return;
            var nl = TextFile.EolString(TextFile.DetectEol(_side[to].Text, TextFile.DetectEol(_side[from].Text, Eol.CrLf)));
            var r = _lines[to].ToList();
            int at = to == 0 ? h.A : h.B, n = to == 0 ? h.CountA : h.CountB;
            r.RemoveRange(at, n);
            r.InsertRange(at, _lines[from].Skip(from == 0 ? h.A : h.B).Take(from == 0 ? h.CountA : h.CountB));
            _side[to].Text = string.Join(nl, r);
            _side[to].Set!(_side[to].Text);
            Fill_();
            if (_at >= 0) Go(0);
        }
    }
}
