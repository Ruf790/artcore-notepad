using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ArtCore.Notepad.Core;
using Microsoft.Win32.SafeHandles;

namespace ArtCore.Notepad
{
    /// <summary>What a terminal talks with: a program here or a shell of a server.</summary>
    interface ITermLink : IDisposable
    {
        void Write(string s);
        void Resize(int cols, int rows);
        bool Running { get; }
    }

    /// <summary>The shell of a server over SSH.</summary>
    sealed class SshShell : ITermLink
    {
        readonly SshLink _l;
        readonly Renci.SshNet.ShellStream _s;
        readonly BlockingCollection<byte[]> _out = new BlockingCollection<byte[]>();
        volatile bool _closed;

        public SshShell(SshLink l, int cols, int rows, Action<string> output, Action exited, string folder)
        {
            _l = l;
            _s = l.Client.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 0, 0, 65536);
            var d = new UTF8Encoding(false).GetDecoder();
            _s.DataReceived += (o, e) => { string t; lock (d) { var c = new char[e.Data.Length + 2]; int n = d.GetChars(e.Data, 0, e.Data.Length, c, 0); t = new string(c, 0, n); } if (t.Length > 0) output(t); };
            _s.Closed += (o, e) => { if (_closed) return; _closed = true; exited(); };
            new Thread(() =>
            {
                try { foreach (var b in _out.GetConsumingEnumerable()) { _s.Write(b, 0, b.Length); _s.Flush(); } }
                catch (Exception ex) when (SshRemote.Fails(ex) || ex is ObjectDisposedException) { if (!_closed) { _closed = true; exited(); } }
            }) { IsBackground = true, Name = "ssh" }.Start();
            if (folder.Length > 1) Write("cd '" + folder.Replace("'", "'\\''") + "'\r");
        }

        public void Write(string s) { if (!_out.IsAddingCompleted) _out.Add(new UTF8Encoding(false).GetBytes(s)); }
        public void Resize(int cols, int rows) { try { _s.ChangeWindowSize((uint)cols, (uint)rows, 0, 0); } catch (Exception ex) when (SshRemote.Fails(ex) || ex is ObjectDisposedException) { } }
        public bool Running => !_closed && _l.Connected;
        public void Dispose() { _closed = true; _out.CompleteAdding(); Task.Run(() => { try { _s.Dispose(); } catch (Exception ex) when (SshRemote.Fails(ex) || ex is ObjectDisposedException) { } _l.Dispose(); }); }
    }

    /// <summary>A console program behind the pseudo console of Windows (10 version 1809 and newer).</summary>
    sealed class ConPty : ITermLink
    {
        [StructLayout(LayoutKind.Sequential)] struct COORD { public short X, Y; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string? r1, desktop, title; public int x, y, w, h, cw, ch, fill, flags; public short show, r2; public IntPtr r3, hIn, hOut, hErr;
        }
        [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO s; public IntPtr attributes; }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr process, thread; public int pid, tid; }

        [DllImport("kernel32.dll")] static extern int CreatePseudoConsole(COORD size, SafeFileHandle input, SafeFileHandle output, int flags, out IntPtr pc);
        [DllImport("kernel32.dll")] static extern int ResizePseudoConsole(IntPtr pc, COORD size);
        [DllImport("kernel32.dll")] static extern void ClosePseudoConsole(IntPtr pc);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr attributes, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, int flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);
        [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessW(string? app, StringBuilder command, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr environment, string? dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern int WaitForSingleObject(IntPtr h, int ms);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);

        IntPtr _pc;
        readonly IntPtr _process;
        readonly FileStream _in, _out;
        readonly object _lock = new object();
        public int Pid { get; }

        public ConPty(string command, string dir, int cols, int rows, Action<string> output, Action exited)
        {
            if (!CreatePipe(out var inRead, out var inWrite, IntPtr.Zero, 0) || !CreatePipe(out var outRead, out var outWrite, IntPtr.Zero, 0)) throw new Win32Exception();
            int hr = CreatePseudoConsole(new COORD { X = (short)cols, Y = (short)rows }, inRead, outWrite, 0, out _pc);
            if (hr != 0) throw new Win32Exception(hr);
            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            var list = Marshal.AllocHGlobal(size);
            try
            {
                if (!InitializeProcThreadAttributeList(list, 1, 0, ref size) || !UpdateProcThreadAttribute(list, 0, (IntPtr)0x20016, _pc, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();
                var si = new STARTUPINFOEX { attributes = list };
                si.s.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
                si.s.flags = 0x100;                 // empty standard handles: the child must not get the ones of this program
                if (!CreateProcessW(null, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, false, 0x80000, IntPtr.Zero, dir, ref si, out var pi)) { var ex = new Win32Exception(); ClosePseudoConsole(_pc); throw ex; }
                CloseHandle(pi.thread);
                _process = pi.process;
                Pid = pi.pid;
                DeleteProcThreadAttributeList(list);
            }
            finally { Marshal.FreeHGlobal(list); inRead.Dispose(); outWrite.Dispose(); }
            _in = new FileStream(inWrite, FileAccess.Write, 1);
            _out = new FileStream(outRead, FileAccess.Read, 1);
            new Thread(() =>
            {
                var d = new UTF8Encoding(false).GetDecoder();
                var b = new byte[16384];
                var c = new char[16386];
                try { int n; while ((n = _out.Read(b, 0, b.Length)) > 0) { int k = d.GetChars(b, 0, n, c, 0); if (k > 0) output(new string(c, 0, k)); } }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException) { }
            }) { IsBackground = true, Name = "terminal" }.Start();
            new Thread(() => { WaitForSingleObject(_process, -1); Thread.Sleep(100); exited(); }) { IsBackground = true, Name = "terminal end" }.Start();
        }

        public void Write(string s)
        {
            var b = new UTF8Encoding(false).GetBytes(s);
            // a program that does not read must not stop the window
            Task.Run(() => { try { lock (_in) { _in.Write(b, 0, b.Length); _in.Flush(); } } catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { } });
        }

        public void Resize(int cols, int rows) { lock (_lock) if (_pc != IntPtr.Zero) ResizePseudoConsole(_pc, new COORD { X = (short)cols, Y = (short)rows }); }

        public bool Running => WaitForSingleObject(_process, 0) != 0;

        public void Dispose()
        {
            IntPtr pc;
            lock (_lock) { pc = _pc; _pc = IntPtr.Zero; }
            if (pc == IntPtr.Zero) return;
            // it waits until everything is read, so not here; its end is also the end of the programs in it
            var t = new Thread(() => { ClosePseudoConsole(pc); if (WaitForSingleObject(_process, 1500) != 0) TerminateProcess(_process, 1); try { _in.Dispose(); _out.Dispose(); } catch (IOException) { } }) { Name = "terminal close" };
            t.Start();
        }
    }

    /// <summary>Draws the screen of a terminal and sends it the keys.</summary>
    sealed class TerminalView : DockPanel
    {
        public string Title;
        public readonly string Kind;
        public TermScreen Screen { get; }
        ITermLink? _pty;
        readonly Canvas_ _canvas;
        readonly ScrollBar _bar = new ScrollBar { Orientation = Orientation.Vertical };
        readonly StringBuilder _pending = new StringBuilder();
        bool _posted;
        public bool Ended { get; private set; }
        public event Action? End;

        int _offset;                                  // lines scrolled back
        (int line, int col)? _selA, _selB;
        double _cw = 8, _ch = 16;
        static Settings S => App.Settings;

        public TerminalView(string title, string kind, Func<int, int, Action<string>, Action, ITermLink> start)
        {
            Title = title;
            Kind = kind;
            Screen = new TermScreen(100, 12) { Reply = s => _pty?.Write(s) };
            _canvas = new Canvas_(this) { Focusable = true, FocusVisualStyle = null, ClipToBounds = true, Cursor = Cursors.IBeam };
            InputMethod.SetIsInputMethodEnabled(_canvas, false);
            _bar.Scroll += (s, e) => { _offset = Screen.History - (int)_bar.Value; _canvas.InvalidateVisual(); };
            Children.Add(_bar.DockTo(Dock.Right));
            Children.Add(_canvas);
            Measure_();
            _pty = start(Screen.Cols, Screen.Rows, s =>
            {
                lock (_pending) { _pending.Append(s); if (_posted) return; _posted = true; }
                Dispatcher.BeginInvoke(new Action(Take), DispatcherPriority.Background);
            }, () => Dispatcher.BeginInvoke(new Action(() => { Take(); Ended = true; End?.Invoke(); }), DispatcherPriority.Background));
        }

        void Take()
        {
            string s;
            lock (_pending) { s = _pending.ToString(); _pending.Clear(); _posted = false; }
            if (s.Length == 0) return;
            int before = Screen.History;
            Screen.Write(s);
            // who has scrolled back goes on reading the same lines
            if (_offset > 0) _offset = Math.Max(0, Math.Min(Screen.History, _offset + Screen.History - before));
            Bar();
            _canvas.InvalidateVisual();
        }

        public bool Running => _pty != null && !Ended && _pty.Running;
        public bool HasFocus => _canvas.IsKeyboardFocused;
        public void TakeFocus() { Keyboard.Focus(_canvas); }
        public void Close() { _pty?.Dispose(); _pty = null; }
        public void Send(string s) { _offset = 0; _pty?.Write(s); }
        public void Restyle() { Measure_(); Fit(); _canvas.InvalidateVisual(); }

        void Bar()
        {
            _bar.Maximum = Screen.History;
            _bar.ViewportSize = _bar.LargeChange = Screen.Rows;
            _bar.SmallChange = 1;
            _bar.Value = Screen.History - _offset;
            _bar.Visibility = Screen.History > 0 ? Visibility.Visible : Visibility.Hidden;
        }

        Typeface _face = null!, _bold = null!;
        double Size => S.FontSize * 96 / 72.0;

        FormattedText Text(string s, Typeface f, Brush b) =>
#pragma warning disable CS0618
            new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, Size, b, null, TextFormattingMode.Display);
#pragma warning restore CS0618

        void Measure_()
        {
            _face = new Typeface(S.Font);
            _bold = new Typeface(new FontFamily(S.Font), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var t = Text(new string('W', 10), _face, Brushes.Black);
            _cw = t.WidthIncludingTrailingWhitespace / 10;
            _ch = Math.Ceiling(t.Height);
        }

        const double Pad = 8;

        void Fit()
        {
            if (_canvas.ActualWidth < 60 || _canvas.ActualHeight < 20) return;
            int c = Math.Max(10, (int)((_canvas.ActualWidth - Pad) / _cw)), r = Math.Max(2, (int)((_canvas.ActualHeight - 4) / _ch));
            if (c == Screen.Cols && r == Screen.Rows) return;
            Screen.Resize(c, r);
            _pty?.Resize(c, r);
            _offset = 0;
            Bar();
            _canvas.InvalidateVisual();
        }

        // Campbell of the Windows console, and a set that can be read on white
        static readonly int[] OnDark = { 0x4c4c4c, 0xe74856, 0x3fb950, 0xd7a53a, 0x4f8ff7, 0xc561d6, 0x3fb3c9, 0xcccccc, 0x8b8b8b, 0xff6b78, 0x56d364, 0xf2d06b, 0x79b0ff, 0xdb8bea, 0x66d9ea, 0xf2f2f2 };
        static readonly int[] OnLight = { 0x000000, 0xc01c28, 0x1f7a33, 0x8f6200, 0x0b4fc4, 0x8a2a9e, 0x0b6e80, 0x55606b, 0x6b7680, 0xd4453c, 0x2b8a3e, 0xa06c00, 0x2468d8, 0xa347b5, 0x0f8296, 0x1f2328 };

        readonly Dictionary<int, Brush> _brushes = new Dictionary<int, Brush>();
        bool _brushDark;

        Brush BrushOf(int c, string def)
        {
            if (c == -1) return Ui.Brush(Ui.Theme[def]);
            if (_brushDark != Ui.Theme.Dark) { _brushes.Clear(); _brushDark = Ui.Theme.Dark; }
            if (_brushes.TryGetValue(c, out var b)) return b;
            int rgb = (c & 1 << 24) != 0 ? c & 0xFFFFFF : c < 16 ? (Ui.Theme.Dark ? OnDark : OnLight)[c] : TermScreen.Palette(c);
            return _brushes[c] = Ui.Brush(rgb);
        }

        void Draw(DrawingContext g)
        {
            g.DrawRectangle(Ui.Brush(Ui.Theme["editor"]), null, new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight));
            int top = Screen.History - _offset;
            var sel = Ui.Brush(Ui.Theme["selection"]);
            for (int r = 0; r < Screen.Rows && top + r < Screen.Total; r++)
            {
                var l = Screen.Line(top + r);
                double y = 2 + r * _ch;
                int n = Math.Min(l.Length, Screen.Cols);
                for (int i = 0; i < n;)
                {
                    var c = l[i];
                    int e = i + 1;
                    bool odd = c.Ch > 0x2BFF;          // another font draws these: one by one, so that the columns stay
                    while (e < n && l[e].SameStyle(c) && (!odd && l[e].Ch <= 0x2BFF && l[e].Ch != 0 || l[e].Ch == 0)) e++;
                    int fg = c.Fg, bg = c.Bg;
                    if ((c.Attr & TermCell.Bold) != 0 && fg >= 0 && fg < 8) fg += 8;
                    var fb = BrushOf(fg, "text");
                    var bb = bg == -1 ? null : BrushOf(bg, "editor");
                    if ((c.Attr & TermCell.Inverse) != 0) { var k = fb; fb = bb ?? BrushOf(-1, "editor"); bb = k; }
                    double x = Pad + i * _cw;
                    if (bb != null) g.DrawRectangle(bb, null, new Rect(x, y, (e - i) * _cw, _ch));
                    for (int k = i; k < e && _selA != null && _selB != null; k++) if (Selected(top + r, k)) g.DrawRectangle(sel, null, new Rect(Pad + k * _cw, y, _cw, _ch));
                    var b = new StringBuilder();
                    for (int k = i; k < e; k++) if (l[k].Ch != 0) b.Append(char.ConvertFromUtf32(l[k].Ch));
                    var s = b.ToString();
                    if (s.Trim().Length > 0)
                    {
                        var t = Text(s, (c.Attr & TermCell.Bold) != 0 ? _bold : _face, fb);
                        if ((c.Attr & TermCell.Underline) != 0) t.SetTextDecorations(TextDecorations.Underline);
                        if ((c.Attr & TermCell.Strike) != 0) t.SetTextDecorations(TextDecorations.Strikethrough);
                        if ((c.Attr & TermCell.Italic) != 0) t.SetFontStyle(FontStyles.Italic);
                        bool dim = (c.Attr & TermCell.Dim) != 0;
                        if (dim) g.PushOpacity(0.6);
                        g.DrawText(t, new Point(x, y));
                        if (dim) g.Pop();
                    }
                    i = e;
                }
            }
            if (Screen.CursorVisible && _offset == 0 && !Ended)
            {
                var at = new Rect(Pad + Screen.X * _cw, 2 + Screen.Y * _ch, _cw, _ch);
                if (_canvas.IsKeyboardFocused) { g.PushOpacity(0.55); g.DrawRectangle(Ui.Brush(Ui.Theme["accent"]), null, at); g.Pop(); }
                else g.DrawRectangle(null, new Pen(Ui.Brush(Ui.Theme["muted"]), 1), new Rect(at.X + 0.5, at.Y + 0.5, at.Width - 1, at.Height - 1));
            }
        }

        // ------------------------------------------------------------------ selection

        bool Selected(int line, int col)
        {
            var a = _selA!.Value; var b = _selB!.Value;
            if (a.line > b.line || a.line == b.line && a.col > b.col) { var t = a; a = b; b = t; }
            return (line > a.line || line == a.line && col >= a.col) && (line < b.line || line == b.line && col < b.col);
        }

        bool HasSelection => _selA != null && _selB != null && _selA != _selB;

        public string SelectedText()
        {
            if (!HasSelection) return "";
            int x = Math.Min(_selA!.Value.line, _selB!.Value.line), y = Math.Min(Screen.Total - 1, Math.Max(_selA.Value.line, _selB.Value.line));
            return string.Join("\r\n", Enumerable.Range(x, y - x + 1).Select(l =>
            {
                var row = Screen.Line(l);
                return string.Concat(Enumerable.Range(0, row.Length).Where(c => row[c].Ch != 0 && Selected(l, c)).Select(c => char.ConvertFromUtf32(row[c].Ch))).TrimEnd();
            }));
        }

        void CopySelection()
        {
            var t = SelectedText();
            if (t.Length > 0) try { Clipboard.SetDataObject(t, true); } catch (COMException) { }      // another program holds the clipboard
            _selA = _selB = null;
            _canvas.InvalidateVisual();
        }

        public void Paste(string t)
        {
            t = t.Replace("\r\n", "\r").Replace('\n', '\r');
            if (t.TrimEnd('\r').Contains("\r") && !Screen.BracketedPaste)
            {
                if (Msg.Ask(Window.GetWindow(this)!, Loc.T("term.pasteAsk", t.TrimEnd('\r').Split('\r').Length), Loc.T("term.paste"), Loc.T("cancel")) != 0) return;
            }
            Send(Screen.BracketedPaste ? "\x1b[200~" + t.Replace("\x1b", "") + "\x1b[201~" : t);
        }

        void PasteClipboard() { try { if (Clipboard.ContainsText()) Paste(Clipboard.GetText()); } catch (COMException) { } }

        (int line, int col) At(Point p) => (Math.Max(0, Math.Min(Screen.Total - 1, Screen.History - _offset + (int)((p.Y - 2) / _ch))), Math.Max(0, Math.Min(Screen.Cols, (int)Math.Round((p.X - Pad) / _cw))));

        void Scroll(int lines) { _offset = Math.Max(0, Math.Min(Screen.History, _offset + lines)); Bar(); _canvas.InvalidateVisual(); }

        // ------------------------------------------------------------------ keys

        public static string? Sequence(Key k, ModifierKeys m, bool app)
        {
            int mod = 1 + ((m & ModifierKeys.Shift) != 0 ? 1 : 0) + ((m & ModifierKeys.Alt) != 0 ? 2 : 0) + ((m & ModifierKeys.Control) != 0 ? 4 : 0);
            string csi(string end) => mod > 1 ? "\x1b[1;" + mod + end : (app ? "\x1bO" : "\x1b[") + end;
            string tilde(int n) => "\x1b[" + n + (mod > 1 ? ";" + mod : "") + "~";
            switch (k)
            {
                case Key.Enter: return "\r";
                case Key.Back: return (m & ModifierKeys.Control) != 0 ? "\x17" : "\x7f";
                case Key.Tab: return (m & ModifierKeys.Shift) != 0 ? "\x1b[Z" : "\t";
                case Key.Escape: return "\x1b";
                case Key.Space: return (m & ModifierKeys.Control) != 0 ? "\0" : null;
                case Key.Up: return csi("A");
                case Key.Down: return csi("B");
                case Key.Right: return csi("C");
                case Key.Left: return csi("D");
                case Key.Home: return csi("H");
                case Key.End: return csi("F");
                case Key.Insert: return tilde(2);
                case Key.Delete: return tilde(3);
                case Key.PageUp: return tilde(5);
                case Key.PageDown: return tilde(6);
                case Key.F1: case Key.F2: case Key.F3: case Key.F4: return mod > 1 ? "\x1b[1;" + mod + "PQRS"[k - Key.F1] : "\x1bO" + "PQRS"[k - Key.F1];
                case Key.F5: return tilde(15);
            }
            if (k >= Key.F6 && k <= Key.F12) return tilde(new[] { 17, 18, 19, 20, 21, 23, 24 }[k - Key.F6]);
            if (k >= Key.A && k <= Key.Z)
            {
                if (m == ModifierKeys.Control) return ((char)(k - Key.A + 1)).ToString();
                if (m == ModifierKeys.Alt) return "\x1b" + (char)('a' + (k - Key.A));
            }
            return null;
        }

        void OnKey(KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            var m = Keyboard.Modifiers;
            if (k == Key.F4 && m == ModifierKeys.Alt) return;
            if (k == Key.C && (m == ModifierKeys.Control && HasSelection || m == (ModifierKeys.Control | ModifierKeys.Shift))) { CopySelection(); e.Handled = true; return; }
            if (k == Key.V && (m & ModifierKeys.Control) != 0 && (m & ModifierKeys.Alt) == 0 || k == Key.Insert && m == ModifierKeys.Shift) { PasteClipboard(); e.Handled = true; return; }
            if (m == ModifierKeys.Shift && (k == Key.PageUp || k == Key.PageDown)) { Scroll(k == Key.PageUp ? Screen.Rows - 1 : 1 - Screen.Rows); e.Handled = true; return; }
            // AltGr = Ctrl+Alt writes letters
            if (m == (ModifierKeys.Control | ModifierKeys.Alt)) return;
            var s = Sequence(k, m, Screen.AppKeys);
            if (s == null) return;
            e.Handled = true;
            if (Ended) { End?.Invoke(); return; }
            _selA = _selB = null;
            Send(s);
        }

        sealed class Canvas_ : FrameworkElement
        {
            readonly TerminalView _t;
            bool _drag;
            public Canvas_(TerminalView t)
            {
                _t = t;
                SizeChanged += (s, e) => _t.Fit();
                GotKeyboardFocus += (s, e) => InvalidateVisual();
                LostKeyboardFocus += (s, e) => InvalidateVisual();
            }
            protected override void OnRender(DrawingContext g) => _t.Draw(g);
            protected override void OnKeyDown(KeyEventArgs e) => _t.OnKey(e);
            protected override void OnTextInput(TextCompositionEventArgs e)
            {
                if (e.Text.Length > 0 && (e.Text[0] >= ' ' && e.Text[0] != 127)) { _t._selA = _t._selB = null; _t.Send(e.Text); e.Handled = true; }
            }
            protected override void OnMouseDown(MouseButtonEventArgs e)
            {
                _t.TakeFocus();
                e.Handled = true;
                if (e.ChangedButton == MouseButton.Right) { if (_t.HasSelection) _t.CopySelection(); else _t.PasteClipboard(); return; }
                if (e.ChangedButton != MouseButton.Left) return;
                var p = _t.At(e.GetPosition(this));
                if (e.ClickCount == 2)
                {
                    var l = _t.Screen.Text(p.line);
                    int a = Math.Min(p.col, l.Length), b = a;
                    bool w(char c) => !char.IsWhiteSpace(c) && "\"'()[]{}<>|,;".IndexOf(c) < 0;
                    while (a > 0 && w(l[a - 1])) a--;
                    while (b < l.Length && w(l[b])) b++;
                    _t._selA = (p.line, a);
                    _t._selB = (p.line, b);
                }
                else { _t._selA = _t._selB = p; _drag = true; CaptureMouse(); }
                InvalidateVisual();
            }
            protected override void OnMouseMove(MouseEventArgs e) { if (_drag) { _t._selB = _t.At(e.GetPosition(this)); InvalidateVisual(); } }
            protected override void OnMouseUp(MouseButtonEventArgs e) { if (_drag) { _drag = false; ReleaseMouseCapture(); } }
            protected override void OnMouseWheel(MouseWheelEventArgs e)
            {
                e.Handled = true;
                if (_t.Screen.Alt) for (int i = 0; i < 3; i++) _t.Send(Sequence(e.Delta > 0 ? Key.Up : Key.Down, ModifierKeys.None, _t.Screen.AppKeys)!);
                else _t.Scroll(e.Delta > 0 ? 3 : -3);
            }
        }
    }

    // The terminals under the text, beside the results of the search.
    sealed partial class MainWindow
    {
        readonly Grid _termHost = new Grid();
        readonly List<TerminalView> _terms = new List<TerminalView>();
        TerminalView? _term;
        StackPanel _botTabs = null!, _botTools = null!;
        string _bottom = "results";
        /// <summary>There are results that the user has not closed.</summary>
        bool _resOpen;

        /// <summary>The panel at the bottom: "results" or "terminal".</summary>
        void ShowBottom(string what, bool focus = false)
        {
            _bottom = what;
            bool t = what == "terminal" && _terms.Count > 0;
            if (what == "terminal" && !t || what == "db" && !_dbOpen || what == "log" && !_logOpen) _bottom = "results";
            Visibility on(string id) => _bottom == id ? Visibility.Visible : Visibility.Collapsed;
            _resList.Visibility = _resTitle.Visibility = on("results");
            _termHost.Visibility = on("terminal");
            _dbHost.Visibility = on("db");
            _logHost.Visibility = on("log");
            if (_bottom == "log") _logNew = 0;
            foreach (var x in _terms) x.Visibility = x == _term ? Visibility.Visible : Visibility.Collapsed;
            BottomTabs();
            if (_results.Visibility != Visibility.Visible)
            {
                _results.Visibility = _resSplit.Visibility = Visibility.Visible;
                _center.RowDefinitions[4].Height = new GridLength(S.ResultsHeight);
                _center.RowDefinitions[4].MinHeight = 60;
            }
            if (t && focus) Dispatcher.BeginInvoke(new Action(() => _term?.TakeFocus()), DispatcherPriority.Input);
        }

        void BottomTabs()
        {
            _botTabs.Children.Clear();
            _botTools.Children.Clear();
            void tab(string title, string icon, bool on, Action click, Action? close)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var i = Ui.Icon(icon, on ? "accent" : "muted", 11.5);
                i.Margin = new Thickness(0, 0, 7, 0);
                row.Children.Add(i);
                row.Children.Add(Ui.Label(title, on ? "text" : "muted", 12.5));
                if (close != null) { var x = Ui.IconButton(Fa.Xmark, Loc.T("close"), close, 10, 18, 18); x.Margin = new Thickness(6, 0, -4, 0); row.Children.Add(x); }
                var b = new Button { Content = row, Style = Ui.Find("Flat"), Padding = new Thickness(10, 0, 10, 0), Height = 26, Focusable = false, Margin = new Thickness(0, 0, 2, 0) };
                if (on) b.Bg("selected");
                b.Click += (s, e) => { if (e.OriginalSource == b) click(); };
                _botTabs.Children.Add(b);
            }
            if (_resOpen) tab(Loc.T("results"), Fa.MagnifyingGlass, _bottom == "results", () => ShowBottom("results"), null);
            foreach (var t in _terms.ToList()) tab(t.Title, t.Kind == "site" ? Fa.Globe : t.Kind == "ssh" ? Fa.Server : Fa.Terminal, _bottom == "terminal" && t == _term, () => { _term = t; ShowBottom("terminal", true); }, () => CloseTerminal(t));
            if (_dbOpen) tab(Loc.T("db.tab"), Fa.Database, _bottom == "db", () => ShowBottom("db"), () => { if (!KeepChanges()) return; _dbOpen = false; _gridData = null; _gridTable = ""; _gridRows.Clear(); _grid.ItemsSource = null; AfterClose(); });
            if (_logOpen) tab(Loc.T("log.tab") + (_logNew > 0 ? " (" + _logNew + ")" : ""), Fa.TriangleExclamation, _bottom == "log", () => ShowBottom("log"), StopLog);
            var plus = Ui.IconButton(Fa.Plus, Loc.T("term.new"), () => { }, 12, 28, 26);
            plus.Click += (s, e) => OpenMenu(MenuOf(ShellItems()), plus);
            _botTools.Children.Add(plus);
        }

        static List<(string id, string title, string command)>? _shells;

        static List<(string id, string title, string command)> Shells()
        {
            if (_shells != null) return _shells;
            var l = new List<(string, string, string)>();
            var sys = Environment.SystemDirectory;
            var pwsh = Checks.Find("pwsh", "");
            if (pwsh.Length > 0) l.Add(("pwsh", "PowerShell 7", "\"" + pwsh + "\" -NoLogo"));
            var ps = Path.Combine(sys, @"WindowsPowerShell\v1.0\powershell.exe");
            if (File.Exists(ps)) l.Add(("powershell", "PowerShell", "\"" + ps + "\" -NoLogo"));
            l.Add(("cmd", "cmd", "\"" + Path.Combine(sys, "cmd.exe") + "\""));
            if (Git.Exe.Length > 0)
            {
                var root = Path.GetDirectoryName(Path.GetDirectoryName(Git.Exe)) ?? "";
                var bash = new[] { Path.Combine(root, @"bin\bash.exe"), Path.Combine(Path.GetDirectoryName(root) ?? root, @"bin\bash.exe") }.FirstOrDefault(File.Exists);
                if (bash != null) l.Add(("bash", "Git Bash", "\"" + bash + "\" --login -i"));
            }
            return _shells = l;
        }

        IEnumerable<object> ShellItems() => Shells().Select(x => (object)Item(x.title, Fa.Terminal, () => { S.Shell = x.id; NewTerminal(x.id); }, null, true, S.Shell == x.id))
            .Concat(Sites.Where(s => s.Protocol == "sftp").Select(s => (object)Item("SSH: " + s.Title, Fa.Server, () => SshTerminal(s))));

        string TerminalDir()
        {
            var d = S.Folder.Length > 0 ? S.Folder : Cur != null && Cur.Path.Length > 0 && Cur.Remote == null ? Path.GetDirectoryName(Cur.Path)! : "";
            return Directory.Exists(d) ? d : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        void NewTerminal(string id = "")
        {
            var all = Shells();
            var x = all.FirstOrDefault(s => s.id == (id.Length > 0 ? id : S.Shell));
            if (x.command == null) x = all[0];
            StartTerminal(x.title, "shell", x.command, TerminalDir(), true);
        }

        TerminalView? StartTerminal(string title, string kind, string command, string dir, bool focus) => StartTerminal(title, kind, (c, r, o, e) => new ConPty(command, dir, c, r, o, e), focus);

        TerminalView? StartTerminal(string title, string kind, Func<int, int, Action<string>, Action, ITermLink> start, bool focus)
        {
            TerminalView t;
            try { t = new TerminalView(title, kind, start); }
            catch (EntryPointNotFoundException) { Info(Loc.T("term.old")); return null; }
            catch (Exception ex) when (ex is Win32Exception || SshRemote.Fails(ex) || ex is ObjectDisposedException) { Info(Loc.T("term.failed", title, ex.Message)); return null; }
            t.End += () =>
            {
                if (!_terms.Contains(t)) return;
                // the end of a shell closes its tab; what a server said last stays to be read
                if (kind == "shell" || kind == "ssh" && t.Screen.ScreenText().TrimEnd().EndsWith("logout")) CloseTerminal(t);
                else { t.Title = title + " (" + Loc.T("term.ended") + ")"; if (_results.Visibility == Visibility.Visible) BottomTabs(); }
            };
            _terms.Add(t);
            _termHost.Children.Add(t);
            _term = t;
            ShowBottom("terminal", focus);
            return t;
        }

        void CloseTerminal(TerminalView t)
        {
            bool had = t.HasFocus;
            _terms.Remove(t);
            _termHost.Children.Remove(t);
            t.Close();
            if (t == _site) _site = null;
            if (_term == t) _term = _terms.LastOrDefault();
            if (_results.Visibility != Visibility.Visible) return;
            AfterClose();
            if (had) _view.FocusEditor();
        }

        /// <summary>A tab of the bottom panel went: another one takes its place, or the panel goes too.</summary>
        void AfterClose()
        {
            bool has(string id) => id == "terminal" ? _terms.Count > 0 : id == "db" ? _dbOpen : id == "log" ? _logOpen : _resOpen;
            var next = new[] { _bottom, "terminal", "db", "log", "results" }.FirstOrDefault(has);
            if (next == null) HideResults(); else ShowBottom(next);
        }

        /// <summary>Ctrl+`: open, go to it, and back to the text.</summary>
        void ToggleTerminal()
        {
            if (_terms.Count == 0) { NewTerminal(); return; }
            if (_results.Visibility == Visibility.Visible && _bottom == "terminal" && _term?.HasFocus == true) { HideBottom(); return; }
            ShowBottom("terminal", true);
        }

        void CloseTerminals() { foreach (var t in _terms.ToList()) t.Close(); _terms.Clear(); _site = null; }
    }
}
