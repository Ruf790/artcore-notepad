using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    [StructLayout(LayoutKind.Sequential)]
    struct SCNotification
    {
        public IntPtr hwndFrom, idFrom;
        public int code;
        public IntPtr position;
        public int ch, modifiers, modificationType;
        public IntPtr text, length, linesAdded;
        public int message;
        public IntPtr wParam, lParam, line;
        public int foldLevelNow, foldLevelPrev, margin, listType, x, y, token;
        public IntPtr annotationLinesAdded;
        public int updated, listCompletionMethod, characterSource;
    }

    /// <summary>A Scintilla window: positions are bytes of the UTF-8 text.</summary>
    sealed class SciWindow
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr DirectFn(IntPtr ptr, uint msg, IntPtr w, IntPtr l);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateLexerFn([MarshalAs(UnmanagedType.LPStr)] string name);

        static IntPtr _dll;
        static CreateLexerFn? _createLexer;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public IntPtr Handle { get; }
        readonly DirectFn _fn;
        readonly IntPtr _ptr;

        static void LoadDlls()
        {
            if (_dll != IntPtr.Zero) return;
            _dll = LoadDll("Scintilla.dll");
            var lex = LoadDll("Lexilla.dll");
            var p = Native.GetProcAddress(lex, "CreateLexer");
            if (p == IntPtr.Zero) throw new InvalidOperationException("Lexilla.dll: no CreateLexer");
            _createLexer = Marshal.GetDelegateForFunctionPointer<CreateLexerFn>(p);
        }

        static IntPtr LoadDll(string name)
        {
            var h = Native.LoadLibrary(Path.Combine(AppPaths.AppDir, name));
            if (h == IntPtr.Zero) throw new DllNotFoundException(name + ", error " + Marshal.GetLastWin32Error());
            return h;
        }

        public SciWindow(IntPtr parent, bool visible)
        {
            LoadDlls();
            Handle = Native.CreateWindowEx(0, "Scintilla", "", Native.WS_CHILD | Native.WS_CLIPSIBLINGS | (visible ? Native.WS_VISIBLE : 0), 0, 0, 10, 10, parent, IntPtr.Zero, _dll, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new InvalidOperationException("Scintilla window, error " + Marshal.GetLastWin32Error());
            _fn = Marshal.GetDelegateForFunctionPointer<DirectFn>(Native.SendMessage(Handle, M.GetDirectFunction, IntPtr.Zero, IntPtr.Zero));
            _ptr = Native.SendMessage(Handle, M.GetDirectPointer, IntPtr.Zero, IntPtr.Zero);
        }

        public long Call(int msg, long w = 0, long l = 0) => (long)_fn(_ptr, (uint)msg, new IntPtr(w), new IntPtr(l));

        public int Int(int msg, long w = 0, long l = 0) => (int)Call(msg, w, l);

        /// <summary>The string goes as lParam (zero-terminated UTF-8).</summary>
        public unsafe long Str(int msg, long w, string s)
        {
            var b = Utf8.GetBytes(s + "\0");
            fixed (byte* p = b) return Call(msg, w, (long)p);
        }

        /// <summary>The string goes as lParam, its length in bytes as wParam.</summary>
        public unsafe long StrLen(int msg, string s)
        {
            var b = Utf8.GetBytes(s + "\0");
            fixed (byte* p = b) return Call(msg, b.Length - 1, (long)p);
        }

        public unsafe long StrW(int msg, string w, string l)
        {
            byte[] a = Utf8.GetBytes(w + "\0"), b = Utf8.GetBytes(l + "\0");
            fixed (byte* p = a) fixed (byte* q = b) return Call(msg, (long)p, (long)q);
        }

        public int Length => Int(M.GetLength);
        public int Caret => Int(M.GetCurrentPos);
        public int Anchor => Int(M.GetAnchor);
        public int SelStart => Int(M.GetSelectionStart);
        public int SelEnd => Int(M.GetSelectionEnd);
        public bool HasSelection => SelStart != SelEnd;
        public int LineCount => Int(M.GetLineCount);
        public int LineOf(int pos) => Int(M.LineFromPosition, pos);
        public int LineStart(int line) => Int(M.PositionFromLine, line);
        public int LineEnd(int line) => Int(M.GetLineEndPosition, line);
        public int CaretLine => LineOf(Caret);
        public byte ByteAt(int pos) => pos < 0 || pos >= Length ? (byte)0 : (byte)Call(M.GetCharAt, pos);

        public string Text => Range(0, Length);

        public string Range(int a, int b)
        {
            if (b <= a) return "";
            var p = new IntPtr(Call(M.GetRangePointer, a, b - a));
            var buf = new byte[b - a];
            Marshal.Copy(p, buf, 0, buf.Length);
            return Utf8.GetString(buf);
        }

        public string LineText(int line) => Range(LineStart(line), LineEnd(line));
        public string Selected => Int(M.GetSelections) > 1 || Int(M.SelectionIsRectangle) != 0 ? CopySelection() : Range(SelStart, SelEnd);

        unsafe string CopySelection()
        {
            int n = Int(M.GetSelText);
            var b = new byte[n + 1];
            fixed (byte* p = b) Call(M.GetSelText, 0, (long)p);
            return Utf8.GetString(b, 0, n);
        }

        public void Load(string text)
        {
            Call(M.ClearAll);
            Call(M.Allocate, text.Length + 1000);
            StrLen(M.AppendText, text);
        }

        public void Replace(int a, int b, string text)
        {
            Call(M.SetTargetRange, a, b);
            StrLen(M.ReplaceTarget, text);
        }

        /// <summary>Changes the text as one undo step, only where it differs: the caret, the marks and the folds around stay.</summary>
        public void ReplaceAllText(string text)
        {
            var old = Text;
            if (old == text) return;
            int a = 0, max = Math.Min(old.Length, text.Length);
            while (a < max && old[a] == text[a]) a++;
            if (a > 0 && char.IsHighSurrogate(old[a - 1])) a--;
            int e = 0;
            while (e < max - a && old[old.Length - 1 - e] == text[text.Length - 1 - e]) e++;
            if (e > 0 && char.IsLowSurrogate(old[old.Length - e])) e--;
            int from = Utf8.GetByteCount(old.Substring(0, a)), to = Length - Utf8.GetByteCount(old.Substring(old.Length - e));
            Call(M.BeginUndoAction);
            Replace(from, to, text.Substring(a, text.Length - e - a));
            Call(M.EndUndoAction);
        }

        public void Select(int a, int b)
        {
            Call(M.EnsureVisibleEnforcePolicy, LineOf(Math.Min(a, b)));
            Call(M.SetSel, a, b);
        }

        public void GoToLine(int line, bool center = true)
        {
            line = Math.Max(0, Math.Min(LineCount - 1, line));
            Call(M.EnsureVisibleEnforcePolicy, line);
            Call(M.GotoLine, line);
            if (center) Center();
            Call(M.VCHome);
        }

        public void Center()
        {
            int vis = Int(M.VisibleFromDocLine, CaretLine), page = Int(M.LinesOnScreen);
            int first = Int(M.GetFirstVisibleLine);
            if (vis < first + 3 || vis > first + page - 4) Call(M.SetFirstVisibleLine, Math.Max(0, vis - page / 3));
        }

        public static IntPtr CreateLexer(string name)
        {
            var p = _createLexer!(name);
            return p;
        }

        public static int Bgr(int rgb) => (rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16 & 0xFF;
        public static long Abgr(int rgb, int alpha = 255) => (long)alpha << 24 | (uint)Bgr(rgb);
    }

    /// <summary>Scintilla inside the WPF window.</summary>
    sealed class EditorView : HwndHost
    {
        public SciWindow Sci = null!;
        public Doc? Doc;
        public readonly bool Mini;
        public event Action? Ready;
        /// <summary>Right click: screen position is taken from the cursor.</summary>
        public Action<EditorView>? Menu;
        /// <summary>Minimap: the pointer is at this y (pixels).</summary>
        public Action<int>? MiniDrag;
        public Action<IntPtr>? MiniWheel;

        public EditorView(bool mini) { Mini = mini; Focusable = !mini; }

        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            Sci = new SciWindow(parent.Handle, true);
            Native.RevokeDragDrop(Sci.Handle);          // files and text dropped on the editor go to the window
            Dispatcher.BeginInvoke(new Action(() => Ready?.Invoke()));
            return new HandleRef(this, Sci.Handle);
        }

        protected override void DestroyWindowCore(HandleRef h) => Native.DestroyWindow(h.Handle);

        bool _drag;

        protected override IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (Mini)
            {
                int y = (short)((long)l >> 16 & 0xFFFF);
                switch (msg)
                {
                    case Native.WM_LBUTTONDOWN: case Native.WM_LBUTTONDBLCLK: _drag = true; Native.SetCapture(h); MiniDrag?.Invoke(y); handled = true; return IntPtr.Zero;
                    case Native.WM_MOUSEMOVE: if (_drag) MiniDrag?.Invoke(y); handled = true; return IntPtr.Zero;
                    case Native.WM_LBUTTONUP: _drag = false; Native.ReleaseCapture(); handled = true; return IntPtr.Zero;
                    case Native.WM_CAPTURECHANGED: _drag = false; break;
                    case Native.WM_RBUTTONDOWN: case Native.WM_CONTEXTMENU: handled = true; return IntPtr.Zero;
                    case Native.WM_MOUSEWHEEL: MiniWheel?.Invoke(w); handled = true; return IntPtr.Zero;
                }
            }
            else if (msg == Native.WM_CONTEXTMENU)
            {
                Menu?.Invoke(this);
                handled = true;
                return IntPtr.Zero;
            }
            return base.WndProc(h, msg, w, l, ref handled);
        }

        protected override bool TabIntoCore(System.Windows.Input.TraversalRequest request) { if (!Mini) Native.SetFocus(Sci.Handle); return !Mini; }

        public bool Focused => Sci != null && Native.GetFocus() == Sci.Handle;
        public void FocusEditor() { if (Sci != null && !(Doc?.Page.Length > 0)) Native.SetFocus(Sci.Handle); }
    }
}
