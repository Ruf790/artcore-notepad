using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>Two folders on this computer: what is only in one of them, what differs; files go from one to the other with a button.</summary>
    sealed class FolderWindow : ToolWindow
    {
        readonly MainWindow _w;
        public readonly TextBox PathA, PathB;
        public readonly ListBox List = new ListBox { BorderThickness = new Thickness(0), SelectionMode = SelectionMode.Extended };
        readonly TextBlock _state = Ui.Label("", "muted", 12.5);
        readonly CheckBox _same = new CheckBox(), _eol = new CheckBox();
        readonly Button _toRight, _toLeft, _go;
        CancellationTokenSource? _stop;
        string _a = "", _b = "";
        public List<FolderPair> All = new List<FolderPair>();

        public FolderWindow(MainWindow w, string left, string right) : base(w, Loc.T("cmd.folders").TrimEnd('…'), 980, 660)
        {
            _w = w;
            var top = new Grid { Margin = new Thickness(16, 10, 16, 8) };
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            DockPanel box(out TextBox b, string text)
            {
                var d = new DockPanel();
                var t = b = new TextBox { Text = text, Height = 30, Padding = new Thickness(7, 4, 7, 4) };
                d.Children.Add(Ui.IconButton(Fa.FolderOpen, Loc.T("cmd.openFolder"), () => { var f = MainWindow.AskFolder(this, t.Text); if (f != null) t.Text = f; }, 13, 32, 30).DockTo(Dock.Right));
                d.Children.Add(t);
                return d;
            }
            top.Children.Add(box(out PathA, left).At(0, 0));
            top.Children.Add(Ui.IconButton(Fa.RightLeft, Loc.T("dirs.swap"), () => { (PathA.Text, PathB.Text) = (PathB.Text, PathA.Text); var _ = Run(); }, 13, 38, 30).At(0, 1));
            top.Children.Add(box(out PathB, right).At(0, 2));
            _go = Ui.TextButton(Loc.T("cmp.compare"), () => { if (_stop != null) _stop.Cancel(); else { var _ = Run(); } }, true);
            _go.Margin = new Thickness(10, 0, 0, 0);
            top.Children.Add(_go.At(0, 3));
            foreach (var t in new[] { PathA, PathB }) t.KeyDown += (s, e) => { if (e.Key == Key.Enter) { var _ = Run(); } };
            Root.Children.Add(top.DockTo(Dock.Top));

            var row = new DockPanel { Margin = new Thickness(16, 0, 16, 8) };
            _toRight = Ui.TextButton(Loc.T("dirs.toRight"), () => { var _ = Copy(true); });
            _toLeft = Ui.TextButton(Loc.T("dirs.toLeft"), () => { var _ = Copy(false); });
            foreach (var b in new[] { _toLeft, _toRight }) { b.Height = 28; b.Margin = new Thickness(8, 0, 0, 0); b.IsEnabled = false; row.Children.Add(b.DockTo(Dock.Right)); }
            _same.Content = Loc.T("dirs.same");
            _eol.Content = Loc.T("dirs.eol");
            _eol.ToolTip = Loc.T("dirs.eolTip");
            foreach (var c in new[] { _same, _eol }) { c.Margin = new Thickness(0, 0, 18, 0); c.VerticalAlignment = VerticalAlignment.Center; c.Click += (s, e) => Fill(); row.Children.Add(c.DockTo(Dock.Left)); }
            row.LastChildFill = false;
            Root.Children.Add(row.DockTo(Dock.Top));
            _state.Margin = new Thickness(16, 5, 16, 6);
            Root.Children.Add(new Border { Child = _state }.Bg("chrome").DockTo(Dock.Bottom));

            List.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(PairLine)) };
            List.SelectionChanged += (s, e) =>
            {
                var l = List.SelectedItems.OfType<FolderPair>().ToList();
                _toRight.IsEnabled = l.Any(p => p.State != '>' && p.State != '=');
                _toLeft.IsEnabled = l.Any(p => p.State != '<' && p.State != '=');
            };
            List.MouseDoubleClick += (s, e) => Open(List.SelectedItem as FolderPair);
            List.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { Open(List.SelectedItem as FolderPair); e.Handled = true; } };
            List.PreviewMouseRightButtonUp += (s, e) =>
            {
                if (!(ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem i) || !(i.DataContext is FolderPair p)) return;
                if (!List.SelectedItems.Contains(p)) List.SelectedItem = p;
                e.Handled = true;
                var m = new ContextMenu();
                m.Items.Add(MainWindow.Item(Loc.T("cmp.compare"), Fa.CodeCompare, () => Open(p)));
                m.Items.Add(new Separator());
                if (_toRight.IsEnabled) m.Items.Add(MainWindow.Item(Loc.T("dirs.toRight"), Fa.ArrowRight, () => { var _ = Copy(true); }));
                if (_toLeft.IsEnabled) m.Items.Add(MainWindow.Item(Loc.T("dirs.toLeft"), Fa.ArrowLeft, () => { var _ = Copy(false); }));
                m.Placement = PlacementMode.MousePoint;
                m.IsOpen = true;
            };
            Root.Children.Add(List);
            Closed += (s, e) => _stop?.Cancel();
            Loaded += (s, e) => { if (left.Length > 0 && right.Length > 0) { var _ = Run(); } else (left.Length == 0 ? PathA : PathB).Focus(); };
        }

        public async Task Run()
        {
            if (_stop != null) return;
            string a = PathA.Text.Trim().Trim('"'), b = PathB.Text.Trim().Trim('"');
            foreach (var x in new[] { a, b }) if (!Directory.Exists(x)) { _state.Text = Loc.T("dirs.none", x); return; }
            if (string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) { _state.Text = Loc.T("dirs.one"); return; }
            (_a, _b) = (a, b);
            App.Settings.LastFolders = new List<string> { a, b };
            _stop = new CancellationTokenSource();
            _go.Content = Loc.T("ff.stop");
            var errors = new List<string>();
            try
            {
                var ct = _stop.Token;
                All = await Task.Run(() => FolderCompare.Run(a, b, errors, ct, (n, all) => Dispatcher.BeginInvoke(new Action(() => { if (_stop != null) _state.Text = n + " / " + all; }))));
                Fill();
                _state.ToolTip = errors.Count > 0 ? string.Join("\n", errors.Take(30)) : null;
                if (errors.Count > 0) _state.Text += "  ·  " + Loc.T("ff.errors", errors.Count);
            }
            catch (OperationCanceledException) { _state.Text = Loc.T("ff.stopped"); }
            finally { _stop = null; _go.Content = Loc.T("cmp.compare"); }
        }

        void Fill()
        {
            bool shown(FolderPair p) => p.State == '=' ? _same.IsChecked == true : p.State != 'e' || _eol.IsChecked != true;
            List.ItemsSource = All.Where(shown).ToList();
            int n(char s) => All.Count(p => p.State == s);
            _state.Text = All.All(p => p.State == '=') ? Loc.T("dirs.equal", All.Count) : Loc.T("dirs.found", n('!') + n('e'), n('<'), n('>'), n('='));
        }

        string Full(string root, FolderPair p) => Path.Combine(root, p.Path.Replace('/', '\\'));

        public void Open(FolderPair? p)
        {
            if (p == null) return;
            try
            {
                string a = Full(_a, p), b = Full(_b, p);
                foreach (var f in new[] { a, b }) if (File.Exists(f) && (new FileInfo(f).Length > 20 << 20 || TextFile.LooksBinary(TextFile.ReadShared(f)))) { _state.Text = Loc.T("dirs.binary", p.Path); return; }
                var lang = Languages.Detect(p.Path);
                CompareSide side(string f) => File.Exists(f) ? _w.SideOfFile(f, lang, () => { var _ = Again(p); }) : new CompareSide(Loc.T("dirs.noFile", f), "", lang);
                _w.ShowCompare(side(a), side(b));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _state.Text = ex.Message; }
        }

        /// <summary>One file was changed in the window of the comparison.</summary>
        async Task Again(FolderPair p)
        {
            try { string a = Full(_a, p), b = Full(_b, p); p.State = await Task.Run(() => !File.Exists(a) ? '>' : !File.Exists(b) ? '<' : FolderCompare.Same(a, b)); Fill(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>The chosen files go to the other side; what is overwritten can be found in the history of versions of the file.</summary>
        public async Task Copy(bool right)
        {
            var l = List.SelectedItems.OfType<FolderPair>().Where(p => p.State != '=' && p.State != (right ? '>' : '<')).ToList();
            if (l.Count == 0) return;
            string from = right ? _a : _b, to = right ? _b : _a;
            int over = l.Count(p => p.State == '!' || p.State == 'e');
            if (Msg.Ask(this, Loc.Plural("dirs.ask", l.Count) + "\n" + to + (over > 0 ? "\n\n" + Loc.Plural("dirs.over", over) : ""), Loc.T("dirs.copy"), Loc.T("cancel")) != 0) return;
            var errors = new List<string>();
            await Task.Run(() =>
            {
                foreach (var p in l)
                    try { FolderCompare.Copy(Full(from, p), Full(to, p)); p.State = '='; if (right) { p.RightSize = p.LeftSize; p.RightTime = p.LeftTime; } else { p.LeftSize = p.RightSize; p.LeftTime = p.RightTime; } }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { errors.Add(p.Path + ": " + ex.Message); }
            });
            Fill();
            _w.FilesChanged();
            _state.Text = errors.Count > 0 ? string.Join("  ", errors.Take(3)) : Loc.Plural("dirs.copied", l.Count);
        }
    }

    /// <summary>One file of two folders: what is different, sizes and times of both sides.</summary>
    sealed class PairLine : DockPanel
    {
        readonly TextBlock _sign = Ui.Label("", "text", 12), _name = Ui.Label("", "text", 12.5), _what = Ui.Label("", "muted", 12), _l = Ui.Label("", "muted", 12), _r = Ui.Label("", "muted", 12);

        public PairLine()
        {
            _sign.FontFamily = Ui.Icons;
            _sign.Width = 26;
            _what.Width = 170;
            _l.Width = _r.Width = 185;
            Children.Add(_sign.DockTo(Dock.Left));
            Children.Add(_r.DockTo(Dock.Right));
            Children.Add(_l.DockTo(Dock.Right));
            Children.Add(_what.DockTo(Dock.Right));
            Children.Add(_name);
            DataContextChanged += (s, e) => Show(DataContext as FolderPair);
        }

        void Show(FolderPair? p)
        {
            if (p == null) return;
            _sign.Text = p.State == '<' ? Fa.ArrowLeft : p.State == '>' ? Fa.ArrowRight : p.State == '=' ? Fa.Check : p.State == 'e' ? Fa.TurnDown : Fa.CodeCompare;
            _sign.Fg(p.State == '=' ? "muted" : p.State == '!' ? "changed" : p.State == 'e' ? "muted" : "accent");
            _what.Text = Loc.T("dirs." + (p.State == '<' ? "stateLeft" : p.State == '>' ? "stateRight" : p.State == '=' ? "stateSame" : p.State == 'e' ? "stateEol" : "stateDiffer"));
            _name.Text = p.Path;
            _name.ToolTip = p.Path;
            string side(long size, DateTime t) => t == default ? "—" : MainWindow.Bytes(size) + "  ·  " + t.ToString("g", Loc.Culture);
            _l.Text = side(p.LeftSize, p.LeftTime);
            _r.Text = side(p.RightSize, p.RightTime);
        }
    }
}
