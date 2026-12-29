using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The project on GitHub. Here the pull requests: what each one changes, whether its build is green, and the button that merges it. Issues and releases are in GitHubPages.cs.</summary>
    sealed partial class GitHubWindow : ToolWindow
    {
        readonly MainWindow _w;
        readonly GitHubApi _api;
        public readonly ListBox List = new ListBox { BorderThickness = new Thickness(0) }, FileList = new ListBox { BorderThickness = new Thickness(0) };
        readonly StackPanel _head = new StackPanel { Margin = new Thickness(18, 12, 18, 8) }, _checks = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        readonly TextBlock _state = Ui.Label("", "muted", 12.5);
        readonly DispatcherTimer _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        Button? _merge;
        TextBlock? _mergeNote;
        bool _closed;
        int _run;
        public List<PullRequest> All = new List<PullRequest>();
        public PullRequest? Now;
        public List<PullFile> Files = new List<PullFile>();
        public List<PullCheck> Checks = new List<PullCheck>();

        public GitHubWindow(MainWindow w, GitHubApi api, string page = "pulls") : base(w, "GitHub  ·  " + api.Owner + "/" + api.Name, 1180, 740)
        {
            _w = w;
            _api = api;
            _page = page;
            _tabs.Margin = new Thickness(0, 0, 12, 0);
            _tabs.VerticalAlignment = VerticalAlignment.Center;
            Tools.Children.Add(_tabs.InChrome());
            _new = Ui.TextButton("", () => { var _ = New(); }, true);
            _new.Height = 28;
            _new.Margin = new Thickness(0, 0, 10, 0);
            Tools.Children.Add(_new.InChrome());
            _kind = Ui.Toggle(Loc.T("gh.closed"), Loc.T("gh.closedTip"), false, on => { _closed = on; var _ = Load(); }, 100, 28);
            Tools.Children.Add(_kind.InChrome());
            Tools.Children.Add(Ui.IconButton(Fa.Rotate, Loc.T("tree.refresh") + " (F5)", () => { var _ = Load(); }, 12).InChrome());
            Tools.Children.Add(Ui.IconButton(Fa.Globe, Loc.T("gh.site"), () => _w.Shell("https://github.com/" + api.Owner + "/" + api.Name + "/" + _page), 12).InChrome());
            Button me = null!;
            me = Ui.IconButton(Fa.User, Loc.T("hub.account"), () => { var _ = _w.AccountMenu(this, me, k => { _api.Token = k; var __ = Load(); }); }, 12);
            Tools.Children.Add(me.InChrome());
            _state.Margin = new Thickness(18, 5, 16, 6);
            _state.TextWrapping = TextWrapping.Wrap;
            Root.Children.Add(new Border { Child = _state }.Bg("chrome").DockTo(Dock.Bottom));
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star), MinWidth = 320 });
            List.SelectionChanged += (s, e) => { Chosen((List.SelectedItem as ListBoxItem)?.Tag); };
            g.Children.Add(List.At(0, 0));
            g.Children.Add(new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, Focusable = false }.Bg("border").At(0, 1));
            var right = new DockPanel().Bg("panel");
            _headScroll = new ScrollViewer { Content = _head, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            right.Children.Add(_headScroll.DockTo(Dock.Top));
            _what.HorizontalAlignment = HorizontalAlignment.Left;
            _what.Margin = new Thickness(18, 2, 18, 8);
            right.Children.Add(_what.DockTo(Dock.Top));
            _talk = new HubTalk(w, api) { Changed = () => { var _ = Load(); }, Counted = n => { _said = n; What(); } };
            FileList.PreviewMouseLeftButtonUp += (s, e) => { if (MainWindow.Up<ListBoxItem>(e.OriginalSource as DependencyObject)?.Tag is PullFile f) { var _ = Show(f); } };
            var rest = new Grid();
            rest.Children.Add(FileList);
            rest.Children.Add(_talk);
            right.Children.Add(rest);
            g.Children.Add(right.At(0, 2));
            Root.Children.Add(g);
            PreviewKeyDown += (s, e) => { if (e.Key == Key.F5) { e.Handled = true; var _ = Load(); } };
            _again.Tick += (s, e) => { _again.Stop(); if (Now != null) { var _ = Look(Now, _run); } else if (NowRelease != null) { var _ = LookAt(NowRelease, _run); } };
            Closed += (s, e) => { _again.Stop(); _run++; };
            Tabs();
            Loaded += (s, e) => { if (_run == 0) { var _ = Load(); } };
        }

        internal static string When(DateTime t)
        {
            var d = DateTime.UtcNow - t;
            return d.TotalMinutes < 60 ? Loc.Plural("gh.minutes", Math.Max(1, (int)d.TotalMinutes)) : d.TotalHours < 24 ? Loc.Plural("gh.hours", (int)d.TotalHours) : t.ToLocalTime().ToString("d", Loc.Culture);
        }

        internal static TextBlock Mark(string state)
        {
            var i = Ui.Icon(state == "ok" ? Fa.CircleCheck : state == "bad" ? Fa.CircleXmark : state == "run" ? Fa.Clock : Fa.Circle, state == "ok" ? "saved" : state == "bad" ? "error" : state == "run" ? "changed" : "muted", 13);
            i.ToolTip = state.Length > 0 ? Loc.T("gh.check." + state) : null;
            return i;
        }

        public Task Load() => _page == "issues" ? LoadIssues() : _page == "releases" ? LoadReleases() : LoadPulls();

        async Task LoadPulls()
        {
            int run = ++_run;
            _again.Stop();
            _state.Text = Loc.T("gh.loading");
            var was = Now?.Number;
            try
            {
                var l = await Task.Run(() => _api.Pulls(_closed));
                if (run != _run) return;
                All = l;
            }
            catch (IOException ex) { if (run == _run) { _state.Text = ex.Message; All = new List<PullRequest>(); List.Items.Clear(); Clear(); } return; }
            List.Items.Clear();
            foreach (var p in All) List.Items.Add(Row(p));
            _state.Text = All.Count == 0 ? Loc.T(_closed ? "gh.noneClosed" : "gh.none") : Loc.Plural("gh.count", All.Count) + (_api.Token.Length == 0 ? "   ·   " + Loc.T("gh.noKey") : "");
            if (All.Count == 0) { Clear(); return; }
            List.SelectedIndex = Math.Max(0, All.FindIndex(p => p.Number == was));
            // the marks of the others, one after another: the list is there at once
            foreach (var p in All.Where(p => p.State == "open").Take(15).ToList())
            {
                if (_page != "pulls") return;
                if (run != _run && Now != p) { if (!All.Contains(p)) return; }
                try { p.Checks = GitHubApi.Together(await Task.Run(() => _api.Checks(p.HeadSha))); } catch (IOException) { return; }
                Remark(p);
            }
        }

        void Remark(PullRequest p)
        {
            foreach (ListBoxItem i in List.Items) if (i.Tag == p && i.Content is DockPanel d) { d.Children.RemoveAt(0); var m = Mark(p.Checks); m.Margin = new Thickness(4, 0, 10, 0); DockPanel.SetDock(m, Dock.Left); d.Children.Insert(0, m); }
        }

        ListBoxItem Row(PullRequest p)
        {
            var d = new DockPanel();
            var m = Ui.Icon(p.Merged ? Fa.CodeMerge : p.State == "closed" ? Fa.Xmark : Fa.Circle, p.Merged ? "accent" : "muted", 13);
            m.Margin = new Thickness(4, 0, 10, 0);
            d.Children.Add(m.DockTo(Dock.Left));
            var s = new StackPanel();
            var t = Ui.Label(p.Title, "text", 13);
            s.Children.Add(t);
            var b = Ui.Label("#" + p.Number + "  ·  " + p.Author + "  ·  " + When(p.Updated) + (p.Draft ? "  ·  " + Loc.T("gh.draft") : ""), "muted", 11.5);
            b.Margin = new Thickness(0, 2, 0, 0);
            s.Children.Add(b);
            d.Children.Add(s);
            return new ListBoxItem { Content = d, Tag = p, Padding = new Thickness(8, 7, 8, 7), ToolTip = p.Title };
        }

        void Clear() { Now = null; NowIssue = null; NowRelease = null; _said = -1; What(); _head.Children.Clear(); FileList.Items.Clear(); Files = new List<PullFile>(); }

        async Task Pick(PullRequest p)
        {
            int run = ++_run;
            _again.Stop();
            Clear();
            Now = p;
            var t = Ui.Label(p.Title, "text", 16);
            t.FontWeight = FontWeights.SemiBold;
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            _head.Children.Add(t);
            var by = Ui.Label("#" + p.Number + "  ·  " + p.Author + "  ·  " + p.Head + "  →  " + p.Base, "muted", 12);
            by.Margin = new Thickness(0, 5, 0, 0);
            by.TextWrapping = TextWrapping.Wrap;
            _head.Children.Add(by);
            _checks.Children.Clear();
            _head.Children.Add(_checks);
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            _merge = null;
            if (p.State == "open")
            {
                _merge = Ui.TextButton(Loc.T("gh.merge"), () => { var _ = Merge("merge"); }, true);
                _merge.Margin = new Thickness(0, 0, 4, 6);
                _merge.IsEnabled = false;
                row.Children.Add(_merge);
                Button how = null!;
                how = Ui.IconButton(Fa.ChevronDown, Loc.T("gh.how"), () =>
                {
                    var m = new ContextMenu { PlacementTarget = how, Placement = PlacementMode.Bottom };
                    foreach (var x in new[] { "merge", "squash", "rebase" }) m.Items.Add(MainWindow.Item(Loc.T("gh.how." + x), "", () => { var _ = Merge(x); }, null, _merge?.IsEnabled == true));
                    m.IsOpen = true;
                }, 11, 26, 30);
                how.Margin = new Thickness(0, 0, 10, 6);
                row.Children.Add(how);
                if (p.HeadRepo.Length == 0 || string.Equals(p.HeadRepo, _api.Owner + "/" + _api.Name, StringComparison.OrdinalIgnoreCase))
                {
                    var sw = Ui.TextButton(Loc.T("gh.switch"), () => { var _ = _w.TakeBranch(p.Head); });
                    sw.Margin = new Thickness(0, 0, 8, 6);
                    row.Children.Add(sw);
                }
            }
            var web = Ui.TextButton(Loc.T("gh.open"), () => _w.Shell(p.Url));
            web.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(web);
            _head.Children.Add(row);
            _mergeNote = Ui.Label("", "muted", 12);
            _mergeNote.TextWrapping = TextWrapping.Wrap;
            _mergeNote.TextTrimming = TextTrimming.None;
            _head.Children.Add(_mergeNote);
            if (p.Body.Trim().Length > 0)
            {
                var body = new TextBox { Style = null, Text = p.Body.Trim(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(-2, 10, 0, 4), MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                body.SetResourceReference(ForegroundProperty, "c.text");
                _head.Children.Add(body);
            }
            _said = -1;
            _talking = false;
            What();
            var talk = _talk.Load(p.Number, true, p.Merged ? "merged" : p.State);
            var look = Look(p, run);
            try
            {
                var files = await Task.Run(() => _api.Files(p.Number));
                if (run != _run) return;
                Files = files;
                foreach (var f in files) FileList.Items.Add(FileRow(f));
                What();
            }
            catch (IOException ex) { if (run == _run) _state.Text = ex.Message; }
            await look;
            await talk;
        }

        ListBoxItem FileRow(PullFile f)
        {
            var p = new DockPanel();
            var st = Ui.Label(f.State.ToString(), f.State == 'D' ? "error" : f.State == 'A' ? "saved" : "changed", 12);
            st.FontWeight = FontWeights.Bold;
            st.Width = 18;
            p.Children.Add(st.DockTo(Dock.Left));
            var minus = Ui.Label("−" + f.Removed, "error", 11.5);
            minus.Width = 44; minus.TextAlignment = TextAlignment.Right;
            var plus = Ui.Label("+" + f.Added, "saved", 11.5);
            plus.Width = 44; plus.TextAlignment = TextAlignment.Right;
            p.Children.Add(minus.DockTo(Dock.Right));
            p.Children.Add(plus.DockTo(Dock.Right));
            var n = Ui.Label(f.Path.Substring(f.Path.LastIndexOf('/') + 1));
            n.Margin = new Thickness(0, 0, 8, 0);
            p.Children.Add(n.DockTo(Dock.Left));
            p.Children.Add(Ui.Label(f.Path.Contains("/") ? f.Path.Substring(0, f.Path.LastIndexOf('/')) : "", "muted", 11.5));
            return new ListBoxItem { Content = p, Tag = f, Cursor = Cursors.Hand, ToolTip = f.From.Length > 0 ? f.From + " → " + f.Path : f.Path };
        }

        /// <summary>The build and whether it can be merged; asked again while GitHub is still at work.</summary>
        async Task Look(PullRequest p, int run)
        {
            try
            {
                var (now, checks) = await Task.Run(() => { var x = _api.Pull(p.Number); return (x, _api.Checks(x.HeadSha)); });
                if (run != _run) return;
                bool other = now.HeadSha != p.HeadSha;
                p.HeadSha = now.HeadSha; p.BaseSha = now.BaseSha; p.Mergeable = now.Mergeable; p.MergeState = now.MergeState; p.Merged = now.Merged; p.State = now.State; p.Draft = now.Draft;
                Checks = checks;
                p.Checks = GitHubApi.Together(checks);
                if (p.State == "open") Remark(p);
                _checks.Children.Clear();
                foreach (var c in checks.Take(12))
                {
                    var r = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent };
                    var m = Mark(c.State);
                    m.Width = 22;
                    r.Children.Add(m.DockTo(Dock.Left));
                    r.Children.Add(Ui.Label(c.Name + "   " + Loc.T("gh.check." + c.State), "text", 12.5));
                    if (c.Url.StartsWith("https://")) { r.Cursor = Cursors.Hand; r.ToolTip = Loc.T("gh.log"); r.MouseLeftButtonUp += (s, e) => _w.Shell(c.Url); }
                    _checks.Children.Add(r);
                }
                if (checks.Count == 0) _checks.Children.Add(Ui.Label(Loc.T("gh.noChecks"), "muted", 12.5));
                bool can = p.State == "open" && !p.Draft && p.Mergeable == true && _api.Token.Length > 0;
                if (_merge != null) _merge.IsEnabled = can;
                _mergeNote!.Text = p.Merged ? Loc.T("gh.merged") : p.State != "open" ? Loc.T("gh.isClosed") : p.Draft ? Loc.T("gh.isDraft") : p.Mergeable == false ? Loc.T("gh.conflict", p.Base) : p.Mergeable == null ? Loc.T("gh.asking") : _api.Token.Length == 0 ? Loc.T("gh.noKey") : p.Checks == "run" ? Loc.T("gh.wait") : p.Checks == "bad" ? Loc.T("gh.bad") : "";
                _mergeNote.Fg(p.Mergeable == false || p.Checks == "bad" ? "error" : "muted");
                if (p.State == "open" && (p.Mergeable == null || p.Checks == "run")) { _again.Interval = TimeSpan.FromSeconds(p.Mergeable == null ? 3 : 15); _again.Start(); }
                if (other) { var _ = Pick(p); }
            }
            catch (IOException ex) { if (run == _run) _state.Text = ex.Message; }
        }

        public async Task Show(PullFile f)
        {
            var p = Now;
            if (p == null) return;
            _state.Text = Loc.T("gh.loading");
            try
            {
                var lang = Languages.Detect(f.Path);
                var from = f.From.Length > 0 ? f.From : f.Path;
                // git has most of it here already; the rest comes from GitHub
                async Task<string> text(string path, string sha) => await _w.GitText(path, sha) ?? await Task.Run(() => _api.Text(path, sha));
                var old = f.State == 'A' ? "" : await text(from, await _w.GitBase(p.BaseSha, p.HeadSha) ?? p.BaseSha);
                var now = f.State == 'D' ? "" : await text(f.Path, p.HeadSha);
                _state.Text = "";
                if (old.IndexOf('\0') >= 0 || now.IndexOf('\0') >= 0) { _state.Text = Loc.T("dirs.binary", f.Path); return; }
                _w.ShowCompare(new CompareSide(p.Base + "  " + from, old, lang), new CompareSide(p.Head + "  " + f.Path, now, lang));
            }
            catch (IOException ex) { _state.Text = ex.Message; }
        }

        public async Task<bool> Merge(string how)
        {
            var p = Now;
            if (p == null || _merge?.IsEnabled != true) return false;
            var warn = p.Checks == "bad" ? Loc.T("gh.bad") + "\n\n" : p.Checks == "run" ? Loc.T("gh.wait") + "\n\n" : "";
            if (Msg.Ask(this, warn + Loc.T("gh.mergeAsk", p.Number, p.Title, p.Base) + "\n" + Loc.T("gh.how." + how), Loc.T("gh.merge"), Loc.T("cancel")) != 0) return false;
            _merge.IsEnabled = false;
            _state.Text = Loc.T("gh.merging");
            try { await Task.Run(() => _api.Merge(p.Number, p.HeadSha, how)); }
            catch (IOException ex) { _state.Text = ex.Message; await Look(p, _run); return false; }
            await Load();
            _state.Text = Loc.T("gh.mergedNow", p.Number, p.Base);
            _w.Merged(p.Base);
            return true;
        }
    }

    sealed partial class MainWindow
    {
        GitHubWindow? _gitHub;

        internal async void ShowGitHub() => await OpenGitHub("pulls");

        async Task OpenGitHub(string page)
        {
            await LoadGit();
            if (_gitHub != null) { _gitHub.Activate(); return; }
            if (Git.Exe.Length == 0) { NoGit(); return; }
            var api = _repo.Length == 0 ? null : await GitHub();
            if (api == null) { Info(Loc.T(_repo.Length == 0 ? "git.noRepo" : "gh.notHere"), (Loc.T("cmd.publish"), PublishDialog), (Loc.T("cmd.clone"), CloneDialog)); return; }
            if (_gitHub != null) return;
            _gitHub = new GitHubWindow(this, api, page);
            _gitHub.Closed += (s, e) => _gitHub = null;
            _gitHub.Show();
        }

        /// <summary>The remote that is on GitHub: "origin" mostly.</summary>
        string _hubRemote = "origin";

        /// <summary>The project on GitHub and the key for it: the own one from the settings, otherwise the one that git signs in with when it pushes.</summary>
        async Task<GitHubApi?> GitHub()
        {
            var names = _remotes.OrderBy(r => r != "origin").ToList();
            foreach (var r in names)
            {
                var url = (await Git.Run(_repo, "", "remote", "get-url", r)).Out.Trim();
                var x = GitHubApi.Repo(url);
                if (x == null) continue;
                _hubRemote = r;
                return new GitHubApi { Owner = x.Value.owner, Name = x.Value.name, Token = await HubKey() };
            }
            return null;
        }

        async Task<string> GitKey()
        {
            // never a window with a question: only what is known already
            var a = await Git.Quiet(_repo.Length > 0 ? _repo : Home, "protocol=https\nhost=github.com\n\n", "credential", "fill");
            return a.Code == 0 ? GitHubApi.TokenOf(a.Out) : "";
        }

        internal string? AskGitHubKey(Window owner)
        {
            var w = new KeyWindow(this, owner, S.GitHubKey.Length > 0);
            w.ShowDialog();
            if (w.Key == null) return null;
            S.GitHubKey = ServerLink.Hide(w.Key);
            return w.Key;
        }

        /// <summary>"src/a.php:12" of a comment, as it is in the folder now.</summary>
        internal void OpenInRepo(string place)
        {
            var m = System.Text.RegularExpressions.Regex.Match(place, @"^(.*?)(?::(\d+))?$");
            var path = Path.GetFullPath(Path.Combine(_repo, m.Groups[1].Value.Replace('/', '\\')));
            // the name comes from outside: nothing beyond the project is opened
            if (!path.StartsWith(_repo.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) { Say(Loc.T("open.gone", m.Groups[1].Value)); return; }
            OpenAtLine(path, m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0);
            Activate();
        }

        /// <summary>A file of a commit, if git has that commit here.</summary>
        internal async Task<string?> GitText(string path, string sha)
        {
            var a = await Git.Run(_repo, "", "show", sha + ":" + path);
            return a.Code == 0 ? TextFile.FromBytes(a.Raw).Text : null;
        }

        /// <summary>Where the two went apart: what others did in the main branch meanwhile is not a change of this one.</summary>
        internal async Task<string?> GitBase(string a, string b)
        {
            var r = await Git.Run(_repo, "", "merge-base", a, b);
            return r.Code == 0 ? r.Out.Trim() : null;
        }

        internal async Task TakeBranch(string name)
        {
            if (name.StartsWith("-") || !SavedForGit()) return;
            var f = await Git.Run(_repo, "", "fetch", "origin");
            if (f.Code != 0) { Info(Loc.T("git.failed", f.Text)); return; }
            if (await GitDo("git.switched", "switch", name)) { Activate(); Say(Loc.T("gh.onBranch", name)); }
        }

        /// <summary>Merged on GitHub: the branch here can get it at once.</summary>
        internal async void Merged(string branch)
        {
            await Git.Run(_repo, "", "fetch", "--prune");
            await LoadGit();
            if (_git.Branch == branch) Info(Loc.T("gh.pull", branch), (Loc.T("git.pull"), () => { var _ = GitNet("pull"); }));
        }
    }

    /// <summary>A key of GitHub is typed in; it is kept encrypted by Windows.</summary>
    sealed class KeyWindow : Dialog
    {
        /// <summary>null = closed without a change, "" = the key is forgotten.</summary>
        public string? Key;

        public KeyWindow(MainWindow _w, Window owner, bool has) : base(owner, Loc.T("gh.key"), 470)
        {
            var t = Ui.Label(Loc.T("gh.keyText"), "text", 13);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            t.Margin = new Thickness(0, 4, 0, 10);
            Body.Children.Add(t);
            var box = new PasswordBox { Height = 32 };
            Body.Children.Add(box);
            var make = Ui.TextButton(Loc.T("gh.keyMake"), () => _w.Shell("https://github.com/settings/personal-access-tokens/new"));
            make.HorizontalAlignment = HorizontalAlignment.Left;
            make.Margin = new Thickness(0, 10, 0, 0);
            Body.Children.Add(make);
            var ok = Ui.TextButton("OK", () => { if (box.Password.Trim().Length > 0) Key = box.Password.Trim(); Close(); }, true);
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            if (has) Buttons.Children.Add(Ui.TextButton(Loc.T("gh.keyForget"), () => { Key = ""; Close(); }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Loaded += (s, e) => box.Focus();
        }
    }
}
