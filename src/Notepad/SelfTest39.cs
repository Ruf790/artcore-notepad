using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The part of the self-test for 3.9: scripts and styles, moving code, versions of PHP, Git, folders, numbers, bytes.
    sealed partial class MainWindow
    {
        async Task Test39(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            var was = S.Folder;
            var v = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "code39");
            if (Directory.Exists(v)) { foreach (var f in Directory.GetFiles(v, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(v, true); }
            string P(string n) => Path.Combine(v, n.Replace('/', '\\'));
            void put(string n, string t) { Directory.CreateDirectory(Path.GetDirectoryName(P(n))!); File.WriteAllBytes(P(n), new UTF8Encoding(false).GetBytes(t.Replace("\n", "\r\n"))); }
            put("js/shop.js", "/**\n * Добавляет товар в корзину.\n */\nfunction addToCart(id, count) {\n    cart.push({ id, count });\n}\n\nconst cart = [];\n\nclass Basket {\n    total(rate) { return cart.length * rate; }\n}\n\naddToCart(5, 1);\n");
            put("css/site.css", ".card { color: #333; padding: 12px; }\n.card-title { font-weight: bold; }\n.old-banner { display: none; }\n.is-active { color: red; }\n");
            put("index.php", "<?php\n$name = 'Кружка';\n$price = 100;\n$count = 3;\n\n$sum = $price * $count;\nif ($sum > 200) {\n    $sum = $sum * 0.9;\n}\n\necho number_format($sum, 2);\nmysql_query('SELECT 1');\necho utf8_encode($name);\n?>\n<div class=\"card\"><b class=\"card-title is-active\">x</b></div>\n<button onclick=\"addToCart(7, 2)\">+</button>\n");
            put("lib.php", "<?php\n\nfunction discount(float $sum, int $percent = 10): float\n{\n    return $sum - $sum * $percent / 100;\n}\n");
            SetTheme("dark");
            SetFolder(v);
            Topmost = true;
            Activate();
            var page = Open(P("index.php"))!;
            await UpdateIndex();
            await Idle(300);
            void at(string part, int plus = 1) => Sci.Call(M.GotoPos, TextByte(part) + plus);

            // ---------------------------------------------------------- scripts and styles
            at("card-title is");
            GoToDefinition();
            ok("from a class in the page to its rule", await Wait(() => Cur!.Name == "site.css" && Sci.CaretLine == 1, 5000), Cur!.Name + ":" + Sci.CaretLine);
            _ffHits = new List<FileHit>();
            Usages();
            await Wait(() => _ffHits.Count > 0 && _ffStop == null, 5000);
            ok("where the class is used", _ffHits.Count == 2 && _ffHits.Any(h => h.Path.EndsWith("index.php")), _resTitle.Text + Sci.Caret + StyleAt(Sci, Sci.Caret) + string.Join(" | ", _ffHits.Select(h => h.Path + h.Line)));
            Show(page);
            at("addToCart(7");
            GoToDefinition();
            ok("from a handler to the function in the script", await Wait(() => Cur!.Name == "shop.js" && Sci.CaretLine == 3, 5000), Cur!.Name + ":" + Sci.CaretLine);
            _ffHits = new List<FileHit>();
            Usages();
            await Wait(() => _ffHits.Count > 0 && _ffStop == null, 5000);
            ok("where the function is used", _ffHits.Count == 3, string.Join(" | ", _ffHits.Select(h => h.Path + h.Line)));
            await Shot("79-dark-js-usages");
            Sci.Call(M.GotoPos, Sci.Length);
            Sci.Str(M.AddText, 0, "\r\naddTo");
            Complete(true);
            ok("hints with functions of the project", Sci.Int(M.AutoCActive) != 0);
            Sci.Call(M.AutoCCancel);
            Sci.Call(M.Undo);
            await UnusedStyles();
            ok("one class is used nowhere", _ffHits.Count == 1 && _ffHits[0].Text.Contains("old-banner"), string.Join(" | ", _ffHits.Select(h => h.Text)));

            // ---------------------------------------------------------- code moved
            Show(page);
            var before = Sci.Text;
            Sci.Select(TextByte("$sum = $price"), TextByte("\r\n\r\necho"));
            AutoName = _ => "orderTotal";
            await Extract(true);
            ok("a function out of the selected code", Sci.Text.Contains("$sum = orderTotal($price, $count);") && Sci.Text.Contains("function orderTotal(") && Sci.Text.Contains("return $sum;"), Sci.Text);
            await Shot("80-dark-extract");
            Sci.Call(M.Undo);
            eq("one step back", before, Sci.Text);
            Sci.Select(TextByte("number_format"), TextByte(";\r\nmysql"));
            AutoName = _ => "text";
            await Extract(false);
            ok("a variable out of an expression", Sci.Text.Contains("$text = number_format($sum, 2);\r\necho $text;"), Sci.Text);
            Sci.Call(M.Undo);
            var lib = Open(P("lib.php"))!;
            at("discount");
            MakeDoc();
            ok("the comment over a function", Sci.Text.Contains(" * @param float $sum") && Sci.Text.Contains(" * @return float"), Sci.Text);
            Sci.Call(M.Undo);
            AutoName = null;
            Sci.Call(M.SetSavePoint);

            await CheckVersion("8.2");
            ok("what PHP 8.2 does not take", _ffHits.Any(h => h.Review == "php:gone" && h.Text.Contains("mysql_query")) && _ffHits.Any(h => h.Review == "php:old" && h.Text.Contains("utf8_encode")) && S.PhpTarget == "8.2", string.Join(" | ", _ffHits.Select(h => h.Review + h.Text)));
            await Shot("81-dark-version");
            HideBottom();

            // ---------------------------------------------------------- numbers, clipboard, .editorconfig
            var plain = NewDoc("a\r\nbb\r\nc");
            Sci.Call(M.SelectAll);
            PutNumbers(NumberPlaces(), Numbering.Make("08", 1, 3, false));
            eq("numbers before the lines", "08a\r\n09bb\r\n10c", Sci.Text);
            Sci.Call(M.Undo);
            Sci.Call(M.SetRectangularSelectionAnchor, 1); Sci.Call(M.SetRectangularSelectionCaret, Sci.LineEnd(2));
            PutNumbers(NumberPlaces(), Numbering.Make("1", 1, 3, false));
            eq("numbers in a column", "a1\r\nb1b\r\nc3".Replace("b1b", "b2b"), Sci.Text);
            var nw = new NumbersWindow(this, 3) { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left + 380, Top = Top + 300 };
            nw.First.Text = "x"; nw.By.Text = "нет";
            nw.Show();
            nw.First.Text = "id-01"; nw.By.Text = "5";
            await Shot("82-dark-numbers");
            nw.Close();
            Clips.Clear();
            AddClip("один\nдва"); AddClip("три"); AddClip("один\nдва");
            ok("copied twice, kept once", Clips.Count == 2 && Clips[0].StartsWith("один"));
            Sci.ReplaceAllText("");
            PutClip(Clips[0]);
            eq("with the line ends of the text", "один\r\nдва", Sci.Text);
            plain.ForcedDirty = false; Sci.Call(M.SetSavePoint);

            put(".editorconfig", "root = true\n[*.txt]\nindent_style = space\nindent_size = 2\ntrim_trailing_whitespace = true\ninsert_final_newline = true\nend_of_line = lf\n");
            put("notes.txt", "a  \nb");
            var notes = Open(P("notes.txt"))!;
            ok("indents of the project", !notes.UseTabs && notes.TabSize == 2);
            Sci.Str(M.InsertText, 0, "x");
            Save(notes);
            eq("saved as the project wants", "xa\nb\n", Encoding.UTF8.GetString(File.ReadAllBytes(P("notes.txt"))));

            // ---------------------------------------------------------- bytes
            File.WriteAllBytes(P("data.bin"), Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).Concat(Encoding.UTF8.GetBytes("Кружка")).ToArray());
            var hex = ShowHex(P("data.bin"))!;
            await Idle(300);
            await hex.Next("Кружка");
            ok("text found among the bytes", hex.Found == 5000, hex.Found);
            await ShotOf(hex, "83-dark-hex");
            hex.Go("0x100");
            ok("an address", hex.Found == 256);
            hex.Close();

            // ---------------------------------------------------------- two folders
            if (Directory.Exists(P("../code39b"))) Directory.Delete(P("../code39b"), true);
            foreach (var f in new[] { "js/shop.js", "css/site.css", "lib.php" }) { Directory.CreateDirectory(Path.GetDirectoryName(P("../code39b/" + f))!); File.Copy(P(f), P("../code39b/" + f), true); }
            File.AppendAllText(P("../code39b/lib.php"), "// другое\r\n");
            File.WriteAllText(P("../code39b/new.txt"), "только здесь");
            var fw = CompareFolders(v, Path.GetFullPath(P("../code39b")));
            await Wait(() => fw.All.Count > 0, 5000);
            string states() => string.Join(" ", fw.All.Where(x => x.State != '=').Select(x => x.State + x.Path));
            ok("two folders", states() == "<.editorconfig <data.bin <index.php !lib.php >new.txt <notes.txt", states());
            await ShotOf(fw, "84-dark-folders");
            fw.List.SelectAll();
            answer = 0;
            await fw.Copy(true);
            ok("copied to the right", File.Exists(P("../code39b/index.php")) && !File.ReadAllText(P("../code39b/lib.php")).Contains("другое") && states() == ">new.txt", states());
            fw.Close();

            // ---------------------------------------------------------- git
            if (Git.Exe.Length > 0) await TestGit39(v, P, put, ok);
            else SelfTest.Note("no git here: the history was not looked at");

            answer = 1;
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            SetFolder(was);
            _infos.Children.Clear();
            Topmost = false;
            ok("3.9: nothing is left open", _docs.Count == keep.Count, _docs.Count);
        }

        async Task ShotOf(Window w, string name)
        {
            var h = Hwnd;
            Hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            w.Topmost = true;
            w.Activate();
            await Shot(name);
            Hwnd = h;
        }

        async Task TestGit39(string v, Func<string, string> P, Action<string, string> put, Action<string, bool, object?> ok)
        {
            async Task<string> git(params string[] a) { var r = await Git.Run(v, "", a); if (r.Code != 0) SelfTest.Note(string.Join(" ", a) + ": " + r.Text); return r.Out.Trim(); }
            foreach (var x in _docs.Where(x => x.Path.StartsWith(v)).ToList()) { x.Dirty = false; }
            await git("init", "-q", "-b", "main");
            await git("config", "user.name", "Иван"); await git("config", "user.email", "t@example.com"); await git("config", "core.autocrlf", "false");
            await git("add", "-A"); await git("commit", "-q", "-m", "Первая версия");
            await git("switch", "-q", "-c", "design");
            put("css/site.css", ".card { color: #444; padding: 12px; }\n.card-title { font-weight: bold; }\n");
            await git("commit", "-q", "-am", "Новый цвет карточек");
            await git("switch", "-q", "main");
            put("lib.php", "<?php\n\nfunction discount(float $sum, int $percent = 15): float\n{\n    return $sum - $sum * $percent / 100;\n}\n");
            await git("commit", "-q", "-am", "Скидка 15%");
            _repo = "";
            S.SidePanel = true; S.SideView = "git";
            ShowSide();
            await LoadGit();
            answer = 0;
            ok("a branch merged", await Merge("design") && (await git("rev-list", "--count", "HEAD")) == "4" && File.ReadAllText(P("css/site.css")).Contains("#444"), null);
            CheckDisk();
            put("index.php", "<?php\necho 'новое';\n");
            await LoadGit();
            _gitMessage.Text = "Другая страница";
            await Commit();
            ShowGitLog();
            await Wait(() => _gitLog != null && _gitLog.Changed.Count > 0, 8000);
            ok("the whole history", _gitLog!.All.Count == 5 && _gitLog.All[0].Head && _gitLog.All.Any(c => c.Parents.Length == 2) && _gitLog.Changed.Count == 1, _gitLog.All.Count + " " + _gitLog.Changed.Count);
            await ShotOf(_gitLog, "85-dark-git-history");
            await _gitLog.Show(_gitLog.All[0], _gitLog.Changed[0]);
            ok("a file before and after", _compare != null, null);
            _compare?.Close();
            _gitLog.Close();

            ok("the last commit undone", await UndoCommit() && (await git("rev-list", "--count", "HEAD")) == "4" && File.ReadAllText(P("index.php")).Contains("новое") && _gitMessage.Text == "Другая страница", _gitMessage.Text);
            ok("changes put aside", await Stash("не готово") && _git.Files.Count == 0 && !File.ReadAllText(P("index.php")).Contains("новое") && (await Stashes()).Single().Text.EndsWith("не готово"), string.Join("|", (await Stashes()).Select(s => s.Text)));
            ok("and brought back", await GitDo("git.stashBack", "stash", "pop", "stash@{0}") && File.ReadAllText(P("index.php")).Contains("новое") && (await Stashes()).Count == 0, null);
            _gitMessage.Text = "Другая страница";
            await LoadGit();
            await Commit();
            var log = LogCommit.Parse((await Git.Run(v, "", "log", "--format=" + LogCommit.Format)).Out);
            ok("a commit taken back by a new one", await Revert(log[0]) && !File.ReadAllText(P("index.php")).Contains("новое") && (await git("rev-list", "--count", "HEAD")) == "6", null);

            // the same line on both sides
            await git("switch", "-q", "-c", "other");
            put("lib.php", "<?php\n// другая ветка\n");
            await git("commit", "-q", "-am", "Другой вариант");
            await git("switch", "-q", "main");
            put("lib.php", "<?php\n// эта ветка\n");
            await git("commit", "-q", "-am", "Этот вариант");
            CheckDisk();
            _gitMessage.Text = "";
            await Merge("other");
            ok("a conflict: what to do, and the message is there", _gitBusy == "MERGE_HEAD" && _gitState.IsVisible && _git.Files.Any(f => f.State == 'U') && _gitMessage.Text.Contains("other"), _gitBusy + _gitMessage.Text);
            await Shot("86-dark-git-conflict");
            ApplyLanguage();
            await Idle(600);
            ok("still there after the window was built again", _gitState.Children.Count == 2, _gitState.Children.Count);
            _infos.Children.Clear();
            await Commit();
            ok("no commit with conflict marks", BusyNow().Length > 0 && _infos.Children.Count == 1, _infos.Children.Count);
            foreach (var x in _docs.Where(x => Same(x.Path, P("lib.php"))).ToList()) { x.Dirty = false; CloseDoc(x); }
            put("lib.php", "<?php\n// обе ветки\n");
            await LoadGit();
            await Commit();
            ok("solved and committed", BusyNow().Length == 0 && _git.Files.Count == 0 && (await git("log", "-1", "--format=%P")).Contains(" ") && !_gitState.IsVisible, _git.Files.Count);
            await git("switch", "-q", "-c", "third", "HEAD~1");
            put("lib.php", "<?php\n// третья\n");
            await git("commit", "-q", "-am", "Третий");
            await LoadGit();
            await Merge("main");
            Abort();
            ok("a merge aborted", await Wait(() => BusyNow().Length == 0, 5000) && File.ReadAllText(P("lib.php")).Contains("третья"), null);
            await Idle(500);
            _infos.Children.Clear();
            _gitMessage.Text = "";
        }
    }
}
