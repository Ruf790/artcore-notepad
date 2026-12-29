using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>What the windows of GitHub have in common: fields with a name, a line at the bottom that says what goes on.</summary>
    class HubDialog : Dialog
    {
        protected readonly MainWindow W;
        protected readonly CancellationTokenSource Stop = new CancellationTokenSource();
        public readonly TextBlock State = Wrap("", "muted", 12.5);
        /// <summary>Something is under way: the window does not begin it a second time.</summary>
        protected bool Busy;

        protected HubDialog(MainWindow w, Window owner, string title, double width) : base(owner, title, width)
        {
            W = w;
            State.Margin = new Thickness(0, 12, 0, 0);
            Closed += (s, e) => Stop.Cancel();
        }

        public static TextBlock Wrap(string text, string color = "text", double size = 13)
        {
            var t = Ui.Label(text, color, size);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            return t;
        }

        protected T Field<T>(string label, T e, double top = 10) where T : FrameworkElement
        {
            var l = Ui.Label(label, "muted", 12);
            l.Margin = new Thickness(0, top, 0, 4);
            Body.Children.Add(l);
            Body.Children.Add(e);
            return e;
        }

        internal static TextBox Long(double height) => new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = height, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(7, 6, 7, 6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        protected void Tell(string text, bool bad = false) { State.Text = text; State.Fg(bad ? "error" : "muted"); }

        protected Button Main(string title, Action go)
        {
            var b = Ui.TextButton(title, go, true);
            Buttons.Children.Add(b);
            return b;
        }

        /// <summary>The state and the buttons are the last.</summary>
        protected void End()
        {
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(State);
            Body.Children.Add(Buttons);
        }

        /// <summary>Runs one thing at a time; what goes wrong is said in the window.</summary>
        protected async Task<bool> Work(Button b, Func<Task<bool>> f)
        {
            if (Busy) return false;
            Busy = true;
            b.IsEnabled = false;
            try { return await f(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Tell(ex.Message, true); return false; }
            catch (OperationCanceledException) { return false; }
            finally { Busy = false; b.IsEnabled = true; }
        }
    }

    /// <summary>Signing in: git's own window opens the browser, and Windows keeps the key.</summary>
    sealed class SignWindow : HubDialog
    {
        public HubUser? User;
        readonly Button _go;

        public SignWindow(MainWindow w, Window owner) : base(w, owner, Loc.T("hub.sign"), 480)
        {
            var t = Wrap(Loc.T(Git.Exe.Length > 0 ? "hub.signText" : "hub.signNoGit"));
            t.LineHeight = 20;
            t.Margin = new Thickness(0, 4, 0, 0);
            Body.Children.Add(t);
            _go = Git.Exe.Length > 0 ? Main(Loc.T("hub.signGo"), () => { var _ = Go(); }) : Main(Loc.T("hub.getGit"), () => W.Shell("https://git-scm.com/download/win"));
            _go.IsDefault = true;
            Buttons.Children.Add(Ui.TextButton(Loc.T("hub.byKey"), async () =>
            {
                if (Busy || W.AskGitHubKey(this) is not string k || k.Length == 0) return;
                try { User = (await W.Account(true)).user; } catch (IOException ex) { Tell(ex.Message, true); return; }
                if (User != null) Close();
            }));
            End();
        }

        public Task<bool> Go() => Work(_go, async () =>
        {
            Tell(Loc.T("hub.waiting"));
            var why = await W.SignByGit(Stop.Token);
            Stop.Token.ThrowIfCancellationRequested();
            if (why.Length > 0) { Tell(why, true); return false; }
            User = (await W.Account(true)).user;
            if (User == null) { Tell(Loc.T("gh.badKey"), true); return false; }
            Close();
            return true;
        });
    }

    /// <summary>The projects of the account, or any address: what is chosen comes into a folder and is opened.</summary>
    sealed class CloneWindow : HubDialog
    {
        readonly TextBox _find = new TextBox(), _dir = new TextBox();
        public readonly ListBox List = new ListBox { Height = 290 };
        readonly Button _go, _sign;
        readonly Grid _under = new Grid();
        readonly ProgressBar _bar = new ProgressBar { Height = 4, Maximum = 100, Margin = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed };
        public List<HubRepo> All = new List<HubRepo>();
        public string Result = "";

        public CloneWindow(MainWindow w, Window owner) : base(w, owner, Loc.T("cmd.clone"), 640)
        {
            Field(Loc.T("hub.find"), _find, 2);
            _find.TextChanged += (s, e) => Fill();
            _find.PreviewKeyDown += (s, e) => { if (e.Key == Key.Down && List.Items.Count > 0) { List.SelectedIndex = Math.Max(0, List.SelectedIndex); (List.SelectedItem as ListBoxItem)?.Focus(); e.Handled = true; } };
            _under.Margin = new Thickness(0, 10, 0, 0);
            _under.Children.Add(new Border { Child = List, CornerRadius = new CornerRadius(6) }.Line(new Thickness(1)));
            _sign = Ui.TextButton(Loc.T("hub.sign"), async () => { if (await W.SignIn(this)) await Load(); }, true);
            _sign.HorizontalAlignment = HorizontalAlignment.Center;
            _sign.VerticalAlignment = VerticalAlignment.Center;
            _sign.Visibility = Visibility.Collapsed;
            _under.Children.Add(_sign);
            Body.Children.Add(_under);
            List.SelectionChanged += (s, e) => Enable();
            List.MouseDoubleClick += (s, e) => { if (MainWindow.Up<ListBoxItem>(e.OriginalSource as DependencyObject) != null) { var _ = Go(); } };
            var row = new DockPanel();
            row.Children.Add(Ui.TextButton("…", () => { var f = Native.PickFolder(new WindowInteropHelper(this).Handle, Loc.T("hub.where"), _dir.Text); if (f != null) _dir.Text = f; }).DockTo(Dock.Right));
            row.Children.Add(_dir);
            _dir.Text = App.Settings.CloneDir.Length > 0 ? App.Settings.CloneDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "GitHub");
            _dir.TextChanged += (s, e) => Enable();
            Field(Loc.T("hub.where"), row);
            Body.Children.Add(_bar);
            _go = Main(Loc.T("hub.clone"), () => { var _ = Go(); });
            _go.IsDefault = true;
            End();
            Enable();
            Loaded += (s, e) => { _find.Focus(); var _ = Load(); };
        }

        public string Find { set => _find.Text = value; }
        public string Dir { set => _dir.Text = value; }

        /// <summary>What would be cloned now: an address that was typed, or the chosen project.</summary>
        string Address => GitHubApi.CloneAddress(_find.Text) is var a && a.Length > 0 && !(List.SelectedItem is ListBoxItem) ? a : ((List.SelectedItem as ListBoxItem)?.Tag as HubRepo)?.CloneUrl ?? "";

        void Enable()
        {
            var a = Address;
            _go.IsEnabled = !Busy && a.Length > 0 && _dir.Text.Trim().Length > 0;
            if (!Busy && a.Length > 0) Tell("→ " + Path.Combine(_dir.Text.Trim(), GitHubApi.FolderOf(a)));
        }

        public async Task Load()
        {
            Tell(Loc.T("gh.loading"));
            try
            {
                var (api, user) = await W.Account(false);
                _sign.Visibility = user == null ? Visibility.Visible : Visibility.Collapsed;
                if (user == null) { Tell(Loc.T("hub.signOrAddress")); Enable(); return; }
                All = await Task.Run(api.Repos);
                Tell(Loc.Plural("hub.repos", All.Count) + "  ·  " + user.Login);
                Fill();
            }
            catch (IOException ex) { Tell(ex.Message, true); }
        }

        void Fill()
        {
            var words = _find.Text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List.Items.Clear();
            foreach (var r in All.Where(r => words.All(x => (r.FullName + " " + r.About).IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)).Take(300))
            {
                var d = new DockPanel();
                var i = Ui.Icon(r.Private ? Fa.Lock : r.Fork ? Fa.CodeBranch : Fa.Book, "muted", 12);
                i.Width = 26;
                i.ToolTip = Loc.T(r.Private ? "hub.private" : "hub.public");
                d.Children.Add(i.DockTo(Dock.Left));
                var when = Ui.Label(r.Updated == default ? "" : GitHubWindow.When(r.Updated), "muted", 11.5);
                when.Margin = new Thickness(12, 0, 4, 0);
                d.Children.Add(when.DockTo(Dock.Right));
                var n = Ui.Label(r.FullName, "text", 13);
                n.Margin = new Thickness(0, 0, 12, 0);
                d.Children.Add(n.DockTo(Dock.Left));
                d.Children.Add(Ui.Label(r.About, "muted", 12));
                List.Items.Add(new ListBoxItem { Content = d, Tag = r, Padding = new Thickness(6, 6, 6, 6), ToolTip = r.About.Length > 0 ? r.About : null });
            }
            if (words.Length > 0 && List.Items.Count == 1) List.SelectedIndex = 0;
            Enable();
        }

        public Task<bool> Go() => Work(_go, async () =>
        {
            var a = Address;
            string parent = _dir.Text.Trim(), name = GitHubApi.FolderOf(a);
            if (a.Length == 0 || name.Length == 0) return false;
            if (Git.Exe.Length == 0) { Tell(Loc.T("git.noGit"), true); return false; }
            var to = Path.Combine(parent, name);
            if (Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any())
            {
                if (Msg.Ask(this, Loc.T("hub.exists", to), Loc.T("hub.openIt"), Loc.T("cancel")) != 0) return false;
                return Done(parent, to);
            }
            bool ours = !Directory.Exists(to);
            Directory.CreateDirectory(parent);
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            Tell(Loc.T("hub.cloning", name));
            var r = await Git.Live(parent, "", l => Dispatcher.BeginInvoke(new Action(() =>
            {
                var m = System.Text.RegularExpressions.Regex.Match(l, @"^(Receiving objects|Resolving deltas|Updating files):\s+(\d+)%");
                if (m.Success && Busy) { _bar.Value = int.Parse(m.Groups[2].Value); Tell(Loc.T(m.Groups[1].Value[2] == 'c' ? "hub.receiving" : "hub.unpacking", _bar.Value)); }
            })), Stop.Token, "clone", "--progress", "--", a, to);
            _bar.Visibility = Visibility.Collapsed;
            if (Stop.IsCancellationRequested || r.Code != 0)
            {
                // half a project is of no use to anybody; only what this window has made is taken away
                if (ours && Directory.Exists(to)) await Task.Run(() => Remove(to));
                if (!Stop.IsCancellationRequested) Tell(Loc.T("git.failed", string.Join("\n", r.Err.Split('\r', '\n').Where(x => x.StartsWith("fatal:") || x.StartsWith("remote:") || x.StartsWith("error:")).DefaultIfEmpty(r.Text))), true);
                return false;
            }
            return Done(parent, to);
        });

        /// <summary>Git writes its objects read-only.</summary>
        static void Remove(string dir)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        bool Done(string parent, string to)
        {
            App.Settings.CloneDir = parent;
            Result = to;
            Close();
            W.SetFolder(to);
            W.Say(Loc.T("hub.cloned", to));
            return true;
        }
    }

    /// <summary>A folder becomes a project on GitHub. Before anything goes out, the files are searched for passwords and keys.</summary>
    sealed class PublishWindow : HubDialog
    {
        const long TooLarge = 100L * 1024 * 1024;
        readonly string _dir;
        readonly TextBox _name = new TextBox(), _about = new TextBox();
        readonly Border _who = new Border { HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock _files = Wrap("", "text", 13);
        readonly StackPanel _rows = new StackPanel();
        readonly Button _go;
        HubRepo? _made;
        bool _ready;
        int _run;
        public bool Private = true;
        /// <summary>Not under git yet, or without a single commit: all the files go into the first one.</summary>
        public bool Fresh;
        public List<Secret> Found = new List<Secret>();
        public List<string> Files = new List<string>(), Nested = new List<string>(), Large = new List<string>();
        public bool Ready => _ready;

        public PublishWindow(MainWindow w, Window owner, string dir) : base(w, owner, Loc.T("cmd.publish"), 640)
        {
            _dir = dir;
            var at = Ui.Label(dir, "muted", 12);
            at.ToolTip = dir;
            Body.Children.Add(at);
            _name.Text = GitHubApi.RepoName(Path.GetFileName(dir.TrimEnd('\\')));
            Field(Loc.T("hub.name"), _name);
            Field(Loc.T("hub.about"), _about);
            Field(Loc.T("hub.who"), _who);
            Who();
            var head = Field(Loc.T("hub.goes"), _files, 14);
            Body.Children.Add(new ScrollViewer { Content = _rows, MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 8, 0, 0) });
            _go = Main(Loc.T("hub.publish"), () => { var _ = Go(); });
            End();
            _go.IsEnabled = false;
            Loaded += (s, e) => { _name.Focus(); _name.SelectAll(); var _ = Look(); };
        }

        public string RepoName { set => _name.Text = value; }

        void Who() => _who.Child = Ui.Segments((Loc.T("hub.private"), Private, () => { Private = true; Who(); }), (Loc.T("hub.public"), !Private, () => { Private = false; Who(); }));

        async Task<Git.Answer> git(params string[] a)
        {
            var r = await Git.Run(_dir, "", a);
            if (r.Code != 0) throw new IOException(Loc.T("git.failed", r.Text));
            return r;
        }

        /// <summary>What would go out, and what is wrong with it. Nothing is written into the folder.</summary>
        public async Task Look()
        {
            int run = ++_run;
            _ready = false;
            _go.IsEnabled = false;
            _rows.Children.Clear();
            _files.Text = Loc.T("hub.looking");
            var tmp = Path.Combine(Path.GetTempPath(), "acn-publish-" + Guid.NewGuid().ToString("N"));
            try
            {
                bool under = Directory.Exists(Path.Combine(_dir, ".git")) || File.Exists(Path.Combine(_dir, ".git"));
                bool fresh = !under || (await Git.Run(_dir, "", "rev-parse", "-q", "--verify", "HEAD")).Code != 0;
                Git.Answer list;
                if (under) list = fresh ? await git("ls-files", "-z", "--cached", "--others", "--exclude-standard") : await git("ls-tree", "-r", "-z", "--name-only", "HEAD");
                else
                {
                    // the rules of .gitignore are asked of git; it keeps its own files elsewhere meanwhile
                    await git("init", "-q", "--bare", tmp);
                    list = await git("--git-dir=" + tmp, "--work-tree=" + _dir, "ls-files", "-z", "--others", "--exclude-standard");
                }
                var all = list.Out.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
                var nested = all.Where(f => f.EndsWith("/")).ToList();
                all = all.Where(f => !f.EndsWith("/")).ToList();
                string log = "";
                if (!fresh)
                {
                    var l = await Git.Live(_dir, "", null, Stop.Token, Secrets.LogArguments.Concat(new[] { "HEAD" }).ToArray());
                    if (l.Code != 0) throw new IOException(Loc.T("git.failed", l.Text));
                    log = l.Out;
                }
                var (found, large, size) = await Task.Run(() => Read(all, fresh, log));
                if (run != _run || Stop.IsCancellationRequested) return;
                Fresh = fresh; Files = all; Nested = nested; Found = found; Large = large;
                _files.Text = Loc.Plural("hub.files", all.Count) + "  ·  " + Size(size) + (fresh ? "" : "  ·  " + Loc.T("hub.commits"));
                ShowFound();
                _ready = all.Count > 0 && large.Count == 0;
                _go.IsEnabled = _ready;
                if (all.Count == 0) _files.Text = Loc.T("hub.empty");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { if (run == _run) { _files.Text = ""; Tell(ex.Message, true); } }
            finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } }
        }

        internal static string Size(long b) => b < 1024 * 1024 ? Math.Max(1, b / 1024).ToString("N0", Loc.Culture) + " KB" : (b / 1048576.0).ToString("N1", Loc.Culture) + " MB";

        (List<Secret>, List<string>, long) Read(List<string> files, bool fresh, string log)
        {
            var found = fresh ? new List<Secret>() : Secrets.InLog(log);
            var large = new List<string>();
            long size = 0;
            foreach (var f in files)
            {
                if (Stop.IsCancellationRequested) break;
                var i = new FileInfo(Path.Combine(_dir, f.Replace('/', '\\')));
                if (!i.Exists) continue;
                size += i.Length;
                if (i.Length > TooLarge) large.Add(f);
                if (!fresh) continue;
                if (Secrets.InName(f) is Secret n) { found.Add(n); continue; }
                if (i.Length > 5 * 1024 * 1024) continue;
                try
                {
                    var b = TextFile.ReadShared(i.FullName);
                    if (Array.IndexOf(b, (byte)0, 0, Math.Min(b.Length, 8000)) >= 0 && !(b.Length > 1 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF))) continue;
                    if (found.Count < 300) found.AddRange(Secrets.InText(f, TextFile.FromBytes(b).Text));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return (found, large, size);
        }

        void ShowFound()
        {
            _rows.Children.Clear();
            void note(string text, string color) { var t = Wrap(text, color, 12.5); t.Margin = new Thickness(0, 0, 0, 8); _rows.Children.Add(t); }
            foreach (var f in Large) note(Loc.T("hub.large", f), "error");
            if (Nested.Count > 0) note(Loc.T("hub.nested", string.Join(", ", Nested.Take(5))), "muted");
            if (Found.Count == 0) { if (Files.Count > 0) note(Loc.T("hub.noSecrets"), "muted"); return; }
            note(Loc.Plural("hub.secrets", Found.Count) + " " + Loc.T(Fresh ? "hub.secretsFresh" : "hub.secretsOld"), "error");
            foreach (var g in Found.GroupBy(f => f.Path).Take(60))
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Background = System.Windows.Media.Brushes.Transparent };
                if (Fresh)
                {
                    var b = Ui.TextButton(Loc.T("hub.leave"), () => { var _ = Leave(g.Key); });
                    b.Height = 26;
                    row.Children.Add(b.DockTo(Dock.Right));
                }
                var i = Ui.Icon(Fa.TriangleExclamation, "changed", 12);
                i.Width = 24;
                row.Children.Add(i.DockTo(Dock.Left));
                var t = new StackPanel { Cursor = Cursors.Hand };
                t.Children.Add(Ui.Label(g.Key, "text", 12.5));
                t.Children.Add(Ui.Label(string.Join("  ·  ", g.Take(4).Select(f => Loc.T("hub.kind." + f.Kind) + (f.Line > 0 ? ", " + Loc.T("check.line", f.Line) : "") + (f.Shown.Length > 0 ? ": " + f.Shown : "") + (f.Commit.Length > 0 ? " (" + f.Commit.Substring(0, 7) + ")" : ""))) + (g.Count() > 4 ? "  …" : ""), "muted", 11.5));
                t.MouseLeftButtonUp += (s, e) =>
                {
                    var p = Path.Combine(_dir, g.Key.Replace('/', '\\'));
                    if (File.Exists(p)) W.OpenAtLine(p, g.First().Line);
                };
                row.Children.Add(t);
                _rows.Children.Add(row);
            }
        }

        /// <summary>The file stays here and does not go out: a line in .gitignore.</summary>
        public async Task Leave(string path)
        {
            if (Busy) return;
            var f = Path.Combine(_dir, ".gitignore");
            try
            {
                var old = File.Exists(f) ? File.ReadAllText(f) : "";
                var nl = old.Contains("\n") && !old.Contains("\r\n") ? "\n" : "\r\n";
                File.AppendAllText(f, (old.Length > 0 && !old.EndsWith("\n") ? nl : "") + Secrets.Ignore(path) + nl, new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Tell(ex.Message, true); return; }
            await Look();
        }

        public Task<bool> Go() => Work(_go, async () =>
        {
            var name = _name.Text.Trim();
            if (!_ready) return false;
            if (name.Length == 0 || GitHubApi.RepoName(name) != name) { Tell(Loc.T("hub.badName", GitHubApi.RepoName(name)), true); return false; }
            var (api, user) = await W.Account(false);
            if (user == null)
            {
                if (!await W.SignIn(this)) return false;
                (api, user) = await W.Account(false);
                if (user == null) return false;
            }
            var ask = Loc.T(Private ? "hub.askPrivate" : "hub.askPublic", user.Login + "/" + name) + (Found.Count > 0 ? "\n\n" + Loc.Plural("hub.secrets", Found.Count) + " " + Loc.T("hub.askSecrets") : "");
            // with something suspicious the safe answer comes first
            if (Found.Count > 0 ? Msg.Ask(this, ask, Loc.T("cancel"), Loc.T("hub.anyway")) != 1 : Msg.Ask(this, ask, Loc.T("hub.publish"), Loc.T("cancel")) != 0) return false;

            Tell(Loc.T("hub.publishing"));
            if (!Directory.Exists(Path.Combine(_dir, ".git")) && !File.Exists(Path.Combine(_dir, ".git")))
            {
                await git("init", "-q");
                await git("symbolic-ref", "HEAD", "refs/heads/main");
            }
            if (Fresh && (await Git.Run(_dir, "", "rev-parse", "-q", "--verify", "HEAD")).Code != 0)
            {
                if ((await Git.Run(_dir, "", "config", "user.email")).Out.Trim().Length == 0)
                {
                    // the address that GitHub has for people who do not show theirs
                    await git("config", "user.name", user.Login);
                    await git("config", "user.email", user.Id + "+" + user.Login + "@users.noreply.github.com");
                }
                // just the files that were looked at: one that came meanwhile stays out
                var a = await Git.Run(_dir, string.Join("\0", Files), "--literal-pathspecs", "add", "--pathspec-from-file=-", "--pathspec-file-nul");
                if (a.Code != 0) throw new IOException(Loc.T("git.failed", a.Text));
                await git("commit", "-q", "-m", Loc.T("hub.first"));
            }
            var about = _about.Text.Trim();
            _made ??= await Task.Run(() => api.CreateRepo(name, about, Private));
            var remotes = (await git("remote")).Out.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var remote = remotes.Contains("origin") ? "github" : "origin";
            if (!remotes.Contains(remote)) await git("remote", "add", remote, _made.CloneUrl);
            else if ((await git("remote", "get-url", remote)).Out.Trim() != _made.CloneUrl) throw new IOException(Loc.T("hub.remoteTaken", remote));
            var p = await Git.Live(_dir, "", null, Stop.Token, "push", "-u", remote, "HEAD");
            if (p.Code != 0) { Tell(Loc.T("hub.madeNotSent", p.Text), true); return false; }
            Close();
            await W.LoadGit();
            var url = _made.Url;
            W.Info(Loc.T("hub.published", _made.FullName), (Loc.T("gh.open"), () => W.Shell(url)));
            return true;
        });
    }

    /// <summary>A pull request from the branch one is on.</summary>
    sealed class NewPullWindow : HubDialog
    {
        readonly GitHubApi _api;
        readonly string _repo, _remote;
        readonly ComboBox _base = new ComboBox { MinWidth = 220 };
        readonly TextBox _title = new TextBox(), _body = Long(170);
        readonly TextBlock _what = Wrap("", "muted", 12.5);
        readonly CheckBox _draft = new CheckBox { Content = Loc.T("hub.asDraft"), Margin = new Thickness(0, 12, 0, 0) };
        readonly Button _go, _branch;
        string _head = "", _main = "";
        bool _touched, _filling;
        public PullRequest? Made;

        public NewPullWindow(MainWindow w, Window owner, GitHubApi api, string repo, string remote) : base(w, owner, Loc.T("cmd.newPull"), 640)
        {
            _api = api; _repo = repo; _remote = remote;
            Field(Loc.T("hub.into"), _base, 2);
            _base.HorizontalAlignment = HorizontalAlignment.Left;
            _what.Margin = new Thickness(0, 8, 0, 0);
            Body.Children.Add(_what);
            _branch = Ui.TextButton(Loc.T("git.newBranch"), async () => { if (await W.BranchFor(this)) await Load(); });
            _branch.HorizontalAlignment = HorizontalAlignment.Left;
            _branch.Margin = new Thickness(0, 8, 0, 0);
            _branch.Visibility = Visibility.Collapsed;
            Body.Children.Add(_branch);
            Field(Loc.T("hub.title"), _title);
            Field(Loc.T("hub.text"), _body);
            Body.Children.Add(_draft);
            _go = Main(Loc.T("hub.create"), () => { var _ = Go(); });
            End();
            _go.IsEnabled = false;
            _title.TextChanged += (s, e) => { if (!_filling) _touched = true; };
            _body.TextChanged += (s, e) => { if (!_filling) _touched = true; };
            _base.SelectionChanged += (s, e) => { if (!_filling) { var _ = Compare(); } };
            Loaded += (s, e) => { _title.Focus(); var _ = Load(); };
        }

        public string TitleText { get => _title.Text; set => _title.Text = value; }
        public string BodyText => _body.Text;
        public bool Can => _go.IsEnabled;

        public async Task Load()
        {
            _head = (await Git.Run(_repo, "", "branch", "--show-current")).Out.Trim();
            var a = await Git.Run(_repo, "", "for-each-ref", "--sort=-committerdate", "--format=%(refname:lstrip=3)", "refs/remotes/" + _remote);
            var l = a.Out.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(b => b != "HEAD").ToList();
            if (_main.Length == 0) try { _main = (await Task.Run(_api.About)).Main; } catch (IOException ex) { Tell(ex.Message, true); }
            if (_main.Length == 0) _main = l.Contains("main") ? "main" : l.Contains("master") ? "master" : l.FirstOrDefault() ?? "main";
            if (!l.Contains(_main)) l.Insert(0, _main);
            _filling = true;
            _base.Items.Clear();
            foreach (var b in l.Where(b => b != _head || b == _main).OrderBy(b => b != _main).Take(200)) _base.Items.Add(b);
            _base.SelectedItem = _main;
            _filling = false;
            await Compare();
        }

        async Task Compare()
        {
            var to = _base.SelectedItem as string ?? _main;
            bool same = _head == to;
            _branch.Visibility = same || _head.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _go.IsEnabled = false;
            if (_head.Length == 0 || same) { _what.Text = Loc.T(_head.Length == 0 ? "hub.noBranch" : "hub.onMain", to); return; }
            var range = "refs/remotes/" + _remote + "/" + to;
            var log = await Git.Run(_repo, "", "log", "--no-merges", "--format=%s", range + "..HEAD");
            var subjects = log.Out.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var stat = (await Git.Run(_repo, "", "diff", "--name-only", "-z", range + "...HEAD")).Out.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).Length;
            var open = (await Git.Run(_repo, "", "status", "--porcelain")).Out.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            _what.Text = _head + "  →  " + to + "\n" + (log.Code != 0 ? Loc.T("hub.unknownBase") : subjects.Count == 0 ? Loc.T("hub.nothingNew", to) : Loc.Plural("hub.commitCount", subjects.Count) + "  ·  " + Loc.Plural("hub.files", stat)) + (open > 0 ? "\n" + Loc.Plural("hub.notCommitted", open) : "");
            _go.IsEnabled = log.Code != 0 || subjects.Count > 0;
            if (_touched || subjects.Count == 0) return;
            _filling = true;
            _title.Text = subjects[0];
            var own = new[] { ".github/PULL_REQUEST_TEMPLATE.md", "PULL_REQUEST_TEMPLATE.md", "docs/PULL_REQUEST_TEMPLATE.md" }.Select(f => Path.Combine(_repo, f.Replace('/', '\\'))).FirstOrDefault(File.Exists);
            try { _body.Text = own != null ? TextFile.Load(own).Text : subjects.Count > 1 ? string.Join("\r\n", Enumerable.Reverse(subjects).Select(s => "- " + s)) : ""; }
            catch (IOException) { }
            _filling = false;
        }

        public Task<bool> Go() => Work(_go, async () =>
        {
            var title = _title.Text.Trim();
            var to = _base.SelectedItem as string ?? "";
            if (title.Length == 0) { Tell(Loc.T("hub.needTitle"), true); _title.Focus(); return false; }
            // another branch may have been taken meanwhile
            var now = (await Git.Run(_repo, "", "branch", "--show-current")).Out.Trim();
            if (now != _head) { await Load(); return false; }
            Tell(Loc.T("hub.sending", _head));
            var p = await Git.Live(_repo, "", null, Stop.Token, "push", "-u", _remote, "refs/heads/" + _head + ":refs/heads/" + _head);
            if (p.Code != 0) { Tell(Loc.T("git.failed", p.Text), true); return false; }
            Tell(Loc.T("hub.creating"));
            bool draft = _draft.IsChecked == true;
            string body = _body.Text.Replace("\r\n", "\n").Trim(), head = _head;
            Made = await Task.Run(() => _api.CreatePull(title, head, to, body, draft));
            Close();
            return true;
        });
    }

    sealed class NewIssueWindow : HubDialog
    {
        readonly GitHubApi _api;
        readonly TextBox _title = new TextBox(), _body = Long(200);
        readonly Button _go;
        public Issue? Made;

        public NewIssueWindow(MainWindow w, Window owner, GitHubApi api, string body = "") : base(w, owner, Loc.T("cmd.newIssue"), 600)
        {
            _api = api;
            Field(Loc.T("hub.title"), _title, 2);
            Field(Loc.T("hub.text"), _body);
            _body.Text = body;
            _go = Main(Loc.T("hub.create"), () => { var _ = Go(); });
            End();
            Loaded += (s, e) => _title.Focus();
        }

        public string TitleText { set => _title.Text = value; }

        public Task<bool> Go() => Work(_go, async () =>
        {
            string title = _title.Text.Trim(), body = _body.Text.Replace("\r\n", "\n").Trim();
            if (title.Length == 0) { Tell(Loc.T("hub.needTitle"), true); _title.Focus(); return false; }
            Tell(Loc.T("hub.creating"));
            Made = await Task.Run(() => _api.CreateIssue(title, body));
            Close();
            return true;
        });
    }

    /// <summary>A release: the tag, what is new, files. Until everything is there it stays a draft.</summary>
    sealed class NewReleaseWindow : HubDialog
    {
        readonly GitHubApi _api;
        readonly string _before;
        readonly TextBox _tag = new TextBox { Width = 180 }, _title = new TextBox(), _body = Long(200);
        readonly ComboBox _target = new ComboBox { Width = 260 };
        readonly CheckBox _early = new CheckBox { Content = Loc.T("hub.early"), Margin = new Thickness(0, 12, 0, 0) };
        readonly StackPanel _list = new StackPanel();
        readonly StackPanel _build = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        readonly Button _go, _asDraft;
        bool _filling, _titled;
        int _run;
        public readonly List<string> Files = new List<string>();
        public string Build = "";
        public Release? Made;

        public NewReleaseWindow(MainWindow w, Window owner, GitHubApi api, IEnumerable<Release> all, IEnumerable<string> branches, string main) : base(w, owner, Loc.T("cmd.newRelease"), 660)
        {
            _api = api;
            _before = all.Where(r => !r.Draft).OrderByDescending(r => r.When).FirstOrDefault()?.Tag ?? "";
            var two = new Grid();
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            two.ColumnDefinitions.Add(new ColumnDefinition());
            StackPanel col(string label, FrameworkElement e)
            {
                var l = Ui.Label(label, "muted", 12);
                l.Margin = new Thickness(0, 2, 0, 4);
                e.HorizontalAlignment = HorizontalAlignment.Left;
                var s = new StackPanel();
                s.Children.Add(l);
                s.Children.Add(e);
                return s;
            }
            two.Children.Add(col(Loc.T("hub.tag") + (_before.Length > 0 ? "   (" + Loc.T("hub.lastTag", _before) + ")" : ""), _tag).At(0, 0));
            two.Children.Add(col(Loc.T("hub.target"), _target).At(0, 1));
            Body.Children.Add(two);
            foreach (var b in new[] { main }.Concat(branches).Where(b => b.Length > 0).Distinct().Take(100)) _target.Items.Add(b);
            _target.SelectedIndex = 0;
            Body.Children.Add(_build);
            Field(Loc.T("hub.title"), _title);
            Field(Loc.T("hub.news"), _body);
            var fill = Ui.TextButton(Loc.T("hub.fill"), () => { var _ = Fill(); });
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Margin = new Thickness(0, 8, 0, 0);
            fill.ToolTip = Loc.T("hub.fillTip");
            Body.Children.Add(fill);
            var add = Ui.TextButton(Loc.T("hub.addFiles"), () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = Loc.T("files.all") + "|*.*" };
                if (!Busy && d.ShowDialog(this) == true) { Files.AddRange(d.FileNames.Except(Files, StringComparer.OrdinalIgnoreCase)); ShowFiles(); }
            });
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0);
            Field(Loc.T("hub.releaseFiles"), add, 12);
            _list.Margin = new Thickness(0, 6, 0, 0);
            Body.Children.Add(_list);
            Body.Children.Add(_early);
            _go = Main(Loc.T("hub.release"), () => { var _ = Go(false); });
            _asDraft = Ui.TextButton(Loc.T("hub.saveDraft"), () => { var _ = Go(true); });
            Buttons.Children.Add(_asDraft);
            End();
            _title.TextChanged += (s, e) => { if (!_filling) _titled = _title.Text.Length > 0; };
            _tag.TextChanged += (s, e) => { if (!_titled) { _filling = true; _title.Text = _tag.Text; _filling = false; } };
            _target.SelectionChanged += (s, e) => { var _ = LookAtBuild(); };
            _tag.Text = GitHubApi.NextTag(_before);
            Loaded += (s, e) => { _tag.Focus(); _tag.SelectAll(); var _ = LookAtBuild(); };
        }

        public string Tag_ { get => _tag.Text; set => _tag.Text = value; }
        public string News { get => _body.Text; set => _body.Text = value; }

        void ShowFiles()
        {
            _list.Children.Clear();
            foreach (var f in Files)
            {
                var row = new DockPanel();
                row.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("hub.removeFile"), () => { if (!Busy) { Files.Remove(f); ShowFiles(); } }, 11, 26, 24).DockTo(Dock.Right));
                var l = Ui.Label(Path.GetFileName(f), "text", 12.5);
                l.ToolTip = f;
                row.Children.Add(l);
                _list.Children.Add(row);
            }
        }

        /// <summary>A release of something that does not build is seldom meant.</summary>
        public async Task LookAtBuild()
        {
            int run = ++_run;
            var b = _target.SelectedItem as string ?? "";
            _build.Children.Clear();
            Build = "";
            try
            {
                var state = await Task.Run(() => GitHubApi.Together(_api.Checks(_api.HeadOf("heads/" + b))));
                if (run != _run) return;
                Build = state;
                var i = GitHubWindow.Mark(state);
                i.Margin = new Thickness(0, 0, 8, 0);
                _build.Children.Add(i);
                _build.Children.Add(Ui.Label(state.Length == 0 ? Loc.T("gh.noChecks") : b + ": " + Loc.T("hub.build." + state), state == "bad" ? "error" : "muted", 12.5));
            }
            catch (IOException) { }
        }

        public async Task Fill()
        {
            if (Busy) return;
            string tag = _tag.Text.Trim(), to = _target.SelectedItem as string ?? "";
            try
            {
                var t = await Task.Run(() => _api.NotesFor(tag, to, _before));
                _body.Text = (_body.Text.Trim().Length > 0 ? _body.Text.TrimEnd() + "\r\n\r\n" : "") + t.Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            catch (IOException ex) { Tell(ex.Message, true); }
        }

        public Task<bool> Go(bool draft) => Work(draft ? _asDraft : _go, async () =>
        {
            string tag = _tag.Text.Trim(), to = _target.SelectedItem as string ?? "", title = _title.Text.Trim(), body = _body.Text.Replace("\r\n", "\n").Trim();
            bool early = _early.IsChecked == true;
            if (!GitHubApi.GoodRef(tag)) { Tell(Loc.T("hub.badTag"), true); _tag.Focus(); return false; }
            var gone = Files.FirstOrDefault(f => !File.Exists(f));
            if (gone != null) { Tell(Loc.T("open.gone", gone), true); return false; }
            Tell(Loc.T("gh.loading"));
            bool taken = await Task.Run(() => _api.HasTag(tag));
            if (!draft)
            {
                var ask = Loc.T("hub.askRelease", tag, to) + (taken ? "\n\n" + Loc.T("hub.tagTaken", tag) : "") + (Build == "bad" || Build == "run" ? "\n\n" + to + ": " + Loc.T("hub.build." + Build) : "") + (body.Length == 0 ? "\n\n" + Loc.T("hub.noNews") : "");
                if (Msg.Ask(this, ask, Loc.T("hub.release"), Loc.T("cancel")) != 0) { Tell(""); return false; }
            }
            Tell(Loc.T("hub.creating"));
            // with files it begins as a draft: nobody sees it half ready
            if (Made == null) Made = await Task.Run(() => _api.CreateRelease(tag, to, title, body, draft || Files.Count > 0, early));
            _tag.IsEnabled = _target.IsEnabled = _title.IsEnabled = _body.IsEnabled = _early.IsEnabled = false;       // it exists now: only its files can still be missing
            foreach (var f in Files.ToList())
            {
                if (Made.Files.Any(x => x.Name == Path.GetFileName(f))) continue;
                var r = Made;
                try { await Task.Run(() => _api.Upload(r, f, p => Dispatcher.BeginInvoke(new Action(() => Tell(Loc.T("hub.uploading", Path.GetFileName(f), (int)(p * 100))))), Stop.Token)); }
                catch (IOException ex) { Tell(Loc.T("hub.stillDraft", ex.Message), true); return false; }
                Made.Files.Add(new HubFile { Name = Path.GetFileName(f) });
            }
            if (!draft && Made.Draft) { var id = Made.Id; Made = await Task.Run(() => _api.PublishDraft(id)); }
            Close();
            return true;
        });
    }
}
