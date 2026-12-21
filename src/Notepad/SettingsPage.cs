using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The settings in a tab: a search, the sections, only the changed ones, the values of the open folder.</summary>
    sealed class SettingsPage : PageView
    {
        readonly MainWindow _w;
        static Settings S => App.Settings;
        public readonly TextBox Find = new TextBox { Height = 36, FontSize = 14, Padding = new Thickness(32, 0, 90, 0) };
        readonly TextBlock _count = Ui.Label("", "muted", 12.5);
        readonly StackPanel _modes = new StackPanel { Orientation = Orientation.Horizontal }, _sections = new StackPanel { Margin = new Thickness(10, 12, 10, 12) }, _list = new StackPanel { Margin = new Thickness(26, 6, 30, 40), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        readonly Dictionary<string, FrameworkElement> _heads = new Dictionary<string, FrameworkElement>(), _rows = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<string, Button> _links = new Dictionary<string, Button>();
        /// <summary>all, changed, folder.</summary>
        public string Mode { get; private set; } = "all";
        /// <summary>The settings on the page now.</summary>
        public List<SettingDef> Shown { get; private set; } = new List<SettingDef>();
        bool _busy;
        static List<string>? _fonts;

        public SettingsPage(MainWindow w)
        {
            _w = w;
            this.Bg("editor");
            var top = new StackPanel { Margin = new Thickness(36, 20, 36, 0) };
            var box = new Grid { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Width = 760 };
            box.Children.Add(Find);
            var glass = Ui.Icon(Fa.MagnifyingGlass, "muted", 13);
            glass.HorizontalAlignment = HorizontalAlignment.Left;
            glass.Margin = new Thickness(13, 0, 0, 0);
            glass.IsHitTestVisible = false;
            box.Children.Add(glass);
            _count.HorizontalAlignment = HorizontalAlignment.Right;
            _count.Margin = new Thickness(0, 0, 13, 0);
            _count.IsHitTestVisible = false;
            box.Children.Add(_count);
            top.SizeChanged += (s, e) => box.Width = Math.Min(760, Math.Max(200, top.ActualWidth));
            top.Children.Add(box);
            _modes.Margin = new Thickness(0, 12, 0, 0);
            top.Children.Add(_modes);
            var all = new DockPanel();
            all.Children.Add(new Border { Child = top }.Line(new Thickness(0, 0, 0, 1)).DockTo(Dock.Top));
            var side = new Border { Width = 246, Child = new ScrollViewer { Content = _sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } }.Line(new Thickness(0, 0, 1, 0));
            all.Children.Add(side.DockTo(Dock.Left));
            all.SizeChanged += (s, e) => side.Visibility = all.ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
            _scroll.Content = _list;
            _scroll.ScrollChanged += (s, e) => MarkSection();
            all.Children.Add(_scroll);
            Child = all;
            Find.TextChanged += (s, e) => { Fill(); _scroll.ScrollToTop(); };
            Find.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && Find.Text.Length > 0) { Find.Text = ""; e.Handled = true; } };
            IsVisibleChanged += (s, e) => { if (!IsVisible) Save(); };
        }

        void Save()
        {
            try { S.Save(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _w.Info(ex.Message); }
        }

        public override void TakeFocus() { if (Shown.Count == 0) Fill(); Find.Focus(); Find.SelectAll(); }

        /// <summary>Called when a setting changed somewhere else too; a field that is being typed in is left alone.</summary>
        public override void Refresh()
        {
            if (_busy || _list.IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox) return;
            double at = _scroll.VerticalOffset;
            Fill();
            _scroll.ScrollToVerticalOffset(at);
        }

        public void SetMode(string mode) { Mode = mode; Fill(); _scroll.ScrollToTop(); }

        /// <summary>To one setting: the php.exe that was not found, the address of the model.</summary>
        public void GoTo(string id)
        {
            Mode = "all";
            Find.Text = "";
            Fill();
            UpdateLayout();
            if (_rows.TryGetValue(id, out var r)) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + r.TranslatePoint(new Point(0, 0), _scroll).Y - 40);
        }

        void Fill()
        {
            if (S.OverFolder.Length == 0 && Mode == "folder") Mode = "all";
            var q = Find.Text.Trim();
            Modes();
            var inMode = SettingsList.All.Where(d => Mode == "all" || Mode == "changed" && d.Changed(S) || Mode == "folder" && d.ForFolder).ToList();
            Shown = inMode.Where(d => SettingsList.Fits(d, q)).ToList();
            _count.Text = q.Length > 0 ? Loc.T("set.found", Shown.Count) : "";
            _list.Children.Clear();
            _heads.Clear();
            _rows.Clear();
            _links.Clear();
            _sections.Children.Clear();
            foreach (var s in SettingsList.Sections)
            {
                var here = Shown.Where(d => d.Section == s).ToList();
                Link(s, here.Count, q.Length > 0 || Mode == "changed");
                if (here.Count == 0) continue;
                var h = Ui.Head(Loc.T(s));
                h.FontSize = 12;
                h.Margin = new Thickness(14, 18, 0, 4);
                _heads[s] = h;
                _list.Children.Add(h);
                foreach (var d in here) { var r = Row(d, q); _rows[d.Id] = r; _list.Children.Add(r); }
            }
            if (Shown.Count == 0)
            {
                var none = Ui.Label(Loc.T(Mode == "changed" && q.Length == 0 ? "set.noChanged" : "pal.none"), "muted", 13.5);
                none.Margin = new Thickness(14, 24, 0, 0);
                _list.Children.Add(none);
            }
            Dispatcher.BeginInvoke(new Action(MarkSection), DispatcherPriority.Loaded);
        }

        void Modes()
        {
            _modes.Children.Clear();
            void tab(string id, string title)
            {
                var l = Ui.Label(title, Mode == id ? "accent" : "muted", 13);
                if (Mode == id) l.FontWeight = FontWeights.SemiBold;
                var b = new Button { Content = l, Style = Ui.Find("Flat"), Height = 30, Padding = new Thickness(8, 0, 8, 0), Focusable = false, Tag = id };
                b.Click += (s, e) => SetMode(id);
                var under = new Border { Child = b, BorderThickness = new Thickness(0, 0, 0, 2), Margin = new Thickness(0, 0, 8, 0), BorderBrush = Brushes.Transparent };
                if (Mode == id) under.SetResourceReference(BorderBrushProperty, "c.accent");
                _modes.Children.Add(under);
            }
            tab("all", Loc.T("set.all"));
            int changed = SettingsList.All.Count(d => d.Changed(S));
            tab("changed", Loc.T("set.changed") + (changed > 0 ? " (" + changed + ")" : ""));
            if (S.OverFolder.Length > 0) tab("folder", Loc.T("set.forFolder", Path.GetFileName(S.OverFolder.TrimEnd('\\')) is var n && n.Length > 0 ? n : S.OverFolder));
        }

        void Link(string section, int n, bool counts)
        {
            var l = Ui.Label(Loc.T(section) + (counts && n > 0 ? "  (" + n + ")" : ""), n > 0 ? "text" : "muted", 13);
            if (n == 0) l.Opacity = 0.6;
            var b = new Button { Content = l, Style = Ui.Find("Flat"), Height = 30, Padding = new Thickness(12, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Left, Focusable = false, IsEnabled = true };
            b.Click += (s, e) => { if (_heads.TryGetValue(section, out var h)) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + h.TranslatePoint(new Point(0, 0), _scroll).Y - 10); };
            _links[section] = b;
            _sections.Children.Add(b);
        }

        /// <summary>The section at the top of the page is marked in the list on the left.</summary>
        void MarkSection()
        {
            if (!IsVisible) return;
            string at = "";
            foreach (var h in _heads) if (at.Length == 0 || h.Value.IsDescendantOf(_scroll) && h.Value.TranslatePoint(new Point(0, 0), _scroll).Y < 60) at = h.Key;
            foreach (var l in _links) if (l.Key == at) l.Value.Bg("selected"); else l.Value.Background = Brushes.Transparent;
        }

        /// <summary>The text with what was searched for on a yellow ground.</summary>
        static TextBlock Marked(string text, string q, string color, double size)
        {
            var t = Ui.Label("", color, size);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            int at = 0;
            foreach (var (a, n) in SettingsList.Hits(text, q))
            {
                if (a > at) t.Inlines.Add(new Run(text.Substring(at, a - at)));
                t.Inlines.Add(new Run(text.Substring(a, n)) { Background = Ui.Brush(0xffe08a), Foreground = Ui.Brush(0x1e2329) });
                at = a + n;
            }
            if (at < text.Length) t.Inlines.Add(new Run(text.Substring(at)));
            return t;
        }

        FrameworkElement Row(SettingDef d, string q)
        {
            var p = new StackPanel();
            bool own = Mode == "folder" && S.IsForFolder(d.Id), changed = Mode != "folder" && d.Changed(S);
            object? value = !d.HasValue ? null : Mode == "folder" ? S.Value(d.Id) : S.User(d.Id);
            var title = Marked(d.Title, q, "text", 13.5);
            title.FontWeight = FontWeights.SemiBold;
            var head = new WrapPanel();
            if (d.Kind == SettingKind.Check)
            {
                var c = new CheckBox { Content = title, IsChecked = value is bool b && b };
                c.Click += (s, e) => Set(d, c.IsChecked == true);
                head.Children.Add(c);
            }
            else head.Children.Add(title);
            if (own || changed)
            {
                var r = new Button { Content = Ui.Label(Loc.T(own ? "set.resetFolder" : "set.reset"), "accent", 12), Style = Ui.Find("Flat"), Height = 20, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(10, 0, 0, 0), Focusable = false, Cursor = Cursors.Hand, Tag = "reset" };
                r.Click += (s, e) => Reset(d);
                head.Children.Add(r);
            }
            else if (Mode != "folder" && S.IsForFolder(d.Id)) { var f = Ui.Label(Loc.T("set.folderHas"), "muted", 12); f.Margin = new Thickness(12, 0, 0, 0); head.Children.Add(f); }
            p.Children.Add(head);
            if (d.Note.Length > 0) { var n = Marked(d.Note, q, "muted", 12.5); n.Margin = new Thickness(d.Kind == SettingKind.Check ? 25 : 0, 3, 0, 0); p.Children.Add(n); }
            FrameworkElement? field = d.Kind == SettingKind.Choice ? Choice(d, value) : d.Kind == SettingKind.Text ? Text(d, (string)(value ?? "")) : d.Kind == SettingKind.Special ? Special(d) : null;
            if (field != null) { field.Margin = new Thickness(0, 7, 0, 0); p.Children.Add(field); }
            return new Border { Child = p, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9, 14, 10), Tag = d.Id, BorderThickness = new Thickness(own || changed ? 3 : 0, 0, 0, 0) }.Line(new Thickness(own || changed ? 3 : 0, 0, 0, 0), "accent");
        }

        // ------------------------------------------------------------------ changes

        public void Set(SettingDef d, object value)
        {
            if (Mode == "folder") S.SetForFolder(d.Id, value); else S.SetUser(d.Id, value);
            Apply(d.Id);
        }

        public void Reset(SettingDef d)
        {
            if (Mode == "folder") S.ClearForFolder(d.Id); else S.SetUser(d.Id, d.Default);
            Apply(d.Id);
        }

        void Apply(string id)
        {
            _busy = true;
            try
            {
                switch (id)
                {
                    case "Theme": _w.ApplyTheme(); break;
                    case "Language": Save(); _busy = false; _w.ApplyLanguage(); return;        // the page is made anew
                    case "MenuInTitle": if (S.MenuInTitle) S.ClassicBars = true; break;
                    case "PhpPath": case "NodePath": _w.CheckAgain(); break;
                    case "AiUrl": S.AiModel = ""; break;
                }
                if (id != "Theme") _w.SettingsChanged();
            }
            finally { _busy = false; }
            Save();
            // the control that was used has done its work: the page may be built again
            Dispatcher.BeginInvoke(new Action(Refresh));
        }

        FrameworkElement Choice(SettingDef d, object? value)
        {
            var c = new ComboBox { Width = 330, HorizontalAlignment = HorizontalAlignment.Left };
            var now = value?.ToString() ?? "";
            foreach (var (id, title) in Items(d.Id, now)) c.Items.Add(new ComboBoxItem { Content = title, Tag = id, IsSelected = id == now });
            c.SelectionChanged += (s, e) => { if (c.SelectedItem is ComboBoxItem x && (string)x.Tag != now) Set(d, value is int ? int.Parse((string)x.Tag) : x.Tag); };
            return c;
        }

        static IEnumerable<(string id, string title)> Items(string id, string now)
        {
            IEnumerable<(string, string)> numbers(params int[] n) => n.Concat(new[] { int.Parse(now) }).Distinct().OrderBy(x => x).Select(x => (x.ToString(), x.ToString()));
            switch (id)
            {
                case "Theme": return new[] { ("system", Loc.T("theme.system")) }.Concat(ThemeDef.All.Select(t => (t.Id, t.Title)));
                case "Language": return new[] { ("ru", "Русский"), ("en", "English") };
                case "SidePlace": return new[] { ("left", Loc.T("lay.left")), ("right", Loc.T("lay.right")) };
                case "PanelPlace": return new[] { ("bottom", Loc.T("lay.bottom")), ("right", Loc.T("lay.right")) };
                case "Font": return (_fonts ??= Fonts.SystemFontFamilies.Select(f => f.Source).Where(IsMono).ToList()).Concat(new[] { now }).Distinct().OrderBy(f => f).Select(f => (f, f));
                case "FontSize": return numbers(Enumerable.Range(8, 17).ToArray());
                case "TabSize": return numbers(2, 3, 4, 8);
                case "NewEncoding": return TextEnc.All.Select(e => (e.Id, e.Title));
                case "NewEol": return new[] { Eol.CrLf, Eol.Lf, Eol.Cr }.Select(e => (e.ToString(), TextFile.EolTitle(e)));
                case "NewLanguage": return Languages.All.Select(l => (l.Id, l.Id == "txt" ? Loc.T("lang.text") : l.Title));
                default: return new[] { (now, now) };
            }
        }

        /// <summary>Same width of "i" and "W": fonts for code.</summary>
        static bool IsMono(string name)
        {
            try
            {
                var f = new Typeface(name);
                if (!f.TryGetGlyphTypeface(out var g) || !g.CharacterToGlyphMap.TryGetValue('i', out var a) || !g.CharacterToGlyphMap.TryGetValue('W', out var b)) return false;
                return Math.Abs(g.AdvanceWidths[a] - g.AdvanceWidths[b]) < 0.001;
            }
            catch (Exception) { return false; }       // a damaged font
        }

        TextBox Text(SettingDef d, string value)
        {
            var t = new TextBox { Width = 430, Text = value, HorizontalAlignment = HorizontalAlignment.Left };
            void done()
            {
                var v = t.Text.Trim();
                if (d.Id == "SiteUrl" && v.Length > 0 && !v.Contains("://")) v = "http://" + v;
                if (v == (Mode == "folder" ? S.Value(d.Id) : S.User(d.Id)) as string) return;
                Set(d, v);
            }
            t.LostKeyboardFocus += (s, e) => done();
            t.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Find.Focus(); } };
            return t;
        }

        // ------------------------------------------------------------------ lines with buttons of their own

        FrameworkElement? Special(SettingDef d)
        {
            Button left(string key, Action a) { var b = Ui.TextButton(Loc.T(key), a); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 8, 0); return b; }
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            switch (d.Id)
            {
                case "themes":
                    row.Children.Add(left("theme.folder", OpenThemes));
                    row.Children.Add(left("theme.reload", () => { App.Themes(); _w.ApplyTheme(); Fill(); }));
                    if (ThemeDef.Errors.Count > 0) row.Children.Add(Ui.Label(string.Join("\n", ThemeDef.Errors), "error", 12));
                    return row;
                case "PhpPath": return Tool(d, "php");
                case "NodePath": return Tool(d, "node");
                case "AiUrl":
                {
                    var p = new StackPanel();
                    p.Children.Add(Text(d, S.AiUrl));
                    if (S.AiUrl.Length > 0 && !AiClient.Near(S.AiUrl)) { var w = Ui.Label(Loc.T("set.aiFar"), "error", 12); w.TextWrapping = TextWrapping.Wrap; w.Margin = new Thickness(0, 4, 0, 0); p.Children.Add(w); }
                    return p;
                }
                case "AiKey":
                {
                    var k = new PasswordBox { Width = 330, Height = 28, Padding = new Thickness(6, 4, 6, 4) }.Bg("field").Fg("text");
                    k.SetResourceReference(Control.BorderBrushProperty, "c.border");
                    k.LostKeyboardFocus += (s, e) => { if (k.Password.Length > 0) { S.AiKey = ServerLink.Hide(k.Password.Trim()); Apply("AiKey"); } };
                    row.Children.Add(k);
                    if (S.AiKey.Length > 0) { var kept = Ui.Label("✓  " + Loc.T("set.aiKeyKept"), "muted", 12); kept.Margin = new Thickness(12, 0, 0, 0); row.Children.Add(kept); }
                    return row;
                }
                case "AiModel": return Models();
                case "keys": row.Children.Add(left("set.keysOpen", () => new KeysWindow(_w).ShowDialog())); return row;
                case "defaultApps": row.Children.Add(left("set.appsOpen", _w.DefaultApps)); return row;
                case "update": row.Children.Add(left("set.updateNow", () => { var _ = _w.CheckUpdate(false); })); return row;
            }
            return null;
        }

        /// <summary>php.exe or node.exe: what was found, with its version, and a button to choose another one.</summary>
        FrameworkElement Tool(SettingDef d, string name)
        {
            var chosen = (string)((Mode == "folder" ? S.Value(d.Id) : S.User(d.Id)) ?? "");
            var row = new WrapPanel();
            var text = Ui.Label("…", "muted");
            text.MaxWidth = 460;
            row.Children.Add(text);
            var pick = Ui.TextButton(Loc.T("set.browse"), () =>
            {
                var o = new Microsoft.Win32.OpenFileDialog { Filter = name + ".exe|" + name + ".exe|*.exe|*.exe" };
                if (o.ShowDialog(_w) != true) return;
                if (Checks.VersionOf(o.FileName).Length == 0) { Msg.Ask(_w, Loc.T("set.notTool", o.FileName, d.Title), "OK"); return; }
                Set(d, o.FileName);
            });
            pick.Margin = new Thickness(14, 0, 0, 0);
            row.Children.Add(pick);
            if (chosen.Length > 0) row.Children.Add(Ui.TextButton(Loc.T("set.auto"), () => Set(d, "")));
            var ui = Dispatcher;
            Task.Run(() =>
            {
                var exe = Checks.Find(name, chosen);
                var v = exe.Length > 0 ? Checks.VersionOf(exe) : "";
                ui.BeginInvoke(new Action(() =>
                {
                    text.Text = v.Length > 0 ? v + "  ·  " + exe : Loc.T("set.notFound");
                    text.ToolTip = exe.Length > 0 ? exe : null;
                    text.Fg(v.Length > 0 ? "text" : "muted");
                }));
            });
            return row;
        }

        FrameworkElement Models()
        {
            var p = new StackPanel();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var c = new ComboBox { Width = 330 };
            var state = Ui.Label("", "muted", 12);
            state.TextWrapping = TextWrapping.Wrap;
            state.Margin = new Thickness(0, 6, 0, 0);
            void fill(IEnumerable<string> models)
            {
                c.Items.Clear();
                c.Items.Add(new ComboBoxItem { Content = Loc.T("set.aiFirst"), Tag = "", IsSelected = S.AiModel.Length == 0 });
                foreach (var m in models.Concat(new[] { S.AiModel }).Where(m => m.Length > 0).Distinct()) c.Items.Add(new ComboBoxItem { Content = m, Tag = m, IsSelected = m == S.AiModel });
            }
            fill(new string[0]);
            c.SelectionChanged += (s, e) => { if (c.SelectedItem is ComboBoxItem x) S.AiModel = (string)x.Tag; };
            row.Children.Add(c);
            var go = Ui.TextButton(Loc.T("set.aiFind"), () => { });
            go.Click += async (s, e) =>
            {
                go.IsEnabled = false;
                state.Text = Loc.T("ai.looking");
                try
                {
                    if (S.AiUrl.Length == 0)
                    {
                        var found = await MainWindow.AiFind();
                        if (found.Count == 0) { state.Text = Loc.T("ai.none"); return; }
                        S.AiUrl = found[0].url;
                        Fill();
                        return;
                    }
                    var a = new AiClient { Url = S.AiUrl, Key = ServerLink.Open(S.AiKey) };
                    var l = await Task.Run(() => a.Models());
                    fill(l);
                    state.Text = Loc.T("set.aiOk", l.Count);
                }
                catch (IOException ex) { state.Text = Loc.T("ai.failed", ex.Message); }
                finally { go.IsEnabled = true; }
            };
            row.Children.Add(go);
            p.Children.Add(row);
            p.Children.Add(state);
            return p;
        }

        void OpenThemes()
        {
            // an example to start from: a copy of the theme that is on now
            try
            {
                Directory.CreateDirectory(AppPaths.UserThemesDir);
                if (Directory.GetFiles(AppPaths.UserThemesDir, "*.json").Length == 0)
                {
                    var o = new JObj { ["ru"] = "Моя тема", ["en"] = "My theme", ["dark"] = Ui.Theme.Dark, ["order"] = 100.0 };
                    var c = new JObj();
                    foreach (var k in ThemeDef.Keys) c[k] = "#" + Ui.Theme[k].ToString("x6");
                    o["colors"] = c;
                    File.WriteAllText(Path.Combine(AppPaths.UserThemesDir, "my-theme.json"), Json.Write(o));
                }
                Process.Start(new ProcessStartInfo(AppPaths.UserThemesDir) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _w.Info(ex.Message); }
        }
    }
}
