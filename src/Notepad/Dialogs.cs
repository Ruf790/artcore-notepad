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
}
