using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    static class Git
    {
        public sealed class Answer { public int Code; public string Out = "", Err = ""; public byte[] Raw = new byte[0]; public string Text => (Err + "\n" + Out).Trim(); }

        static string? _exe;
        public static string Exe => _exe ??= Find();
        static string Find()
        {
            var e = Checks.Find("git", "");
            if (e.Length > 0) return e;
            foreach (var v in new[] { "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" })
                foreach (var d in new[] { @"Git\cmd\git.exe", @"Programs\Git\cmd\git.exe" })
                {
                    var b = Environment.GetEnvironmentVariable(v);
                    if (!string.IsNullOrEmpty(b) && File.Exists(Path.Combine(b, d))) return Path.Combine(b, d);
                }
            return "";
        }

        internal static string Quote(string a) => a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? a : "\"" + System.Text.RegularExpressions.Regex.Replace(a, "(\\\\*)(\"|$)", m => new string('\\', m.Groups[1].Length * 2) + (m.Groups[2].Length > 0 ? "\\\"" : "")) + "\"";

        public static Task<Answer> Run(string dir, string input, params string[] args) => Run(dir, new UTF8Encoding(false).GetBytes(input), args);

        public static Task<Answer> Run(string dir, byte[] input, params string[] args) => RunOn("", dir, input, args);

        /// <summary>With an index of its own ("" = the one of the repository): what the user has staged stays as it is.</summary>
        public static Task<Answer> RunOn(string index, string dir, byte[] input, params string[] args) => Go(index, false, dir, input, args);

        /// <summary>Without any window that asks: what is not known is not found.</summary>
        public static Task<Answer> Quiet(string dir, string input, params string[] args) => Go("", true, dir, new UTF8Encoding(false).GetBytes(input), new[] { "-c", "credential.interactive=false" }.Concat(args).ToArray());

        /// <summary>A long one: says how far it is, and can be stopped together with everything it has started.</summary>
        public static Task<Answer> Live(string dir, string input, Action<string>? progress, CancellationToken ct, params string[] args) => Go("", false, dir, new UTF8Encoding(false).GetBytes(input), args, progress, ct);

        /// <summary>Git starts others (the window that signs in, the transport): they end with it.</summary>
        static void Kill(Process p)
        {
            try
            {
                if (p.HasExited) return;
                var k = new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true };
                using (var x = Process.Start(k)) x?.WaitForExit(5000);
                if (!p.HasExited) p.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
        }

        /// <summary>Lines end with a mere carriage return while a number in them grows.</summary>
        static string ReadLines(StreamReader r, Action<string> line)
        {
            var all = new StringBuilder();
            var now = new StringBuilder();
            for (int c; (c = r.Read()) >= 0;)
            {
                all.Append((char)c);
                if (c != '\r' && c != '\n') { now.Append((char)c); continue; }
                if (now.Length > 0) line(now.ToString());
                now.Clear();
            }
            return all.ToString();
        }

        static Task<Answer> Go(string index, bool quiet, string dir, byte[] input, string[] args, Action<string>? progress = null, CancellationToken ct = default) => Task.Run(() =>
        {
            var psi = new ProcessStartInfo(Exe, string.Join(" ", new[] { "-c", "core.quotepath=false", "-c", "core.fsmonitor=false", "-c", "i18n.logOutputEncoding=utf-8" }.Concat(args).Select(Quote)))
            {
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
            };
            // a question in a window that nobody sees would hang for ever; the window of Git Credential Manager still works
            psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            psi.EnvironmentVariables["GIT_OPTIONAL_LOCKS"] = "0";
            if (quiet) { psi.EnvironmentVariables["GCM_INTERACTIVE"] = "never"; psi.EnvironmentVariables["GIT_ASKPASS"] = ""; psi.EnvironmentVariables["SSH_ASKPASS"] = ""; }
            if (index.Length > 0) psi.EnvironmentVariables["GIT_INDEX_FILE"] = index;
            using (var p = Process.Start(psi)!)
            using (ct.Register(() => Kill(p)))
            {
                var err = progress == null ? p.StandardError.ReadToEndAsync() : Task.Run(() => ReadLines(p.StandardError, progress));
                var feed = Task.Run(() => { try { p.StandardInput.BaseStream.Write(input, 0, input.Length); p.StandardInput.Close(); } catch (IOException) { } });
                var m = new MemoryStream();
                p.StandardOutput.BaseStream.CopyTo(m);
                p.WaitForExit();
                return new Answer { Code = p.ExitCode, Raw = m.ToArray(), Out = new UTF8Encoding(false).GetString(m.ToArray()), Err = err.Result };
            }
        });
    }

    // Changes since the last commit, commit, push, pull; the history of a file.
    sealed partial class MainWindow
    {
        string _repo = "";
        GitStatus _git = new GitStatus();
        ListBox _gitList = null!, _history = null!;
        TextBlock _gitBranch = null!, _gitNote = null!;
        TextBox _gitMessage = null!;
        FrameworkElement _gitPanel = null!;
        StackPanel _gitForm = null!;
        StackPanel _gitState = null!, _gitStart = null!;
        readonly HashSet<string> _gitOff = new HashSet<string>();

        UIElement BuildGit()
        {
            var p = new DockPanel();
            var top = new DockPanel { Margin = new Thickness(10, 0, 6, 4) };
            void tool(string icon, string key, Action a) => top.Children.Add(Ui.IconButton(icon, Loc.T(key), a, 12, 28, 26).DockTo(Dock.Right));
            Button more = null!;
            more = Ui.IconButton(Fa.EllipsisVertical, Loc.T("menu.more"), () => GitMore(more), 12, 24, 26);
            top.Children.Add(more.DockTo(Dock.Right));
            var hub = Ui.IconButton("", Loc.T("cmd.gitHub"), ShowGitHub, 12, 28, 26);
            var cat = Ui.Icon(FaB.Github, "muted", 14);
            cat.FontFamily = Ui.Brands;
            hub.Content = cat;
            top.Children.Add(hub.DockTo(Dock.Right));
            tool(Fa.ClockRotateLeft, "cmd.gitLog", ShowGitLog);
            tool(Fa.Upload, "git.push", () => { var _ = GitNet("push"); });
            tool(Fa.Download, "git.pull", () => { var _ = GitNet("pull"); });
            var bi = Ui.Icon(Fa.CodeBranch, "muted", 12);
            bi.Margin = new Thickness(4, 0, 7, 0);
            top.Children.Add(bi.DockTo(Dock.Left));
            _gitBranch = Ui.Label("");
            _gitBranch.Cursor = Cursors.Hand;
            _gitBranch.ToolTip = Loc.T("git.branches");
            _gitBranch.MouseLeftButtonUp += (s, e) => Branches();
            top.Children.Add(_gitBranch);
            p.Children.Add(top.DockTo(Dock.Top));
            _gitState = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(12, 4, 10, 6) };
            p.Children.Add(_gitState.DockTo(Dock.Top));
            _gitForm = new StackPanel { Margin = new Thickness(10, 4, 10, 10) };
            _gitMessage = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 66, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(6, 5, 6, 5), ToolTip = Loc.T("git.message"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _gitMessage.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; var _ = Commit(); } };
            var mh = new DockPanel();
            mh.Children.Add(Ui.IconButton(Fa.WandMagicSparkles, Loc.T("ai.commit"), () => { var _ = CommitText(); }, 11, 26, 22).DockTo(Dock.Right));
            mh.Children.Add(Ui.Label(Loc.T("git.message"), "muted", 11.5));
            _gitForm.Children.Add(mh);
            _gitForm.Children.Add(_gitMessage);
            var b = Ui.TextButton(Loc.T("git.commit"), () => { var _ = Commit(); }, true);
            b.Margin = new Thickness(0, 8, 0, 0);
            _gitForm.Children.Add(b);
            p.Children.Add(_gitForm.DockTo(Dock.Bottom));
            _gitNote = Ui.Label("", "muted");
            _gitNote.TextWrapping = TextWrapping.Wrap;
            _gitNote.Margin = new Thickness(14, 6, 12, 6);
            p.Children.Add(_gitNote.DockTo(Dock.Top));
            _gitStart = GitStart();
            p.Children.Add(_gitStart.DockTo(Dock.Top));
            _gitList = new ListBox();
            _gitList.PreviewMouseLeftButtonUp += (s, e) => { if (!(e.OriginalSource is DependencyObject o) || Up<CheckBox>(o) != null) return; if (Up<ListBoxItem>(o)?.Tag is GitFile f) CompareGit(f); };
            _gitList.PreviewMouseRightButtonUp += (s, e) => { if (Up<ListBoxItem>(e.OriginalSource as DependencyObject) is ListBoxItem i && i.Tag is GitFile f) { OpenMenu(GitMenu(f), i, PlacementMode.MousePoint); e.Handled = true; } };
            p.Children.Add(_gitList);
            return p;
        }

        internal static T? Up<T>(DependencyObject? d) where T : DependencyObject
        {
            while (d != null && !(d is T)) d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }

        /// <summary>The repository that the panel shows: of the folder; when that one has none, of the open file.
        /// It stays while a file of it is open, so that a look at another tab does not take the changes away.</summary>
        string FindRepo()
        {
            var r = S.Folder.Length > 0 ? RepoOf(S.Folder) : "";
            if (r.Length > 0) return r;
            if (Cur != null && Cur.Remote == null && Cur.Path.Length > 0 && RepoOf(Path.GetDirectoryName(Cur.Path)!) is var c && c.Length > 0) return c;
            return _repo.Length > 0 && Directory.Exists(_repo) && _docs.Any(d => d.Remote == null && ProjectFolder.Holds(_repo, d.Path)) ? _repo : "";
        }

        /// <summary>Another tab: its repository, when the folder has none.</summary>
        void GitFollows()
        {
            if (!_started || Git.Exe.Length == 0 || Same(FindRepo(), _repo)) return;
            var _ = LoadGit();
        }

        /// <summary>"Git  ·  artcore-tracker": with two copies of a project it matters which one it is.</summary>
        void GitTitle()
        {
            if (S.SideView != "git") return;
            _sideTitle.Text = Loc.T("side.git") + (_repo.Length > 0 ? "  ·  " + FolderTitle(_repo) : "");
            _sideTitle.ToolTip = _repo.Length > 0 ? _repo : null;
        }

        string GitDir => FindRepo() is var r && r.Length > 0 ? r : S.Folder.Length > 0 ? S.Folder : Cur?.Path.Length > 0 && Cur.Remote == null ? Path.GetDirectoryName(Cur.Path)! : "";

        /// <summary>The folder with .git above this one, without asking git.</summary>
        static string RepoOf(string dir)
        {
            for (var d = dir; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                if (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git"))) return d;
            return "";
        }

        public async Task LoadGit()
        {
            var repo = _repo = FindRepo();
            GitTitle();
            var no = Git.Exe.Length == 0 ? "git.noGit" : _repo.Length == 0 ? "git.noRepo" : "";
            _gitForm.Visibility = no.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            _gitStart.Visibility = no == "git.noRepo" ? Visibility.Visible : Visibility.Collapsed;
            if (no.Length > 0) { _gitNote.Text = no == "git.noRepo" && S.Folder.Length > 0 ? Loc.T("git.noRepoIn", FolderTitle(S.Folder)) : Loc.T(no); _gitNote.Visibility = Visibility.Visible; _gitBranch.Text = ""; _gitList.Items.Clear(); _git = new GitStatus(); GitStatusText(); _gitState.Visibility = Visibility.Collapsed; return; }
            var a = await Git.Run(_repo, "", "status", "--porcelain=v1", "-b", "-z", "--untracked-files=all");
            if (repo != _repo) return;      // another one was asked for meanwhile
            // a commit, a pull, another branch: the authors of the lines are asked for again
            _noRepo.Clear();
            foreach (var x in _docs) x.BlameVersion = -1;
            ChangesAgain();
            if (a.Code != 0) { _gitNote.Text = a.Text; _gitNote.Visibility = Visibility.Visible; return; }
            _git = GitStatus.Parse(a.Out);
            _gitBranch.Text = _git.Branch + (_git.Ahead > 0 ? "  ↑" + _git.Ahead : "") + (_git.Behind > 0 ? "  ↓" + _git.Behind : "");
            GitStatusText();
            await LoadRemotes();
            ShowBusy();
            _gitNote.Text = Loc.T("git.clean");
            _gitNote.Visibility = _git.Files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _gitList.Items.Clear();
            foreach (var f in _git.Files.Take(2000))
            {
                var row = new DockPanel();
                var c = new CheckBox { IsChecked = !_gitOff.Contains(f.Path), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
                c.Click += (s, e) => { if (c.IsChecked == true) _gitOff.Remove(f.Path); else _gitOff.Add(f.Path); };
                row.Children.Add(c.DockTo(Dock.Left));
                var st = Ui.Label(f.State == '?' ? "+" : f.State.ToString(), f.State == 'D' || f.State == 'U' ? "error" : f.State == 'M' ? "changed" : "saved", 12);
                st.FontWeight = FontWeights.Bold;
                st.Width = 16;
                st.TextAlignment = TextAlignment.Center;
                row.Children.Add(st.DockTo(Dock.Right));
                var t = Ui.Label(Path.GetFileName(f.Path));
                t.Margin = new Thickness(2, 0, 6, 0);
                row.Children.Add(t.DockTo(Dock.Left));
                row.Children.Add(Ui.Label(Path.GetDirectoryName(f.Path) ?? "", "muted", 11.5));
                _gitList.Items.Add(new ListBoxItem { Content = row, Tag = f, ToolTip = f.Path + "\n" + Loc.T("git.state" + (f.State == '?' ? "N" : f.State.ToString())) });
            }
        }

        string Full(string path) => Path.Combine(_repo, path.Replace('/', '\\'));

        async void CompareGit(GitFile f)
        {
            var lang = Languages.Detect(f.Path);
            var old = f.State == '?' || f.State == 'A' ? new byte[0] : (await Git.Run(_repo, "", "show", "HEAD:" + (f.From.Length > 0 ? f.From : f.Path))).Raw;
            var left = new CompareSide(Loc.T("cmp.commit", Path.GetFileName(f.Path)), TextFile.FromBytes(old).Text, lang);
            if (!File.Exists(Full(f.Path))) { Compare(left, new CompareSide(Loc.T("cmp.deleted"), "", lang)); return; }
            var d = Open(Full(f.Path));
            if (d != null) Compare(left, SideOf(d));
        }

        ContextMenu GitMenu(GitFile f)
        {
            var l = new List<object> { Item(Loc.T("cmp.compare"), Fa.CodeCompare, () => CompareGit(f)) };
            if (File.Exists(Full(f.Path))) { l.Add(Item(Loc.T("tree.open"), Fa.FileLines, () => Open(Full(f.Path)))); l.Add(Item(Loc.T("tab.explorer"), Fa.FolderOpen, () => ShowInExplorer(Full(f.Path)))); }
            l.Add(new Separator());
            l.Add(Item(Loc.T(f.State == '?' ? "tree.delete" : "git.discard"), Fa.RotateLeft, async () =>
            {
                if (f.State == '?') { DeletePath(Full(f.Path)); await LoadGit(); return; }
                if (Msg.Ask(this, Loc.T("git.discardAsk", f.Path), Loc.T("git.discard"), Loc.T("cancel")) != 0) return;
                try { if (File.Exists(Full(f.Path))) FileHistory.Add(Full(f.Path), TextFile.ReadShared(Full(f.Path))); } catch (IOException) { }
                var a = f.State == 'A' || f.State == 'R' ? await Git.Run(_repo, "", "reset", "-q", "--", f.Path) : await Git.Run(_repo, "", "checkout", "-q", "HEAD", "--", f.Path);
                if (a.Code != 0) Info(a.Text);
                CheckDisk();
                await LoadGit();
            }));
            return MenuOf(l);
        }

        async Task Commit()
        {
            var msg = _gitMessage.Text.Trim();
            if (msg.Length == 0) { Say(Loc.T("git.needMessage")); _gitMessage.Focus(); return; }
            if (_docs.Any(d => d.IsDirty && d.Path.StartsWith(_repo, StringComparison.OrdinalIgnoreCase)))
            {
                int q = Msg.Ask(this, Loc.T("git.unsaved"), Loc.T("cmd.saveAll"), Loc.T("git.asIs"), Loc.T("cancel"));
                if (q < 0 || q == 2) return;
                if (q == 0) SaveAll();
                await LoadGit();
            }
            var files = _git.Files.Where(f => !_gitOff.Contains(f.Path)).SelectMany(f => f.From.Length > 0 ? new[] { f.Path, f.From } : new[] { f.Path }).ToList();
            if (files.Count == 0) { Say(Loc.T("git.noFiles")); return; }
            var open = Unsolved().Where(files.Contains).ToList();
            if (open.Count > 0) { Info(Loc.T("git.unsolved", string.Join(", ", open.Take(5)))); return; }
            var list = string.Join("\0", files);
            var file = Path.Combine(Path.GetTempPath(), "acn-commit-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(file, msg, new UTF8Encoding(false));
                var a = await Git.Run(_repo, list, "--literal-pathspecs", "add", "-A", "--pathspec-from-file=-", "--pathspec-file-nul");
                // a merge is committed as a whole: git takes no list of files for it
                if (a.Code == 0) a = BusyNow().Length > 0 ? await Git.Run(_repo, "", "commit", "-F", file) : await Git.Run(_repo, list, "--literal-pathspecs", "commit", "-F", file, "--pathspec-from-file=-", "--pathspec-file-nul");
                if (a.Code != 0) { Info(Loc.T("git.failed", a.Text)); return; }
                _gitMessage.Text = "";
                Info(Loc.T("git.done", msg.Split('\n')[0].Trim()), (Loc.T("git.push"), () => { var _ = GitNet("push"); }));
            }
            finally { try { File.Delete(file); } catch (IOException) { } }
            await LoadGit();
        }

        /// <summary>A commit with one changed place of the file; the other changes stay where they are, staged ones too.</summary>
        async Task<bool> CommitChange(LineChange c, string message)
        {
            var d = Cur!;
            if (d.Base == null || d.Path.Length == 0) return false;
            if (d.IsDirty && !Save(d)) return false;
            var repo = RepoOf(Path.GetDirectoryName(d.Path)!);
            var rel = d.Path.Substring(repo.Length).TrimStart('\\').Replace('\\', '/');
            async Task<string?> ask(string index, byte[] input, params string[] a)
            {
                var r = await Git.RunOn(index, repo, input, a);
                if (r.Code == 0) return r.Out;
                Info(Loc.T("git.failed", r.Text));
                return null;
            }
            var none = new byte[0];
            foreach (var busy in new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD" })
                if ((await Git.Run(repo, none, "rev-parse", "-q", "--verify", busy)).Code == 0) { Info(Loc.T("chg.merging")); return false; }
            var head = await Git.Run(repo, none, "show", "HEAD:" + rel);
            var tree = await ask("", none, "ls-tree", "-z", "HEAD", "--", rel);
            if (head.Code != 0 || tree == null) return false;
            var was = System.Text.RegularExpressions.Regex.Match(tree, @"^(\d+) blob ([0-9a-f]+)\t");
            var old = d.Encoding.Decode(head.Raw);
            // the bytes that git has must come back exactly, or the commit would change more than this place
            if (!was.Success || !d.Encoding.Encode(old).SequenceEqual(head.Raw)) { Info(Loc.T("chg.whole")); return false; }
            var text = TextOf(d);
            var now = LineChange.Cut(text);
            var x = LineChange.Between(LineChange.Cut(old), now).FirstOrDefault(y => y.Kind == c.Kind && y.OldLine == c.OldLine && y.Old.SequenceEqual(c.Old));
            if (x == null) { ChangesAgain(); Say(Loc.T("chg.moved")); return false; }
            var part = x.Apply(old, x.Kind == '-' ? new List<string>() : now.Skip(x.Line).Take(x.Count).ToList(), TextFile.EolString(d.Eol));
            if (!d.Encoding.CanEncode(part)) { Info(Loc.T("chg.whole")); return false; }
            string index = Path.Combine(Path.GetTempPath(), "acn-index-" + Guid.NewGuid().ToString("N")), file = index + ".txt";
            try
            {
                File.WriteAllText(file, message, new UTF8Encoding(false));
                var blob = (await ask("", d.Encoding.Encode(part), "hash-object", "-w", "--stdin"))?.Trim();
                if (blob == null) return false;
                var entry = was.Groups[1].Value + "," + blob + "," + rel;
                if (await ask(index, none, "read-tree", "HEAD") == null || await ask(index, none, "update-index", "--cacheinfo", entry) == null) return false;
                if (await ask(index, none, "commit", "-F", file) == null) return false;
                // the file was not staged: its place in the real index goes on with the commit
                var staged = (await Git.Run(repo, none, "--literal-pathspecs", "ls-files", "-s", "-z", "--", rel)).Out;
                if (staged.Contains(" " + was.Groups[2].Value + " 0\t")) await ask("", none, "update-index", "--cacheinfo", entry);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); return false; }
            finally { foreach (var f in new[] { file, index, index + ".lock" }) try { File.Delete(f); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } }
            Info(Loc.T("git.done", message.Split('\n')[0].Trim()), (Loc.T("git.push"), () => { _repo = repo; var _ = GitNet("push"); }));
            await LoadGit();
            return true;
        }

        async Task GitNet(string what)
        {
            if (_repo.Length == 0) return;
            Say(Loc.T("git.working"));
            var a = what == "pull" ? await Git.Run(_repo, "", "pull", "--ff-only") : _git.Upstream.Length > 0 ? await Git.Run(_repo, "", "push") : await Git.Run(_repo, "", "push", "-u", "origin", "HEAD");
            _stMsg.Text = "";
            Info(a.Code == 0 ? Loc.T(what == "pull" ? "git.pulled" : "git.pushed") + (a.Out.Contains("Already up to date") ? " " + Loc.T("git.upToDate") : "") : Loc.T("git.failed", a.Text));
            if (what == "pull") { CheckDisk(); LoadTree(); }
            await LoadGit();
        }

        async void Branches()
        {
            if (_repo.Length == 0) return;
            var a = await Git.Run(_repo, "", "for-each-ref", "--sort=-committerdate", "--format=%(refname:short)", "refs/heads");
            var l = a.Out.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Take(40).Select(b => (object)Item(b, "", async () => await Switch("switch", b), null, true, b == _git.Branch)).ToList();
            l.Add(new Separator());
            l.Add(Item(Loc.T("git.newBranch"), Fa.Plus, async () => { var n = InputWindow.Ask(this, Loc.T("git.newBranch"), ""); if (n != null) await Switch("switch", "-c", n); }));
            OpenMenu(MenuOf(l), _gitBranch, PlacementMode.Bottom);
        }

        async Task Switch(params string[] args)
        {
            if (args[args.Length - 1].StartsWith("-")) return;
            var a = await Git.Run(_repo, "", args);
            if (a.Code != 0) Info(Loc.T("git.failed", a.Text));
            CheckDisk();
            LoadTree();
            await LoadGit();
        }

        // ------------------------------------------------------------------ versions of this file: saved copies and commits

        UIElement BuildHistory()
        {
            _history = new ListBox();
            _history.PreviewMouseLeftButtonUp += (s, e) => { if (Up<ListBoxItem>(e.OriginalSource as DependencyObject)?.Tag is Action a) a(); };
            return _history;
        }

        int _historyRun;

        async void ShowHistory()
        {
            if (_history == null || S.SideView != "history" || !S.SidePanel || Cur == null) return;
            var d = Cur;
            int run = ++_historyRun;
            _history.Items.Clear();
            void head(string key) { var t = Ui.Label(Loc.T(key), "accent", 12); t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(4, _history.Items.Count == 0 ? 0 : 10, 0, 2); _history.Items.Add(new ListBoxItem { Content = t, IsHitTestVisible = false, Focusable = false }); }
            void row(string a, string b, Action go, string? tip = null)
            {
                var p = new StackPanel();
                p.Children.Add(Ui.Label(a));
                p.Children.Add(Ui.Label(b, "muted", 11.5));
                _history.Items.Add(new ListBoxItem { Content = p, Tag = go, ToolTip = tip });
            }
            if (d.Path.Length == 0) { _history.Items.Add(new ListBoxItem { Content = Ui.Label(Loc.T("hist.unsaved"), "muted"), IsHitTestVisible = false }); return; }
            var copies = await Task.Run(() => FileHistory.List(d.Path));
            if (run != _historyRun) return;
            head("hist.copies");
            foreach (var v in copies)
                row(v.Time.ToLocalTime().ToString("g", Loc.Culture), v.Size.ToString("N0", Loc.Culture) + " B", () =>
                {
                    try { Compare(new CompareSide(Loc.T("cmp.copy", v.Time.ToLocalTime().ToString("g", Loc.Culture)), TextFile.FromBytes(FileHistory.Read(v)).Text, d.Lang), SideOf(d)); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { Info(ex.Message); }
                });
            if (copies.Count == 0) _history.Items.Add(new ListBoxItem { Content = Ui.Label(Loc.T("hist.none"), "muted"), IsHitTestVisible = false });
            var repo = d.Remote == null ? RepoOf(Path.GetDirectoryName(d.Path)!) : "";
            if (repo.Length == 0 || Git.Exe.Length == 0) return;
            var rel = d.Path.Substring(repo.Length).TrimStart('\\').Replace('\\', '/');
            var a1 = await Git.Run(repo, "", "log", "-n", "200", "--follow", "--name-only", "-z", "--format=" + GitCommit.Format, "--", rel);
            if (run != _historyRun || a1.Code != 0) return;
            head("hist.commits");
            foreach (var c in GitCommit.Parse(a1.Out))
                row(c.Subject, c.Author + "  ·  " + c.Time.ToLocalTime().ToString("g", Loc.Culture), async () =>
                {
                    var x = await Git.Run(repo, "", "show", c.Id + ":" + (c.Path.Length > 0 ? c.Path : rel));
                    if (x.Code != 0) { Info(x.Text); return; }
                    Compare(new CompareSide(c.Id.Substring(0, 7) + "  " + c.Subject, TextFile.FromBytes(x.Raw).Text, d.Lang), SideOf(d));
                }, c.Id.Substring(0, 10) + "\n" + c.Subject);
        }

        // ------------------------------------------------------------------ comparing

        CompareSide SideOf(Doc d) => new CompareSide(d.Remote != null ? d.Remote.Path : d.Path.Length > 0 ? d.Path : d.Title, TextOf(d), d.Lang, d.ReadOnly ? null : new Action<string>(t =>
        {
            if (!_docs.Contains(d)) return;
            With(d, s => s.ReplaceAllText(t));
            if (_scratchDoc == d) { d.Version++; d.Dirty = true; }
            UpdateTab(d);
            _analyseTimer.Start();
            _backupTimer.Start();
        }));

        CompareWindow? _compare;

        void Compare(CompareSide a, CompareSide b)
        {
            _compare = new CompareWindow(this, a, b);
            _compare.Show();
        }

        IEnumerable<object> CompareItems()
        {
            var d = Cur!;
            foreach (var x in _mru.Where(x => x != d).Take(12)) yield return Item(Loc.T("cmp.with", x.Name), "", () => Compare(SideOf(x), SideOf(d)));
            if (_docs.Count > 1) yield return new Separator();
            yield return Item(Loc.T("cmp.file"), Fa.FolderOpen, () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("files.all") + "|*.*" };
                if (dlg.ShowDialog(this) != true) return;
                try { Compare(new CompareSide(dlg.FileName, TextFile.Load(dlg.FileName).Text, Languages.Detect(dlg.FileName)), SideOf(d)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("open.failed", dlg.FileName, ex.Message)); }
            });
            yield return Item(Loc.T("cmp.disk"), Fa.FloppyDisk, () =>
            {
                try { Compare(new CompareSide(Loc.T("cmp.saved", d.Name), TextFile.Load(d.Path, d.Encoding).Text, d.Lang), SideOf(d)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("open.failed", d.Path, ex.Message)); }
            }, null, d.Path.Length > 0);
            if (d.Remote != null) yield return Item(Loc.T("cmp.remote"), Fa.Server, () => CompareRemote(d));
            var repo = d.Path.Length > 0 && d.Remote == null ? RepoOf(Path.GetDirectoryName(d.Path)!) : "";
            if (repo.Length > 0 && Git.Exe.Length > 0)
                yield return Item(Loc.T("cmp.head"), Fa.CodeBranch, async () =>
                {
                    var a = await Git.Run(repo, "", "show", "HEAD:" + d.Path.Substring(repo.Length).TrimStart('\\').Replace('\\', '/'));
                    if (a.Code != 0) Info(a.Text); else Compare(new CompareSide(Loc.T("cmp.commit", d.Name), TextFile.FromBytes(a.Raw).Text, d.Lang), SideOf(d));
                });
            yield return Item(Loc.T("cmp.history"), Fa.ClockRotateLeft, () => { S.SidePanel = true; S.SideView = "history"; ShowSide(); });
        }
    }
}
