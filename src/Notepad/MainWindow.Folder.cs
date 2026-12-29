using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The folder in the panel: it follows the file that was opened, its name switches between the folders used lately.
    sealed partial class MainWindow
    {
        Button _folderBack = null!;

        static string FolderTitle(string path) => Path.GetFileName(path.TrimEnd('\\')) is var n && n.Length > 0 ? n : path;

        FrameworkElement BuildFolderHead()
        {
            var row = new DockPanel { Margin = new Thickness(14, 2, 6, 2), MinHeight = 26, Background = Brushes.Transparent };
            _folderBack = Ui.IconButton(Fa.RightLeft, "", () => { if (OtherFolder() is var f && f.Length > 0) SetFolder(f); }, 11, 26, 24);
            row.Children.Add(_folderBack.DockTo(Dock.Right));
            var name = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Loc.T("side.folders") };
            _folderName.Margin = new Thickness(0, 0, 6, 0);
            _folderName.VerticalAlignment = VerticalAlignment.Center;
            name.Children.Add(_folderName);
            name.Children.Add(Ui.Icon(Fa.ChevronDown, "muted", 9));
            name.MouseLeftButtonUp += (s, e) => { e.Handled = true; OpenMenu(MenuOf(FolderItems()), name, PlacementMode.Bottom); };
            row.Children.Add(name);
            return new Border { Child = row }.Line(new Thickness(0, 1, 0, 0));
        }

        /// <summary>The folder that was open before this one.</summary>
        string OtherFolder() => S.RecentFolders.FirstOrDefault(f => !Same(f, S.Folder) && Directory.Exists(f)) ?? "";

        void ShowOtherFolder()
        {
            var f = OtherFolder();
            _folderBack.Visibility = f.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _folderBack.ToolTip = f.Length > 0 ? Loc.T("side.back", f) : null;
        }

        IEnumerable<object> FolderItems()
        {
            foreach (var f in S.RecentFolders.Where(Directory.Exists).Take(10).ToList())
            {
                var git = Directory.Exists(Path.Combine(f, ".git"));
                var i = Item(FolderTitle(f) + "   " + Short(Path.GetDirectoryName(f.TrimEnd('\\')) ?? ""), git ? Fa.CodeBranch : Fa.FolderTree, () => { if (!Same(f, S.Folder)) SetFolder(f); }, null, true, Same(f, S.Folder));
                i.ToolTip = f;
                yield return i;
            }
            yield return new Separator();
            yield return Item(Loc.T("cmd.openFolder"), Fa.FolderOpen, PickFolder);
        }

        string ProjectOf(string path) => ProjectFolder.Of(path, S.RecentFolders.Concat(S.Projects), p => File.Exists(p) || Directory.Exists(p), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        /// <summary>A file came from outside: the panel goes to its project. The tabs and the chosen view stay as they are.</summary>
        void FollowFolder(Doc d)
        {
            if (!S.FollowFolder || _dbg != null || d.Path.Length == 0 || ProjectFolder.Holds(S.Folder, d.Path)) return;
            var root = ProjectOf(d.Path);
            if (root.Length == 0 || Same(root, S.Folder)) return;
            S.Folder = root;
            LoadTree();
            ShowSide();
            Say(Loc.T("side.now", root));
        }

        /// <summary>The site and its copy for GitHub have the same names: a word before the wrong one is edited.</summary>
        void TwinNote(Doc d)
        {
            if (!_started || d.Path.Length == 0) return;
            var same = _docs.Where(x => x != d && x.Remote == null && x.Path.Length > 0 && string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 0) return;
            var root = ProjectOf(d.Path);
            var twin = same.FirstOrDefault(x => ProjectFolder.Twins(root, d.Path, ProjectOf(x.Path), x.Path));
            if (twin == null) return;
            Info(Loc.T("twin.text", root, ProjectOf(twin.Path)),
                (Loc.T("twin.go"), () => { if (_docs.Contains(twin)) { Show(twin); _view.FocusEditor(); } }),
                (Loc.T("twin.compare"), () => { if (_docs.Contains(twin) && _docs.Contains(d)) Compare(new CompareSide(twin.Path, SideOf(twin).Text, twin.Lang), new CompareSide(d.Path, SideOf(d).Text, d.Lang)); }));
        }
    }
}
