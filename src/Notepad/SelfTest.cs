using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>ArtCoreNotepad.exe --selftest: the built program checks itself on the CI's Windows machine;
    /// --screenshot DIR also takes pictures. Result: %TEMP%\artcore_notepad_selftest.txt, exit code 0 or 1.</summary>
    static class SelfTest
    {
        static readonly StringBuilder Log = new StringBuilder();
        public static bool Ok = true;

        public static void Check(string name, bool cond, object? detail = null)
        {
            Log.AppendLine((cond ? "OK    " : "FAIL  ") + name + (detail != null ? " — " + detail : ""));
            if (!cond) Ok = false;
        }

        public static void Eq(string name, string expected, string got) => Check(name, expected == got, expected == got ? null : "expected <" + expected + "> got <" + got + ">");

        public static async void Run(MainWindow w, string? shots, bool quick)
        {
            var file = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest.txt");
            var dog = new System.Threading.Timer(_ => { File.WriteAllText(file, Log + "FAIL  not finished in time"); Environment.Exit(3); }, null, 180000, -1);
            try { if (quick) await w.TestStart(); else await w.TestAll(shots); }
            catch (Exception ex) { Check("no exception", false, ex); }
            File.WriteAllText(file, Log.ToString());
            GC.KeepAlive(dog);
            Environment.Exit(Ok ? 0 : 1);
        }

        public static void Note(string s) => Log.AppendLine("      " + s);
    }

    sealed partial class MainWindow
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        string? _shots;

        static async Task Idle(int ms = 250)
        {
            await Task.Delay(ms);
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        async Task Shot(string name)
        {
            if (_shots == null) return;
            await Idle(450);
            try
            {
                Native.GetWindowRect(Hwnd, out var r);
                using (var b = new System.Drawing.Bitmap(r.Right - r.Left, r.Bottom - r.Top))
                {
                    using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Left, r.Top, 0, 0, b.Size);
                    Directory.CreateDirectory(_shots);
                    b.Save(Path.Combine(_shots, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex) { SelfTest.Note("shot " + name + ": " + ex.Message); }
        }

        void TypeText(string s) { foreach (var c in s) if (c == '\n') Sci.Call(M.NewLine); else Native.SendMessage(Sci.Handle, Native.WM_CHAR, new IntPtr(c), IntPtr.Zero); }

        /// <summary>The lightest place of the vertical scroll bar's track in the middle of its width, 0-255, on the average.</summary>
        double BarBrightness()
        {
            Native.GetWindowRect(Sci.Handle, out var r);
            using (var b = new System.Drawing.Bitmap(1, r.Bottom - r.Top - 40))
            {
                using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Right - 4, r.Top + 20, 0, 0, b.Size);
                double sum = 0;
                for (int y = 0; y < b.Height; y++) sum += b.GetPixel(0, y).GetBrightness();
                return Math.Round(255 * sum / b.Height);
            }
        }

        async Task Press(int vk)
        {
            PostMessage(Sci.Handle, Native.WM_KEYDOWN, new IntPtr(vk), IntPtr.Zero);
            PostMessage(Sci.Handle, Native.WM_KEYUP, new IntPtr(vk), new IntPtr(unchecked((int)0xC0000000)));
            await Idle(80);
        }

        const string Restart = "текст, который не сохраняли 😀\r\nвторая строка";

        public async Task TestStart()
        {
            for (int i = 0; i < 200 && !_started; i++) await Task.Delay(50);
            SelfTest.Check("started again", _started, StartMs + " ms");
            SelfTest.Eq("the unsaved text is back after a restart", Restart, _started ? Sci.Text : "");
            SelfTest.Check("it is still marked as unsaved", Cur!.IsDirty && Cur.Path.Length == 0);
            SelfTest.Check("all the tabs are back", _docs.Count == 5, _docs.Count);
            var php = _docs.First(x => x.Name == "browse.php");
            SelfTest.Check("the place in the text too", php.Caret > 0 && php.Encoding.Id == "windows-1251", php.Caret);
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);

        /// <summary>The real keyboard: "Ctrl+D" as a person presses it.</summary>
        static async Task Keys(params byte[] vk)
        {
            foreach (var k in vk) keybd_event(k, 0, 0, IntPtr.Zero);
            foreach (var k in vk.Reverse()) keybd_event(k, 0, 2, IntPtr.Zero);
            await Idle(200);
        }

        public async Task TestAll(string? shots)
        {
            _shots = shots;
            SetTheme("dark");
            var t = new Action<string, bool, object?>(SelfTest.Check);
            void ok(string n, bool c, object? d = null) => t(n, c, d);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            for (int i = 0; i < 100 && !_started; i++) await Task.Delay(100);
            ok("the window and the three Scintilla windows", _started);
            if (!_started) return;
            SelfTest.Note("ready " + StartMs + " ms after the start, screen " + SystemParameters.PrimaryScreenWidth + "x" + SystemParameters.PrimaryScreenHeight);
            Left = 0; Top = 0;
            Width = Math.Min(1440, SystemParameters.WorkArea.Width);
            Height = Math.Min(860, SystemParameters.WorkArea.Height);
            var answers = new List<string>();
            int answer = 1;
            Msg.Auto = q => { answers.Add(q); return answer; };

            // ---------------------------------------------------------- a project to work on
            var dir = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "tracker");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            foreach (var s in new[] { "admin", "include", "languages", "templates", "uploads" }) Directory.CreateDirectory(Path.Combine(dir, s));
            void put(string name, string text, string enc = "utf-8") => File.WriteAllBytes(Path.Combine(dir, name), TextEnc.Get(enc).Encode(text.Replace("\r\n", "\n").Replace("\n", "\r\n")));
            put("browse.php", Php, "windows-1251");
            put("include/functions.php", "<?php\n\nfunction category_name(int $category): string\n{\n    return CATEGORIES[$category] ?? 'Другое';\n}\n");
            put("include/class_torrent.php", "<?php\n\nclass Torrent\n{\n    private int $category = 0;\n\n    public function __construct(int $category)\n    {\n        $this->category = $category;\n    }\n}\n");
            put("include/init.php", "<?php\n$db = new mysqli('localhost', 'user', '', 'tracker');\n");
            put("templates/style.css", "/* Основные цвета */\n:root { --accent: #d4453c; }\n\n.torrent-list .row:hover {\n    background: #f5f6f8;\n    border-left: 3px solid var(--accent);\n}\n");
            put("templates/main.js", "// Поиск по списку\nconst input = document.querySelector('#search');\n\nfunction filterRows(text) {\n    return rows.filter(r => r.name.includes(text));\n}\n\ninput.addEventListener('input', e => filterRows(e.target.value));\n");
            put("update.sql", "-- Новая колонка\nALTER TABLE torrents ADD COLUMN visible TINYINT(1) NOT NULL DEFAULT 1;\nSELECT id, name FROM torrents WHERE seeders > 0 ORDER BY added DESC;\n");
            put("config.json", "{\"name\":\"tracker\",\"per_page\":50,\"debug\":false}");
            foreach (var n in new[] { "announce.php", "details.php", "index.php", "upload.php" }) put(n, "<?php\nrequire_once __DIR__ . '/include/init.php';\n");
            put("readme.txt", "Трекер\n");
            string P(string n) => Path.Combine(dir, n.Replace('/', '\\'));

            SetFolder(dir);
            await Idle();
            ok("folder tree", _tree.Items.Count == 1 && ((TreeViewItem)_tree.Items[0]).Items.Count == 13, ((TreeViewItem)_tree.Items[0]).Items.Count);
            foreach (var k in Items((TreeViewItem)_tree.Items[0]).Take(4)) if (k.Tag is string q && (q.EndsWith("include") || q.EndsWith("templates"))) k.IsExpanded = true;

            // ---------------------------------------------------------- opening
            Open(P("templates/style.css")); Open(P("templates/main.js")); Open(P("update.sql"));
            OpenArgs(new List<string> { "-n22", P("browse.php") });
            await Idle(900);
            var d = Cur!;
            ok("the empty first tab gave its place", _docs.Count == 4, _docs.Count);
            eq("encoding", "windows-1251", d.Encoding.Id);
            eq("line ends", "CrLf", d.Eol.ToString());
            eq("text", Php.Replace("\r\n", "\n"), TextOf(d).Replace("\r\n", "\n"));
            ok("-n22", Sci.CaretLine == 21, Sci.CaretLine + 1);
            ok("PHP highlighting", Sci.Int(M.GetStyleIndexAt, TextByte("function get")) == 121, Sci.Int(M.GetStyleIndexAt, TextByte("function get")));
            ok("PHP comment", Sci.Int(M.GetStyleIndexAt, TextByte("список раздач")) == 124, Sci.Int(M.GetStyleIndexAt, TextByte("список раздач")));
            ok("folding", (Sci.Int(M.GetFoldLevel, 12) & C.SC_FOLDLEVELHEADERFLAG) != 0);
            ok("functions", d.Outline.Any(o => o.Name == "get_torrents"), d.Outline.Count);
            ok("completion words", d.Words.Contains("get_torrents") && d.Words.Contains("leechers"));
            ok("minimap shows the same text", _map.Sci.Length == Sci.Length);
            ok("not changed", !d.IsDirty);
            await Shot("01-dark");

            // ---------------------------------------------------------- keys: through the message loop, as from the keyboard
            _view.FocusEditor();
            await Idle();
            int line = Sci.CaretLine;
            await Press(0x28);
            ok("the Down key reaches the editor", Sci.CaretLine == line + 1, Sci.CaretLine);
            await Press(0x24);
            await Press(0x0D);
            ok("the Enter key", Sci.LineCount == Php.Split('\n').Length + 1);
            Sci.Call(M.Undo);
            ok("undo: saved state again", !d.IsDirty);

            // ---------------------------------------------------------- typing
            var n1 = NewDoc("", "", Languages.Get("php"));
            Sci.Str(M.AddText, 6, "<?php\n");
            TypeText("if (");
            eq("a bracket closes itself", "<?php\nif ()", Sci.Text);
            TypeText("$a)");
            eq("the closing one is typed over", "<?php\nif ($a)", Sci.Text);
            TypeText(" {");
            TypeText("\n");
            eq("a block opens with an indent", "<?php\nif ($a) {\r\n    \r\n}", Sci.Text);
            TypeText("echo '");
            eq("a quote closes itself", "<?php\nif ($a) {\r\n    echo ''\r\n}", Sci.Text);
            ok("a new text is a changed one", n1.IsDirty);
            Sci.Call(M.SetText, 0, 0);
            Sci.ReplaceAllText("<?php\r\n$torrents = 1;\r\n");
            await Idle(700);
            Sci.Call(M.GotoPos, Sci.Length);
            TypeText("tor");
            ok("word completion", Sci.Int(M.AutoCActive) != 0);
            Sci.Call(M.AutoCComplete);
            ok("the word is put in", Sci.Text.EndsWith("torrents"), Sci.Text);
            Sci.ReplaceAllText("в\r\nа\r\nб");
            Run("sortAsc");
            eq("sort lines", "а\r\nб\r\nв", Sci.Text);
            Sci.Call(M.SelectAll);
            Run("upper");
            eq("upper case", "А\r\nБ\r\nВ", Sci.Text);
            Sci.Call(M.Undo);
            eq("one undo step", "а\r\nб\r\nв", Sci.Text);
            Sci.Call(M.GotoPos, 0);
            Run("duplicate"); Run("lineDown");
            eq("duplicate, move", "а\r\nа\r\nб\r\nв", Sci.Text);
            Activate();
            Native.SetForegroundWindow(Hwnd);
            _view.FocusEditor();
            await Idle();
            Sci.ReplaceAllText("ab\r\ncd");
            Sci.Call(M.GotoPos, 0);
            await Keys(0x11, 0x44);
            eq("Ctrl+D from the keyboard", "ab\r\nab\r\ncd", Sci.Text);
            await Keys(0x11, 0x10, 0x4C);
            eq("Ctrl+Shift+L from the keyboard", "ab\r\ncd", Sci.Text);
            await Keys(0x09);
            eq("Tab from the keyboard", "    ab\r\ncd", Sci.Text);
            await Keys(0x11, 0x5A);
            eq("Ctrl+Z from the keyboard", "ab\r\ncd", Sci.Text);
            await Keys(0x11, 0x46);
            ok("Ctrl+F opens the search", _findRow.Visibility == Visibility.Visible && _find.IsKeyboardFocused);
            await Keys(0x43); await Keys(0x44);
            await Idle(300);
            ok("typing goes to the search field", _find.Text == "cd" && Sci.Selected == "cd", _find.Text + " / " + Sci.Selected);
            await Keys(0x1B);
            ok("Esc closes it, back to the text", _findRow.Visibility == Visibility.Collapsed && _view.Focused);
            await Keys(0x11, 0x09);
            ok("Ctrl+Tab", Cur != n1);
            await Keys(0x11, 0x09);
            Show(n1);
            SetLanguage(n1, Languages.Get("js"), true);
            Sci.ReplaceAllText("let a = 1;\r\nlet b = 2;");
            Sci.Call(M.SelectAll);
            Run("comment");
            eq("comment", "// let a = 1;\r\n// let b = 2;", Sci.Text);
            Run("comment");
            eq("uncomment", "let a = 1;\r\nlet b = 2;", Sci.Text);
            Sci.ReplaceAllText("{\"a\":1}");
            Run("jsonFormat");
            eq("JSON", "{\r\n  \"a\": 1\r\n}", Sci.Text);
            Sci.ReplaceAllText("x one x two x");
            Sci.Call(M.SetSel, 0, 1);
            AddNext(); AddNext();
            TypeText("Y");
            eq("three cursors", "Y one Y two Y", Sci.Text);

            // ---------------------------------------------------------- find and replace
            Sci.Call(M.SetSel, 0, 0);
            Sci.ReplaceAllText("Жук, жук и жучок 😀 жук");
            ShowFind(true);
            _find.Text = "жук";
            FindNow();
            ok("find counts", _hits.Count == 3, _hits.Count);
            FindNext(1); FindNext(1);
            eq("find next selects", "жук", Sci.Selected);
            _fWord.IsChecked = _q.Word = true;
            _replace.Text = "кот";
            ok("replace all", ReplaceAll() == 3);
            eq("replaced", "кот, кот и жучок 😀 кот", Sci.Text);
            _q.Word = false; _q.Regex = true;
            _find.Text = "(\\w+), (\\w+)"; _replace.Text = "$2; $1";
            FindNow();
            Sci.Call(M.SetSel, 0, 0);
            ReplaceOne(); ReplaceOne();
            eq("regular expression", "кот; кот и жучок 😀 кот", Sci.Text);
            _q.Regex = false; _fRegex.IsChecked = false; _fWord.IsChecked = false;
            HideFind();

            // ---------------------------------------------------------- saving
            Show(d);
            Sci.Call(M.GotoPos, Sci.LineEnd(21));
            TypeText(" // лимит");
            await Idle(100);
            ok("the tab shows a change", d.IsDirty && d.TabDot!.Visibility == Visibility.Visible);
            ok("the changed line is marked", (Sci.Int(M.MarkerGet, 21) & 1 << C.SC_MARKNUM_HISTORY_MODIFIED) != 0, Sci.Int(M.MarkerGet, 21));
            ok("save", Save(d) && !d.IsDirty);
            ok("saved in the same encoding", TextEnc.Get("windows-1251").Decode(File.ReadAllBytes(d.Path)).Contains("$limit = PER_PAGE; // лимит\r\n"));
            ok("the saved line is marked", (Sci.Int(M.MarkerGet, 21) & 1 << C.SC_MARKNUM_HISTORY_SAVED) != 0, Sci.Int(M.MarkerGet, 21));
            answer = 2;
            Sci.Str(M.InsertText, 0, "日本");
            ok("a character that the encoding has not: asked, not saved", !Save(d) && d.IsDirty && answers.Last().Contains("Windows-1251"));
            Sci.Call(M.Undo);
            ok("undo to the saved text", !d.IsDirty);
            SetEol(d, Eol.Lf);
            ok("line ends", !Sci.Text.Contains("\r") && d.IsDirty);
            Sci.Call(M.Undo);
            SetEol(d, Eol.CrLf);

            // another program changes the file
            await Task.Delay(50);
            File.WriteAllBytes(P("update.sql"), Encoding.UTF8.GetBytes("SELECT 2;\r\n"));
            File.SetLastWriteTimeUtc(P("update.sql"), DateTime.UtcNow.AddSeconds(5));
            CheckDisk();
            var sql = _docs.First(x => x.Name == "update.sql");
            ok("a change on the disk is noticed", _infos.Children.Count >= 1);
            Reload(sql, sql.Encoding);
            eq("reload", "SELECT 2;\r\n", TextOf(sql));
            ok("reloaded = not changed", !sql.IsDirty);
            _infos.Children.Clear();

            // ---------------------------------------------------------- session
            Show(n1);
            Sci.ReplaceAllText("несохранённый текст");
            ToggleMark(0);
            SaveSession(false);
            var ses = SessionData.Load();
            ok("session: tabs", ses.Tabs.Count == _docs.Count && ses.Tabs[ses.Active].Title == n1.Title, ses.Tabs.Count);
            eq("session: the unsaved text", "несохранённый текст", SessionData.ReadBackup(ses.Tabs[ses.Active].Backup) ?? "(none)");
            ok("session: bookmarks", ses.Tabs[ses.Active].Marks.SequenceEqual(new[] { 0 }));
            // as after a new start: the tab comes from the session, its text from the backup
            answer = 1;
            var saved = ses.Tabs[ses.Active];
            var copy = new Doc { Title = "restored", Backup = "copy.txt", ForcedDirty = true, Marks = saved.Marks };
            SessionData.WriteBackup("copy.txt", "после запуска");
            AddTab(copy, _docs.Count);
            Show(copy);
            ok("restored text is an unsaved one", Sci.Text == "после запуска" && copy.IsDirty && MarksOf(Sci).Count == 1);
            CloseDoc(copy);
            CloseDoc(n1);
            ok("closing asks about unsaved texts", answers.Count(a => a.Contains("Сохранить изменения")) == 2, answers.Count);

            // ---------------------------------------------------------- mistakes
            var bad = NewDoc("", "", Languages.Get("php"));
            Sci.ReplaceAllText("<?php\r\n// Список\r\n$a = 1\r\n$b = 2;\r\n");
            for (int i = 0; i < 60 && bad.CheckedVersion != bad.Version && !(_tools.TryGetValue("php", out var none) && none.Length == 0); i++) await Task.Delay(200);
            SelfTest.Note("php: " + (_tools.TryGetValue("php", out var php) ? php + " " + Checks.VersionOf(php) : "not looked for"));
            ok("PHP: a mistake is found", bad.Problems.Count == 1 && bad.Problems[0].Line == 4, _stErr.Text + " / " + bad.Problems.FirstOrDefault()?.Message);
            ok("it is underlined and marked", Sci.Int(M.IndicatorValueAt, EditorStyle.IndError, Sci.LineStart(3)) != 0 && (Sci.Int(M.MarkerGet, 3) & 1 << EditorStyle.MarkError) != 0);
            Sci.Call(M.GotoPos, 0);
            NextProblem(1);
            ok("F8 goes there with an explanation", Sci.CaretLine == 3 && Sci.Int(M.CallTipActive) != 0);
            await Shot("09-dark-error-php");
            Sci.ReplaceAllText("<?php\r\n// Список\r\n$a = 1;\r\n$b = 2;\r\n");
            for (int i = 0; i < 60 && bad.CheckedVersion != bad.Version; i++) await Task.Delay(200);
            ok("corrected: the mark goes", bad.Problems.Count == 0 && (Sci.Int(M.MarkerGet, 3) & 1 << EditorStyle.MarkError) == 0, _stErr.Text);
            for (int i = 0; i < 3; i++)
            {
                if (i == 2) { SetTheme("light"); await Idle(); SetTheme("dark"); }
                Sci.ReplaceAllText(string.Concat(Enumerable.Repeat("$a = 1;\r\n", new[] { 300, 5, 90 }[i])));
                await Idle(500);
                ok("the scroll bar is dark (" + i + ")", BarBrightness() < 110, BarBrightness());
            }
            await Shot("10-scrollbar");
            SetLanguage(bad, Languages.Get("json"), true);
            Sci.ReplaceAllText("{\r\n  \"a\": 1\r\n  \"b\": 2\r\n}");
            for (int i = 0; i < 60 && bad.CheckedVersion != bad.Version; i++) await Task.Delay(200);
            ok("JSON: a mistake is found", bad.Problems.Count == 1 && bad.Problems[0].Line == 3, bad.Problems.FirstOrDefault()?.Message);
            S.CheckErrors = false;
            CheckAgain();
            ok("switched off: no marks", Sci.Int(M.MarkerNext, 0, 1 << EditorStyle.MarkError) < 0 && _errButton.Visibility != Visibility.Visible);
            S.CheckErrors = true;
            CheckAgain();
            CloseDoc(bad);

            // ---------------------------------------------------------- in files
            Show(d);
            _ffText.Text = "$category";
            _ffMasks.Text = "*.php";
            _ffTabs.IsChecked = false;
            await FindFiles();
            ok("find in files", _ffHits.Select(h => Path.GetFileName(h.Path)).Distinct().Count() == 3, _resTitle.Text);
            OpenHit(_ffHits.First(h => h.Path.EndsWith("class_torrent.php")), true);
            eq("a result opens its place", "$category", Sci.Selected);
            answer = 0;
            _ffText.Text = "per_page"; _ffWith.Text = "page_size"; _ffMasks.Text = "*.json";
            await ReplaceFiles();
            ok("replace in files", File.ReadAllText(P("config.json")).Contains("page_size"), _resTitle.Text);
            _infos.Children.Clear();
            CloseDoc(Cur!);

            // ---------------------------------------------------------- pictures, split, themes
            Show(d);
            _ffText.Text = "$category"; _ffMasks.Text = "*.php";
            await FindFiles();
            S.SideView = "folder";
            ShowSide();
            ShowFind(false);
            _find.Text = "$category";
            FindNow();
            Sci.GoToLine(21);
            Sci.Call(M.SetFirstVisibleLine, 0);
            await Shot("02-dark-search");
            foreach (var th in ThemeDef.All) { SetTheme(th.Id); await Shot("theme-" + th.Id); }
            ok("every theme is applied", Ui.Theme.Id == ThemeDef.All.Last().Id);
            HideFind();
            HideResults();
            SetTheme("light");
            S.ClassicBars = true;
            RefreshBars();
            await Shot("03-light-classic");
            S.ClassicBars = false;
            RefreshBars();
            SetTheme("dark");
            Run("split");
            await Idle();
            ok("split: two texts", _split && _ed2.Doc != null && _ed2.Doc != d);
            S.SideView = "outline";
            ShowSide();
            await Shot("04-dark-split");
            _ed2.FocusEditor();
            await Idle();
            ok("the focused half is the current one", _view == _ed2);
            Run("split");
            ok("one window again", !_split && Cur != null && _ed2.Doc == null);
            S.SideView = "search";
            ShowSide();
            Show(d);
            foreach (var x in new[] { true, false })
            {
                var m = MenuOf(x ? MainMenu().Cast<object>().Concat(List("- settings update about exit")) : LanguageItems());
                m.PlacementTarget = this;
                m.Placement = PlacementMode.Relative;
                m.HorizontalOffset = x ? 10 : 320;
                m.VerticalOffset = 88;
                m.IsOpen = true;
                await Shot(x ? "05-dark-menu" : "06-dark-languages");
                m.IsOpen = false;
            }
            var edit = MainMenu().ToList()[1];
            edit.IsSubmenuOpen = true;
            S.SideView = "folder";
            ShowSide();
            var set = new SettingsWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 300, Top = 20 };
            set.Show();
            ok("settings window", set.IsVisible);
            await Shot("07-dark-settings");
            set.Close();
            S.Language = "en";
            ApplyLanguage();
            SetTheme("light");
            await Shot("08-light-english");
            ok("English", _cmd["open"].Title == "Open…" && _tabScroll.Parent != null);
            S.Language = "ru";
            ApplyLanguage();

            // ---------------------------------------------------------- a big text
            var big = new StringBuilder();
            for (int i = 0; i < 400000; i++) big.Append("INSERT INTO torrents (id, name) VALUES (").Append(i).Append(", 'Раздача ").Append(i).Append("');\r\n");
            File.WriteAllText(P("dump.sql"), big.ToString(), new UTF8Encoding(false));
            var sw = Stopwatch.StartNew();
            var b = Open(P("dump.sql"))!;
            SelfTest.Note("a file of " + (new FileInfo(b.Path).Length >> 20) + " MB opens in " + sw.ElapsedMilliseconds + " ms");
            ok("a big file", Sci.LineCount == 400001 && sw.ElapsedMilliseconds < 15000, sw.ElapsedMilliseconds);
            Sci.GoToLine(399999);
            ok("to the end", Sci.CaretLine == 399999);
            CloseDoc(b);
            SelfTest.Note("memory " + (Process.GetCurrentProcess().PrivateMemorySize64 >> 20) + " MB");
            ok("nothing is left open by mistake", _docs.Count == 4, _docs.Count);

            // closed like by the user; --starttest looks at what comes back
            NewDoc();
            Sci.ReplaceAllText(Restart);
            int asked = answers.Count;
            OnClosing(null, new System.ComponentModel.CancelEventArgs());
            ok("closing asks nothing", _closing && answers.Count == asked);
        }

        int TextByte(string part) => new Utf8Map(Sci.Text).ToByte(Sci.Text.IndexOf(part, StringComparison.Ordinal));

        const string Php = @"<?php
/**
 * ArtCore Tracker - список раздач
 * Фильтр по категории, поиск и постраничный вывод
 */
declare(strict_types=1);

require_once __DIR__ . '/include/init.php';

const PER_PAGE = 50;

function get_torrents(mysqli $db, int $category, int $page): array
{
    $offset = max(0, $page - 1) * PER_PAGE;
    $sql = ""SELECT id, name, size, seeders, leechers
            FROM torrents
            WHERE category = ? AND visible = 1
            ORDER BY added DESC
            LIMIT ?, ?"";

    $stmt = $db->prepare($sql);
    $limit = PER_PAGE;
    $stmt->bind_param('iii', $category, $offset, $limit);
    $stmt->execute();

    return $stmt->get_result()->fetch_all(MYSQLI_ASSOC);
}

$category = (int)($_GET['cat'] ?? 0);
$page     = (int)($_GET['page'] ?? 1);
$torrents = get_torrents($db, $category, $page);

foreach ($torrents as $row) {
    $name = htmlspecialchars($row['name'], ENT_QUOTES);

    if ($row['seeders'] === 0) {
        // раздача без сидов - показать серым
        echo render_row($name, $row, 'is-dead');
        continue;
    }

    echo render_row($name, $row);
}
";
    }
}
