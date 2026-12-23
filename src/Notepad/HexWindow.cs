using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The bytes of a file, only for looking: any size, search by bytes or text, going to an address.</summary>
    sealed class HexWindow : ToolWindow
    {
        public readonly HexFile File_;
        readonly ListBox _list = new ListBox { BorderThickness = new Thickness(0), FontSize = 14 };
        readonly TextBox _find, _goto;
        readonly TextBlock _state = Ui.Label("", "muted", 12);
        long _at = -1;
        int _len;
        public long Found => _at;
        CancellationTokenSource? _stop;

        /// <summary>The rows are made when they are shown.</summary>
        sealed class Rows : IList
        {
            public readonly HexWindow W;
            public Rows(HexWindow w) { W = w; }
            public int Count => W.File_.Rows;
            public object? this[int i] { get => new HexRow(W, i); set { } }
            public int IndexOf(object? o) => o is HexRow r ? r.Row : -1;
            public bool Contains(object? o) => o is HexRow r && r.Row < Count;
            public IEnumerator GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
            public bool IsReadOnly => true;
            public bool IsFixedSize => true;
            public object SyncRoot => this;
            public bool IsSynchronized => false;
            public int Add(object? o) => -1;
            public void Clear() { }
            public void Insert(int i, object? o) { }
            public void Remove(object? o) { }
            public void RemoveAt(int i) { }
            public void CopyTo(Array a, int i) { }
        }

        public HexWindow(MainWindow w, string path) : base(w, Path.GetFileName(path) + "  ·  HEX", 860, 640)
        {
            File_ = new HexFile(path);
            Tools.Children.Add(Search(out _find, Loc.T("hex.find"), 230));
            Tools.Children.Add(Ui.IconButton(Fa.ArrowDown, Loc.T("cmd.findNext"), () => { var _ = Next(); }, 12).InChrome());
            Tools.Children.Add(Search(out _goto, Loc.T("hex.goto"), 120));
            _find.KeyDown += (s, e) => { if (e.Key == Key.Enter) { var _ = Next(); } };
            _goto.KeyDown += (s, e) => { if (e.Key == Key.Enter) Go(_goto.Text); };
            _state.Margin = new Thickness(16, 5, 16, 6);
            Root.Children.Add(new Border { Child = _state }.Bg("chrome").DockTo(Dock.Bottom));
            _list.FontFamily = new FontFamily(App.Settings.Font + ", Consolas, Courier New, monospace");
            _list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(HexLine)) };
            VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Item);
            VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
            _list.ItemsSource = new Rows(this);
            Root.Children.Add(_list);
            _state.Text = MainWindow.Bytes(File_.Length) + "  ·  " + File_.Length.ToString("N0", Loc.Culture) + " B";
            Closed += (s, e) => { _stop?.Cancel(); File_.Dispose(); };
        }

        public bool Hit(long at) => _at >= 0 && at >= _at && at < _at + _len;

        void Show(long at, int len)
        {
            _at = at;
            _len = len;
            int row = (int)(at / HexFile.Width);
            _list.Items.Refresh();
            _list.ScrollIntoView(_list.Items[Math.Min(File_.Rows - 1, row + 8)]);
            _list.SelectedIndex = row;
            _list.ScrollIntoView(_list.Items[row]);
            _state.Text = at.ToString("X8") + "  =  " + at.ToString("N0", Loc.Culture);
        }

        /// <summary>1F0, 0x1F0 or 496d.</summary>
        public void Go(string s)
        {
            s = s.Trim();
            bool dec = s.EndsWith("d", StringComparison.OrdinalIgnoreCase) && s.Length > 1 && long.TryParse(s.Substring(0, s.Length - 1), out _) && !s.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            if (!(dec ? long.TryParse(s.Substring(0, s.Length - 1), out var at) : long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out at)) || at < 0 || at >= File_.Length) { _state.Text = Loc.T("hex.noPlace"); return; }
            Show(at, 1);
        }

        public async Task Next(string? what = null)
        {
            if (what != null) _find.Text = what;
            if (_find.Text.Length == 0 || File_.Length == 0) return;
            _stop?.Cancel();
            var stop = _stop = new CancellationTokenSource();
            var p = HexFile.Pattern(_find.Text);
            _state.Text = Loc.T("ff.searching");
            try
            {
                long r = await Task.Run(() => { using (var f = new HexFile(File_.Name)) return f.Find(p, _at >= 0 ? Math.Min(File_.Length - 1, _at + 1) : 0, stop.Token); });
                if (stop.IsCancellationRequested) return;
                if (r < 0) _state.Text = Loc.T("hex.none"); else Show(r, p.Length);
            }
            catch (OperationCanceledException) { }
            catch (IOException ex) { _state.Text = ex.Message; }
        }
    }

    sealed class HexRow
    {
        public readonly HexWindow W;
        public readonly int Row;
        public HexRow(HexWindow w, int row) { W = w; Row = row; }
        public override bool Equals(object? o) => o is HexRow r && r.Row == Row && r.W == W;
        public override int GetHashCode() => Row;
    }

    sealed class HexLine : TextBlock
    {
        public HexLine() { DataContextChanged += (s, e) => Show(DataContext as HexRow); }

        void Show(HexRow? r)
        {
            if (r == null) return;
            Inlines.Clear();
            void run(string t, string color, bool bold = false) { var x = new Run(t); x.SetResourceReference(TextElement.ForegroundProperty, "c." + color); if (bold) x.FontWeight = FontWeights.Bold; Inlines.Add(x); }
            (string offset, string hex, string text) v;
            try { v = r.W.File_.Row(r.Row); } catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { return; }
            run(v.offset + "  ", "muted");
            long at = (long)r.Row * HexFile.Width;
            bool any = false;
            for (int i = 0; i < HexFile.Width; i++) any |= r.W.Hit(at + i);
            if (!any) { run(v.hex + " ", "text"); run(v.text, "string"); return; }
            for (int i = 0; i < HexFile.Width; i++) run(v.hex.Substring(i * 3 + (i >= 8 ? 1 : 0), 3) + (i == 7 ? " " : ""), r.W.Hit(at + i) ? "accent" : "text", r.W.Hit(at + i));
            run(" ", "text");
            for (int i = 0; i < v.text.Length; i++) run(v.text[i].ToString(), r.W.Hit(at + i) ? "accent" : "string", r.W.Hit(at + i));
        }
    }
}
