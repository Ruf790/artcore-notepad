using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The part of the self-test for 4.0: tags, hints beside the code, breakpoints with conditions, code changed by a model, pull requests.
    sealed partial class MainWindow
    {
        /// <summary>A small web server: what it is asked and what it answers.</summary>
        static TcpListener TestServer(Func<string, string, (int code, string type, string body)> answer)
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            new Thread(() =>
            {
                try
                {
                    while (true)
                        using (var c = l.AcceptTcpClient())
                        using (var s = c.GetStream())
                        {
                            var head = new StringBuilder();
                            int b;
                            while (!head.ToString().EndsWith("\r\n\r\n") && (b = s.ReadByte()) >= 0) head.Append((char)b);
                            var m = Regex.Match(head.ToString(), @"Content-Length: (\d+)", RegexOptions.IgnoreCase);
                            var body = new byte[m.Success ? int.Parse(m.Groups[1].Value) : 0];
                            for (int n = 0; n < body.Length;) { int k = s.Read(body, n, body.Length - n); if (k <= 0) break; n += k; }
                            var (code, type, text) = answer(head.ToString().Split('\r')[0], Encoding.UTF8.GetString(body));
                            var data = Encoding.UTF8.GetBytes(text);
                            var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " X\r\nContent-Type: " + type + "\r\nContent-Length: " + data.Length + "\r\nConnection: close\r\n\r\n");
                            s.Write(h, 0, h.Length);
                            s.Write(data, 0, data.Length);
                        }
                }
                catch (Exception ex) when (ex is SocketException || ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException) { }
            }) { IsBackground = true }.Start();
            return l;
        }

        async Task Test40(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            var was = S.Folder;
            var v = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "code40");
            if (Directory.Exists(v)) { foreach (var f in Directory.GetFiles(v, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(v, true); }
            string P(string n) => Path.Combine(v, n.Replace('/', '\\'));
            void put(string n, string t) { Directory.CreateDirectory(Path.GetDirectoryName(P(n))!); File.WriteAllBytes(P(n), new UTF8Encoding(false).GetBytes(t.Replace("\n", "\r\n"))); }
            put("shop.php", "<?php\n\n/**\n * Товары одной категории\n */\nfunction find_items(mysqli $db, int $category, int $page = 1, bool $hidden = false): array\n{\n    $rows = [];\n    foreach (read_rows($db, $category) as $row) {\n        $rows[] = $row;\n    }\n    return $rows;\n}\n\nfunction read_rows(mysqli $db, int $category): array\n{\n    return [];\n}\n\nfunction old_price(int $price): int\n{\n    return $price;\n}\n\nclass Cart\n{\n    public function add(int $id, int $count = 1): void\n    {\n        $this->save(true);\n    }\n\n    private function save(bool $now): void\n    {\n    }\n}\n\n$list = find_items($db, 3, 1, true);\n$cart = new Cart();\n$cart->add(5, 2);\n");
            put("page.php", "<?php\nrequire 'shop.php';\n$new = find_items($db, 7);\n$c = new Cart;\n$c->add(1);\n?>\n<div class=\"list\">\n    <p>Текст</p>\n</div>\n");
            SetTheme("dark");
            S.Lens = S.ParamHints = true;
            SetFolder(v);
            Topmost = true;
            Activate();
            Native.SetForegroundWindow(Hwnd);
            void type(string t) { foreach (var ch in t) Native.SendMessage(Sci.Handle, Native.WM_CHAR, new IntPtr(ch), IntPtr.Zero); }

            // ---------------------------------------------------------- hints beside the code
            var shop = Open(P("shop.php"))!;
            ok("how often a function is used", await Wait(() => shop.Lens.Count == 6, 8000) && shop.Lens[4].Trim() == Loc.Plural("lens.count", 2) && shop.Lens[18].Trim() == Loc.T("lens.none") && shop.Lens[23].Trim() == Loc.Plural("lens.count", 2), string.Join(" | ", shop.Lens.Select(x => x.Key + x.Value)));
            ok("they stand in the text", Sci.Int(M.AnnotationGetLines, 4) == 1 && Sci.Int(M.AnnotationGetLines, 5) == 0);
            ok("what the values mean", shop.Hints.TryGetValue(36, out var hint) && hint == "category: 3  ·  page: 1  ·  hidden: true" && shop.Hints.TryGetValue(28, out _) == false, string.Join(" | ", shop.Hints.Select(x => x.Key + x.Value)));
            await Shot("87-dark-hints");
            int h = Sci.Int(M.TextHeight, 0), y = Sci.Int(M.PointYFromPosition, 0, Sci.LineStart(4)) + h + h / 2, left = Enumerable.Range(0, 4).Sum(m => Sci.Int(M.GetMarginWidthN, m));
            ok("a click beside it is a click into the text", !LensClick(_view, left + 700, y) && !LensClick(_view, left + 10, y - h));
            ok("a click shows the places", LensClick(_view, left + 10, y) && await Wait(() => _ffHits.Count == 2 && _ffStop == null, 5000) && _ffHits.Any(x => x.Path.EndsWith("page.php")), string.Join(" | ", _ffHits.Select(x => x.Path + x.Line)));
            HideBottom();
            // lines come and go: the text on the screen stays, the hints go along
            Sci.Call(M.SetFirstVisibleLine, 12);
            int top = Sci.Int(M.DocLineFromVisible, Sci.Int(M.GetFirstVisibleLine));
            S.Lens = false;
            LinesAgain();
            ok("switched off", await Wait(() => Sci.Int(M.AnnotationGetLines, 4) == 0, 5000) && Sci.Int(M.DocLineFromVisible, Sci.Int(M.GetFirstVisibleLine)) == top, Sci.Int(M.DocLineFromVisible, Sci.Int(M.GetFirstVisibleLine)) + " " + top);
            S.Lens = true;
            LinesAgain();
            ok("and on again", await Wait(() => Sci.Int(M.AnnotationGetLines, 4) == 1, 5000) && Sci.Int(M.DocLineFromVisible, Sci.Int(M.GetFirstVisibleLine)) == top, Sci.Int(M.DocLineFromVisible, Sci.Int(M.GetFirstVisibleLine)) + " " + top);
            Sci.Call(M.GotoPos, TextByte("read_rows($db, $category) as") + 2);
            Peek();
            ok("a declaration under the line", await Wait(() => _peek.IsVisible, 5000));
            ClosePeek();
            ok("the hints are there after it", Sci.Int(M.AnnotationGetLines, 4) == 1 && Sci.Int(M.AnnotationGetLines, 8) == 0);

            // a file outside the open folder: who else calls it is not known, so nothing is called unused
            var lone = Path.Combine(v + "_copy", "lone.php");
            Directory.CreateDirectory(Path.GetDirectoryName(lone)!);
            File.WriteAllText(lone, "<?php\n\nfunction nobody_here(): void\n{\n}\n\nfunction twice(): void\n{\n}\n\ntwice();\ntwice();\n");
            var other = Open(lone)!;
            ok("outside the folder nothing is called unused", await Wait(() => other.Lens.Count > 0, 8000) && other.Lens.Count == 1 && other.Lens[5].Trim() == Loc.Plural("lens.count", 2) + " " + Loc.T("lens.here"), string.Join(" | ", other.Lens.Select(x => x.Key + x.Value)));
            Show(shop);

            // ---------------------------------------------------------- breakpoints
            SetBreak(shop, 8, "?$category == 3");
            SetBreak(shop, 11, "!найдено {count($rows)}");
            ToggleBreak(shop, 16);
            Sci.Str(M.InsertText, 0, "\r\n");
            ok("a condition and a note go with their lines", NoteOfBreak(shop, 9) == "?$category == 3" && (Sci.Int(M.MarkerGet, 9) & 1 << EditorStyle.MarkBreakIf) != 0 && (Sci.Int(M.MarkerGet, 12) & 1 << EditorStyle.MarkBreakLog) != 0 && NoteOfBreak(shop, 17) == "", string.Join(" | ", AllBreaks().Select(b => b.Line + b.Note)));
            Sci.Call(M.Undo);
            S.SidePanel = true; S.SideView = "debug";
            ShowSide();
            ok("the menu of a breakpoint", BreakItems(shop, 8).Count == 5 && BreakItems(shop, 3).Count == 4);
            await Shot("88-dark-breakpoints");
            StorePlace(_view);
            var back = SessionData.FromJson(new SessionData { Tabs = { ToSession(shop) } }.ToJson()).Tabs[0];
            eq("kept for the next start", "8?$category == 3,11!найдено {count($rows)},16", string.Join(",", back.Breaks.Select((l, i) => l + back.BreakNotes[i])));
            SetBreak(shop, 8, "");
            ToggleBreak(shop, 11);
            ok("a plain one again, one removed", shop.NoteOf.Count == 0 && AllBreaks().Count == 2 && (Sci.Int(M.MarkerGet, 8) & 1 << EditorStyle.MarkBreakIf) == 0);
            ToggleBreak(shop, 8);
            ToggleBreak(shop, 16);
            S.SideView = "folder";
            ShowSide();

            // ---------------------------------------------------------- tags
            var page = Open(P("page.php"))!;
            await Idle(300);
            var before = Sci.Text;
            Sci.Call(M.GotoPos, TextByte("    <p>"));
            type("<ul class=\"a\">");
            await Idle(100);
            ok("a tag closes itself", Sci.Text.Contains("<ul class=\"a\"></ul>    <p>"), Sci.Text);
            Sci.Call(M.Undo); while (Sci.Text != before && Sci.Int(M.CanUndo) != 0) Sci.Call(M.Undo);
            Sci.Call(M.GotoPos, TextByte("div class") + 3);
            await Idle(200);
            for (int i = 0; i < 3; i++) { Sci.Call(M.DeleteBack); await Idle(60); }
            foreach (var ch in "section") { type(ch.ToString()); await Idle(40); }
            ok("both ends of a tag get the new name", Sci.Text.Contains("<section class=\"list\">") && Sci.Text.Contains("</section>") && !Sci.Text.Contains("div"), Sci.Text);
            Sci.Call(M.Undo);
            await Idle(150);
            ok("one step back takes both", Sci.Text.Contains("<sectio class") && Sci.Text.Contains("</sectio>"), Sci.Text);
            Sci.Call(M.Redo);
            await Idle(150);
            ok("and forward", Sci.Text.Contains("<section class") && Sci.Text.Contains("</section>"), Sci.Text);
            type(" id");
            await Idle(100);
            ok("what comes after the name stays here", Sci.Text.Contains("<section id class") && Sci.Text.Contains("</section>"), Sci.Text);
            for (int i = 0; i < 60 && Sci.Text != before; i++) { Sci.Call(M.Undo); await Idle(30); }
            eq("everything taken back", before, Sci.Text);
            Sci.Call(M.GotoPos, TextByte("$c->add"));
            type("if ($a->b>c) ");
            await Idle(60);
            ok("PHP is not HTML", !Sci.Text.Contains("</b"), Sci.Text);
            Sci.ReplaceAllText(before);
            Sci.Call(M.SetSavePoint);

            // ---------------------------------------------------------- a model that changes code, pull requests
            string merged = "", asked = "";
            var pull = "{\"number\":21,\"title\":\"Скидки в корзине\",\"user\":{\"login\":\"ivan\"},\"head\":{\"ref\":\"sale\",\"sha\":\"HEAD\",\"repo\":{\"full_name\":\"ivan/shop\"}},\"base\":{\"ref\":\"main\",\"sha\":\"BASE\"},\"body\":\"Скидка считается от суммы.\\n\\n- новая функция\\n- тесты\",\"state\":\"open\",\"draft\":false,\"merged_at\":null,\"mergeable\":true,\"html_url\":\"https://github.com/ivan/shop/pull/21\",\"updated_at\":\"" + DateTime.UtcNow.AddHours(-2).ToString("s") + "Z\"}";
            string headSha = "abc", baseSha = "def";
            var server = TestServer((line, body) =>
            {
                string js(string t) => t.Replace("HEAD", headSha).Replace("BASE", baseSha);
                if (line.Contains("/chat/completions"))
                {
                    asked = body;
                    var t = body.Contains("commit messages") ? "Скидка для второй страницы" : "```php\nfunction old_price(int $price): int\n{\n    if ($price < 0) {\n        return 0;\n    }\n    return $price;\n}\n```";
                    return (200, "text/event-stream", "data: " + Json.Write(new JObj { ["choices"] = new List<object?> { new JObj { ["delta"] = new JObj { ["content"] = t } } } }, false) + "\n\ndata: [DONE]\n\n");
                }
                if (line.StartsWith("PUT")) { merged = line + body; return (200, "application/json", "{\"merged\":true}"); }
                if (line.Contains("/pulls?state=open")) return (200, "application/json", merged.Length > 0 ? "[]" : "[" + js(pull) + "," + js(pull).Replace("21", "22").Replace("Скидки в корзине", "Новый поиск по каталогу").Replace("\"sha\":\"" + headSha, "\"sha\":\"bad") + "]");
                if (line.Contains("/pulls/21/files")) return (200, "application/json", "[{\"filename\":\"shop.php\",\"status\":\"modified\",\"additions\":4,\"deletions\":1},{\"filename\":\"tests/sale.php\",\"status\":\"added\",\"additions\":30,\"deletions\":0}]");
                if (line.Contains("/pulls/21")) return (200, "application/json", js(pull));
                if (line.Contains("/bad/check-runs")) return (200, "application/json", "{\"check_runs\":[{\"name\":\"tests\",\"status\":\"completed\",\"conclusion\":\"failure\"}]}");
                if (line.Contains("/check-runs")) return (200, "application/json", "{\"check_runs\":[{\"name\":\"tests\",\"status\":\"completed\",\"conclusion\":\"success\"},{\"name\":\"windows\",\"status\":\"completed\",\"conclusion\":\"success\"}]}");
                if (line.Contains("/status")) return (200, "application/json", "{\"statuses\":[]}");
                return (404, "application/json", "{\"message\":\"Not Found\"}");
            });
            var (url, model, api) = (S.AiUrl, S.AiModel, GitHubApi.Server);
            var at = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port;
            S.AiUrl = at + "/v1"; S.AiModel = "test"; GitHubApi.Server = at;
            try
            {
                Show(shop);
                Sci.Call(M.GotoPos, TextByte("return $price"));
                AutoName = _ => "меньше нуля не бывает";
                var w = await AiEdit();
                AutoName = null;
                ok("the function around the cursor is sent", w != null && asked.Contains("old_price") && asked.Contains("меньше нуля") && Sci.Selected.StartsWith("function old_price") && Sci.Selected.EndsWith("}"), asked);
                if (w != null)
                {
                    await Wait(() => w.Differences > 0, 5000);
                    ok("nothing is written yet", !Sci.Text.Contains("return 0"));
                    await ShotOf(w, "89-dark-ai-edit");
                    w.Accept!();
                    ok("accepted", Sci.Text.Contains("int\r\n{\r\n    if ($price < 0) {\r\n        return 0;\r\n    }\r\n    return $price;\r\n}\r\n\r\nclass Cart"), Sci.Text);
                    Sci.Call(M.Undo);
                    ok("one step back", !Sci.Text.Contains("return 0"));
                    Sci.Call(M.SetSavePoint);
                }

                if (Git.Exe.Length > 0)
                {
                    async Task<string> git(params string[] a) { var r = await Git.Run(v, "", a); if (r.Code != 0) SelfTest.Note(string.Join(" ", a) + ": " + r.Text); return r.Out.Trim(); }
                    await git("init", "-q", "-b", "main");
                    await git("config", "user.name", "Иван"); await git("config", "user.email", "t@example.com"); await git("config", "core.autocrlf", "false");
                    await git("remote", "add", "origin", "https://github.com/ivan/shop.git");
                    await git("add", "-A"); await git("commit", "-q", "-m", "Магазин");
                    baseSha = await git("rev-parse", "HEAD");
                    await git("switch", "-q", "-c", "sale");
                    put("shop.php", File.ReadAllText(P("shop.php")).Replace("\r\n", "\n").Replace("return $price;", "return (int)($price * 0.9);"));
                    await git("commit", "-q", "-am", "Скидка 10%");
                    headSha = await git("rev-parse", "HEAD");
                    await git("switch", "-q", "main");
                    ReadChanged();
                    put("page.php", "<?php\n$new = find_items($db, 7, 2);\n");
                    S.SidePanel = true; S.SideView = "git";
                    ShowSide();
                    ReadChanged();
                    await LoadGit();
                    await CommitText();
                    ok("the message for a commit", _gitMessage.Text == "Скидка для второй страницы" && asked.Contains("find_items($db, 7, 2)") && asked.Contains("Магазин"), _gitMessage.Text);
                    await Shot("90-dark-commit-message");
                    _gitMessage.Text = "";

                    var g = await GitHub();
                    ok("the project on GitHub", g != null && g.Owner == "ivan" && g.Name == "shop");
                    var gw = _gitHub = new GitHubWindow(this, new GitHubApi { Owner = "ivan", Name = "shop", Token = "test" });
                    gw.Closed += (s, e) => _gitHub = null;
                    gw.Show();
                    ok("two requests, what the first one changes", await Wait(() => gw.All.Count == 2 && gw.Files.Count == 2 && gw.Checks.Count == 2 && gw.All[1].Checks == "bad", 10000), gw.All.Count + " " + gw.Files.Count + " " + gw.Checks.Count);
                    await ShotOf(gw, "91-dark-github");
                    _compare = null;
                    await gw.Show(gw.Files[0]);
                    ok("a file before and after", _compare != null && await Wait(() => _compare!.Differences == 1, 5000), _compare?.Differences);
                    _compare?.Close();
                    answer = 1;
                    ok("asked before it is merged", !await gw.Merge("squash") && merged.Length == 0);
                    answer = 0;
                    ok("merged", await gw.Merge("squash") && merged.Contains("/pulls/21/merge") && merged.Contains("squash") && merged.Contains(headSha) && gw.All.Count == 0, merged);
                    gw.Close();
                    answer = 1;
                }
                else SelfTest.Note("no git here: the pull requests were not looked at");
            }
            finally { AutoName = null; (S.AiUrl, S.AiModel, GitHubApi.Server) = (url, model, api); server.Stop(); }

            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            S.SideView = "folder";
            SetFolder(was);
            ShowSide();
            _infos.Children.Clear();
            Topmost = false;
            S.Lens = S.ParamHints = false;
            ok("4.0: nothing is left open", _docs.Count == keep.Count, _docs.Count);
        }
    }
}
