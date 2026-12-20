using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>Find, replace, find in files and mark in one window, as in Notepad++.</summary>
    sealed class FindWindow : Dialog
    {
        readonly MainWindow _w;
        readonly Settings S;
        public string Tab { get; private set; } = "find";
        readonly StackPanel _tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        public readonly TextBox What, With, Masks, Dir;
        readonly FrameworkElement _withRow, _masksRow, _dirRow;
        readonly CheckBox _back, _word, _case, _wrap, _sel, _sub, _bookmarks, _purge, _dot, _clear;
        readonly RadioButton _normal, _ext, _rx, _onBlur, _always;
        readonly CheckBox _alpha;
        readonly Slider _level = new Slider { Minimum = 60, Maximum = 240, Width = 120, Margin = new Thickness(26, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        readonly StackPanel _buttons = new StackPanel();
        readonly TextBlock _state = Ui.Label("", "muted", 12);
        public string State => _state.Text;

        static TextBlock Text(string key) => Ui.Label(Loc.T(key), "text", 12.5);

        public FindWindow(MainWindow w, Settings s) : base(w, Loc.T("fw.title"), 760)
        {
            _w = w;
            S = s;
            Body.Margin = new Thickness(20, 0, 20, 14);
            Body.Children.Add(_tabs);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            FrameworkElement row(int r, string key, TextBox box, List<string>? history, UIElement? extra = null)
            {
                var l = Text(key);
                l.VerticalAlignment = VerticalAlignment.Center;
                l.Margin = new Thickness(0, 0, 10, 8);
                g.Children.Add(l.At(r, 0));
                var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                if (extra != null) d.Children.Add(extra.DockTo(Dock.Right));
                if (history != null)
                {
                    var b = Ui.IconButton(Fa.ChevronDown, Loc.T("fw.history"), () => { }, 11, 26, 28);
                    b.Click += (o, e) =>
                    {
                        var m = new ContextMenu { PlacementTarget = box, Placement = PlacementMode.Bottom, MinWidth = box.ActualWidth };
                        foreach (var x in history.Take(20)) { var i = new MenuItem { Header = new TextBlock { Text = x } }; i.Click += (p, q) => { box.Text = x; box.Focus(); box.SelectAll(); }; m.Items.Add(i); }
                        if (m.Items.Count > 0) m.IsOpen = true;
                    };
                    d.Children.Add(b.DockTo(Dock.Right));
                }
                box.FontFamily = new System.Windows.Media.FontFamily(S.Font);
                d.Children.Add(box);
                g.Children.Add(d.At(r, 1));
                d.Tag = l;
                return d;
            }
            What = new TextBox();
            With = new TextBox();
            Masks = new TextBox { Text = S.FindMasks, ToolTip = Loc.T("ff.masksTip") };
            Dir = new TextBox { Text = S.FindDir.Length > 0 ? S.FindDir : S.Folder };
            row(0, "fw.what", What, S.FindHistory);
            _withRow = row(1, "fw.with", With, S.ReplaceHistory);
            _masksRow = row(2, "fw.masks", Masks, null);
            var browse = Ui.TextButton("…", () => { var f = Native.PickFolder(new WindowInteropHelper(this).Handle, Loc.T("fw.dir"), Dir.Text); if (f != null) Dir.Text = f; });
            browse.Height = 28; browse.MinWidth = 34; browse.Margin = new Thickness(6, 0, 0, 0);
            var proj = Ui.TextButton(Loc.T("fw.project"), () => Dir.Text = S.Folder);
            proj.Height = 28; proj.Margin = new Thickness(6, 0, 0, 0);
            var extras = new StackPanel { Orientation = Orientation.Horizontal };
            extras.Children.Add(browse);
            extras.Children.Add(proj);
            _dirRow = row(3, "fw.dir", Dir, null, extras);
            What.PreviewKeyDown += Enter;
            With.PreviewKeyDown += Enter;
            Masks.PreviewKeyDown += Enter;
            Dir.PreviewKeyDown += Enter;

            // the options on the left, the way of searching and the transparency on the right of them
            var opts = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            opts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            opts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel();
            CheckBox check(Panel p, string key, bool on, Action<bool> set) { var c = new CheckBox { Content = Loc.T(key), IsChecked = on, Margin = new Thickness(0, 0, 0, 7) }; c.Click += (o, e) => set(c.IsChecked == true); p.Children.Add(c); return c; }
            _back = check(left, "fw.back", S.FindBack, v => S.FindBack = v);
            _word = check(left, "fw.word", false, v => { });
            _case = check(left, "fw.case", false, v => { });
            _wrap = check(left, "fw.wrap", S.FindWrap, v => S.FindWrap = v);
            _sel = check(left, "fw.inSelection", false, v => { });
            _sub = check(left, "fw.sub", S.FindSub, v => S.FindSub = v);
            _bookmarks = check(left, "fw.bookmarks", S.MarkBookmarks, v => S.MarkBookmarks = v);
            _purge = check(left, "fw.purge", S.MarkPurge, v => S.MarkPurge = v);
            opts.Children.Add(left);
            var right = new StackPanel();
            var mode = Ui.Label(Loc.T("fw.mode"), "muted", 12);
            mode.Margin = new Thickness(0, 0, 0, 6);
            right.Children.Add(mode);
            RadioButton radio(Panel p, string key, string group, bool on) { var r = new RadioButton { Content = Loc.T(key), GroupName = group, IsChecked = on, Margin = new Thickness(0, 0, 0, 7) }; p.Children.Add(r); return r; }
            _normal = radio(right, "fw.normal", "mode", true);
            _ext = radio(right, "fw.extended", "mode", false);
            var rxRow = new StackPanel { Orientation = Orientation.Horizontal };
            _rx = radio(rxRow, "fw.regex", "mode", false);
            right.Children.Add(rxRow);
            _dot = check(right, "fw.dot", S.FindDot, v => S.FindDot = v);
            _dot.Margin = new Thickness(26, 0, 0, 7);
            foreach (var r in new[] { _normal, _ext, _rx }) r.Checked += (o, e) => _dot.IsEnabled = _rx.IsChecked == true;
            var tr = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            _alpha = check(tr, "fw.alpha", S.FindAlphaMode != "off", v => { if (!v) S.FindAlphaMode = "off"; else S.FindAlphaMode = _always!.IsChecked == true ? "always" : "focus"; Opaque(); });
            _alpha.Margin = new Thickness(0, 0, 0, 5);
            var how = new StackPanel { Margin = new Thickness(26, 0, 0, 0) };
            _onBlur = radio(how, "fw.onBlur", "alpha", S.FindAlphaMode != "always");
            _always = radio(how, "fw.always", "alpha", S.FindAlphaMode == "always");
            _onBlur.Checked += (o, e) => { if (_alpha.IsChecked == true) { S.FindAlphaMode = "focus"; Opaque(); } };
            _always.Checked += (o, e) => { if (_alpha.IsChecked == true) { S.FindAlphaMode = "always"; Opaque(); } };
            tr.Children.Add(how);
            _level.Value = S.FindAlpha;
            _level.ValueChanged += (o, e) => { S.FindAlpha = (int)_level.Value; Opaque(); };
            tr.Children.Add(_level);
            right.Children.Add(tr);
            opts.Children.Add(right.At(0, 1));
            var leftSide = new StackPanel();
            leftSide.Children.Add(g);
            leftSide.Children.Add(opts);
            var all = new DockPanel();
            _buttons.Width = 196;
            _buttons.Margin = new Thickness(16, 0, 0, 0);
            all.Children.Add(_buttons.DockTo(Dock.Right));
            all.Children.Add(leftSide);
            Body.Children.Add(all);
            _state.TextWrapping = TextWrapping.Wrap;
            _state.MinHeight = 18;
            _state.Margin = new Thickness(0, 10, 0, 0);
            Body.Children.Add(_state);
            _clear = new CheckBox();

            Activated += (o, e) => Opaque();
            Deactivated += (o, e) => Opaque();
            SourceInitialized += (o, e) => Opaque();
            Closed += (o, e) => { S.FindDir = Dir.Text.Trim(); S.FindMasks = Masks.Text.Trim().Length > 0 ? Masks.Text.Trim() : "*.*"; };
        }

        // ------------------------------------------------------------------ the tabs

        public void Show(string tab)
        {
            Tab = tab;
            _tabs.Children.Clear();
            foreach (var (id, key) in new[] { ("find", "fw.tabFind"), ("replace", "fw.tabReplace"), ("files", "fw.tabFiles"), ("mark", "fw.tabMark") })
            {
                var b = new Button { Content = Loc.T(key), Style = Ui.Find("Flat"), Height = 30, Padding = new Thickness(14, 0, 14, 0), Focusable = false, Margin = new Thickness(0, 0, 2, 0) };
                if (id == tab) b.Bg("selected");
                b.Click += (o, e) => Show(id);
                _tabs.Children.Add(b);
            }
            Visibility vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            bool files = tab == "files";
            void both(FrameworkElement e, bool on) { e.Visibility = vis(on); ((UIElement)e.Tag).Visibility = vis(on); }
            both(_withRow, tab == "replace" || files);
            both(_masksRow, files);
            both(_dirRow, files);
            _back.Visibility = _wrap.Visibility = vis(tab == "find" || tab == "replace");
            _sel.Visibility = vis(!files);
            _sub.Visibility = vis(files);
            _bookmarks.Visibility = _purge.Visibility = vis(tab == "mark");
            _buttons.Children.Clear();
            void button(string key, Action a, bool main = false)
            {
                var b = Ui.TextButton(Loc.T(key), a, main);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.Margin = new Thickness(0, 0, 0, 7);
                b.MinHeight = 30;
                b.Height = double.NaN;
                if (b.Content is string t) b.Content = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
                _buttons.Children.Add(b);
            }
            switch (tab)
            {
                case "find":
                    button("fw.next", () => Next(), true);
                    button("fw.count", () => Say(_w.WinCount(Query(), _sel.IsChecked == true)));
                    button("fw.allHere", () => { Remember(); _w.WinFindAll(Query(), false); });
                    button("fw.allTabs", () => { Remember(); _w.WinFindAll(Query(), true); });
                    break;
                case "replace":
                    button("fw.next", () => Next(), true);
                    button("fw.replace", () => { Remember(); Say(_w.WinReplace(Query(), With.Text, _sel.IsChecked == true, _wrap.IsChecked == true)); });
                    button("fw.replaceAll", () => { Remember(); Say(_w.WinReplaceAll(Query(), With.Text, _sel.IsChecked == true, false)); });
                    button("fw.replaceTabs", () => { Remember(); Say(_w.WinReplaceAll(Query(), With.Text, false, true)); });
                    break;
                case "files":
                    button("fw.findAll", () => { var _ = Files(false); }, true);
                    button("fw.replaceFiles", () => { var _ = Files(true); });
                    break;
                case "mark":
                    button("fw.markAll", () => { Remember(); Say(_w.WinMark(Query(), _sel.IsChecked == true, _bookmarks.IsChecked == true, _purge.IsChecked == true)); }, true);
                    button("fw.clearMarks", () => { _w.WinClearMarks(); Say(""); });
                    button("fw.copyMarked", () => Say(_w.WinCopyMarked()));
                    break;
            }
            button("close", Close);
            Title = Loc.T(tab == "find" ? "fw.tabFind" : tab == "replace" ? "fw.tabReplace" : tab == "files" ? "fw.tabFiles" : "fw.tabMark");
            Say("");
        }

        void Enter(object o, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (Tab == "files") { var _ = Files(false); return; }
            if (Tab == "mark") { Say(_w.WinMark(Query(), _sel.IsChecked == true, _bookmarks.IsChecked == true, _purge.IsChecked == true)); return; }
            Next((Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }

        // ------------------------------------------------------------------ the work

        public SearchQuery Query() => new SearchQuery { Text = What.Text, Case = _case.IsChecked == true, Word = _word.IsChecked == true, Regex = _rx.IsChecked == true, Extended = _ext.IsChecked == true, Dot = _rx.IsChecked == true && _dot.IsChecked == true };

        /// <summary>What the main window had: the text, the options.</summary>
        public void Take(SearchQuery q, bool inSelection)
        {
            What.Text = q.Text;
            _case.IsChecked = q.Case;
            _word.IsChecked = q.Word;
            (q.Regex ? _rx : q.Extended ? _ext : _normal).IsChecked = true;
            _sel.IsChecked = inSelection;
            _dot.IsEnabled = q.Regex;
        }

        public void SetOptions(bool word, bool cs, bool wrap, bool back, string mode)
        {
            _word.IsChecked = word; _case.IsChecked = cs;
            _wrap.IsChecked = S.FindWrap = wrap; _back.IsChecked = S.FindBack = back;
            (mode == "regex" ? _rx : mode == "ext" ? _ext : _normal).IsChecked = true;
        }

        void Remember() { Settings.Push(S.FindHistory, What.Text, 30); if (With.Text.Length > 0) Settings.Push(S.ReplaceHistory, With.Text, 30); }

        public void Next(bool? back = null)
        {
            if (What.Text.Length == 0) return;
            Remember();
            bool b = back ?? _back.IsChecked == true;
            Say(_w.WinStep(Query(), b ? -1 : 1, _wrap.IsChecked == true, _sel.IsChecked == true));
        }

        async Task Files(bool replace)
        {
            if (What.Text.Length == 0) return;
            if (!Directory.Exists(Dir.Text.Trim())) { Say(Loc.T("fw.noDir"), true); return; }
            Remember();
            S.FindDir = Dir.Text.Trim();
            Say(Loc.T("ff.searching"));
            await _w.WinFiles(Query(), Masks.Text, Dir.Text.Trim(), _sub.IsChecked == true, replace ? With.Text : null);
            Say("");
        }

        /// <summary>"!" at the start = something went wrong.</summary>
        public void Say(string text, bool bad = false)
        {
            if (text.StartsWith("!", StringComparison.Ordinal)) { bad = true; text = text.Substring(1); }
            _state.Text = text;
            _state.Fg(bad ? "error" : "muted");
        }

        // ------------------------------------------------------------------ transparency

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

        /// <summary>See-through when the editor has the focus (or always), as in Notepad++.</summary>
        void Opaque()
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            const int ExStyle = -20, Layered = 0x80000;
            bool see = S.FindAlphaMode == "always" || S.FindAlphaMode == "focus" && !IsActive;
            int ex = GetWindowLong(h, ExStyle);
            if (!see) { if ((ex & Layered) != 0) SetLayeredWindowAttributes(h, 0, 255, 2); return; }
            if ((ex & Layered) == 0) SetWindowLong(h, ExStyle, ex | Layered);
            SetLayeredWindowAttributes(h, 0, (byte)Math.Max(60, Math.Min(255, S.FindAlpha)), 2);
        }
    }
}
