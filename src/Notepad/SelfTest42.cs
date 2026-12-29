using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The part of the self-test for 4.2: the folder of the opened file, two copies of one file.
    sealed partial class MainWindow
    {
        async Task Test42(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            var keep = _docs.ToList();
            var was = S.Folder;
            var view = S.SideView;
            var v = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "code42");
            if (Directory.Exists(v)) { foreach (var f in Directory.GetFiles(v, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(v, true); }
            string P(string n) => Path.Combine(v, n.Replace('/', '\\'));
            void put(string n, string t) { Directory.CreateDirectory(Path.GetDirectoryName(P(n))!); File.WriteAllText(P(n), t); }
            put("web/.htaccess", "Options -Indexes\n");
            put("web/chat.php", "<?php\necho 'site';\n");
            put("web/include/init.php", "<?php\n");
            if (Git.Exe.Length == 0) put("tracker/.git/HEAD", "ref: refs/heads/main\n");
            put("tracker/chat.php", "<?php\necho 'copy';\n");
            if (Git.Exe.Length > 0)
            {
                foreach (var a in new[] { new[] { "init", "-q" }, new[] { "add", "." }, new[] { "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-qm", "first" } }) await Git.Run(P("tracker"), "", a);
                put("tracker/chat.php", "<?php\necho 'copy';\n// changed\n");
            }
            put("logs/php_error_log", "[29-Dec-2026] PHP Notice\n");
            _infos.Children.Clear();
            S.FollowFolder = true;

            SetFolder(P("tracker"));
            FromOutside(new System.Collections.Generic.List<string> { P("web/chat.php") });
            await Idle();
            ok("the panel follows the file", Same(S.Folder, P("web")) && _folderName.Text == "WEB" && Same(Cur!.Path, P("web/chat.php")), S.Folder);
            ok("its line in the tree is marked", _tree.SelectedItem is TreeViewItem m && Same((string)m.Tag, P("web/chat.php")));
            ok("one file: no word about copies", _infos.Children.Count == 0, _infos.Children.Count);
            FromOutside(new System.Collections.Generic.List<string> { P("logs/php_error_log") });
            ok("a log leaves the folder alone", Same(S.Folder, P("web")), S.Folder);
            FromOutside(new System.Collections.Generic.List<string> { P("web/include/init.php") });
            ok("a file further down as well", Same(S.Folder, P("web")), S.Folder);

            ok("the way back", _folderBack.IsVisible && Same(OtherFolder(), P("tracker")), OtherFolder());
            _folderBack.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Idle();
            ok("one click changes the folder", Same(S.Folder, P("tracker")) && Same(OtherFolder(), P("web")), S.Folder);
            var items = FolderItems().OfType<MenuItem>().ToList();
            ok("the list of folders", items.Count >= 3 && items[0].IsChecked && Same((string)items[0].ToolTip, P("tracker")) && Same((string)items[1].ToolTip, P("web")), items.Count);

            OpenFromTree(P("tracker/chat.php"));
            await Idle();
            ok("two copies: a word", _infos.Children.Count == 1 && Same(Cur!.Path, P("tracker/chat.php")), _infos.Children.Count);
            await Shot("100-light-two-copies");
            var buttons = ((DockPanel)((Border)_infos.Children[0]).Child).Children.OfType<Button>().ToList();
            // [0] closes, the others stand from right to left
            buttons[2].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Idle();
            ok("the button leads to the other copy", Same(Cur!.Path, P("web/chat.php")) && _infos.Children.Count == 0, Cur.Path);

            if (Git.Exe.Length > 0)
            {
                // the folder of the site has no Git, its copy in the other tab has
                foreach (var x in _docs.Where(x => ProjectFolder.Holds(P("tracker"), x.Path)).ToList()) CloseDoc(x);
                SetFolder(P("web"));
                S.SideView = "git"; ShowSide();
                ok("a folder without Git is called by its name", await Wait(() => _repo == "" && _gitNote.IsVisible && _gitNote.Text.Contains("web"), 5000), _gitNote.Text);
                Open(P("tracker/chat.php"));
                ok("the panel takes the repository of the file", await Wait(() => Same(_repo, P("tracker")) && _gitList.Items.Count == 1 && _gitForm.IsVisible, 8000) && _sideTitle.Text.Contains("tracker") && Same(S.Folder, P("web")), _repo + " " + _gitList.Items.Count);
                await Shot("101-light-git-of-the-file");
                ok("what is published is the folder, not the repository of the file", Same(PublishDir(), P("web")), PublishDir());
                Show(_docs.First(x => Same(x.Path, P("web/chat.php"))));
                await Idle();
                ok("it stays while a file of it is open", Same(_repo, P("tracker")) && _gitList.Items.Count == 1, _repo);
                SetFolder(P("tracker"));
                _infos.Children.Clear();
            }

            S.FollowFolder = false;
            FromOutside(new System.Collections.Generic.List<string> { P("web/chat.php") });
            ok("switched off: the folder stays", Same(S.Folder, P("tracker")), S.Folder);
            S.FollowFolder = true;

            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            SetFolder(was);
            S.RecentFolders.RemoveAll(f => ProjectFolder.Holds(v, f));
            S.SideView = view;
            ShowSide();
            _infos.Children.Clear();
            ok("4.2: nothing is left open", _docs.Count == keep.Count, _docs.Count);
        }
    }
}
