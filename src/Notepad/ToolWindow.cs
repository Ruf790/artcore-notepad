using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A window of its own beside the main one: tools in its title, it can be moved, made larger and left open.</summary>
    class ToolWindow : Window
    {
        /// <summary>In the title, on the left.</summary>
        protected readonly StackPanel Tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        protected readonly DockPanel Root = new DockPanel();

        protected ToolWindow(Window owner, string title, double width, double height)
        {
            Title = title;
            Width = Math.Min(width, SystemParameters.WorkArea.Width - 40);
            Height = Math.Min(height, SystemParameters.WorkArea.Height - 40);
            MinWidth = 520; MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Owner = owner;
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
            Icon = owner.Icon;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(BackgroundProperty, "c.window");
            SetResourceReference(ForegroundProperty, "c.text");
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 42, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
            var bar = new DockPanel { Height = 44 }.Bg("chrome");
            var close = new Button { Content = Ui.Icon(Fa.Xmark, "muted", 14), Width = 46, Height = 44, Focusable = false, Style = Ui.Find("CaptionClose") }.InChrome();
            close.Click += (s, e) => Close();
            bar.Children.Add(close.DockTo(Dock.Right));
            var max = new Button { Content = Ui.Icon(Fa.Square, "muted", 11), Width = 46, Height = 44, Focusable = false, Style = Ui.Find("Caption") }.InChrome();
            max.Click += (s, e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            bar.Children.Add(max.DockTo(Dock.Right));
            var t = Ui.Label(title, "text", 13);
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(18, 0, 8, 0);
            bar.Children.Add(t.DockTo(Dock.Left));
            bar.Children.Add(Tools);
            Root.Children.Add(bar.DockTo(Dock.Top));
            Content = Root;
            SourceInitialized += (s, e) => Native.Frame(new WindowInteropHelper(this).Handle, Ui.Theme.Dark);
            StateChanged += (s, e) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(8) : new Thickness(0);
            Closed += (s, e) => owner.Activate();
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        }

        /// <summary>A text field with a grey hint in it.</summary>
        protected static Grid Search(out TextBox box, string hint, double width)
        {
            var g = new Grid { Width = width, VerticalAlignment = VerticalAlignment.Center };
            var b = box = new TextBox { Padding = new Thickness(8, 3, 8, 3), Height = 28 };
            var h = Ui.Label(hint, "muted", 12);
            h.Margin = new Thickness(11, 0, 0, 0);
            h.IsHitTestVisible = false;
            b.TextChanged += (s, e) => h.Visibility = b.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            g.Children.Add(b);
            g.Children.Add(h);
            WindowChrome.SetIsHitTestVisibleInChrome(g, true);
            return g;
        }
    }
}
