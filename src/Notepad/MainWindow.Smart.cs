using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Members of a class after "->", spelling, conflicts of Git, pictures in a tab.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ what follows "->"

        DateTime _indexedAt;
        PhpTypes? _types;
        Doc? _typesDoc;
        int _typesVersion = -1;

        PhpTypes TypesNow()
        {
            var d = Cur!;
            if (_types != null && _typesDoc == d && _typesVersion == d.Version) return _types;
            _typesDoc = d;
            _typesVersion = d.Version;
            return _types = _index.Types(PhpTypes.Scan(TextOf(d), d.Path), d.Path, Php);
        }

        /// <summary>Reads the changed files of the project now and then; the first time the list comes when it is ready.</summary>
        async void FreshIndex(Action? then = null)
        {
            if ((DateTime.UtcNow - _indexedAt).TotalSeconds < 20 || IndexRoot.Length == 0) return;
            bool first = _index.Files == 0;
            _indexedAt = DateTime.UtcNow;
            await UpdateIndex();
            _types = null;
            if (first) then?.Invoke();
        }

        /// <summary>False = not a place after "->" or "::".</summary>
        bool Members(bool asked)
        {
            var s = Sci;
            var d = Cur!;
            if (d.Lang.Id != "php" || s.Length > 2 << 20) return false;
            int pos = s.Caret, a = pos;
            while (a > 0 && (char.IsLetterOrDigit((char)s.ByteAt(a - 1)) || s.ByteAt(a - 1) == '_' || s.ByteAt(a - 1) >= 128 || s.ByteAt(a - 1) == '$')) a--;
            if (a < 2 || !(s.ByteAt(a - 1) == '>' && s.ByteAt(a - 2) == '-' || s.ByteAt(a - 1) == ':' && s.ByteAt(a - 2) == ':') || !InPhp(s, pos)) return false;
            int version = d.Version;
            FreshIndex(() => { if (Cur == d && d.Version == version && Sci.Caret == pos) Members(asked); });
            var t = TextOf(d);
            var types = TypesNow();
            var at = types.At(t, Utf8Map.ToChar(t, pos));
            if (at == null) return false;
            var (cls, st, own, word, _) = at.Value;
            var l = types.Members(cls).Where(m => (own || !m.Hidden) && (st ? m.Kind == 'c' || m.Static || own && m.Kind == 'm' : m.Kind == 'm' || m.Kind == 'p' && !m.Static))
                .Where(m => !(m.Name.StartsWith("__") && !(word.StartsWith("_") || st && own)))
                .Select(m => m.Kind == 'm' ? m.Name + "()" : st && m.Kind == 'p' ? "$" + m.Name : m.Name)
                .Where(n => n.StartsWith(word, StringComparison.OrdinalIgnoreCase) && n != word).Distinct().Take(400).ToList();
            if (l.Count == 0) { if (s.Int(M.AutoCActive) != 0) s.Call(M.AutoCCancel); return true; }
            s.Str(M.AutoCShow, Encoding.UTF8.GetByteCount(word), string.Join(" ", l));
            return true;
        }

        /// <summary>A method was chosen from the list: the cursor goes between its brackets, the parameters are shown.</summary>
        void MemberChosen()
        {
            var s = Sci;
            int p = s.Caret;
            if (Cur!.Lang.Id != "php" || p < 2 || s.ByteAt(p - 1) != ')' || s.ByteAt(p - 2) != '(') return;
            if (s.ByteAt(p) == '(') { s.Call(M.DeleteRange, p - 2, 2); return; }
            int a = s.Int(M.WordStartPosition, p - 2, 1);
            var name = s.Range(a, p - 2);
            var t = TextOf(Cur);
            var at = TypesNow().At(t, Utf8Map.ToChar(t, a));
            var m = at == null ? null : TypesNow().Members(at.Value.cls).FirstOrDefault(x => x.Kind == 'm' && Same(x.Name, name));
            if (m != null && Regex.IsMatch(m.Signature, @"^[^(]*\(\s*\)")) return;            // nothing to fill in
            s.Call(M.GotoPos, p - 1);
            Signature();
        }

        /// <summary>The member that the word at this place is, with the class known.</summary>
        PhpMember? MemberAt(SciWindow s, int pos)
        {
            if (Cur!.Lang.Id != "php" || s.Length > 2 << 20) return null;
            int a = s.Int(M.WordStartPosition, pos, 1), b = s.Int(M.WordEndPosition, pos, 1);
            if (a < 2 || a == b || !(s.ByteAt(a - 1) == '>' && s.ByteAt(a - 2) == '-' || s.ByteAt(a - 1) == ':' && s.ByteAt(a - 2) == ':')) return null;
            var t = TextOf(Cur);
            var at = TypesNow().At(t, Utf8Map.ToChar(t, a));
            if (at == null) return null;
            var w = s.Range(a, b);
            bool call = s.ByteAt(b) == '(';
            return TypesNow().Members(at.Value.cls).FirstOrDefault(m => call ? m.Kind == 'm' && Same(m.Name, w.TrimStart('$')) : m.Kind != 'm' && m.Name == w.TrimStart('$'));
        }

        // ------------------------------------------------------------------ spelling

        bool _spellBusy;

        async void CheckSpelling(Doc d)
        {
            var s = Sci;
            if (!S.Spell || d.Huge || s.Length > 400000 || d.Lang.Id == "diff" || d.Lang.Id == "json") { ClearSpelling(d); return; }
            if (_spellBusy) return;
            _spellBusy = true;
            try
            {
                var t = TextOf(d);
                int version = d.Version;
                s.Call(M.Colourise, s.Int(M.GetEndStyled), -1);
                var parts = new List<(int a, int b)>();
                bool plain = d.Lang.Lexer.Length == 0 || d.Lang.Id == "markdown", page = d.Lang.Lexer == "hypertext";
                if (plain) parts.Add((0, t.Length));
                else
                {
                    // the comments, the strings with Russian words, the text of a page
                    int from = -1, p = 0;
                    Tok kind = Tok.Text;
                    for (int i = 0; i <= t.Length; i++)
                    {
                        var k = Tok.Operator;
                        if (i < t.Length)
                        {
                            int st = s.Int(M.GetStyleIndexAt, p);
                            k = page && st == 0 ? Tok.Header : d.Lang.Styles.TryGetValue(st, out var x) ? x : Tok.Operator;
                            if (k != Tok.Comment && k != Tok.String && k != Tok.Header) k = Tok.Operator;
                            char c = t[i];
                            p += c < 0x80 ? 1 : c < 0x800 ? 2 : c >= 0xD800 && c <= 0xDFFF ? 2 : 3;
                        }
                        if (from >= 0 && (k != kind || i == t.Length)) { if (kind != Tok.String || HasRussian(t, from, i)) parts.Add((from, i)); from = -1; }
                        if (from < 0 && k != Tok.Operator) { from = i; kind = k; }
                    }
                }
                var dir = Path.Combine(AppPaths.AppDir, "data", "spell");
                var bad = await Task.Run(() => { Spelling.Load(dir); return parts.SelectMany(x => Spelling.Find(t, x.a, x.b)).Take(3000).ToList(); });
                if (Cur != d || d.Version != version || !_ready) return;
                ClearSpelling(d);
                var map = new Utf8Map(t);
                foreach (var b in bad) { int a = map.ToByte(b.start); Sci.Call(M.IndicatorFillRange, a, map.ToByte(b.start + b.len) - a); }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { S.Spell = false; Info(ex.Message); }
            finally { _spellBusy = false; }
            if (Cur != null && Cur != d) CheckSpelling(Cur);
        }

        static bool HasRussian(string t, int a, int b) { for (int i = a; i < b; i++) if (t[i] >= 0x400 && t[i] < 0x500) return true; return false; }

        void ClearSpelling(Doc d) => With(d, s => { s.Call(M.SetIndicatorCurrent, EditorStyle.IndSpell); s.Call(M.IndicatorClearRange, 0, s.Length); });

        /// <summary>For the menu of the right button: what the marked word under the pointer may have been.</summary>
        IEnumerable<object> SpellItems()
        {
            Native.GetCursorPos(out var p);
            Native.ScreenToClient(Sci.Handle, ref p);
            return SpellItems(Sci.Int(M.PositionFromPoint, p.X, p.Y));
        }

        internal List<object> SpellItems(int pos)
        {
            var l = new List<object>();
            if (pos < 0 || !S.Spell || Sci.Int(M.IndicatorValueAt, EditorStyle.IndSpell, pos) == 0) return l;
            int a = Sci.Int(M.IndicatorStart, EditorStyle.IndSpell, pos), b = Sci.Int(M.IndicatorEnd, EditorStyle.IndSpell, pos);
            var w = Sci.Range(a, b);
            if (w.Length == 0 || w.Length > 60) return l;
            foreach (var x in Spelling.Suggest(w)) { var i = Item(x, "", () => { if (Editable() && Sci.Range(a, b) == w) Sci.Replace(a, b, x); }); i.FontWeight = FontWeights.SemiBold; l.Add(i); }
            if (l.Count == 0) l.Add(Item(Loc.T("spell.nothing"), "", () => { }, null, false));
            l.Add(Item(Loc.T("spell.learn", w), Fa.Plus, () => { try { Spelling.Learn(w); } catch (IOException ex) { Info(ex.Message); } CheckSpelling(Cur!); }));
            l.Add(new Separator());
            return l;
        }

        // ------------------------------------------------------------------ conflicts

        Border? _conflictBar;
        Doc? _conflictDoc;
        int _conflictCount;

        void ShowConflicts(Doc d)
        {
            var l = Sci.Length > 8 << 20 ? new List<Conflict>() : Conflict.Find(TextOf(d));
            Sci.Call(M.MarkerDeleteAll, EditorStyle.MarkOurs);
            Sci.Call(M.MarkerDeleteAll, EditorStyle.MarkTheirs);
            foreach (var c in l)
            {
                bool theirs = false;
                int line = c.Line - 1;
                foreach (var x in TextOf(d).Substring(c.Start, c.End - c.Start).TrimEnd('\n').Split('\n'))
                {
                    if (x.StartsWith("=======")) theirs = true;
                    Sci.Call(M.MarkerAdd, line++, theirs ? EditorStyle.MarkTheirs : EditorStyle.MarkOurs);
                }
            }
            // the bar is not built again after every letter, and stays away once it was closed
            if (_conflictDoc == d && _conflictCount == l.Count) return;
            _conflictDoc = d;
            _conflictCount = l.Count;
            if (_conflictBar != null) { _infos.Children.Remove(_conflictBar); _conflictBar = null; }
            if (l.Count == 0) return;
            _conflictBar = Info(Loc.Plural("cfl.count", l.Count), (Loc.T("cfl.open"), () => { if (ConflictsOf(d).Count > 0) new ConflictWindow(this, d).Show(); _conflictDoc = null; ShowConflicts(d); }), (Loc.T("cfl.next"), () => { _conflictDoc = null; ShowConflicts(d); var n = Conflict.Find(TextOf(d)); if (n.Count > 0) Sci.GoToLine((n.FirstOrDefault(x => x.Line - 1 > Sci.CaretLine) ?? n[0]).Line - 1); }));
        }

        public List<Conflict> ConflictsOf(Doc d) => _docs.Contains(d) ? Conflict.Find(TextOf(d)) : new List<Conflict>();

        public void Resolve(Doc d, Conflict c, string choice)
        {
            var t = TextOf(d);
            if (!_docs.Contains(d) || c.End > t.Length || d.ReadOnly) return;
            Show(d);
            var m = new Utf8Map(t);
            int a = m.ToByte(c.Start), b = m.ToByte(c.End);
            Sci.Call(M.BeginUndoAction);
            Sci.Replace(a, b, c.Result(choice));
            Sci.Call(M.EndUndoAction);
            Sci.Select(a, a);
            Sci.Center();
            ShowConflicts(d);
            if (ConflictsOf(d).Count > 0 || d.Path.Length == 0 || d.Remote != null) return;
            var repo = RepoOf(Path.GetDirectoryName(d.Path)!);
            if (repo.Length > 0 && Git.Exe.Length > 0)
                Info(Loc.T("cfl.done", d.Name), (Loc.T("cfl.add"), async () => { if (!Save(d)) return; var r = await Git.Run(repo, "", "add", "--", d.Path); if (r.Code != 0) Info(r.Text); else { Say(Loc.T("cfl.added", d.Name)); await LoadGit(); } }));
        }

        // ------------------------------------------------------------------ pictures

        readonly Grid _pic = new Grid { Visibility = Visibility.Collapsed };
        Image? _picImage;
        BitmapSource? _picSource;
        TextBlock? _picInfo;
        ScaleTransform _picZoom = new ScaleTransform(1, 1);
        ScrollViewer? _picScroll;

        /// <summary>A tab with a picture: the editor under it is empty and cannot be written to.</summary>
        void ShowPicture(Doc d)
        {
            if (d.Picture.Length == 0) { if (_pic.Visibility == Visibility.Visible) { _pic.Visibility = Visibility.Collapsed; _ed1.Visibility = Visibility.Visible; if (_split) _ed2.Visibility = Visibility.Visible; } return; }
            _pic.Children.Clear();
            Grid.SetColumn(_pic, _view == _ed1 ? 0 : 2);
            _view.Visibility = Visibility.Hidden;
            _sticky.Visibility = Visibility.Collapsed;
            _pic.Visibility = Visibility.Visible;
            _pic.Bg("editor");
            _picSource = null;
            var note = "";
            long size = 0;
            try
            {
                size = new FileInfo(d.Path).Length;
                using (var m = new MemoryStream(File.ReadAllBytes(d.Path)))
                {
                    var f = BitmapDecoder.Create(m, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    _picSource = f.Frames.OrderByDescending(x => x.PixelWidth).First();          // an icon has several
                    note = f.Frames.Count > 1 ? "  ·  " + Loc.T("pic.frames", f.Frames.Count) : "";
                }
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is FormatException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.COMException || ex is OverflowException)
            {
                var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                p.Children.Add(Ui.Label(Loc.T("pic.cannot"), "muted", 14));
                var b = Ui.TextButton(Loc.T("pic.other"), () => Shell(d.Path));
                b.Margin = new Thickness(0, 12, 0, 0);
                p.Children.Add(b);
                _pic.Children.Add(p);
                return;
            }
            var src = _picSource!;
            var dpi = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
            // a chess board shows what is transparent
            var board = new DrawingBrush(new DrawingGroup { Children = { new GeometryDrawing(Ui.Brush(Ui.Theme.Dark ? 0x3a3d42 : 0xffffff), null, new RectangleGeometry(new Rect(0, 0, 16, 16))), new GeometryDrawing(Ui.Brush(Ui.Theme.Dark ? 0x2f3237 : 0xe4e7eb), null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 8, 8)), new RectangleGeometry(new Rect(8, 8, 8, 8)) } }) } }) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
            _picImage = new Image { Source = src, Width = src.PixelWidth / dpi, Height = src.PixelHeight / dpi, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_picImage, BitmapScalingMode.HighQuality);
            _picZoom = new ScaleTransform(1, 1);
            var box = new Border { Child = _picImage, Background = board, LayoutTransform = _picZoom, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _picScroll = new ScrollViewer { Content = box, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 32), Focusable = true, FocusVisualStyle = null };
            _pic.Children.Add(_picScroll);
            _picInfo = Ui.Label("", "muted", 12.5);
            _picInfo.Margin = new Thickness(14, 0, 14, 0);
            var zoom = new StackPanel { Orientation = Orientation.Horizontal };
            void set(double z) { z = Math.Max(0.05, Math.Min(32, z)); _picZoom.ScaleX = _picZoom.ScaleY = z; RenderOptions.SetBitmapScalingMode(_picImage, z >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality); info(); }
            string color = "";
            void info() => _picInfo.Text = src.PixelWidth + " × " + src.PixelHeight + note + "  ·  " + (size < 10240 ? size.ToString("N0", Loc.Culture) + " B" : (size / 1024.0).ToString("N0", Loc.Culture) + " KB") + "  ·  " + Math.Round(_picZoom.ScaleX * 100) + "%" + color;
            zoom.Children.Add(Ui.IconButton(Fa.MagnifyingGlassMinus, "−", () => set(_picZoom.ScaleX / 1.25), 12, 28, 26));
            zoom.Children.Add(Ui.IconButton(Fa.MagnifyingGlassPlus, "+", () => set(_picZoom.ScaleX * 1.25), 12, 28, 26));
            var one = Ui.TextButton("1:1", () => set(1));
            one.MinWidth = 44; one.Height = 26;
            zoom.Children.Add(one);
            double fit() => Math.Min(1, Math.Min((_pic.ActualWidth - 24) / _picImage.Width, (_pic.ActualHeight - 56) / _picImage.Height));
            var all = Ui.TextButton(Loc.T("pic.fit"), () => set(fit()));
            all.Height = 26;
            zoom.Children.Add(all);
            var bar = new DockPanel { Height = 32, VerticalAlignment = VerticalAlignment.Bottom }.Bg("panel");
            zoom.Margin = new Thickness(0, 0, 8, 0);
            bar.Children.Add(zoom.DockTo(Dock.Right));
            bar.Children.Add(_picInfo);
            _pic.Children.Add(bar);
            _picScroll.PreviewMouseWheel += (s, e) => { if (Keyboard.Modifiers != ModifierKeys.Control && !(_picZoom.ScaleX < 1 && _picScroll.ScrollableHeight == 0)) return; set(_picZoom.ScaleX * (e.Delta > 0 ? 1.25 : 0.8)); e.Handled = true; };
            _picImage.MouseMove += (s, e) =>
            {
                var c = PixelAt(src, e.GetPosition(_picImage).X / _picImage.Width, e.GetPosition(_picImage).Y / _picImage.Height);
                color = c == null ? "" : "  ·  " + c.Value.x + ", " + c.Value.y + "  ·  #" + c.Value.rgb.ToString("x6") + (c.Value.a < 255 ? " (" + Math.Round(c.Value.a / 2.55) + "%)" : "");
                info();
            };
            _picImage.MouseLeave += (s, e) => { color = ""; info(); };
            _picImage.MouseLeftButtonUp += (s, e) => { var c = PixelAt(src, e.GetPosition(_picImage).X / _picImage.Width, e.GetPosition(_picImage).Y / _picImage.Height); if (c != null) { Copy("#" + c.Value.rgb.ToString("x6")); Say(Loc.T("pic.copied", "#" + c.Value.rgb.ToString("x6"))); } };
            info();
            Dispatcher.BeginInvoke(new Action(() => { if (_pic.ActualWidth > 60 && fit() < 1) set(fit()); }), System.Windows.Threading.DispatcherPriority.Loaded);
            var scroll = _picScroll;
            Dispatcher.BeginInvoke(new Action(() => { if (_picScroll == scroll && _pic.Visibility == Visibility.Visible && IsActive) Keyboard.Focus(scroll); }), System.Windows.Threading.DispatcherPriority.Input);
        }

        internal static (int x, int y, int rgb, int a)? PixelAt(BitmapSource s, double fx, double fy)
        {
            int x = (int)(fx * s.PixelWidth), y = (int)(fy * s.PixelHeight);
            if (x < 0 || y < 0 || x >= s.PixelWidth || y >= s.PixelHeight) return null;
            var c = new FormatConvertedBitmap(new CroppedBitmap(s, new Int32Rect(x, y, 1, 1)), PixelFormats.Bgra32, null, 0);
            var b = new byte[4];
            c.CopyPixels(b, 4, 0);
            return (x, y, b[2] << 16 | b[1] << 8 | b[0], b[3]);
        }
    }

    /// <summary>One conflict after another: ours and theirs side by side, with a button for each way out.</summary>
    sealed class ConflictWindow : Dialog
    {
        readonly MainWindow _w;
        readonly Doc _d;
        int _at;
        readonly TextBlock _count = Ui.Label("", "muted"), _left = Ui.Label("", "saved", 12.5), _right = Ui.Label("", "accent", 12.5);
        readonly TextBox _a = Box(), _b = Box();

        static TextBox Box() => new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 360, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(8, 6, 8, 6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };

        public ConflictWindow(MainWindow w, Doc d) : base(w, Loc.T("cfl.title", d.Name), 980)
        {
            _w = w;
            _d = d;
            var top = new DockPanel();
            top.Children.Add(Ui.IconButton(Fa.ArrowUp, Loc.T("cmp.prev"), () => { _at--; Fill(); }).DockTo(Dock.Left));
            top.Children.Add(Ui.IconButton(Fa.ArrowDown, Loc.T("cmp.next"), () => { _at++; Fill(); }).DockTo(Dock.Left));
            _count.Margin = new Thickness(10, 0, 0, 0);
            top.Children.Add(_count);
            Body.Children.Add(top);
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            void side(TextBlock t, TextBox b, int col) { var p = new StackPanel(); t.Margin = new Thickness(2, 0, 0, 5); p.Children.Add(t); p.Children.Add(b); g.Children.Add(p.At(0, col)); }
            side(_left, _a, 0);
            side(_right, _b, 2);
            Body.Children.Add(g);
            void choose(string key, string c, bool first = false) => Buttons.Children.Add(Ui.TextButton(Loc.T(key), () => Take(c), first));
            choose("cfl.ours", "ours", true);
            choose("cfl.theirs", "theirs");
            choose("cfl.both", "both");
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close));
            Body.Children.Add(Buttons);
            Fill();
        }

        public void Take(string c)
        {
            var l = _w.ConflictsOf(_d);
            if (_at < l.Count) _w.Resolve(_d, l[_at], c);
            Fill();
        }

        void Fill()
        {
            var l = _w.ConflictsOf(_d);
            if (l.Count == 0) { Close(); return; }
            _at = (_at % l.Count + l.Count) % l.Count;
            var c = l[_at];
            _count.Text = Loc.T("cfl.at", _at + 1, l.Count, c.Line);
            _left.Text = Loc.T("cfl.ours") + (c.OurName.Length > 0 ? "  (" + c.OurName + ")" : "");
            _right.Text = Loc.T("cfl.theirs") + (c.TheirName.Length > 0 ? "  (" + c.TheirName + ")" : "");
            _a.Text = c.Ours;
            _b.Text = c.Theirs;
        }
    }

    /// <summary>A regular expression tried on a text, by the PCRE of the user's PHP or by the engine of this program.</summary>
    sealed class RegexWindow : Dialog
    {
        readonly TextBox _rx, _with, _text;
        readonly TextBlock _note = Ui.Label("", "muted", 12);
        readonly ListBox _list = new ListBox { Height = 170, FontFamily = new FontFamily("Consolas") };
        readonly TextBox _out;
        readonly ComboBox _engine = new ComboBox { Width = 190 };
        readonly System.Windows.Threading.DispatcherTimer _t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly string _php;
        readonly Marks _marks;
        int _turn;
        public List<RegexHit> Hits = new List<RegexHit>();
        public string Error => _note.Text;

        public RegexWindow(MainWindow w, string pattern, string sample, string php) : base(w, Loc.T("cmd.regex"), 820)
        {
            _php = php;
            TextBox box(string key, string v, double h = 28)
            {
                var l = Ui.Label(Loc.T(key), "muted", 11.5);
                l.Margin = new Thickness(0, 8, 0, 3);
                Body.Children.Add(l);
                var b = new TextBox { Text = v, FontFamily = new FontFamily("Consolas"), FontSize = 13.5, Height = h };
                if (h > 40) { b.AcceptsReturn = true; b.AcceptsTab = true; b.TextWrapping = TextWrapping.Wrap; b.VerticalContentAlignment = VerticalAlignment.Top; b.Padding = new Thickness(8, 6, 8, 6); b.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
                return b;
            }
            _rx = box("rx.pattern", pattern);
            var row = new DockPanel();
            if (php.Length > 0) _engine.Items.Add(new ComboBoxItem { Content = "PHP (preg_*)", Tag = "php", IsSelected = true });
            _engine.Items.Add(new ComboBoxItem { Content = Loc.T("rx.own"), Tag = "net", IsSelected = php.Length == 0 });
            _engine.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(_engine.DockTo(Dock.Right));
            row.Children.Add(_rx);
            Body.Children.Add(row);
            _rx.ToolTip = Loc.T("rx.tip");
            _note.Margin = new Thickness(2, 5, 0, 0);
            _note.TextWrapping = TextWrapping.Wrap;
            _text = box("rx.text", sample, 170);
            var over = new AdornerDecorator { Child = _text };
            Body.Children.Add(over);
            _marks = new Marks(_text);
            Loaded += (s, e) => { AdornerLayer.GetAdornerLayer(_text)!.Add(_marks); _rx.Focus(); _rx.CaretIndex = _rx.Text.Length; };
            Body.Children.Add(_note);
            Body.Children.Add(_list);
            _with = box("rx.with", "");
            Body.Children.Add(_with);
            _out = new TextBox { IsReadOnly = true, Height = 74, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(8, 6, 8, 6), FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Body.Children.Add(_out);
            Buttons.Children.Add(Ui.TextButton(Loc.T("rx.copy"), () => { var (p, f) = RegexLab.Cut(_rx.Text); w.CopyText(RegexLab.PhpString(p, f)); }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close, true));
            Body.Children.Add(Buttons);
            _t.Tick += (s, e) => { _t.Stop(); var _ = Try(); };
            foreach (var b in new[] { _rx, _with, _text }) b.TextChanged += (s, e) => { _t.Stop(); _t.Start(); };
            _engine.SelectionChanged += (s, e) => { _t.Stop(); _t.Start(); };
            _list.SelectionChanged += (s, e) => { if ((_list.SelectedItem as ListBoxItem)?.Tag is RegexHit h && h.Start + h.Length <= _text.Text.Length) { _text.Select(h.Start, h.Length); var r = _text.GetLineIndexFromCharacterIndex(h.Start); if (r >= 0) _text.ScrollToLine(r); } };
            Closed += (s, e) => _t.Stop();
            _t.Start();
        }

        public async Task Try()
        {
            int turn = ++_turn;
            var (p, f) = RegexLab.Cut(_rx.Text);
            string text = _text.Text, with = _with.Text;
            bool php = (_engine.SelectedItem as ComboBoxItem)?.Tag as string == "php";
            if (p.Length == 0) { Show_(new List<RegexHit>(), "", ""); return; }
            try
            {
                var (hits, r) = await Task.Run(() =>
                {
                    if (php) return RegexLab.Php(_php, p, f, text, with.Length > 0 ? with : null);
                    var h = RegexLab.Net(p, f, text);
                    var o = RegexOptions.CultureInvariant | (f.Contains("i") ? RegexOptions.IgnoreCase : 0) | (f.Contains("m") ? RegexOptions.Multiline : 0) | (f.Contains("s") ? RegexOptions.Singleline : 0);
                    return (h, with.Length > 0 ? Regex.Replace(text, p, with, o, TimeSpan.FromSeconds(2)) : null);
                });
                if (turn == _turn) Show_(hits, hits.Count == 0 ? Loc.T("rx.none") : Loc.Plural("rx.count", hits.Count), r ?? "");
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is RegexMatchTimeoutException || ex is IOException || ex is TimeoutException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { if (turn == _turn) { Show_(new List<RegexHit>(), ex.Message, ""); _note.Fg("error"); } }
        }

        void Show_(List<RegexHit> l, string note, string replaced)
        {
            Hits = l;
            _note.Text = note;
            _note.Fg("muted");
            _out.Text = replaced;
            _out.Visibility = replaced.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _list.Items.Clear();
            foreach (var h in l.Take(200))
            {
                var t = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                var m = new Run(h.Start + h.Length <= _text.Text.Length ? _text.Text.Substring(h.Start, h.Length).Replace("\r", "").Replace("\n", "↵") : "") { FontWeight = FontWeights.Bold };
                m.SetResourceReference(TextElement.ForegroundProperty, "c.accent");
                t.Inlines.Add(m);
                foreach (var g in h.Groups) { var k = new Run("    " + g.name + ": "); k.SetResourceReference(TextElement.ForegroundProperty, "c.muted"); t.Inlines.Add(k); t.Inlines.Add(new Run(g.start < 0 ? "—" : g.text.Replace("\r", "").Replace("\n", "↵"))); }
                _list.Items.Add(new ListBoxItem { Content = t, Tag = h });
            }
            _marks.Hits = l;
            _marks.InvalidateVisual();
        }

        /// <summary>The matches painted over the text field.</summary>
        sealed class Marks : Adorner
        {
            public List<RegexHit> Hits = new List<RegexHit>();
            readonly TextBox _b;
            public Marks(TextBox b) : base(b) { _b = b; IsHitTestVisible = false; b.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => InvalidateVisual())); b.SizeChanged += (s, e) => InvalidateVisual(); }

            protected override void OnRender(DrawingContext g)
            {
                var c = Ui.Rgb(Ui.Theme["match"]);
                var brushes = new[] { new SolidColorBrush(Color.FromArgb(90, c.R, c.G, c.B)), new SolidColorBrush(Color.FromArgb(50, c.R, c.G, c.B)) };
                g.PushClip(new RectangleGeometry(new Rect(1, 1, Math.Max(0, _b.ActualWidth - 2), Math.Max(0, _b.ActualHeight - 2))));
                int n = 0;
                foreach (var h in Hits.Take(400))
                {
                    var b = brushes[n++ % 2];
                    int end = Math.Min(_b.Text.Length, h.Start + h.Length);
                    for (int i = h.Start; i < end;)
                    {
                        int line = _b.GetLineIndexFromCharacterIndex(i);
                        if (line < 0) break;
                        int stop = Math.Min(end, _b.GetCharacterIndexFromLineIndex(line) + _b.GetLineLength(line));
                        if (stop <= i) stop = i + 1;
                        Rect a = _b.GetRectFromCharacterIndex(i), z = _b.GetRectFromCharacterIndex(stop - 1, true);
                        if (!a.IsEmpty && !z.IsEmpty && a.Bottom > 0 && a.Top < _b.ActualHeight) g.DrawRectangle(b, null, new Rect(a.Left, a.Top, Math.Max(3, z.Left - a.Left), a.Height));
                        i = stop;
                    }
                }
                g.Pop();
            }
        }
    }
}
