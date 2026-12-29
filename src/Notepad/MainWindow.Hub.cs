using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The account on GitHub, and what is begun from here: a clone, a new project, a request, an issue, a release.
    sealed partial class MainWindow
    {
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        const string Host = "protocol=https\nhost=github.com\n\n";
        HubUser? _hubUser;
        string _hubKey = "";

        /// <summary>The key that is there already, without asking anybody: the own one from the settings, otherwise git's.</summary>
        async Task<string> HubKey()
        {
            var key = ServerLink.Open(S.GitHubKey);
            return key.Length > 0 || Git.Exe.Length == 0 ? key : await GitKey();
        }

        /// <summary>Who is signed in; user = null: nobody, or GitHub does not take the key any more.</summary>
        internal async Task<(GitHubApi api, HubUser? user)> Account(bool again)
        {
            var key = await HubKey();
            var api = new GitHubApi { Token = key };
            if (key.Length == 0) { _hubUser = null; return (api, null); }
            if (again || _hubUser == null || _hubKey != key)
            {
                _hubUser = null;
                try { _hubUser = await Task.Run(api.Me); }
                catch (IOException ex) when (GitHubApi.Refused(ex)) { return (api, null); }
                _hubKey = key;
            }
            return (api, _hubUser);
        }

        internal async Task<bool> SignIn(Window owner)
        {
            try { if ((await Account(true)).user != null) return true; }
            catch (IOException ex) { Msg.Ask(owner, ex.Message, "OK"); return false; }
            var w = new SignWindow(this, owner);
            w.ShowDialog();
            if (w.User == null) return false;
            Say(Loc.T("hub.signed", w.User.Login));
            return true;
        }

        /// <summary>Git's own sign-in window opens the browser, Windows keeps the key. "" = done, otherwise what went wrong.</summary>
        internal async Task<string> SignByGit(CancellationToken ct)
        {
            // a key that GitHub refuses would only come back again
            var old = await Git.Quiet(Home, Host, "credential", "fill");
            if (old.Code == 0 && GitHubApi.TokenOf(old.Out) is var was && was.Length > 0)
            {
                try { await Task.Run(new GitHubApi { Token = was }.Me); S.GitHubKey = ""; return ""; }
                catch (IOException ex) when (GitHubApi.Refused(ex)) { await Git.Run(Home, old.Out + "\n", "credential", "reject"); }
                catch (IOException ex) { return ex.Message; }
            }
            var a = await Git.Live(Home, Host, null, ct, "credential", "fill");
            if (ct.IsCancellationRequested) return Loc.T("cancel");
            if (a.Code != 0 || GitHubApi.TokenOf(a.Out).Length == 0) return a.Err.Contains("terminal prompts disabled") || a.Err.Contains("credential-manager") ? Loc.T("hub.noManager") : Loc.T("hub.notSigned");
            await Git.Run(Home, a.Out + "\n", "credential", "approve");
            S.GitHubKey = "";
            return "";
        }

        internal async Task<bool> SignOut(Window owner)
        {
            if (Msg.Ask(owner, Loc.T("hub.outAsk"), Loc.T("hub.out"), Loc.T("cancel")) != 0) return false;
            S.GitHubKey = "";
            if (Git.Exe.Length > 0)
            {
                var a = await Git.Quiet(Home, Host, "credential", "fill");
                if (a.Code == 0) await Git.Run(Home, a.Out + "\n", "credential", "reject");
            }
            _hubUser = null; _hubKey = "";
            Say(Loc.T("hub.isOut"));
            return true;
        }

        async void SignHere()
        {
            try
            {
                var (_, user) = await Account(true);
                if (user == null) { await SignIn(this); return; }
                Info(Loc.T("hub.youAre", user.Login), (Loc.T("hub.out"), () => { var _ = SignOut(this); }));
            }
            catch (IOException ex) { Info(ex.Message); }
        }

        /// <summary>The menu of the account, for the button of the GitHub window.</summary>
        internal async Task AccountMenu(Window owner, UIElement at, Action<string> changed)
        {
            HubUser? user = null;
            try { user = (await Account(false)).user; } catch (IOException) { }
            var l = new List<object>();
            if (user != null) l.Add(Item(Loc.T("hub.youAre", user.Login), Fa.User, () => Shell("https://github.com/" + Uri.EscapeDataString(user.Login))));
            else l.Add(Item(Loc.T("hub.sign") + "…", Fa.User, async () => { if (await SignIn(owner)) changed(await HubKey()); }));
            l.Add(Item(Loc.T("gh.key") + "…", Fa.Key, async () => { if (AskGitHubKey(owner) != null) { _hubUser = null; changed(await HubKey()); } }));
            if (user != null) { l.Add(new Separator()); l.Add(Item(Loc.T("hub.out"), Fa.Xmark, async () => { if (await SignOut(owner)) changed(""); })); }
            var m = MenuOf(l);
            m.PlacementTarget = at;
            m.Placement = PlacementMode.Bottom;
            m.IsOpen = true;
        }

        // ------------------------------------------------------------------ begun from the menu, the welcome page, the Git panel

        void CloneDialog() => new CloneWindow(this, this).ShowDialog();

        /// <summary>The folder that is open, or the project around it; "" = there is none.</summary>
        string PublishDir() => S.Folder.Length == 0 ? FindRepo() : RepoOf(S.Folder) is var r && r.Length > 0 ? r : S.Folder;

        async void PublishDialog()
        {
            if (Git.Exe.Length == 0) { NoGit(); return; }
            if (PublishDir().Length == 0) PickFolder();
            var dir = PublishDir();
            if (dir.Length == 0 || !Directory.Exists(dir)) return;
            if (Path.GetPathRoot(dir) == dir || string.Equals(dir.TrimEnd('\\'), Home, StringComparison.OrdinalIgnoreCase)) { Info(Loc.T("hub.tooWide", dir)); return; }
            await LoadGit();
            // the panel may show the repository of the open file: that one says nothing about this folder
            if (Same(_repo, dir) && await GitHub() is GitHubApi api) { Info(Loc.T("hub.already", api.Owner + "/" + api.Name), (Loc.T("gh.open"), () => Shell("https://github.com/" + api.Owner + "/" + api.Name))); return; }
            if (_docs.Any(d => d.IsDirty && d.Path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                if (Msg.Ask(this, Loc.T("git.saveFirst"), Loc.T("cmd.saveAll"), Loc.T("cancel")) != 0) return;
                SaveAll();
            }
            new PublishWindow(this, this, dir).ShowDialog();
        }

        void NoGit() => Info(Loc.T("git.noGit"), (Loc.T("hub.getGit"), () => Shell("https://git-scm.com/download/win")));

        /// <summary>The project of this folder, signed in; null = it was said why not.</summary>
        async Task<GitHubApi?> HubHere(Window owner)
        {
            await LoadGit();
            if (Git.Exe.Length == 0) { NoGit(); return null; }
            var api = _repo.Length == 0 ? null : await GitHub();
            if (api == null)
            {
                Info(Loc.T(_repo.Length == 0 ? "git.noRepo" : "gh.notHere"), (Loc.T("cmd.publish"), PublishDialog), (Loc.T("cmd.clone"), CloneDialog));
                return null;
            }
            if (api.Token.Length == 0 && !await SignIn(owner)) return null;
            api.Token = await HubKey();
            return api;
        }

        internal async Task<PullRequest?> NewPull(Window owner)
        {
            var api = await HubHere(owner);
            if (api == null || !SavedForGit()) return null;
            var w = new NewPullWindow(this, owner, api, _repo, _hubRemote);
            w.ShowDialog();
            await LoadGit();
            if (w.Made != null) Say(Loc.T("hub.pullMade", w.Made.Number));
            return w.Made;
        }

        internal async Task<Issue?> NewIssue(Window owner)
        {
            var api = await HubHere(owner);
            if (api == null) return null;
            // code that is selected goes along
            var code = Cur != null && Cur.Page.Length == 0 && Sci.HasSelection && Sci.SelEnd - Sci.SelStart < 5000 ? "\r\n\r\n```" + Cur.Lang.Id + "\r\n" + Sci.Selected.TrimEnd() + "\r\n```" : "";
            var w = new NewIssueWindow(this, owner, api, code);
            w.ShowDialog();
            return w.Made;
        }

        internal async Task<Release?> NewRelease(Window owner)
        {
            var api = await HubHere(owner);
            if (api == null) return null;
            List<Release> all;
            string main;
            try { (all, main) = await Task.Run(() => (api.Releases(), api.About().Main)); }
            catch (IOException ex) { if (owner == this) Info(ex.Message); else Msg.Ask(owner, ex.Message, "OK"); return null; }
            var b = (await Git.Run(_repo, "", "for-each-ref", "--sort=-committerdate", "--format=%(refname:lstrip=3)", "refs/remotes/" + _hubRemote)).Out.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x != "HEAD");
            var w = new NewReleaseWindow(this, owner, api, all, b, main);
            w.ShowDialog();
            if (w.Made != null && !w.Made.Draft) { Say(Loc.T("hub.released", w.Made.Tag)); var _ = Git.Run(_repo, "", "fetch", "--tags", _hubRemote); }
            return w.Made;
        }

        async void Begin(string what)
        {
            object? made = what == "pulls" ? await NewPull(this) : what == "issues" ? await NewIssue(this) : (object?)await NewRelease(this);
            if (made == null) return;
            await OpenGitHub(what);
            if (_gitHub != null) await _gitHub.Go(what, made);
        }

        /// <summary>Commits of the main branch that nobody has yet go along into the new one.</summary>
        internal async Task<bool> BranchFor(Window owner)
        {
            var n = AutoName != null ? AutoName("branch") : InputWindow.Ask(owner, Loc.T("git.newBranch"), "");
            if (n == null) return false;
            if (!GitHubApi.GoodRef(n)) { Msg.Ask(owner, Loc.T("hub.badBranch"), "OK"); return false; }
            var a = await Git.Run(_repo, "", "switch", "-c", n);
            if (a.Code != 0) Msg.Ask(owner, Loc.T("git.failed", a.Text), "OK");
            await LoadGit();
            return a.Code == 0;
        }

        internal void OpenAtLine(string path, int line)
        {
            if (Open(path) == null) return;
            if (line > 0) Sci.GoToLine(line - 1);
        }

        /// <summary>The Git panel of a folder that is not under git: what can be done about it.</summary>
        StackPanel GitStart()
        {
            var p = new StackPanel { Margin = new Thickness(14, 6, 12, 6), Visibility = Visibility.Collapsed };
            foreach (var (key, act) in new (string, Action)[] { ("cmd.publish", PublishDialog), ("cmd.clone", CloneDialog) })
            {
                var b = Ui.TextButton(Loc.T(key), act, p.Children.Count == 0);
                b.Margin = new Thickness(0, 0, 0, 8);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                p.Children.Add(b);
            }
            return p;
        }
    }
}
