using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The first number, the step and how it is written.</summary>
    sealed class NumbersWindow : Dialog
    {
        public readonly TextBox First = new TextBox { Text = "1" }, By = new TextBox { Text = "1" };
        public readonly CheckBox Align = new CheckBox();
        readonly TextBlock _show = Ui.Label("", "muted", 12.5);
        public List<string>? Result;
        readonly int _count;
        readonly Button _ok;

        public NumbersWindow(Window owner, int count) : base(owner, Loc.T("cmd.numbersIn"), 420)
        {
            _count = count;
            void row(string key, FrameworkElement e) { var d = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; var t = Ui.Label(Loc.T(key)); t.Width = 130; d.Children.Add(t.DockTo(Dock.Left)); d.Children.Add(e); Body.Children.Add(d); }
            row("num.first", First);
            row("num.step", By);
            Align.Content = Loc.T("num.align");
            Align.Margin = new Thickness(130, 10, 0, 0);
            Body.Children.Add(Align);
            _show.FontFamily = new System.Windows.Media.FontFamily(App.Settings.Font);
            _show.Margin = new Thickness(0, 14, 0, 0);
            Body.Children.Add(_show);
            _ok = Ui.TextButton(Loc.T("num.go"), () => { Result = Make(_count); Close(); }, true);
            _ok.IsDefault = true;
            Buttons.Children.Add(_ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            First.TextChanged += (s, e) => Show_();
            By.TextChanged += (s, e) => Show_();
            Align.Click += (s, e) => Show_();
            Loaded += (s, e) => { First.Focus(); First.SelectAll(); };
            Show_();
        }

        List<string> Make(int n) => Numbering.Make(First.Text, int.TryParse(By.Text.Trim(), out var s) ? s : throw new FormatException(Loc.T("num.badStep")), n, Align.IsChecked == true);

        void Show_()
        {
            try { var l = Make(_count); _show.Text = string.Join("   ", l.Take(4)) + (l.Count > 5 ? "   …   " : "   ") + (l.Count > 4 ? l[l.Count - 1] : ""); _show.Fg("muted"); _ok.IsEnabled = true; }
            catch (FormatException ex) { _show.Text = ex.Message; _show.Fg("error"); _ok.IsEnabled = false; }
        }
    }

    // Numbers down the lines, what was copied before, bytes, two folders, .editorconfig.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ numbers

        /// <summary>The places where numbers go: every cursor, the left side of a block, else the begin of every selected line.</summary>
        List<(int a, int b, int spaces)> NumberPlaces()
        {
            var s = Sci;
            var r = new List<(int, int, int)>();
            int n = s.Int(M.GetSelections);
            if (n > 1)
            {
                for (int i = 0; i < n; i++)
                {
                    int a = s.Int(M.GetSelectionNStart, i), b = s.Int(M.GetSelectionNEnd, i);
                    // a block goes past the end of a short line: spaces fill it up
                    r.Add((a, b, Math.Min(s.Int(M.GetSelectionNCaretVirtualSpace, i), s.Int(M.GetSelectionNAnchorVirtualSpace, i))));
                }
                return r.OrderBy(x => x.Item1).ToList();
            }
            int from = s.LineOf(s.SelStart), to = s.LineOf(s.SelEnd);
            if (to > from && s.SelEnd == s.LineStart(to)) to--;
            for (int l = from; l <= to; l++) r.Add((s.LineStart(l), s.LineStart(l), 0));
            return r;
        }

        void Numbers()
        {
            if (!Editable()) return;
            var l = NumberPlaces();
            if (l.Count < 2) { Say(Loc.T("num.select")); return; }
            var w = new NumbersWindow(this, l.Count);
            w.ShowDialog();
            if (w.Result != null) PutNumbers(l, w.Result);
        }

        void PutNumbers(List<(int a, int b, int spaces)> at, List<string> texts)
        {
            Sci.Call(M.BeginUndoAction);
            for (int i = at.Count - 1; i >= 0; i--) Sci.Replace(at[i].a, at[i].b, new string(' ', at[i].spaces) + texts[i]);
            Sci.Call(M.EndUndoAction);
            _view.FocusEditor();
        }

        // ------------------------------------------------------------------ what was copied before

        /// <summary>Only in memory, only what was copied in this program or was there when it came to the front; the last one first.</summary>
        internal readonly List<string> Clips = new List<string>();
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);

        void WatchClipboard() { AddClipboardFormatListener(Hwnd); }

        internal void ClipChanged()
        {
            if (!S.ClipHistory || !IsActive) return;
            try
            {
                var o = Clipboard.GetDataObject();
                // password managers mark what they copy
                if (o == null || o.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || o.GetDataPresent("Clipboard Viewer Ignore") || !o.GetDataPresent(DataFormats.UnicodeText)) return;
                if (o.GetData(DataFormats.UnicodeText) is string t) AddClip(t);
            }
            catch (Exception ex) when (ex is COMException || ex is OutOfMemoryException) { }
        }

        internal void AddClip(string t)
        {
            if (t.Trim().Length == 0 || t.Length > 1 << 20) return;
            Clips.Remove(t);
            Clips.Insert(0, t);
            if (Clips.Count > 30) Clips.RemoveAt(Clips.Count - 1);
        }

        internal static string ClipTitle(string t) { var x = Regex.Replace(t.Trim(), @"\s+", " "); int n = t.TrimEnd('\r', '\n').Split('\n').Length; return (x.Length > 70 ? x.Substring(0, 70) + "…" : x) + (n > 1 ? "   " + Loc.Plural("clip.lines", n) : ""); }

        void ClipMenu()
        {
            if (Clips.Count == 0) { Say(Loc.T(S.ClipHistory ? "clip.none" : "clip.off")); return; }
            var l = Clips.Select((t, i) => { var x = Item((i < 9 ? i + 1 + "   " : "     ") + ClipTitle(t), "", () => PutClip(t)); x.ToolTip = t.Length > 1500 ? t.Substring(0, 1500) + "…" : t; return (object)x; }).ToList();
            l.Add(new Separator());
            l.Add(Item(Loc.T("clip.clear"), Fa.TrashCan, () => Clips.Clear()));
            var m = MenuOf(l);
            m.MaxHeight = 560;
            // 1 … 9 choose without the mouse
            m.PreviewKeyDown += (s, e) => { int k = e.Key >= System.Windows.Input.Key.D1 && e.Key <= System.Windows.Input.Key.D9 ? e.Key - System.Windows.Input.Key.D1 : e.Key >= System.Windows.Input.Key.NumPad1 && e.Key <= System.Windows.Input.Key.NumPad9 ? e.Key - System.Windows.Input.Key.NumPad1 : -1; if (k >= 0 && k < Clips.Count) { e.Handled = true; m.IsOpen = false; PutClip(Clips[k]); } };
            int p = Sci.Caret;
            m.Placement = PlacementMode.Relative;
            m.PlacementTarget = _editors;
            m.HorizontalOffset = 60;
            m.VerticalOffset = 20;
            m.IsOpen = true;
            if (m.ItemContainerGenerator.ContainerFromIndex(0) is MenuItem first) first.Focus();
        }

        internal void PutClip(string t)
        {
            if (!Editable()) return;
            Clips.Remove(t);
            Clips.Insert(0, t);
            // its line breaks become the ones of this text
            Sci.Str(M.ReplaceSel, 0, Regex.Replace(t, "\r\n|\n|\r", TextFile.EolString(Cur!.Eol)));
            _view.FocusEditor();
        }

        // ------------------------------------------------------------------ bytes, folders

        internal HexWindow? ShowHex(string path)
        {
            try { var w = new HexWindow(this, path); w.Show(); return w; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("open.failed", path, ex.Message)); return null; }
        }

        void HexHere()
        {
            var d = Cur!;
            if (d.Path.Length > 0) { if (d.IsDirty) Say(Loc.T("hex.saved")); ShowHex(d.Path); return; }
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("files.all") + "|*.*" };
            if (dlg.ShowDialog(this) == true) ShowHex(dlg.FileName);
        }

        internal static string? AskFolder(Window owner, string at)
        {
            return Native.PickFolder(new System.Windows.Interop.WindowInteropHelper(owner).Handle, Loc.T("cmd.openFolder"), Directory.Exists(at) ? at : "");
        }

        internal FolderWindow CompareFolders(string left, string right)
        {
            var w = new FolderWindow(this, left, right);
            w.Show();
            return w;
        }

        void CompareFolders()
        {
            var last = S.LastFolders;
            CompareFolders(S.Folder.Length > 0 ? S.Folder : last.Count > 0 ? last[0] : "", last.Count > 1 && (S.Folder.Length == 0 || Same(last[0], S.Folder)) ? last[1] : "");
        }

        /// <summary>After something done here: texts without changes of their own are read again without a question.</summary>
        void ReadChanged()
        {
            foreach (var d in _docs.ToList())
                if (d.Path.Length > 0 && d.Loaded && d.Remote == null && !d.IsDirty && d.Stamp != 0 && Doc.StampOf(d.Path) is var now && now != 0 && now != d.Stamp) Reload(d, null);
            CheckDisk();
        }

        internal void FilesChanged() { ReadChanged(); LoadTree(); if (S.SidePanel && S.SideView == "git") { var _ = LoadGit(); } }

        /// <summary>A file on the disk as a side of a comparison: an open one changes in its tab, another one is written at once, its old text goes to the history.</summary>
        internal CompareSide SideOfFile(string path, Language lang, Action changed)
        {
            var d = _docs.FirstOrDefault(x => Same(x.Path, path) && x.Loaded);
            if (d != null) return SideOf(d);
            var l = TextFile.Load(path);
            return new CompareSide(path, l.Text, lang, l.Lossy ? null : new Action<string>(t =>
            {
                try
                {
                    if (!l.Encoding.CanEncode(t)) { Info(Loc.T("files.cantEncode", l.Encoding.Title)); return; }
                    FileHistory.Add(path, TextFile.ReadShared(path));
                    TextFile.Save(path, t, l.Encoding);
                    changed();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("save.failed", path, ex.Message)); }
            }));
        }

        // ------------------------------------------------------------------ .editorconfig

        EditorConfig ConfigOf(Doc d, string path) => S.EditorConfig && d.Remote == null && path.Length > 0 ? EditorConfig.For(path) : new EditorConfig();

        /// <summary>Indents of the project for an opened file.</summary>
        void UseConfig(Doc d, bool fresh)
        {
            var c = ConfigOf(d, d.Path);
            if (c.Empty) return;
            if (c.Tabs != null) d.UseTabs = c.Tabs.Value;
            int n = d.UseTabs && c.Tab > 0 ? c.Tab : c.Size;
            if (n > 0) d.TabSize = n;
            if (!fresh) return;
            // a file with nothing in it yet
            if (c.LineEnd != null) d.Eol = c.LineEnd.Value;
            if (c.Charset.Length > 0) d.Encoding = TextEnc.Get(c.Charset);
        }

        /// <summary>Before saving: the ends of the lines and of the text as the project wants them.</summary>
        void ConfigText(Doc d, EditorConfig c)
        {
            if (c.Trim == null && c.FinalNewLine == null && c.LineEnd == null) return;
            With(d, s =>
            {
                var t = s.Text;
                var now = c.Apply(t);
                if (now != t) s.ReplaceAllText(now);
                if (c.LineEnd != null && d.Eol != c.LineEnd.Value) { d.Eol = c.LineEnd.Value; s.Call(M.SetEOLMode, d.Eol == Eol.CrLf ? C.SC_EOL_CRLF : d.Eol == Eol.Lf ? C.SC_EOL_LF : C.SC_EOL_CR); }
            });
        }
    }
}
