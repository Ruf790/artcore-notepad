using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A .torrent as a tree: what it holds, and the trackers, web seeds and comment, which can be changed without changing its info hash.</summary>
    sealed class TorrentWindow : Dialog
    {
        readonly MainWindow _w;
        public string Path { get; private set; }
        public TorrentFile Torrent { get; private set; }
        public readonly TextBox Announce, Trackers, Seeds, Comment;
        public readonly TreeView Tree = new TreeView { Height = 240, Margin = new Thickness(0, 4, 0, 0) };
        readonly TextBlock _state = Ui.Label("", "muted", 12);
        public string State => _state.Text;
        readonly string _hash;

        static TextBlock Text(string key) => Ui.Label(Loc.T(key), "muted", 12);

        public TorrentWindow(MainWindow w, string path, TorrentFile t) : base(w, System.IO.Path.GetFileName(path), 760)
        {
            _w = w;
            Path = path;
            Torrent = t;
            _hash = t.InfoHash;
            Body.Margin = new Thickness(20, 0, 20, 14);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int row = 0;
            void line(string key, UIElement value)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = Text(key);
                l.Margin = new Thickness(0, 0, 14, 6);
                l.VerticalAlignment = VerticalAlignment.Top;
                g.Children.Add(l.At(row, 0));
                if (value is FrameworkElement f) f.Margin = new Thickness(0, 0, 0, 6);
                g.Children.Add(value.At(row, 1));
                row++;
            }
            // text that can be selected and copied
            TextBox shown(string s, bool mono = false) => new TextBox { Text = s, IsReadOnly = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, Padding = new Thickness(0), FontFamily = mono ? new System.Windows.Media.FontFamily(App.Settings.Font) : FontFamily, TextWrapping = TextWrapping.Wrap }.Fg("text");
            UIElement copy(string s)
            {
                var d = new DockPanel();
                d.Children.Add(Ui.IconButton(Fa.Copy, Loc.T("tor.copy"), () => { Clipboard.SetText(s); _state.Text = Loc.T("tor.copied"); }, 12, 26, 22).DockTo(Dock.Right));
                d.Children.Add(shown(s, true));
                return d;
            }

            var files = t.Files;
            line("tor.name", shown(t.Name));
            line("tor.size", shown(MainWindow.Bytes(t.TotalSize) + "  ·  " + Loc.Plural("tor.files", files.Count(f => !f.Padding))));
            if (t.HasV1) line("tor.hash", copy(t.InfoHash));
            if (t.Version >= 2) line("tor.hash2", copy(t.InfoHashV2));
            line("tor.pieces", shown(t.Pieces > 0 ? t.Pieces + " × " + MainWindow.Bytes(t.PieceLength) : MainWindow.Bytes(t.PieceLength)));
            line("tor.private", shown(t.Private ? Loc.T("tor.privateYes") : Loc.T("tor.privateNo")));
            if (t.Source.Length > 0) line("tor.source", shown(t.Source));
            if (t.CreatedBy.Length > 0 || t.Created != null) line("tor.created", shown(string.Join("  ·  ", new[] { t.Created?.ToString("g", Loc.Culture) ?? "", t.CreatedBy }.Where(x => x.Length > 0))));
            Body.Children.Add(g);

            TextBox box(string text, int lines)
            {
                var b = new TextBox { Text = text, FontFamily = new System.Windows.Media.FontFamily(App.Settings.Font), Margin = new Thickness(0, 4, 0, 10) };
                if (lines > 1) { b.AcceptsReturn = true; b.TextWrapping = TextWrapping.NoWrap; b.Height = 8 + lines * 18; b.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; b.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto; }
                b.TextChanged += (s, e) => _state.Text = Loc.T("tor.changed");
                return b;
            }
            Body.Children.Add(Text("tor.announce"));
            Body.Children.Add(Announce = box(t.Announce, 1));
            var h = new DockPanel();
            h.Children.Add(Ui.Label(Loc.T("tor.tiersTip"), "muted", 11.5).DockTo(Dock.Right));
            h.Children.Add(Text("tor.trackers"));
            Body.Children.Add(h);
            Body.Children.Add(Trackers = box(TorrentFile.TiersText(t.AnnounceList), 4));
            Body.Children.Add(Text("tor.seeds"));
            Body.Children.Add(Seeds = box(string.Join("\r\n", t.UrlList), 2));
            Body.Children.Add(Text("tor.comment"));
            Body.Children.Add(Comment = box(t.Comment, 2));
            Comment.TextWrapping = TextWrapping.Wrap;

            Body.Children.Add(Text("tor.tree"));
            FillTree(files);
            Body.Children.Add(Tree);

            var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Ui.TextButton(Loc.T("tor.asText"), AsText));
            buttons.Children.Add(Ui.TextButton(Loc.T("tor.magnet"), () => { Clipboard.SetText(Torrent.Magnet()); _state.Text = Loc.T("tor.magnetCopied"); }));
            buttons.Children.Add(Ui.TextButton(Loc.T("cmd.saveAs"), () =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { FileName = System.IO.Path.GetFileName(Path), Filter = "Torrent|*.torrent", AddExtension = true, OverwritePrompt = true, InitialDirectory = System.IO.Path.GetDirectoryName(Path) };
                if (dlg.ShowDialog(this) == true) Save(dlg.FileName);
            }));
            var save = Ui.TextButton(Loc.T("cmd.save"), () => Save(Path), true);
            buttons.Children.Add(save);
            bottom.Children.Add(buttons.DockTo(Dock.Right));
            _state.TextWrapping = TextWrapping.Wrap;
            bottom.Children.Add(_state);
            Body.Children.Add(bottom);
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Loaded += (s, e) => Announce.Focus();
            _state.Text = "";
        }

        void FillTree(List<TorrentEntry> files)
        {
            // folders first, then files, as in Explorer
            var root = new Node { Name = Torrent.Name };
            foreach (var f in files.Take(50000))
            {
                if (f.Padding) continue;
                var n = root;
                var path = Torrent.Single ? f.Path.Skip(f.Path.Length - 1).ToArray() : f.Path;
                for (int i = 0; i < path.Length - 1; i++)
                {
                    if (!n.Folders.TryGetValue(path[i], out var c)) n.Folders[path[i]] = c = new Node { Name = path[i] };
                    n = c;
                }
                n.Files.Add((path.Length > 0 ? path[path.Length - 1] : "?", f.Length));
            }
            long size(Node n) => n.Size = n.Files.Sum(f => f.len) + n.Folders.Values.Sum(size);
            size(root);
            TreeViewItem item(string name, string icon, long len, int level, string color)
            {
                var head = new DockPanel();
                head.Children.Add(Ui.Label(MainWindow.Bytes(len), "muted", 11.5).DockTo(Dock.Right));
                var gl = Ui.Icon(icon, color, 12);
                gl.Width = 20;
                head.Children.Add(gl.DockTo(Dock.Left));
                head.Children.Add(new TextBlock { Text = name, Margin = new Thickness(4, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                return new TreeViewItem { Header = head, Padding = new Thickness(4 + level * 14, 0, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            }
            void add(ItemsControl to, Node n, int level)
            {
                foreach (var c in n.Folders.Values.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var i = item(c.Name, Fa.Folder, c.Size, level, "accent");
                    add(i, c, level + 1);
                    i.IsExpanded = level < 1 && n.Folders.Count < 20;
                    to.Items.Add(i);
                }
                foreach (var f in n.Files.OrderBy(x => x.name, StringComparer.CurrentCultureIgnoreCase)) to.Items.Add(item(f.name, Fa.File, f.len, level, "muted"));
            }
            if (Torrent.Single) add(Tree, root, 0);
            else
            {
                var top = item(root.Name, Fa.FolderOpen, root.Size, 0, "accent");
                add(top, root, 1);
                top.IsExpanded = true;
                Tree.Items.Add(top);
            }
        }

        sealed class Node
        {
            public string Name = "";
            public long Size;
            public readonly Dictionary<string, Node> Folders = new Dictionary<string, Node>();
            public readonly List<(string name, long len)> Files = new List<(string, long)>();
        }

        /// <summary>The fields into the torrent; false = a field is wrong.</summary>
        bool Take()
        {
            var bad = Trackers.Text.Replace("\r", "").Split('\n').Concat(Seeds.Text.Replace("\r", "").Split('\n')).Concat(new[] { Announce.Text })
                .Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && !Uri.TryCreate(x, UriKind.Absolute, out _));
            if (bad != null) { _state.Text = Loc.T("tor.badUrl", bad); return false; }
            Torrent.Announce = Announce.Text.Trim();
            Torrent.AnnounceList = TorrentFile.Tiers(Trackers.Text);
            Torrent.UrlList = Seeds.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            Torrent.Comment = Comment.Text.Trim();
            return true;
        }

        public bool Save(string path)
        {
            if (!Take()) return false;
            try
            {
                var bytes = Torrent.Save();
                if (TorrentFile.Load(bytes).InfoHash != _hash) { _state.Text = Loc.T("tor.hashChanged"); return false; }
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                Path = path;
                Title = System.IO.Path.GetFileName(path);
                _state.Text = Loc.T("tor.saved", _hash);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
            {
                _state.Text = Loc.T("save.failed", path, ex.Message);
                return false;
            }
        }

        void AsText()
        {
            byte[] b;
            try { b = File.ReadAllBytes(Path); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _state.Text = ex.Message; return; }
            _w.ShowText(Bencode.Show(b) ?? "", System.IO.Path.GetFileName(Path) + " (bencode)");
        }
    }
}
