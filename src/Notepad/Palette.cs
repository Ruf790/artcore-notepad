using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    sealed class PaletteItem
    {
        public string Title = "", Detail = "", Icon = "", Keys = "", File = "";
        /// <summary>The heading over this line, "" for the others of its group.</summary>
        public string Head = "";
        /// <summary>Goes into the field instead of closing the list (the lines of "?").</summary>
        public string? Fill;
        public Action Run = () => { };
        public List<int> Marks = new List<int>();
    }

    /// <summary>One field for everything: a file by a few letters, ">" a command, "@" a function of this text, ":" a line, "#" a text in all files, "?" what there is.</summary>
    sealed class PaletteWindow : Window
    {
        public readonly TextBox Box = new TextBox { Height = 34, FontSize = 14, Margin = new Thickness(8, 8, 8, 6) };
        public readonly ListBox List = new ListBox { MaxHeight = 420, Margin = new Thickness(4, 0, 4, 6) };
        readonly Func<string, List<PaletteItem>> _find;
        readonly TextBlock _hint = Ui.Label("", "muted", 11.5);
        bool _closing;

        public PaletteWindow(Window owner, string start, Func<string, List<PaletteItem>> find)
        {
            _find = find;
            Owner = owner;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Width = Math.Min(680, Math.Max(400, owner.ActualWidth - 80));
            SizeToContent = SizeToContent.Height;
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(BackgroundProperty, "c.panel");
            SetResourceReference(ForegroundProperty, "c.text");
            var p = new StackPanel();
            p.Children.Add(Box);
            p.Children.Add(List);
            _hint.Margin = new Thickness(14, 0, 14, 8);
            _hint.Text = Loc.T("pal.hint");
            p.Children.Add(_hint);
            Content = new Border { Child = p }.Line(new Thickness(1), "accent");
            Box.Text = start;
            Box.CaretIndex = start.Length;
            Box.TextChanged += (s, e) => Fill();
            List.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(PaletteLine)) };
            List.PreviewMouseLeftButtonUp += (s, e) => { if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem i && i.DataContext is PaletteItem x) Choose(x); };
            PreviewKeyDown += (s, e) => e.Handled = Press(e.Key);
            SourceInitialized += (s, e) => Native.Frame(new WindowInteropHelper(this).Handle, Ui.Theme.Dark);
            Loaded += (s, e) => { Box.Focus(); Fill(); };
            Deactivated += (s, e) => Away();
            Closing += (s, e) => _closing = true;
        }

        void Away() { if (!_closing) Close(); }

        public bool Press(Key k)
        {
            int n = List.Items.Count, i = List.SelectedIndex;
            switch (k)
            {
                case Key.Escape: Away(); return true;
                case Key.Enter: if (List.SelectedItem is PaletteItem x) Choose(x); return true;
                case Key.Down: i = n == 0 ? -1 : (i + 1) % n; break;
                case Key.Up: i = n == 0 ? -1 : (i - 1 + n) % n; break;
                case Key.PageDown: i = Math.Min(n - 1, i + 10); break;
                case Key.PageUp: i = Math.Max(0, i - 10); break;
                default: return false;
            }
            List.SelectedIndex = i;
            if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
            return true;
        }

        /// <summary>The list again: the text changed or the files of the folder have been read.</summary>
        public void Fill()
        {
            var l = _find(Box.Text);
            List.ItemsSource = l;
            List.SelectedIndex = l.Count > 0 ? 0 : -1;
            if (l.Count > 0) List.ScrollIntoView(l[0]);
            _hint.Text = l.Count == 0 ? Loc.T("pal.none") : Loc.T("pal.hint");
        }

        void Choose(PaletteItem x)
        {
            if (x.Fill != null) { Box.Text = x.Fill; Box.CaretIndex = x.Fill.Length; Box.Focus(); return; }
            Away();
            Owner?.Activate();
            Dispatcher.BeginInvoke(x.Run);
        }
    }

    sealed class PaletteLine : StackPanel
    {
        readonly TextBlock _head = Ui.Head("");
        readonly DockPanel _row = new DockPanel { Height = 24 };
        readonly TextBlock _icon = new TextBlock { Width = 22, FontSize = 12.5, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, _title = Ui.Label("", "text", 13), _detail = Ui.Label("", "muted", 12), _keys = Ui.Label("", "muted", 11.5);

        public PaletteLine()
        {
            _head.Margin = new Thickness(2, 5, 0, 3);
            Children.Add(_head);
            Children.Add(_row);
            _title.Margin = new Thickness(6, 0, 10, 0);
            _row.Children.Add(_icon.DockTo(Dock.Left));
            _row.Children.Add(_keys.DockTo(Dock.Right));
            _row.Children.Add(_title.DockTo(Dock.Left));
            _row.Children.Add(_detail);
            DataContextChanged += (s, e) =>
            {
                if (!(DataContext is PaletteItem x)) return;
                if (x.File.Length > 0) Ui.SetFileIcon(_icon, Ui.IconKey(x.File)); else { _icon.FontFamily = Ui.Icons; _icon.Text = x.Icon; _icon.Fg("muted"); }
                _head.Text = x.Head.ToUpper();
                _head.Visibility = x.Head.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                _keys.Text = x.Keys;
                _detail.Text = x.Detail;
                _title.Inlines.Clear();
                for (int i = 0; i < x.Title.Length;)
                {
                    bool hit = x.Marks.Contains(i);
                    int e2 = i + 1;
                    while (e2 < x.Title.Length && x.Marks.Contains(e2) == hit) e2++;
                    var r = new Run(x.Title.Substring(i, e2 - i));
                    if (hit) { r.FontWeight = FontWeights.Bold; r.SetResourceReference(TextElement.ForegroundProperty, "c.accent"); }
                    _title.Inlines.Add(r);
                    i = e2;
                }
            };
        }
    }

    sealed partial class MainWindow
    {
        PaletteWindow? _palette;
        List<string> _files = new List<string>();
        string _filesOf = "";
        const int MaxFiles = 60000;

        void ShowPalette(string start)
        {
            if (_palette != null) return;
            var w = _palette = new PaletteWindow(this, start, PaletteItems);
            var p = PointToScreen(new Point(0, 0));
            var m = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice;
            p = m.Transform(p);
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = p.X + Math.Max(0, (ActualWidth - w.Width) / 2);
            w.Top = p.Y + (_full ? 6 : 3);
            // over the search field of the title bar
            if (!_full && _center_.ActualWidth > 60) w.Left = Math.Max(p.X + 4, Math.Min(p.X + ActualWidth - w.Width - 4, p.X + _center_.TranslatePoint(new Point(_center_.ActualWidth / 2, 0), this).X - w.Width / 2));
            w.Closed += (s, e) => { if (_palette == w) _palette = null; _textTimer.Stop(); _textStop?.Cancel(); if (IsActive) _view.FocusEditor(); };
            w.Show();
            ReadFiles();
        }

        /// <summary>The names of the files of the folder: read again each time the list opens, shown from the last time meanwhile.</summary>
        async void ReadFiles()
        {
            var root = S.Folder;
            if (root.Length == 0 || !Directory.Exists(root)) { _files = new List<string>(); _filesOf = ""; return; }
            if (_filesOf != root) _files = new List<string>();
            _filesOf = root;
            var l = await Task.Run(() => new FolderSearch { Root = root }.EnumerateFiles(CancellationToken.None).Take(MaxFiles).ToList());
            if (_filesOf != root || l.SequenceEqual(_files)) return;
            _files = l;
            if (_palette != null && _palette.Box.Text.IndexOfAny(new[] { '>', '@', ':', '#', '?' }) != 0) _palette.Fill();
        }

        List<PaletteItem> Pick(List<PaletteItem> all, string pattern, int max = 100)
        {
            var r = Fuzzy.Find(all, pattern, x => x.Title, max);
            if (pattern.Trim().Length > 0) foreach (var x in r) if (Fuzzy.Score(pattern.Trim(), x.Title, x.Marks) == null) Fuzzy.Score(Fuzzy.OtherLayout(pattern.Trim()), x.Title, x.Marks);
            return r;
        }

        List<PaletteItem> PaletteItems(string t)
        {
            if (t.StartsWith(">"))
            {
                var l = _cmd.Values.Where(c => c.Id != "palette").Select(c => new PaletteItem { Title = c.Title.TrimEnd('…'), Icon = c.Icon, Keys = c.Keys, Run = c.Run }).ToList();
                l.AddRange(ThemeDef.All.Select(x => new PaletteItem { Title = Loc.T("theme") + ": " + x.Title, Icon = Fa.Palette, Run = () => SetTheme(x.Id) }));
                l.AddRange(S.Projects.Select(x => new PaletteItem { Title = Loc.T("menu.projects") + ": " + Path.GetFileName(x.TrimEnd('\\')), Detail = x, Icon = Fa.FolderTree, Run = () => SwitchProject(x) }));
                l.AddRange(Languages.All.Select(x => new PaletteItem { Title = Loc.T("menu.language") + ": " + (x.Id == "txt" ? Loc.T("lang.text") : x.Title), Icon = Fa.Code, Run = () => SetLanguage(Cur!, x, true) }));
                l.AddRange(Shells().Select(x => new PaletteItem { Title = Loc.T("term.new") + ": " + x.title, Icon = Fa.Terminal, Run = () => NewTerminal(x.id) }));
                return Pick(l, t.Substring(1));
            }
            if (t.StartsWith("?")) return HelpItems();
            if (t.StartsWith("#")) return TextItems(t.Substring(1));
            if (t.StartsWith("@"))
                return Pick((Cur?.Outline ?? new List<OutlineItem>()).Select(o => new PaletteItem { Title = o.Name, Detail = Loc.T("pal.line", o.Line), Icon = Fa.Code, Run = () => { Remember_Place(); Sci.GoToLine(o.Line - 1); _view.FocusEditor(); } }).ToList(), t.Substring(1), 2000);
            if (t.StartsWith(":"))
            {
                bool ok = int.TryParse(t.Substring(1).Trim(), out var n) && n > 0;
                return new List<PaletteItem> { new PaletteItem { Title = ok ? Loc.T("pal.goto", Math.Min(n, Sci.LineCount)) : Loc.T("pal.gotoHint", Sci.LineCount), Icon = Fa.ArrowRightLong, Run = () => { if (ok) { Remember_Place(); Sci.GoToLine(n - 1); } _view.FocusEditor(); } } };
            }
            // name:120 opens at the line
            int line = 0;
            var c2 = t.LastIndexOf(':');
            if (c2 > 1 && int.TryParse(t.Substring(c2 + 1), out line)) t = t.Substring(0, c2); else if (c2 > 1) t = t.TrimEnd(':');
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var r = new List<PaletteItem>();
            void add(string path, string detail, Action run) { if (seen.Add(path)) r.Add(new PaletteItem { Title = path.Length > 0 && path.Contains("\\") ? Path.GetFileName(path) : path, Detail = detail, File = path, Run = () => { run(); if (line > 0) Sci.GoToLine(line - 1); _view.FocusEditor(); } }); }
            foreach (var d in _mru.Concat(_docs)) if (d.Page.Length == 0 && (d != Cur || t.Length > 0)) add(d.Path.Length > 0 && d.Remote == null ? d.Path : d.Name, d.Path.Length > 0 && d.Remote == null ? Where(d.Path) : Loc.T("pal.open"), () => Show(d));
            int open = r.Count;
            foreach (var f in _files) add(f, Where(f), () => { if (File.Exists(f)) Open(f); else Info(Loc.T("open.gone", f)); });
            int project = r.Count;
            foreach (var f in S.Recent) add(f, Where(f), () => { if (File.Exists(f)) Open(f); else { S.Recent.Remove(f); Info(Loc.T("open.gone", f)); } });
            var pattern = t.Trim().Replace('/', '\\');
            // a piece of the path was typed: it is looked for in the whole path
            List<PaletteItem> find(IEnumerable<PaletteItem> l, int max) => pattern.Contains("\\") ? Fuzzy.Find(l.ToList(), pattern, x => x.File, max) : Pick(l.ToList(), pattern, max);
            var all = new List<PaletteItem>();
            void group(string title, List<PaletteItem> l) { if (l.Count > 0) l[0].Head = title; all.AddRange(l); }
            if (pattern.Length == 0)
            {
                // nothing typed yet: what is at hand first
                group(Loc.T("pal.groupOpen"), r.Take(open).ToList());
                group(Loc.T("pal.groupRecent"), r.Skip(project).Take(12).ToList());
                group(Loc.T("pal.groupProject"), r.Skip(open).Take(Math.Min(100, project - open)).ToList());
            }
            else
            {
                group(Loc.T(S.Folder.Length > 0 ? "pal.groupProject" : "pal.groupOpen"), find(r.Take(project), 100));
                group(Loc.T("pal.groupRecent"), find(r.Skip(project), 20));
            }
            return all;
        }

        // ------------------------------------------------------------------ "#": a text in all the files

        readonly DispatcherTimer _textTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        CancellationTokenSource? _textStop;
        string _textFor = "", _textAsked = "";
        List<PaletteItem> _textFound = new List<PaletteItem>();

        List<PaletteItem> TextItems(string text)
        {
            if (text.Trim().Length < 2 || S.Folder.Length == 0) return new List<PaletteItem> { new PaletteItem { Title = Loc.T(S.Folder.Length == 0 ? "pal.textNoFolder" : "pal.textHint"), Icon = Fa.MagnifyingGlass, Run = () => { if (S.Folder.Length == 0) PickFolder(); } } };
            if (_textFor == text) return _textFound;
            _textAsked = text;
            _textTimer.Stop();
            _textTimer.Tick -= FindTextNow;
            _textTimer.Tick += FindTextNow;
            _textTimer.Start();
            return new List<PaletteItem> { new PaletteItem { Title = Loc.T("ff.searching"), Icon = Fa.MagnifyingGlass } };
        }

        async void FindTextNow(object? s, EventArgs e)
        {
            _textTimer.Stop();
            _textStop?.Cancel();
            var stop = _textStop = new CancellationTokenSource();
            var text = _textAsked;
            var root = S.Folder;
            var fs = new FolderSearch { Root = root, Masks = "*.*", Subfolders = true };
            var open = _docs.Where(d => d.IsDirty && d.Path.Length > 0).ToDictionary(d => d.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            List<FileHit> hits;
            try { hits = await Task.Run(() => fs.Find(new SearchQuery { Text = text }, p => open.TryGetValue(p, out var t) ? t : null, stop.Token)); }
            catch (Exception ex) when (ex is OperationCanceledException || ex is IOException || ex is UnauthorizedAccessException) { return; }
            if (stop.IsCancellationRequested || _palette == null || text != _textAsked) return;
            _textFor = text;
            _textFound = hits.Take(200).Select(h => new PaletteItem { Title = h.Text.Trim() is var x && x.Length > 90 ? x.Substring(0, 90) + "…" : x, Detail = Where(h.Path) is var w && w.Length > 0 ? w + "\\" + Path.GetFileName(h.Path) + ":" + h.Line : Path.GetFileName(h.Path) + ":" + h.Line, File = h.Path, Run = () => OpenHit(h, true) }).ToList();
            foreach (var i in _textFound) { int at = i.Title.IndexOf(text, StringComparison.CurrentCultureIgnoreCase); if (at >= 0) i.Marks.AddRange(Enumerable.Range(at, Math.Min(text.Length, i.Title.Length - at))); }
            if (_textFound.Count > 0) _textFound.Insert(0, new PaletteItem { Title = Loc.T(hits.Count > 200 ? "pal.textMore" : "pal.textAll", hits.Count), Icon = Fa.ListUl, Run = () => FindInFiles(text, false) });
            if (_palette.Box.Text == "#" + text) _palette.Fill();
            _textFor = "";          // the files may change until the next time
        }

        List<PaletteItem> HelpItems() => new[] { ("", "pal.helpFile", Fa.File, "quickOpen"), (">", "pal.helpCommand", Fa.Terminal, "palette"), (":", "pal.helpLine", Fa.ArrowRightLong, "goto"), ("@", "pal.helpFunction", Fa.Code, "quickFunction"), ("#", "pal.helpText", Fa.MagnifyingGlass, "") }
            .Select(x => new PaletteItem { Title = (x.Item1.Length > 0 ? x.Item1 + "   " : "") + Loc.T(x.Item2), Icon = x.Item3, Keys = x.Item4.Length > 0 ? _cmd[x.Item4].Keys : "", Fill = x.Item1 }).ToList();

        string Where(string path)
        {
            var d = Path.GetDirectoryName(path) ?? "";
            return S.Folder.Length > 0 && d.StartsWith(S.Folder, StringComparison.OrdinalIgnoreCase) ? d.Substring(S.Folder.Length).TrimStart('\\') : d;
        }
    }
}
