using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The part of the self-test for 4.1: GitHub. The answers come from a small server here, the projects lie in folders beside.
    sealed partial class MainWindow
    {
        async Task Test41(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            if (Git.Exe.Length == 0) { SelfTest.Note("no git here: GitHub was not looked at"); return; }
            var keep = _docs.ToList();
            var was = S.Folder;
            var v = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "code41");
            if (Directory.Exists(v)) { foreach (var f in Directory.GetFiles(v, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(v, true); }
            Directory.CreateDirectory(v);
            string P(string n) => Path.Combine(v, n.Replace('/', '\\'));
            void put(string n, string t) { Directory.CreateDirectory(Path.GetDirectoryName(P(n))!); File.WriteAllBytes(P(n), new UTF8Encoding(false).GetBytes(t)); }
            async Task<string> git(string at, params string[] a) { var r = await Git.Run(P(at), "", a); if (r.Code != 0) SelfTest.Note(string.Join(" ", a) + ": " + r.Text); return r.Out.Trim(); }
            string js(string s) => Json.Write(new JObj { ["x"] = s }, false) is var j ? j.Substring(j.IndexOf(':') + 1).TrimEnd('}').Trim() : "";

            // two projects "on GitHub"
            Directory.CreateDirectory(P("hub/shop.git")); Directory.CreateDirectory(P("hub/catalog.git"));
            foreach (var x in new[] { "hub/shop.git", "hub/catalog.git" }) { await git(x, "init", "-q", "--bare"); await git(x, "symbolic-ref", "HEAD", "refs/heads/main"); }

            var seen = new List<string>();
            bool refused = false, tagged = false, made = false;
            var ago = DateTime.UtcNow.AddMinutes(-20).ToString("s") + "Z";
            var newer = DateTime.UtcNow.AddMinutes(-1).ToString("s") + "Z";
            string at = "";
            string release(string tag, bool draft, string files, string text = "") => "{\"id\":" + (tag == "1.4.0" ? 14 : 13) + ",\"tag_name\":\"" + tag + "\",\"name\":\"Магазин " + tag + "\",\"body\":" + js(text) + ",\"author\":{\"login\":\"ivan\"},\"draft\":" + (draft ? "true" : "false") + ",\"published_at\":\"" + (tag == "1.4.0" ? newer : "2026-11-02T10:00:00Z") + "\",\"html_url\":\"https://github.com/ivan/shop/releases\",\"upload_url\":\"" + at + "/up{?name,label}\",\"assets\":[" + files + "]}";
            string pull(int n, string title, string head) => "{\"number\":" + n + ",\"title\":" + js(title) + ",\"user\":{\"login\":\"ivan\"},\"head\":{\"ref\":\"" + head + "\",\"sha\":\"abc\",\"repo\":{\"full_name\":\"ivan/shop\"}},\"base\":{\"ref\":\"main\",\"sha\":\"def\"},\"body\":\"\",\"state\":\"open\",\"draft\":false,\"mergeable\":true,\"html_url\":\"https://github.com/ivan/shop/pull/" + n + "\",\"updated_at\":\"" + ago + "\"}";
            var server = TestServer((line, body) =>
            {
                lock (seen) seen.Add(line + " " + body);
                (int, string, string) yes(string t) => (200, "application/json", t);
                if (refused) return (401, "application/json", "{\"message\":\"Bad credentials\"}");
                if (line.StartsWith("GET /user ")) return yes("{\"login\":\"ivan\",\"id\":77,\"name\":\"Иван\"}");
                if (line.StartsWith("GET /user/repos")) return yes("[" + string.Join(",", new[] { ("shop", "Магазин на PHP", false), ("catalog", "Каталог товаров", true), ("notes", "Заметки", true), ("php-search", "Поиск по каталогу", false) }.Select(r => "{\"name\":\"" + r.Item1 + "\",\"full_name\":\"ivan/" + r.Item1 + "\",\"description\":\"" + r.Item2 + "\",\"private\":" + (r.Item3 ? "true" : "false") + ",\"clone_url\":" + js(P("hub/" + r.Item1 + ".git").Replace('\\', '/')) + ",\"pushed_at\":\"" + ago + "\"}")) + "]");
                if (line.StartsWith("POST /user/repos")) return yes("{\"name\":\"new-shop\",\"full_name\":\"ivan/new-shop\",\"html_url\":\"https://github.com/ivan/new-shop\",\"clone_url\":" + js(P("hub/catalog.git").Replace('\\', '/')) + "}");
                if (line.StartsWith("GET /repos/ivan/shop ")) return yes("{\"name\":\"shop\",\"default_branch\":\"main\"}");
                if (line.StartsWith("POST /repos/ivan/shop/pulls")) { made = true; return yes(pull(31, "Скидка", "sale")); }
                if (line.Contains("/pulls?state=open")) return yes("[" + (made ? pull(31, "Скидка для второй страницы", "sale") + "," : "") + pull(30, "Новый поиск", "search") + "]");
                if (line.Contains("/files?")) return yes("[{\"filename\":\"shop.php\",\"status\":\"modified\",\"additions\":4,\"deletions\":1}]");
                if (line.Contains("/reviews")) return yes("[{\"user\":{\"login\":\"maria\"},\"body\":\"Хорошо, можно сливать.\",\"state\":\"APPROVED\",\"submitted_at\":\"" + ago + "\"}]");
                if (line.Contains("/pulls/") && line.Contains("/comments")) return yes("[{\"user\":{\"login\":\"maria\"},\"body\":\"Здесь лучше округлить.\",\"path\":\"shop.php\",\"line\":3,\"created_at\":\"" + ago + "\"}]");
                if (line.StartsWith("GET") && line.Contains("/comments")) return yes("[{\"user\":{\"login\":\"petr\"},\"body\":\"У меня то же самое.\",\"created_at\":\"" + ago + "\"}]");
                if (line.Contains("/pulls/")) return yes(pull(line.Contains("/31") ? 31 : 30, "x", "sale"));
                if (line.StartsWith("GET") && line.Contains("/issues?")) return yes("[{\"number\":9,\"title\":\"Поиск не находит слово целиком\",\"user\":{\"login\":\"petr\"},\"body\":\"Пишу «чайник», а находит только «чайники».\",\"comments\":1,\"labels\":[{\"name\":\"bug\"}],\"state\":\"open\",\"updated_at\":\"" + ago + "\"},{\"number\":30,\"title\":\"x\",\"pull_request\":{}}]");
                if (line.StartsWith("POST") && line.Contains("/generate-notes")) return yes("{\"body\":\"* Новый поиск #30\"}");
                if (line.StartsWith("POST /repos/ivan/shop/releases")) { tagged = true; return yes(release("1.4.0", body.Contains("\"draft\":true") || body.Contains("\"draft\": true"), "")); }
                if (line.StartsWith("POST /up")) return yes("{}");
                if (line.StartsWith("PATCH") && line.Contains("/releases/")) return yes(release("1.4.0", false, ""));
                var setup = "{\"name\":\"Shop-Setup-1.4.0.exe\",\"size\":48300000,\"download_count\":0,\"browser_download_url\":\"https://github.com/x\"}";
                if (line.Contains("/releases/")) return yes(release("1.4.0", false, setup));
                if (line.Contains("/releases?")) return yes("[" + (tagged ? release("1.4.0", false, setup, "Новое:\n- поиск по каталогу\n- скидка со второй страницы") + "," : "") + release("1.3.9", false, setup.Replace("1.4.0", "1.3.9").Replace(":0,", ":214,"), "Исправления") + "]");
                if (line.Contains("/git/ref/tags/")) return (404, "application/json", "{\"message\":\"Not Found\"}");
                if (line.Contains("/check-runs")) return yes("{\"check_runs\":[{\"name\":\"windows\",\"status\":\"completed\",\"conclusion\":\"success\"}]}");
                if (line.Contains("/status")) return yes("{\"statuses\":[]}");
                if (line.Contains("/commits/")) return yes("{\"sha\":\"abc\"}");
                return yes("{\"number\":9}");
            });
            bool asked(string part) { lock (seen) return seen.Any(x => x.Contains(part)); }
            string last(string part) { lock (seen) return seen.LastOrDefault(x => x.Contains(part)) ?? ""; }
            var (oldServer, oldKey, oldDir) = (GitHubApi.Server, S.GitHubKey, S.CloneDir);
            at = GitHubApi.Server = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port;
            S.GitHubKey = ServerLink.Hide("test");
            _hubUser = null;
            SetTheme("dark");
            Topmost = true;
            Activate();
            int answer = 0;
            string question = "";
            var auto = Msg.Auto;
            Msg.Auto = q => { question = q; return answer; };
            try
            {
                var (_, me) = await Account(true);
                ok("signed in", me != null && me.Login == "ivan" && me.Id == 77);
                refused = true;
                ok("a key that is refused is no sign-in", (await Account(true)).user == null);
                refused = false;
                await Account(true);
                var sw = new SignWindow(this, this);
                sw.Show();
                await ShotOf(sw, "92-dark-sign-in");
                sw.Close();

                // ---------------------------------------------------------- a folder goes to GitHub
                put("site/index.php", "<?php\nrequire 'config.php';\necho 'Магазин';\n");
                put("site/config.php", "<?php\n$config['host'] = 'localhost';\n$config['password'] = 'tr0ub4dor';\n");
                put("site/cache/x.tmp", "1");
                put("site/.gitignore", "cache/\n");
                Directory.CreateDirectory(P("site/lib"));
                await git("site/lib", "init", "-q"); put("site/lib/a.php", "<?php\n"); await git("site/lib", "add", "-A"); await git("site/lib", "-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "x");
                if (_docs.FirstOrDefault(x => x.Path.Length > 0 && RepoOf(Path.GetDirectoryName(x.Path)!).Length == 0) is Doc plain) Show(plain);
                SetFolder(P("site"));
                S.SideView = "git";
                ShowSide();
                await LoadGit();
                ok("a folder without git can be published", _gitStart.Visibility == Visibility.Visible);
                var pw = new PublishWindow(this, this, P("site"));
                pw.Show();
                ok("what would go out", await Wait(() => pw.Ready, 15000) && string.Join(" ", pw.Files.OrderBy(x => x, StringComparer.Ordinal)) == ".gitignore config.php index.php" && pw.Nested.SequenceEqual(new[] { "lib/" }), string.Join(" ", pw.Files) + " | " + string.Join(" ", pw.Nested));
                ok("the password is found", pw.Found.Count == 1 && pw.Found[0].Path == "config.php" && pw.Found[0].Line == 3 && pw.Private, pw.Found.Count);
                ok("nothing was written into the folder", !Directory.Exists(P("site/.git")));
                await ShotOf(pw, "93-dark-publish");
                pw.RepoName = "новый магазин";
                ok("a name that GitHub does not take", !await pw.Go() && !asked("POST /user/repos"));
                pw.RepoName = "new-shop";
                answer = 0;         // with a password found the first button is "no"
                ok("asked because of the password", !await pw.Go() && question.Contains(Loc.T("hub.askSecrets")) && !asked("POST /user/repos"), question);
                await pw.Leave("config.php");
                ok("left out", pw.Ready && pw.Found.Count == 0 && !pw.Files.Contains("config.php") && File.ReadAllText(P("site/.gitignore")).EndsWith("/config.php\n"), string.Join(" ", pw.Files));
                ok("published", await pw.Go() && last("POST /user/repos").Contains("\"new-shop\"") && last("POST /user/repos").Contains("true"), pw.State.Text);
                var gone = await git("hub/catalog.git", "ls-tree", "-r", "--name-only", "main");
                ok("only what was shown has gone", gone.Replace("\r", "") == ".gitignore\nindex.php", gone);
                ok("the folder is under git now", _repo == P("site") && _git.Branch == "main" && _git.Upstream.Length > 0 && _gitStart.Visibility == Visibility.Collapsed, _repo + " " + _git.Branch + " " + _git.Upstream);

                // what an older commit had goes out too
                await git("site", "add", "-f", "config.php"); await git("site", "commit", "-q", "-m", "настройки");
                await git("site", "rm", "-q", "--cached", "config.php"); await git("site", "commit", "-q", "-m", "убрал");
                pw = new PublishWindow(this, this, P("site"));
                pw.Show();
                ok("a password in an older commit", await Wait(() => pw.Ready, 15000) && !pw.Fresh && pw.Found.Count == 1 && pw.Found[0].Commit.Length == 40, pw.Found.Count);
                pw.Close();

                // ---------------------------------------------------------- cloned
                put("first/shop.php", "<?php\nfunction price(int $x): int\n{\n    return $x;\n}\n");
                await git("first", "init", "-q", "-b", "main"); await git("first", "config", "user.name", "Иван"); await git("first", "config", "user.email", "t@example.com");
                await git("first", "add", "-A"); await git("first", "commit", "-q", "-m", "Магазин"); await git("first", "push", "-q", P("hub/shop.git"), "main");
                var cw = new CloneWindow(this, this) { Dir = P("work") };
                cw.Show();
                ok("the projects of the account", await Wait(() => cw.List.Items.Count == 4, 10000), cw.List.Items.Count + " " + cw.State.Text);
                await ShotOf(cw, "94-dark-clone");
                cw.Find = "катал";
                ok("found by its description", cw.List.Items.Count == 2);
                cw.Find = "магазин";
                ok("the only one is chosen", cw.List.Items.Count == 1 && cw.List.SelectedIndex == 0 && cw.State.Text.EndsWith("shop"), cw.State.Text);
                ok("cloned and opened", await cw.Go() && S.Folder == P("work/shop") && File.Exists(P("work/shop/shop.php")) && S.CloneDir == P("work"), cw.State.Text);
                cw = new CloneWindow(this, this) { Dir = P("work") };
                cw.Show();
                await Wait(() => cw.List.Items.Count == 4, 10000);
                cw.Find = "notes";
                ok("what does not work leaves nothing behind", !await cw.Go() && !Directory.Exists(P("work/notes")) && cw.State.Text.Length > 0, cw.State.Text);
                cw.Close();

                // ---------------------------------------------------------- a request
                await LoadGit();
                var api = new GitHubApi { Owner = "ivan", Name = "shop", Token = "test" };
                await git("work/shop", "config", "user.name", "Иван"); await git("work/shop", "config", "user.email", "t@example.com");
                put("work/shop/shop.php", File.ReadAllText(P("work/shop/shop.php")).Replace("return $x;", "return (int)($x * 0.9);"));
                await git("work/shop", "commit", "-q", "-am", "Скидка для второй страницы");
                put("work/shop/todo.txt", "потом\n");
                var np = new NewPullWindow(this, this, api, P("work/shop"), "origin");
                np.Show();
                await Idle(1500);
                ok("no request from the main branch", !np.Can);
                AutoName = _ => "sale";
                ok("a branch takes the commit along", await BranchFor(np) && _git.Branch == "sale", _git.Branch);
                AutoName = null;
                await np.Load();
                ok("the request is filled in", np.Can && np.TitleText == "Скидка для второй страницы", np.TitleText);
                await ShotOf(np, "95-dark-new-pull");
                ok("the branch is sent, the request is made", await np.Go() && np.Made?.Number == 31 && last("POST /repos/ivan/shop/pulls").Contains("\"sale\"") && (await git("hub/shop.git", "branch", "--list", "sale")).Contains("sale"), np.State.Text);

                // ---------------------------------------------------------- the window with everything
                var gw = _gitHub = new GitHubWindow(this, api);
                gw.Closed += (s, e) => _gitHub = null;
                gw.Show();
                await gw.Go("pulls", np.Made!);
                ok("the new request, and what was said", await Wait(() => gw.Now?.Number == 31 && gw.Talk.Notes.Count == 3 && gw.Files.Count == 1, 10000), gw.Talk.Notes.Count);
                gw.ShowTalk();
                await ShotOf(gw, "96-dark-talk");
                OpenInRepo("../first/shop.php:1");
                ok("a place outside the project is not opened", Cur!.Path != P("first/shop.php"));
                OpenInRepo("shop.php:4");
                ok("a place in the project is", Cur!.Path == P("work/shop/shop.php") && Sci.CaretLine == 3, Cur.Path);
                gw.Talk.Answer = "Поправил";
                ok("answered", await gw.Talk.Send() && last("POST /repos/ivan/shop/issues/31/comments").Contains("Поправил") && gw.Talk.Answer == "");
                await gw.Page("issues");
                ok("issues without the requests", await Wait(() => gw.NowIssue?.Number == 9 && gw.Talk.Notes.Count == 1, 10000) && gw.AllIssues.Count == 1, gw.AllIssues.Count);
                await ShotOf(gw, "97-dark-issues");
                answer = 1;
                ok("asked before it is closed", !await gw.Talk.Switch() && !asked("PATCH /repos/ivan/shop/issues/9"));
                answer = 0;
                ok("closed", await gw.Talk.Switch() && last("PATCH /repos/ivan/shop/issues/9").Contains("closed"));
                var iw = new NewIssueWindow(this, gw, api) { TitleText = "Скидка считается дважды" };
                iw.Show();
                ok("a new issue", await iw.Go() && last("POST /repos/ivan/shop/issues ").Contains("дважды"));

                // ---------------------------------------------------------- a release
                put("Shop-Setup-1.4.0.exe", new string('x', 300000));
                var rw = new NewReleaseWindow(this, gw, api, await Task.Run(api.Releases), new[] { "sale", "main" }, "main");
                rw.Show();
                ok("the next number, the build", rw.Tag_ == "1.3.10" && await Wait(() => rw.Build == "ok", 8000), rw.Tag_ + " " + rw.Build);
                rw.Tag_ = "1.4.0";
                rw.News = "Новое:\r\n- поиск по каталогу";
                await rw.Fill();
                ok("the merged requests are added", rw.News.StartsWith("Новое:") && rw.News.Contains("#30"), rw.News);
                await ShotOf(rw, "98-dark-new-release");
                rw.Files.Add(P("Shop-Setup-1.4.0.exe"));
                answer = 1;
                ok("asked before it is released", !await rw.Go(false) && !tagged && question.Contains("1.4.0"), question);
                answer = 0;
                ok("a draft first, then the file, then it is out", await rw.Go(false) && last("POST /repos/ivan/shop/releases ").Contains("true") && last("POST /up").Length > 300000 && last("POST /up").Contains("name=Shop-Setup-1.4.0.exe") && last("PATCH /repos/ivan/shop/releases/14").Contains("false"), rw.State.Text);
                await gw.Go("releases", rw.Made!);
                ok("the release with its file", await Wait(() => gw.NowRelease?.Tag == "1.4.0" && gw.NowRelease.Files.Count == 1 && gw.Checks.Count == 1, 10000) && gw.AllReleases.Count == 2);
                await Idle(500);
                await ShotOf(gw, "99-dark-releases");
                gw.Close();
            }
            finally
            {
                AutoName = null;
                Msg.Auto = auto;
                server.Stop();
                (GitHubApi.Server, S.GitHubKey, S.CloneDir) = (oldServer, oldKey, oldDir);
                _hubUser = null; _hubKey = "";
                foreach (var w in OwnedWindows.Cast<Window>().Where(w => w is HubDialog || w is GitHubWindow).ToList()) w.Close();
            }
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            S.SideView = "folder";
            SetFolder(was);
            ShowSide();
            _infos.Children.Clear();
            Topmost = false;
            ok("4.1: nothing is left open", _docs.Count == keep.Count, _docs.Count);
        }
    }
}
