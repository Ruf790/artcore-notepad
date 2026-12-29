using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>What was said about a request or an issue, and a field to answer.</summary>
    sealed class HubTalk : DockPanel
    {
        readonly MainWindow _w;
        readonly GitHubApi _api;
        readonly StackPanel _list = new StackPanel { Margin = new Thickness(18, 4, 18, 10) };
        readonly TextBox _box = HubDialog.Long(70);
        readonly Button _send, _close;
        readonly TextBlock _note = HubDialog.Wrap("", "error", 12);
        int _number, _run;
        bool _pull, _open;
        /// <summary>It was closed or opened again.</summary>
        public Action? Changed;
        public Action<int>? Counted;
        public List<HubNote> Notes = new List<HubNote>();

        public HubTalk(MainWindow w, GitHubApi api)
        {
            _w = w; _api = api;
            var form = new StackPanel { Margin = new Thickness(18, 8, 18, 12) };
            _box.ToolTip = Loc.T("hub.answerTip");
            _box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; var _ = Send(); } };
            form.Children.Add(_box);
            _note.Margin = new Thickness(0, 6, 0, 0);
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            _send = Ui.TextButton(Loc.T("hub.send"), () => { var _ = Send(); }, true);
            _close = Ui.TextButton("", () => { var _ = Switch(); });
            row.Children.Add(_send.DockTo(Dock.Right));
            row.Children.Add(_close.DockTo(Dock.Right));
            row.Children.Add(_note);
            form.Children.Add(row);
            Children.Add(new Border { Child = form }.Bg("panel").Line(new Thickness(0, 1, 0, 0)).DockTo(Dock.Bottom));
            Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        }

        public string Answer { get => _box.Text; set => _box.Text = value; }

        /// <summary>state = "open", "closed", "merged": what was merged can not be opened again.</summary>
        public async Task Load(int number, bool pull, string state)
        {
            int run = ++_run;
            if (_number != number) _box.Text = "";
            _number = number; _pull = pull; _open = state == "open";
            _note.Text = "";
            Notes = new List<HubNote>();
            _list.Children.Clear();
            _close.Content = Loc.T(_open ? pull ? "hub.closePull" : "hub.closeIssue" : "hub.reopen");
            _close.Visibility = state == "merged" ? Visibility.Collapsed : Visibility.Visible;
            _send.IsEnabled = _close.IsEnabled = _box.IsEnabled = _api.Token.Length > 0;
            try
            {
                var l = await Task.Run(() => _api.Talk(number, pull));
                if (run != _run) return;
                Notes = l;
                Counted?.Invoke(l.Count);
                foreach (var n in l) _list.Children.Add(Row(n));
                if (l.Count == 0) _list.Children.Add(Ui.Label(Loc.T("hub.noTalk"), "muted", 12.5));
            }
            catch (IOException ex) { if (run == _run) _note.Text = ex.Message; }
        }

        /// <summary>A text that can be selected and copied.</summary>
        internal static TextBox Text(string s)
        {
            var t = new TextBox { Style = null, Text = s.Trim(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(-2, 4, 0, 0) };
            t.SetResourceReference(Control.ForegroundProperty, "c.text");
            return t;
        }

        UIElement Row(HubNote n)
        {
            var p = new StackPanel();
            var head = new DockPanel();
            if (n.Kind == "ok" || n.Kind == "bad") { var i = GitHubWindow.Mark(n.Kind); i.ToolTip = null; i.Margin = new Thickness(0, 0, 7, 0); head.Children.Add(i.DockTo(Dock.Left)); }
            var a = Ui.Label(n.Author, "text", 12.5);
            a.FontWeight = FontWeights.SemiBold;
            head.Children.Add(a.DockTo(Dock.Left));
            var b = Ui.Label("   " + GitHubWindow.When(n.When) + (n.Kind == "ok" ? "   " + Loc.T("hub.approved") : n.Kind == "bad" ? "   " + Loc.T("hub.wantsChanges") : ""), "muted", 11.5);
            head.Children.Add(b);
            p.Children.Add(head);
            if (n.Place.Length > 0)
            {
                var at = Ui.Label(n.Place, "accent", 12);
                at.Margin = new Thickness(0, 4, 0, 0);
                at.HorizontalAlignment = HorizontalAlignment.Left;
                at.Cursor = Cursors.Hand;
                at.MouseLeftButtonUp += (s, e) => _w.OpenInRepo(n.Place);
                p.Children.Add(at);
            }
            if (n.Text.Trim().Length > 0) p.Children.Add(Text(n.Text));
            return new Border { Child = p, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 0, 0, 8) }.Bg("window").Line(new Thickness(1));
        }

        public async Task<bool> Send()
        {
            var t = _box.Text.Replace("\r\n", "\n").Trim();
            if (t.Length == 0 || !_send.IsEnabled) return false;
            int number = _number;
            _send.IsEnabled = false;
            try
            {
                await Task.Run(() => _api.Say(number, t));
                if (number != _number) return true;
                _box.Text = "";
                await Load(number, _pull, _open ? "open" : _close.Visibility == Visibility.Visible ? "closed" : "merged");
                return true;
            }
            catch (IOException ex) { _note.Text = ex.Message; return false; }
            finally { _send.IsEnabled = _api.Token.Length > 0; }
        }

        public async Task<bool> Switch()
        {
            int number = _number;
            bool open = !_open;
            if (!open && Msg.Ask(Window.GetWindow(this)!, Loc.T(_pull ? "hub.closePullAsk" : "hub.closeAsk", number), Loc.T("hub.close"), Loc.T("cancel")) != 0) return false;
            // what was written goes out before
            if (_box.Text.Trim().Length > 0 && !await Send()) return false;
            _close.IsEnabled = false;
            try { await Task.Run(() => _api.SetOpen(number, open)); }
            catch (IOException ex) { _note.Text = ex.Message; return false; }
            finally { _close.IsEnabled = true; }
            Changed?.Invoke();
            return true;
        }
    }
}
