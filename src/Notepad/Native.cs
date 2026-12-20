using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ArtCore.Notepad
{
    static class Native
    {
        public const int WM_SETREDRAW = 0x0B, WM_NOTIFY = 0x4E, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_CHAR = 0x102, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105,
                         WM_CONTEXTMENU = 0x7B, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204,
                         WM_MOUSEWHEEL = 0x20A, WM_SETTINGCHANGE = 0x1A, WM_CAPTURECHANGED = 0x215;
        public const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000;

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr LoadLibrary(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] public static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetFocus();
        [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, int flags);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool TranslateMessage(ref System.Windows.Interop.MSG m);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr DispatchMessage(ref System.Windows.Interop.MSG m);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool InvalidateRect(IntPtr h, IntPtr rect, bool erase);
        [DllImport("user32.dll")] public static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr region, int flags);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, int flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("ole32.dll")] public static extern int RevokeDragDrop(IntPtr h);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string? app, string? ids);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#133")] static extern bool AllowDarkModeForWindow(IntPtr h, bool allow);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
            public ushort fFlags; [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted; public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        /// <summary>To the Recycle Bin. Windows warns by itself when the thing would be deleted for good.</summary>
        public static bool Recycle(IntPtr owner, string path)
        {
            var op = new SHFILEOPSTRUCT { hwnd = owner, wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 /* undo */ | 0x10 /* no question */ | 0x4000 /* warn when not recyclable */ };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        /// <summary>Dark scroll bars in the editor (they belong to Windows, not to the program).</summary>
        public static void DarkApp()
        {
            try { SetPreferredAppMode(1); } catch (EntryPointNotFoundException) { }
        }

        static readonly System.Collections.Generic.Dictionary<IntPtr, bool> Themed = new System.Collections.Generic.Dictionary<IntPtr, bool>();

        public static void DarkScrollBars(IntPtr h, bool dark)
        {
            // only when it changes: after every SetWindowTheme Windows draws the bar the old white way until the next full repaint
            if (Themed.TryGetValue(h, out var was) && was == dark) return;
            Themed[h] = dark;
            try { AllowDarkModeForWindow(h, dark); } catch (EntryPointNotFoundException) { }
            SetWindowTheme(h, dark ? "DarkMode_Explorer" : "Explorer", null);
            RedrawWindow(h, IntPtr.Zero, IntPtr.Zero, 0x401 /* with the frame */);
        }

        public static void Frame(IntPtr h, bool dark)
        {
            int d = dark ? 1 : 0, round = 2;
            DwmSetWindowAttribute(h, 20, ref d, 4);
            DwmSetWindowAttribute(h, 33, ref round, 4);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct CHOOSECOLOR { public int size; public IntPtr owner, inst; public int rgb; public IntPtr custom; public int flags; public IntPtr data, hook, template; }
        [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW")] static extern bool ChooseColorDlg(ref CHOOSECOLOR c);

        /// <summary>The colour window of Windows. 0xRRGGBB, null = cancelled.</summary>
        public static int? ChooseColor(IntPtr owner, int rgb, int[] custom)
        {
            var h = GCHandle.Alloc(custom, GCHandleType.Pinned);
            try
            {
                var c = new CHOOSECOLOR { owner = owner, rgb = SciWindow.Bgr(rgb), custom = h.AddrOfPinnedObject(), flags = 3 /* start colour, full size */ };
                c.size = Marshal.SizeOf(c);
                return ChooseColorDlg(ref c) ? SciWindow.Bgr(c.rgb) : (int?)null;
            }
            finally { h.Free(); }
        }

        // ------------------------------------------------------------------ the folder picker of Windows (WPF on .NET Framework has none)

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCls { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint n, IntPtr types);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint o);
            void GetOptions(out uint o);
            void SetDefaultFolder(IShellItem i);
            void SetFolder(IShellItem i);
            void GetFolder(out IShellItem i);
            void GetCurrentSelection(out IShellItem i);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string n);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string n);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string t);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string t);
            void GetResult(out IShellItem i);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem i);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, out IShellItem item);

        public static string? PickFolder(IntPtr owner, string title, string start)
        {
            var d = (IFileDialog)new FileOpenDialogCls();
            try
            {
                d.GetOptions(out var o);
                d.SetOptions(o | 0x20 /* folders */ | 0x40 /* file system only */);
                d.SetTitle(title);
                if (start.Length > 0 && System.IO.Directory.Exists(start))
                {
                    var g = typeof(IShellItem).GUID;
                    SHCreateItemFromParsingName(start, IntPtr.Zero, ref g, out var si);
                    d.SetFolder(si);
                }
                if (d.Show(owner) != 0) return null;
                d.GetResult(out var r);
                r.GetDisplayName(0x80058000 /* file system path */, out var path);
                return path;
            }
            finally { Marshal.ReleaseComObject(d); }
        }
    }
}
