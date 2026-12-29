using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Git beyond commit and push: the history of all, changes put aside, a commit taken back, branches put together.
    sealed partial class MainWindow
    {
        GitLogWindow? _gitLog;
        internal string BranchNow => _git.Branch;
        internal bool IsRemote(string name) => _remotes.Any(r => name.StartsWith(r + "/", StringComparison.Ordinal));
        List<string> _remotes = new List<string>();
        /// <summary>"MERGE_HEAD", "REVERT_HEAD", "CHERRY_PICK_HEAD" while one is not finished, "" otherwise.</summary>
        string _gitBusy = "";

        async void ShowGitLog()
        {
            await LoadGit();
            if (_repo.Length == 0 || Git.Exe.Length == 0) { Info(Loc.T(Git.Exe.Length == 0 ? "git.noGit" : "git.noRepo")); return; }
            if (_gitLog != null) { _gitLog.Activate(); return; }
            _gitLog = new GitLogWindow(this, _repo);
            _gitLog.Closed += (s, e) => _gitLog = null;
            _gitLog.Show();
        }

        internal void ShowCompare(CompareSide a, CompareSide b) => Compare(a, b);

        string BusyNow() { foreach (var x in new[] { "MERGE_HEAD", "REVERT_HEAD", "CHERRY_PICK_HEAD" }) if (File.Exists(Path.Combine(_repo, ".git", x))) return x; return ""; }

        async Task LoadRemotes() => _remotes = (await Git.Run(_repo, "", "remote")).Out.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).ToList();

        /// <summary>Texts that are not saved would be lost or left out. False = the user changed his mind.</summary>
        bool SavedForGit()
        {
            if (!_docs.Any(d => d.IsDirty && d.Path.StartsWith(_repo, StringComparison.OrdinalIgnoreCase))) return true;
            if (Msg.Ask(this, Loc.T("git.saveFirst"), Loc.T("cmd.saveAll"), Loc.T("cancel")) != 0) return false;
            SaveAll();
            return !_docs.Any(d => d.IsDirty && d.Path.StartsWith(_repo, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Runs git, says what came out, reads the files and the panel again.</summary>
        internal async Task<bool> GitDo(string done, params string[] args)
        {
            if (_repo.Length == 0 || !SavedForGit()) return false;
            Say(Loc.T("git.working"));
            var a = await Git.Run(_repo, "", args);
            _stMsg.Text = "";
            ReadChanged();
            LoadTree();
            await LoadGit();
            int conflicts = _git.Files.Count(f => f.State == 'U');
            if (a.Code != 0 && conflicts > 0) { S.SidePanel = true; S.SideView = "git"; ShowSide(); Info(Loc.Plural("git.conflicts", conflicts)); return true; }
            if (a.Code != 0) { Info(Loc.T("git.failed", a.Text)); return false; }
            Say(Loc.T(done) + (a.Out.Contains("Already up to date") ? " " + Loc.T("git.upToDate") : ""));
            return true;
        }

        // ------------------------------------------------------------------ commits

        /// <summary>The last commit is taken back, its changes stay in the files.</summary>
        internal async Task<bool> UndoCommit()
        {
            if (_repo.Length == 0) return false;
            if (BusyNow().Length > 0) { Info(Loc.T("git.finishFirst")); return false; }
            var p = await Git.Run(_repo, "", "rev-list", "--parents", "-n", "1", "HEAD");
            if (p.Code != 0) { Info(Loc.T("git.failed", p.Text)); return false; }
            var ids = p.Out.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            if (ids.Length > 2) { Info(Loc.T("git.undoMerge")); return false; }
            var msg = (await Git.Run(_repo, "", "log", "-1", "--format=%B")).Out.Trim();
            // others may have it already: then only a new commit takes it back
            bool pushed = (await Git.Run(_repo, "", "branch", "-r", "--contains", ids[0])).Out.Trim().Length > 0;
            if (pushed)
            {
                int q = Msg.Ask(this, Loc.T("git.undoPushed", msg.Split('\n')[0]), Loc.T("log.revert"), Loc.T("git.undoAnyway"), Loc.T("cancel"));
                if (q == 0) return await GitDo("git.reverted", "revert", "--no-edit", ids[0]);
                if (q != 1) return false;
            }
            var a = ids.Length == 1 ? await Git.Run(_repo, "", "update-ref", "-d", "HEAD") : await Git.Run(_repo, "", "reset", "--soft", "HEAD~1");
            if (a.Code != 0) { Info(Loc.T("git.failed", a.Text)); return false; }
            if (_gitMessage.Text.Trim().Length == 0) _gitMessage.Text = msg;
            Say(Loc.T("git.undone", msg.Split('\n')[0]));
            await LoadGit();
            return true;
        }

        internal async Task<bool> Revert(LogCommit c)
        {
            if (Msg.Ask(this, Loc.T("git.revertAsk", c.Subject), Loc.T("git.revertGo"), Loc.T("cancel")) != 0) return false;
            return c.Parents.Length > 1 ? await GitDo("git.reverted", "revert", "--no-edit", "-m", "1", c.Id) : await GitDo("git.reverted", "revert", "--no-edit", c.Id);
        }

        internal async Task<bool> Pick(LogCommit c) => c.Parents.Length > 1 ? await GitDo("git.picked", "cherry-pick", "-m", "1", c.Id) : await GitDo("git.picked", "cherry-pick", c.Id);

        // ------------------------------------------------------------------ branches

        async Task<List<string>> OtherBranches()
        {
            var a = await Git.Run(_repo, "", "for-each-ref", "--sort=-committerdate", "--format=%(refname:short)%09%(symref)", "refs/heads", "refs/remotes");
            return a.Out.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimEnd('\r').Split('\t')).Where(x => x.Length < 2 || x[1].Length == 0).Select(x => x[0]).Where(x => x != _git.Branch && x != _git.Upstream).Take(40).ToList();
        }

        internal Task<bool> Merge(string branch) => GitDo("git.merged", "merge", "--no-edit", branch);

        async void Abort()
        {
            var what = BusyNow();
            if (what.Length == 0 || Msg.Ask(this, Loc.T("git.abortAsk"), Loc.T("git.abort"), Loc.T("cancel")) != 0) return;
            await GitDo("git.aborted", what == "MERGE_HEAD" ? "merge" : what == "REVERT_HEAD" ? "revert" : "cherry-pick", "--abort");
        }

        // ------------------------------------------------------------------ put aside

        internal async Task<bool> Stash(string text)
        {
            if (!SavedForGit()) return false;
            await LoadGit();
            if (_git.Files.Count == 0) { Info(Loc.T("git.clean")); return false; }
            return text.Length > 0 ? await GitDo("git.stashed", "stash", "push", "--include-untracked", "-m", text) : await GitDo("git.stashed", "stash", "push", "--include-untracked");
        }

        internal async Task<List<GitStash>> Stashes() => GitStash.Parse((await Git.Run(_repo, "", "stash", "list", "--format=" + GitStash.Format)).Out);

        async void GitMore(UIElement at)
        {
            if (_repo.Length == 0 || Git.Exe.Length == 0) { Info(Loc.T(Git.Exe.Length == 0 ? "git.noGit" : "git.noRepo")); return; }
            OpenMenu(MenuOf(await GitItems()), at, PlacementMode.Bottom);
        }

        internal async Task<List<object>> GitItems()
        {
            var others = await OtherBranches();
            var aside = await Stashes();
            bool busy = BusyNow().Length > 0;
            var l = new List<object> { Cmd("gitLog"), HubMenu(), new Separator() };
            l.Add(Item(Loc.T("git.stash"), Fa.Download, () => { var n = InputWindow.Ask(this, Loc.T("git.stashName"), DateTime.Now.ToString("g", Loc.Culture)); if (n != null) { var _ = Stash(n); } }, null, !busy && _git.Files.Count > 0));
            var back = SubOf(Loc.T("git.stashes", aside.Count), () => aside.Select(x => (object)SubOf(x.Text + "   " + x.Time.ToLocalTime().ToString("g", Loc.Culture), () => new object[]
            {
                Item(Loc.T("git.stashPop"), Fa.Upload, () => { var _ = GitDo("git.stashBack", "stash", "pop", x.Name); }),
                Item(Loc.T("git.stashApply"), Fa.Copy, () => { var _ = GitDo("git.stashBack", "stash", "apply", x.Name); }),
                new Separator(),
                Item(Loc.T("git.stashDrop"), Fa.TrashCan, () => { if (Msg.Ask(this, Loc.T("git.stashDropAsk", x.Text), Loc.T("git.stashDrop"), Loc.T("cancel")) == 0) { var _ = GitDo("git.stashDropped", "stash", "drop", x.Name); } }),
            })), Fa.Upload);
            back.IsEnabled = aside.Count > 0;
            l.Add(back);
            l.Add(new Separator());
            var merge = SubOf(Loc.T("git.merge", _git.Branch), () => others.Select(b => (object)Item(b, "", () => { var _ = Merge(b); })), Fa.CodeBranch);
            merge.IsEnabled = !busy && others.Count > 0;
            l.Add(merge);
            l.Add(Item(Loc.T("log.undo"), Fa.RotateLeft, () => { var _ = UndoCommit(); }, null, !busy));
            if (busy) l.Add(Item(Loc.T("git.abort"), Fa.Xmark, Abort));
            return l;
        }

        /// <summary>While a merge is not finished: what is to be done, and the way back.</summary>
        void ShowBusy()
        {
            _gitBusy = _repo.Length > 0 ? BusyNow() : "";
            _gitState.Children.Clear();
            _gitState.Visibility = _gitBusy.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_gitBusy.Length == 0) return;
            int n = _git.Files.Count(f => f.State == 'U');
            var t = Ui.Label(n > 0 ? Loc.Plural("git.conflicts", n) : Loc.T("git.finish"), n > 0 ? "error" : "text", 12.5);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            _gitState.Children.Add(t);
            var b = Ui.TextButton(Loc.T("git.abort"), Abort);
            b.Margin = new Thickness(0, 6, 0, 0);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            _gitState.Children.Add(b);
            try
            {
                var f = Path.Combine(_repo, ".git", "MERGE_MSG");
                if (_gitMessage.Text.Trim().Length == 0 && File.Exists(f)) _gitMessage.Text = Regex.Replace(File.ReadAllText(f, Encoding.UTF8), @"^#.*$", "", RegexOptions.Multiline).Trim();
            }
            catch (IOException) { }
        }

        /// <summary>Files whose conflict marks are still there: they must not go into a commit.</summary>
        List<string> Unsolved() => _git.Files.Where(f => f.State == 'U' && File.Exists(Full(f.Path))).Where(f => { try { return Conflict.Find(TextFile.Load(Full(f.Path)).Text).Count > 0; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return true; } }).Select(f => f.Path).ToList();
    }
}
