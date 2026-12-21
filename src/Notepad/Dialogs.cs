using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A small window in the colours of the theme.</summary>
    class Dialog : Window
    {
        protected readonly StackPanel Body = new StackPanel { Margin = new Thickness(20, 4, 20, 18) };
        protected readonly StackPanel Buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };

        protected Dialog(Window owner, string title, double width)
        {
            Owner = owner;
            title = title.TrimEnd('…');
            Title = title;
            Width = width;
            SizeToContent = SizeToContent.Height;
            MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(BackgroundProperty, "c.panel");
            SetResourceReference(ForegroundProperty, "c.text");
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
            var all = new DockPanel();
            var head = new DockPanel { Height = 40, Margin = new Thickness(20, 0, 6, 0) };
            head.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("close"), Close, 14, 36, 30).InChrome().DockTo(Dock.Right));
            var t = Ui.Label(title, "text", 13);
            t.FontWeight = FontWeights.SemiBold;
            head.Children.Add(t);
            all.Children.Add(head.DockTo(Dock.Top));
            all.Children.Add(new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = new Border { Child = all }.Line(new Thickness(1));
            SourceInitialized += (s, e) => Native.Frame(new WindowInteropHelper(this).Handle, Ui.Theme.Dark);
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        }
    }

    /// <summary>A question with named buttons. Answers with the number of the button, -1 = closed.</summary>
    sealed class Msg : Dialog
    {
        int _answer = -1;
        /// <summary>The self-test answers by itself.</summary>
        public static Func<string, int>? Auto;

        Msg(Window owner, string text, string[] buttons) : base(owner, AppInfo.Name, 470)
        {
            Body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20, Margin = new Thickness(0, 6, 0, 0) });
            for (int i = 0; i < buttons.Length; i++)
            {
                int n = i;
                var b = Ui.TextButton(buttons[i], () => { _answer = n; Close(); }, i == 0);
                if (i == 0) { b.IsDefault = true; Loaded += (s, e) => b.Focus(); }
                Buttons.Children.Add(b);
            }
            Body.Children.Add(Buttons);
        }

        public static int Ask(Window owner, string text, params string[] buttons)
        {
            if (Auto != null) return Auto(text);
            var m = new Msg(owner, text, buttons);
            m.ShowDialog();
            return m._answer;
        }
    }

    sealed class InputWindow : Dialog
    {
        readonly TextBox _box;
        bool _ok;

        InputWindow(Window owner, string title, string value) : base(owner, title, 420)
        {
            _box = new TextBox { Text = value, Margin = new Thickness(0, 6, 0, 0) };
            Body.Children.Add(_box);
            var ok = Ui.TextButton("OK", () => { _ok = true; Close(); }, true);
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Loaded += (s, e) =>
            {
                _box.Focus();
                int dot = value.LastIndexOf('.');        // a file name: without its extension
                if (dot > 0) _box.Select(0, dot); else _box.SelectAll();
            };
        }

        public static string? Ask(Window owner, string title, string value)
        {
            var w = new InputWindow(owner, title, value);
            w.ShowDialog();
            var t = w._box.Text.Trim();
            return w._ok && t.Length > 0 ? t : null;
        }
    }

    sealed class AboutWindow : Dialog
    {
        public AboutWindow(Window owner) : base(owner, Loc.T("cmd.about"), 440)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 12) };
            row.Children.Add(new Border { Width = 54, Height = 54, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 14, 0), Child = Ui.Icon(Fa.PenNib, "accentText", 26) }.Bg("accent").DockTo(Dock.Left));
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var n = Ui.Label(AppInfo.Name, "text", 18);
            n.FontWeight = FontWeights.SemiBold;
            t.Children.Add(n);
            t.Children.Add(Ui.Label(Loc.T("about.version", AppInfo.Version), "muted"));
            row.Children.Add(t);
            Body.Children.Add(row);
            Body.Children.Add(new TextBlock { Text = Loc.T("about.text"), TextWrapping = TextWrapping.Wrap, LineHeight = 19 });
            var link = new Hyperlink(new Run(AppInfo.RepoUrl));
            link.SetResourceReference(TextElement.ForegroundProperty, "c.accent");
            link.Click += (s, e) => Process.Start(new ProcessStartInfo(AppInfo.RepoUrl) { UseShellExecute = true });
            Body.Children.Add(new TextBlock(link) { Margin = new Thickness(0, 10, 0, 0) });
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close, true));
            Body.Children.Add(Buttons);
        }
    }

    sealed class SettingsWindow : Dialog
    {
        readonly MainWindow _main;
        static Settings S => App.Settings;

        public SettingsWindow(MainWindow main) : base(main, Loc.T("cmd.settings"), 620)
        {
            _main = main;
            Fill();
            Closed += (s, e) => { try { S.Save(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { main.Info(ex.Message); } };
        }

        void Fill()
        {
            Body.Children.Clear();
            Head("set.look");
            Choice("theme", new[] { ("system", Loc.T("theme.system")) }.Concat(ThemeDef.All.Select(t => (t.Id, t.Title))), S.Theme, v => _main.SetTheme(v));
            var files = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Right };
            files.Children.Add(Ui.TextButton(Loc.T("theme.folder"), OpenThemes));
            files.Children.Add(Ui.TextButton(Loc.T("theme.reload"), () => { App.Themes(); _main.ApplyTheme(); Fill(); }));
            Body.Children.Add(files);
            if (ThemeDef.Errors.Count > 0) { var e = Ui.Label(string.Join("\n", ThemeDef.Errors), "error", 12); e.TextWrapping = TextWrapping.Wrap; Body.Children.Add(e); }
            Choice("set.language", new[] { ("ru", "Русский"), ("en", "English") }, S.Language, v => { S.Language = v; _main.ApplyLanguage(); Fill(); });
            Check("set.classic", S.ClassicBars, v => S.ClassicBars = v, true);

            Head("set.text");
            var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Where(IsMono).Concat(new[] { S.Font }).Distinct().OrderBy(f => f).Select(f => (f, f));
            Choice("set.font", fonts, S.Font, v => { S.Font = v; _main.Restyle(); });
            Choice("set.size", Enumerable.Range(8, 17).Concat(new[] { S.FontSize }).Distinct().OrderBy(x => x).Select(n => (n.ToString(), n.ToString())), S.FontSize.ToString(), v => { S.FontSize = int.Parse(v); _main.Restyle(); });
            Choice("set.tab", new[] { 2, 3, 4, 8, S.TabSize }.Distinct().OrderBy(x => x).Select(n => (n.ToString(), n.ToString())), S.TabSize.ToString(), v => S.TabSize = int.Parse(v));
            Check("set.useTabs", S.UseTabs, v => S.UseTabs = v);
            Check("cmd.wrap", S.WordWrap, v => S.WordWrap = v, true);
            Check("cmd.numbers", S.LineNumbers, v => S.LineNumbers = v, true);
            Check("cmd.minimap", S.MiniMap, v => S.MiniMap = v, true);
            Check("cmd.guides", S.IndentGuides, v => S.IndentGuides = v, true);
            Check("set.caretLine", S.CaretLine, v => S.CaretLine = v, true);
            Check("cmd.phpTint", S.PhpTint, v => S.PhpTint = v, true);
            Check("cmd.sticky", S.Sticky, v => { S.Sticky = v; _main.LinesAgain(); });
            Check("cmd.bracketColors", S.BracketColors, v => { S.BracketColors = v; _main.LinesAgain(); });
            Check("cmd.blame", S.Blame, v => { S.Blame = v; _main.LinesAgain(); });

            Check("set.findWindow", S.FindWindow, v => S.FindWindow = v);

            Head("set.typing");
            Check("set.complete", S.AutoComplete, v => S.AutoComplete = v);
            Check("set.sqlNames", S.SqlNames, v => S.SqlNames = v);
            Check("set.phpTips", S.PhpTips, v => S.PhpTips = v);
            Check("set.colors", S.CssColors, v => { S.CssColors = v; _main.ColorsAgain(); });
            Check("cmd.spell", S.Spell, v => { S.Spell = v; _main.LinesAgain(); });
            Check("set.emmet", S.Emmet, v => S.Emmet = v);
            Check("set.brackets", S.AutoBrackets, v => S.AutoBrackets = v);
            Check("set.indent", S.AutoIndent, v => S.AutoIndent = v);
            Check("set.word", S.HighlightWord, v => S.HighlightWord = v);

            Head("set.check");
            Check("set.checkOn", S.CheckErrors, v => { S.CheckErrors = v; _main.CheckAgain(); });
            Check("set.checkVars", S.CheckVars, v => { S.CheckVars = v; _main.CheckAgain(); });
            Check("set.checkUnused", S.CheckUnused, v => { S.CheckUnused = v; _main.CheckAgain(); });
            Check("set.checkArgs", S.CheckArgs, v => { S.CheckArgs = v; _main.CheckAgain(); });
            ToolPath("set.php", "php", S.PhpPath, v => S.PhpPath = v);
            ToolPath("set.node", "node", S.NodePath, v => S.NodePath = v);

            Head("set.run");
            Field("set.siteUrl", S.SiteUrl, v => S.SiteUrl = v.Length == 0 || v.Contains("://") ? v : "http://" + v, "set.siteUrlTip");

            Head("set.ai");
            AiFields();

            Head("set.files");
            Choice("set.newEnc", TextEnc.All.Select(e => (e.Id, e.Title)), S.NewEncoding, v => S.NewEncoding = v);
            Choice("set.newEol", new[] { Eol.CrLf, Eol.Lf, Eol.Cr }.Select(e => (e.ToString(), TextFile.EolTitle(e))), S.NewEol, v => S.NewEol = v);
            Choice("set.newLang", Languages.All.Select(l => (l.Id, l.Id == "txt" ? Loc.T("lang.text") : l.Title)), S.NewLanguage, v => S.NewLanguage = v);
            Check("set.trim", S.TrimOnSave, v => S.TrimOnSave = v);
            Check("set.session", S.KeepSession, v => S.KeepSession = v);

            Head("set.program");
            var kb = Ui.TextButton(Loc.T("cmd.keys"), () => new KeysWindow(_main).ShowDialog());
            kb.HorizontalAlignment = HorizontalAlignment.Left;
            kb.Margin = new Thickness(0, 4, 0, 4);
            Body.Children.Add(kb);
            var da = Ui.TextButton(Loc.T("cmd.defaultApps"), _main.DefaultApps);
            da.HorizontalAlignment = HorizontalAlignment.Left;
            da.Margin = new Thickness(0, 0, 0, 4);
            da.ToolTip = Loc.T("assoc.tip");
            Body.Children.Add(da);
            Check("set.update", S.AutoUpdate, v => S.AutoUpdate = v);
            var b = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            b.Children.Add(Ui.TextButton(Loc.T("cmd.update"), () => { Close(); var _ = _main.CheckUpdate(false); }));
            b.Children.Add(Ui.TextButton(Loc.T("close"), Close, true));
            Body.Children.Add(b);
        }

        /// <summary>Same width of "i" and "W" — fonts for code.</summary>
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

        void OpenThemes()
        {
            // an example to start from: a copy of the theme that is on now
            try
            {
                Directory.CreateDirectory(AppPaths.UserThemesDir);
                var readme = Path.Combine(AppPaths.UserThemesDir, "my-theme.json");
                var src = Path.Combine(AppPaths.ThemesDir, Ui.Theme.Id + ".json");
                if (Directory.GetFiles(AppPaths.UserThemesDir, "*.json").Length == 0)
                {
                    var o = new JObj { ["ru"] = "Моя тема", ["en"] = "My theme", ["dark"] = Ui.Theme.Dark, ["order"] = 100.0 };
                    var c = new JObj();
                    foreach (var k in ThemeDef.Keys) c[k] = "#" + Ui.Theme[k].ToString("x6");
                    o["colors"] = c;
                    File.WriteAllText(readme, Json.Write(o));
                }
                Process.Start(new ProcessStartInfo(AppPaths.UserThemesDir) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _main.Info(ex.Message); }
        }

        /// <summary>php.exe or node.exe: what was found, with its version, and a button to choose another one.</summary>
        void ToolPath(string key, string name, string chosen, Action<string> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var label = Ui.Label(Loc.T(key));
            label.Width = 64;
            row.Children.Add(label.DockTo(Dock.Left));
            void done(string v) { set(v); _main.CheckAgain(); Fill(); }
            if (chosen.Length > 0) row.Children.Add(Ui.TextButton(Loc.T("set.auto"), () => done("")).DockTo(Dock.Right));
            row.Children.Add(Ui.TextButton(Loc.T("set.browse"), () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = name + ".exe|" + name + ".exe|*.exe|*.exe" };
                if (d.ShowDialog(this) != true) return;
                if (Checks.VersionOf(d.FileName).Length == 0) { Msg.Ask(this, Loc.T("set.notTool", d.FileName, Loc.T(key)), "OK"); return; }
                done(d.FileName);
            }).DockTo(Dock.Right));
            var text = Ui.Label("…", "muted");
            row.Children.Add(text);
            Body.Children.Add(row);
            var ui = Dispatcher;
            System.Threading.Tasks.Task.Run(() =>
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
        }

        TextBox Field(string key, string value, Action<string> set, string tip = "")
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var t = new TextBox { Width = 330, Text = value, ToolTip = tip.Length > 0 ? Loc.T(tip) : null };
            t.LostFocus += (s, e) => set(t.Text.Trim());
            Closing += (s, e) => { if (t.IsKeyboardFocused) set(t.Text.Trim()); };
            row.Children.Add(t.DockTo(Dock.Right));
            row.Children.Add(Ui.Label(Loc.T(key)));
            Body.Children.Add(row);
            return t;
        }

        void AiFields()
        {
            Field("set.aiUrl", S.AiUrl, v => { if (v == S.AiUrl) return; S.AiUrl = v; S.AiModel = ""; Fill(); });
            if (S.AiUrl.Length > 0 && !AiClient.Near(S.AiUrl)) { var w = Ui.Label(Loc.T("set.aiFar"), "error", 12); w.TextWrapping = TextWrapping.Wrap; w.Margin = new Thickness(0, 4, 0, 0); Body.Children.Add(w); }
            var kr = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var k = new PasswordBox { Width = 330, Height = 28, Padding = new Thickness(6, 4, 6, 4), ToolTip = Loc.T(S.AiKey.Length > 0 ? "set.aiKeyKept" : "set.aiKeyTip") }.Bg("field").Fg("text");
            k.SetResourceReference(BorderBrushProperty, "c.border");
            void key() { if (k.Password.Length > 0) { S.AiKey = ServerLink.Hide(k.Password.Trim()); Fill(); } }
            k.LostFocus += (s, e) => key();
            Closing += (s, e) => { if (k.Password.Length > 0) S.AiKey = ServerLink.Hide(k.Password.Trim()); };
            kr.Children.Add(k.DockTo(Dock.Right));
            kr.Children.Add(Ui.Label(Loc.T("set.aiKey") + (S.AiKey.Length > 0 ? "  ✓" : "")));
            Body.Children.Add(kr);
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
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
            row.Children.Add(c.DockTo(Dock.Right));
            row.Children.Add(Ui.Label(Loc.T("set.aiModel")));
            Body.Children.Add(row);
            var go = Ui.TextButton(Loc.T("set.aiFind"), () => { });
            go.HorizontalAlignment = HorizontalAlignment.Right;
            go.Margin = new Thickness(0, 6, 0, 0);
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
                    var l = await System.Threading.Tasks.Task.Run(() => a.Models());
                    fill(l);
                    state.Text = Loc.T("set.aiOk", l.Count);
                }
                catch (IOException ex) { state.Text = Loc.T("ai.failed", ex.Message); }
                finally { go.IsEnabled = true; }
            };
            Body.Children.Add(go);
            Body.Children.Add(state);
            Check("cmd.aiAuto", S.AiAuto, v => S.AiAuto = v);
        }

        void Head(string key)
        {
            var t = Ui.Label(Loc.T(key), "accent", 12.5);
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, Body.Children.Count == 0 ? 4 : 18, 0, 4);
            Body.Children.Add(t);
        }

        void Check(string key, bool on, Action<bool> set, bool restyle = false)
        {
            var c = new CheckBox { Content = Loc.T(key), IsChecked = on, Margin = new Thickness(0, 6, 0, 0) };
            c.Click += (s, e) => { set(c.IsChecked == true); if (restyle) _main.RefreshBars(); };
            Body.Children.Add(c);
        }

        void Choice(string key, IEnumerable<(string id, string title)> items, string value, Action<string> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var c = new ComboBox { Width = 260 };
            foreach (var i in items)
            {
                var x = new ComboBoxItem { Content = i.title, Tag = i.id };
                c.Items.Add(x);
                if (i.id == value) c.SelectedItem = x;
            }
            c.SelectionChanged += (s, e) => { if (c.SelectedItem is ComboBoxItem x) set((string)x.Tag); };
            row.Children.Add(c.DockTo(Dock.Right));
            row.Children.Add(Ui.Label(Loc.T(key)));
            Body.Children.Add(row);
        }
    }
}
