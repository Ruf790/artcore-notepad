using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The side panel: folder, find in files, functions, bookmarks.
    sealed partial class MainWindow
    {
        TreeView _tree = null!;
        ListBox _outline = null!, _marks = null!;
        TextBlock _sideTitle = null!;
        Panel _sideTools = null!;
        FrameworkElement _findFiles = null!, _noFolder = null!;
        readonly Dictionary<string, ToggleButton> _rail = new Dictionary<string, ToggleButton>();

        UIElement BuildRail()
        {
            var p = new StackPanel { Width = 46, Margin = new Thickness(0) };
            var b = new Border { Child = p, Padding = new Thickness(0, 6, 0, 0) }.Bg("chrome");
            _rail.Clear();
            void add(string id, string icon, string tip)
            {
                var t = new ToggleButton { Content = Glyph(icon, 15), ToolTip = tip, Width = 36, Height = 36, Margin = new Thickness(0, 0, 0, 4), Focusable = false, Style = Ui.Find("Rail") };
                t.Click += (s, e) =>
                {
                    // the open view again: the panel closes
                    if (S.SidePanel && S.SideView == id) S.SidePanel = false;
                    else { S.SidePanel = true; S.SideView = id; }
                    ShowSide();
                };
                _rail[id] = t;
                p.Children.Add(t);
            }
            add("folder", Fa.FolderTree, Loc.T("side.folder"));
            add("search", Fa.MagnifyingGlass, Loc.T("side.search") + " (Ctrl+Shift+F)");
            add("outline", Fa.ListUl, Loc.T("side.outline"));
            add("marks", Fa.Bookmark, Loc.T("side.marks"));
            add("server", Fa.Server, Loc.T("side.server"));
            add("db", Fa.Database, Loc.T("side.db"));
            add("git", Fa.CodeBranch, Loc.T("side.git"));
            add("debug", Fa.Bug, Loc.T("side.debug") + " (F5)");
            add("history", Fa.ClockRotateLeft, Loc.T("side.history"));
            add("todo", Fa.ListCheck, Loc.T("side.todo"));
            return b;
        }

        UIElement BuildSide()
        {
            var p = new DockPanel();
            var head = new DockPanel { Height = 34, Margin = new Thickness(12, 0, 6, 0) };
            _sideTools = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(_sideTools.DockTo(Dock.Right));
            _sideTitle = Ui.Label("", "text", 12);
            _sideTitle.FontWeight = FontWeights.SemiBold;
            head.Children.Add(_sideTitle);
            p.Children.Add(head.DockTo(Dock.Top));
            p.Children.Add(BuildOpenEditors().DockTo(Dock.Top));
            var g = new Grid();

            _tree = new TreeView();
            _tree.PreviewMouseRightButtonDown += (s, e) => { var i = ItemAt(e.OriginalSource); if (i != null) i.IsSelected = true; };
            bool twice = false;
            _tree.PreviewMouseLeftButtonDown += (s, e) => twice = e.ClickCount == 2;
            _tree.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var i = ItemAt(e.OriginalSource);
                if (i == null || !(i.Tag is string path) || e.OriginalSource is System.Windows.Shapes.Path) return;
                if (Directory.Exists(path)) i.IsExpanded = !i.IsExpanded;
                else { bool stay = twice; Dispatcher.BeginInvoke(new Action(() => OpenFromTree(path, !stay))); }
            };
            _tree.PreviewKeyDown += (s, e) =>
            {
                if (!(_tree.SelectedItem is TreeViewItem i) || !(i.Tag is string path)) return;
                if (e.Key == Key.Enter) { if (Directory.Exists(path)) i.IsExpanded = !i.IsExpanded; else OpenFromTree(path); e.Handled = true; }
                else if (e.Key == Key.F5) { LoadTree(); e.Handled = true; }
                else if (e.Key == Key.Delete) { DeletePath(path); e.Handled = true; }
            };
            _tree.ContextMenuOpening += (s, e) => { _tree.ContextMenu = null; };
            _tree.MouseRightButtonUp += (s, e) => { if (_tree.SelectedItem is TreeViewItem i && i.Tag is string path) { OpenMenu(TreeMenu(path), i, PlacementMode.MousePoint); e.Handled = true; } };
            g.Children.Add(_tree);

            var none = new StackPanel { Margin = new Thickness(16, 24, 16, 0) };
            var text = Ui.Label(Loc.T("side.folderHint"), "muted");
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 0, 0, 12);
            none.Children.Add(text);
            var pick = Ui.TextButton(Loc.T("cmd.openFolder"), PickFolder, true);
            pick.Margin = new Thickness(0);
            none.Children.Add(pick);
            _noFolder = none;
            g.Children.Add(none);

            _findFiles = (FrameworkElement)BuildFindFiles();
            g.Children.Add(_findFiles);

            _outline = new ListBox();
            _outline.PreviewMouseLeftButtonUp += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (_outline.SelectedItem is ListBoxItem i && i.Tag is int l) { Sci.GoToLine(l); _view.FocusEditor(); } }));
            g.Children.Add(_outline);
            _marks = new ListBox();
            _marks.PreviewMouseLeftButtonUp += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (_marks.SelectedItem is ListBoxItem i && i.Tag is int l) { Sci.GoToLine(l); _view.FocusEditor(); } }));
            g.Children.Add(_marks);
            _serverPanel = (FrameworkElement)BuildServer();
            g.Children.Add(_serverPanel);
            _gitPanel = (FrameworkElement)BuildGit();
            g.Children.Add(_gitPanel);
            g.Children.Add((FrameworkElement)BuildHistory());
            g.Children.Add(BuildDebug());
            g.Children.Add(BuildDb());
            _todo = new ListBox();
            _todo.PreviewMouseLeftButtonUp += (s, e) => Dispatcher.BeginInvoke(new Action(() => OpenHit((_todo.SelectedItem as ListBoxItem)?.Tag as FileHit, true)));
            g.Children.Add(_todo);
            p.Children.Add(g);
            return p;
        }

        void ShowSide()
        {
            if (!_rail.ContainsKey(S.SideView)) S.SideView = "folder";
            foreach (var r in _rail) r.Value.IsChecked = S.SidePanel && r.Key == S.SideView;
            bool shown = S.SidePanel && !_zen;
            _colSide.MinWidth = shown ? 150 : 0;
            _colSide.Width = new GridLength(shown ? S.SideWidth : 0);
            _side.Visibility = _sideSplit.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            LayoutButtons();
            string v = S.SideView;
            Visibility vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            bool folder = S.Folder.Length > 0;
            _openBox.Visibility = vis(v == "folder" && S.OpenEditors);
            _folderHead.Visibility = vis(v == "folder" && folder);
            _folderName.Text = (Path.GetFileName(S.Folder.TrimEnd('\\')) is var fn && fn.Length > 0 ? fn : S.Folder).ToUpper();
            ShowOtherFolder();
            _tree.Visibility = vis(v == "folder" && folder);
            _noFolder.Visibility = vis(v == "folder" && !folder);
            _findFiles.Visibility = vis(v == "search");
            _outline.Visibility = vis(v == "outline");
            _marks.Visibility = vis(v == "marks");
            _serverPanel.Visibility = vis(v == "server");
            _gitPanel.Visibility = vis(v == "git");
            _history.Visibility = vis(v == "history");
            _dbgPanel.Visibility = vis(v == "debug");
            if (v == "debug") ShowDebug();
            _dbPanel.Visibility = vis(v == "db");
            _todo.Visibility = vis(v == "todo");
            if (v == "db" && S.SidePanel) ShowDbs();
            if (v == "search" && _ffWhere.Items.Count != Sites.Count(x => x.Protocol == "sftp") + 1) FillWhere();
            if (v == "todo" && S.SidePanel && _ready) ShowTodo();
            _sideTitle.Text = Loc.T("side." + v);
            _sideTitle.ToolTip = null;
            GitTitle();
            _sideTools.Children.Clear();
            void tool(string icon, string tip, Action a) => _sideTools.Children.Add(Ui.IconButton(icon, tip, a, 11.5, 26, 24));
            if (v == "folder" && folder)
            {
                tool(Fa.FileCirclePlus, Loc.T("tree.newFile"), () => NewFile(SelectedDir()));
                tool(Fa.FolderPlus, Loc.T("tree.newFolder"), () => NewFolder(SelectedDir()));
                tool(Fa.Rotate, Loc.T("tree.refresh") + " (F5)", LoadTree);
                tool(Fa.FolderOpen, Loc.T("cmd.openFolder"), PickFolder);
            }
            if (v == "server")
            {
                tool(Fa.Plus, Loc.T("server.add"), () => EditSite(null));
                if (Sites.Count > 0)
                {
                    tool(Fa.Pen, Loc.T("server.edit"), () => EditSite(Site));
                    tool(Fa.TrashCan, Loc.T("server.remove"), RemoveSite);
                    tool(Fa.Rotate, Loc.T("tree.refresh"), LoadServer);
                }
                if (S.SidePanel) ShowServer();
            }
            if (v == "db") tool(Fa.Plus, Loc.T("db.add"), () => EditDb(null));
            if (v == "todo") tool(Fa.Rotate, Loc.T("tree.refresh"), ShowTodo);
            if (v == "git") { tool(Fa.Rotate, Loc.T("tree.refresh"), () => { var _ = LoadGit(); }); if (_ready && S.SidePanel) { var _ = LoadGit(); } }
            if (v == "history") ShowHistory();
            if (v == "outline") ShowOutline();
            if (v == "marks") ShowMarks();
            if (v == "folder" && Cur != null) SelectInTree(Cur.Remote != null ? "" : Cur.Path);
        }

        // ------------------------------------------------------------------ folder

        void PickFolder()
        {
            var start = S.Folder.Length > 0 ? S.Folder : Cur?.Path.Length > 0 ? Path.GetDirectoryName(Cur.Path)! : "";
            var f = Native.PickFolder(Hwnd, Loc.T("cmd.openFolder"), start);
            if (f != null) SetFolder(f);
        }

        public void SetFolder(string path)
        {
            S.Folder = path;
            if (S.SideView != "search") S.SideView = "folder";
            S.SidePanel = true;
            LoadTree();
            ShowSide();
        }

        string SelectedDir()
        {
            if (_tree.SelectedItem is TreeViewItem i && i.Tag is string p) return Directory.Exists(p) ? p : Path.GetDirectoryName(p)!;
            return S.Folder;
        }

        static TreeViewItem? ItemAt(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is TreeViewItem)) d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as TreeViewItem;
        }

        static IEnumerable<TreeViewItem> Items(ItemsControl c) => c.Items.OfType<TreeViewItem>();

        /// <summary>Reads the folder again; the open branches stay open. Nothing watches the disk in the background.</summary>
        void LoadTree()
        {
            ShowFolderName();
            FolderEntered();
            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void walk(ItemsControl c) { foreach (var i in Items(c)) if (i.IsExpanded && i.Tag is string p) { open.Add(p); walk(i); } }
            walk(_tree);
            _tree.Items.Clear();
            if (S.Folder.Length == 0) return;
            if (!Directory.Exists(S.Folder)) { S.Folder = ""; ShowSide(); return; }
            var root = Node(S.Folder, true, 0);
            _tree.Items.Add(root);
            open.Add(S.Folder);
            void expand(TreeViewItem i) { if (!(i.Tag is string p) || !open.Contains(p)) return; i.IsExpanded = true; foreach (var k in Items(i).ToList()) expand(k); }
            expand(root);
            if (Cur != null) SelectInTree(Cur.Path);
        }

        TreeViewItem Node(string path, bool dir, int level)
        {
            var icon = new TextBlock { FontSize = 13, Width = 20, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Ui.SetFileIcon(icon, dir ? "dir" : Ui.IconKey(path));
            var name = Path.GetFileName(path.TrimEnd('\\'));
            var text = new TextBlock { Text = name.Length > 0 ? name : path, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(icon);
            head.Children.Add(text);
            var i = new TreeViewItem { Header = head, Tag = path, Padding = new Thickness(4 + level * 14, 0, 0, 0), ToolTip = null };
            if (!dir) return i;
            i.Items.Add(null);
            i.Expanded += (s, e) => { if (e.OriginalSource == i) { Ui.SetFileIcon(icon, "odir"); if (i.Items.Count == 1 && i.Items[0] == null) Fill(i, path, level + 1); } };
            i.Collapsed += (s, e) => { if (e.OriginalSource == i) Ui.SetFileIcon(icon, "dir"); };
            return i;
        }

        void Fill(TreeViewItem item, string path, int level)
        {
            item.Items.Clear();
            try
            {
                var d = new DirectoryInfo(path);
                foreach (var x in d.GetDirectories().Where(x => (x.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 || x.Name.StartsWith(".")).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                    item.Items.Add(Node(x.FullName, true, level));
                var files = d.GetFiles().Where(x => (x.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 || x.Name.StartsWith(".")).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (var x in files.Take(3000)) item.Items.Add(Node(x.FullName, false, level));
                if (files.Count > 3000) item.Items.Add(new TreeViewItem { Header = Ui.Label(Loc.T("tree.more", files.Count - 3000), "muted"), Padding = new Thickness(4 + level * 14, 0, 0, 0) });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { item.Items.Add(new TreeViewItem { Header = Ui.Label(ex.Message, "muted"), Padding = new Thickness(4 + level * 14, 0, 0, 0) }); }
        }

        TreeViewItem? NodeOf(string path)
        {
            var i = Items(_tree).FirstOrDefault();
            while (i != null && i.Tag is string p)
            {
                if (Same(p, path)) return i;
                if (!path.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return null;
                i = Items(i).FirstOrDefault(k => k.Tag is string q && (Same(q, path) || path.StartsWith(q + "\\", StringComparison.OrdinalIgnoreCase)));
            }
            return null;
        }

        /// <summary>Marks the file of the tab when its branch is open.</summary>
        void SelectInTree(string path)
        {
            if (_tree == null) return;
            if (path.Length == 0) { if (_tree.SelectedItem is TreeViewItem old) old.IsSelected = false; return; }
            var n = NodeOf(path);
            if (n == null || n.IsSelected) return;
            n.IsSelected = true;
            n.BringIntoView();
        }

        void RefreshTree(string dir)
        {
            var n = NodeOf(dir);
            if (n == null || !n.IsExpanded) return;
            LoadTree();
        }

        void OpenFromTree(string path, bool preview = false)
        {
            if (!File.Exists(path)) { LoadTree(); return; }
            if (!Ui.IsPicture(path) && Ui.IconKey(path) == "bin") { Shell(path); return; }
            var d = Open(path, null, preview && S.PreviewTabs);
            if (d != null && !preview) Keep(d);
        }

        ContextMenu TreeMenu(string path)
        {
            bool dir = Directory.Exists(path), root = Same(path, S.Folder);
            var where = dir ? path : Path.GetDirectoryName(path)!;
            var l = new List<object>();
            if (!dir)
            {
                l.Add(Item(Loc.T("tree.open"), Fa.FileLines, () => OpenFromTree(path)));
                l.Add(Item(Loc.T("tree.openDefault"), Fa.UpRightFromSquare, () => Shell(path)));
                l.Add(new Separator());
            }
            l.Add(Item(Loc.T("tree.newFile"), Fa.FileCirclePlus, () => NewFile(where)));
            l.Add(Item(Loc.T("tree.newFolder"), Fa.FolderPlus, () => NewFolder(where)));
            l.Add(new Separator());
            if (dir) l.Add(Item(Loc.T("tree.findHere"), Fa.MagnifyingGlass, () => { S.Folder = path; LoadTree(); ShowFindFiles(); }));
            if (dir && !root) l.Add(Item(Loc.T("tree.makeRoot"), Fa.FolderTree, () => SetFolder(path)));
            if (root && Directory.GetParent(path) != null) l.Add(Item(Loc.T("tree.up"), Fa.ArrowUp, () => SetFolder(Directory.GetParent(path)!.FullName)));
            if (dir) l.Add(Item(Loc.T("dirs.with"), Fa.CodeCompare, () => { var f = AskFolder(this, Path.GetDirectoryName(path) ?? path); if (f != null) CompareFolders(path, f); }));
            else l.Add(Item(Loc.T("cmd.hex"), Fa.Hashtag, () => ShowHex(path)));
            l.Add(Item(Loc.T("tab.copyPath"), Fa.Copy, () => Copy(path)));
            l.Add(Item(Loc.T("tab.explorer"), Fa.FolderOpen, () => ShowInExplorer(path)));
            if (!root)
            {
                l.Add(new Separator());
                l.Add(Item(Loc.T("tab.rename"), Fa.Pen, () => { var n = InputWindow.Ask(this, Loc.T("tab.rename"), Path.GetFileName(path)); if (n != null) RenamePath(path, n); }));
                l.Add(Item(Loc.T("tree.delete"), Fa.TrashCan, () => DeletePath(path), "Del"));
            }
            l.Add(new Separator());
            l.Add(Item(Loc.T("tree.refresh"), Fa.Rotate, LoadTree, "F5"));
            if (root) l.Add(Item(Loc.T("tree.closeFolder"), Fa.Xmark, () => { S.Folder = ""; LoadTree(); ShowSide(); }));
            return MenuOf(l);
        }

        void NewFile(string dir)
        {
            var n = InputWindow.Ask(this, Loc.T("tree.newFile"), "");
            if (n == null) return;
            Files(() =>
            {
                var p = Path.Combine(dir, n);
                using (new FileStream(p, FileMode.CreateNew)) { }
                LoadTree();
                Open(p);
            });
        }

        void NewFolder(string dir)
        {
            var n = InputWindow.Ask(this, Loc.T("tree.newFolder"), "");
            if (n != null) Files(() => { Directory.CreateDirectory(Path.Combine(dir, n)); LoadTree(); });
        }

        void Files(Action a)
        {
            try { a(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { Info(ex.Message); }
        }

        void RenamePath(string path, string name)
        {
            if (name.Length == 0 || name == Path.GetFileName(path)) return;
            Files(() =>
            {
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException(Loc.T("tree.badName", name));
                var to = Path.Combine(Path.GetDirectoryName(path)!, name);
                if (Directory.Exists(path)) Directory.Move(path, to); else File.Move(path, to);
                // the tabs follow their files
                foreach (var d in _docs)
                {
                    if (Same(d.Path, path)) d.Path = to;
                    else if (d.Path.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)) d.Path = to + d.Path.Substring(path.Length);
                    else continue;
                    if (!d.LangChosen && d.Loaded) { var l = Languages.Detect(d.Path); if (l != d.Lang) SetLanguage(d, l, false); }
                    UpdateTab(d);
                }
                if (Cur != null) Title = Cur.Name + " - " + AppInfo.Name;
                LoadTree();
                UpdateStatus();
                _backupTimer.Start();
            });
        }

        void DeletePath(string path)
        {
            if (Same(path, S.Folder)) return;
            if (Msg.Ask(this, Loc.T("tree.deleteAsk", Path.GetFileName(path)), Loc.T("tree.delete"), Loc.T("cancel")) != 0) return;
            if (!Native.Recycle(Hwnd, path)) { LoadTree(); return; }
            foreach (var d in _docs.Where(d => Same(d.Path, path) || d.Path.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
                if (d.IsDirty) { d.ForcedDirty = true; d.Stamp = 0; } else Remove(d, false);
            LoadTree();
        }

        // ------------------------------------------------------------------ functions, bookmarks

        static ListBoxItem Row(string text, int line, double indent)
        {
            var p = new DockPanel();
            var n = Ui.Label((line + 1).ToString(), "muted", 11);
            n.Margin = new Thickness(8, 0, 0, 0);
            p.Children.Add(n.DockTo(Dock.Right));
            var t = Ui.Label(text, "text", 12.5);
            t.Margin = new Thickness(indent, 0, 0, 0);
            p.Children.Add(t);
            return new ListBoxItem { Content = p, Tag = line };
        }

        Doc? _outlineDoc;
        int _outlineVersion = -1;

        void ShowOutline()
        {
            if (_outline == null || S.SideView != "outline" || !S.SidePanel || Cur == null) return;
            if (_outlineDoc == Cur && _outlineVersion == Cur.AnalysedVersion && _outline.Items.Count > 0) return;
            _outlineDoc = Cur;
            _outlineVersion = Cur.AnalysedVersion;
            _outline.Items.Clear();
            foreach (var o in Cur.Outline) _outline.Items.Add(Row(o.Name, o.Line - 1, Math.Min(60, o.Indent * 3)));
            if (_outline.Items.Count == 0) _outline.Items.Add(new ListBoxItem { Content = Ui.Label(Loc.T("outline.none"), "muted"), IsHitTestVisible = false });
        }

        void ShowMarks()
        {
            if (S.SideView != "marks" || !S.SidePanel || Cur == null || !_ready) return;
            _marks.Items.Clear();
            foreach (var l in MarksOf(Sci)) _marks.Items.Add(Row(Sci.LineText(l).Trim() is var t && t.Length > 0 ? t.Substring(0, Math.Min(200, t.Length)) : Loc.T("marks.empty"), l, 0));
            if (_marks.Items.Count == 0)
            {
                var t = Ui.Label(Loc.T("marks.hint"), "muted");
                t.TextWrapping = TextWrapping.Wrap;
                _marks.Items.Add(new ListBoxItem { Content = t, IsHitTestVisible = false });
            }
        }
    }
}
