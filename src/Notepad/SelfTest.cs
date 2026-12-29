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
            // as it goes: a program that hangs or falls leaves what it had done
            try { File.WriteAllText(LogFile, Log.ToString()); } catch (IOException) { }
        }

        static readonly string LogFile = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest.txt");

        public static void Eq(string name, string expected, string got) => Check(name, expected == got, expected == got ? null : "expected <" + expected + "> got <" + got + ">");

        /// <summary>Only the part for the window (--part35): a quick look while working on it.</summary>
        public static bool OnlyWindow;
        /// <summary>Only the part for 3.9 (--part39).</summary>
        public static bool Only39, Only40, Only41;

        public static async void Run(MainWindow w, string? shots, bool quick)
        {
            var file = LogFile;
            var dog = new System.Threading.Timer(_ => { File.WriteAllText(file, Log + "FAIL  not finished in time"); Environment.Exit(3); }, null, 600000, -1);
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
        int answer = 1;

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
            // the older parts count lines on the screen: the hints of 4.0 have a part of their own
            S.Lens = S.ParamHints = false;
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
            answer = 1;
            answers_ = answers;
            Msg.Auto = q => { answers.Add(q); return answer; };

            // ---------------------------------------------------------- a project to work on
            var dir = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "tracker");
            if (Directory.Exists(dir)) { foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(dir, true); }
            foreach (var s in new[] { "admin", "include", "languages", "templates", "uploads" }) Directory.CreateDirectory(Path.Combine(dir, s));
            void put(string name, string text, string enc = "utf-8") => File.WriteAllBytes(Path.Combine(dir, name), TextEnc.Get(enc).Encode(text.Replace("\r\n", "\n").Replace("\n", "\r\n")));
            put("browse.php", PhpSample, "windows-1251");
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
            if (SelfTest.Only39) { Open(P("browse.php")); await Test39(dir); return; }
            if (SelfTest.Only41) { Open(P("browse.php")); await Test41(dir); return; }
            if (SelfTest.Only40) { Open(P("browse.php")); await Test40(dir); return; }
            if (SelfTest.OnlyWindow) { Open(P("browse.php")); await TestCode(dir); if (Environment.GetEnvironmentVariable("ACN_CODE") == null) await TestWindow(dir); return; }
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
            eq("text", PhpSample.Replace("\r\n", "\n"), TextOf(d).Replace("\r\n", "\n"));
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
            ok("the Enter key", Sci.LineCount == PhpSample.Split('\n').Length + 1);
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
            await Idle(300);
            ok("Ctrl+F opens the find window", _findWin != null && _findWin.IsActive && _findWin.What.IsKeyboardFocused);
            await Keys(0x43); await Keys(0x44); await Keys(0x0D);
            await Idle(300);
            ok("typing goes to the window, Enter finds", _findWin?.What.Text == "cd" && Sci.Selected == "cd", _findWin?.What.Text + " / " + Sci.Selected);
            await Keys(0x1B);
            await Idle(300);
            ok("Esc closes the window, back to the text", _findWin == null && _view.Focused);
            // the bar over the text, for those who choose it
            S.FindWindow = false;
            Sci.Select(0, 0);
            await Keys(0x11, 0x46);
            ok("Ctrl+F opens the bar", _findRow.Visibility == Visibility.Visible && _find.IsKeyboardFocused);
            await Keys(0x43); await Keys(0x44);
            await Idle(300);
            ok("typing goes to the search field", _find.Text == "cd" && Sci.Selected == "cd", _find.Text + " / " + Sci.Selected);
            await Keys(0x1B);
            ok("Esc closes it, back to the text", _findRow.Visibility == Visibility.Collapsed && _view.Focused);
            S.FindWindow = true;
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

            // ---------------------------------------------------------- 2.0: snippets, macros, colours, PHP
            var n2 = NewDoc("", "", Languages.Get("php"));
            Sci.ReplaceAllText("<?php\r\n");
            Sci.Call(M.Colourise, 0, -1);
            Sci.Call(M.GotoPos, Sci.Length);
            TypeText("forek");
            Sci.Call(M.AutoCCancel);
            await Press(0x09);
            eq("a snippet: the first field is selected", "items", Sci.Selected);
            TypeText("rows");
            Sci.Call(M.AutoCCancel);
            await Press(0x09);
            eq("Tab goes to the second", "key", Sci.Selected);
            TypeText("k");
            await Press(0x09); TypeText("v"); await Press(0x09); TypeText("x();");
            eq("the snippet is filled in", "<?php\r\nforeach ($rows as $k => $v) {\r\n    x();\r\n}", Sci.Text);
            Sci.ReplaceAllText("<?php\r\n");
            Sci.Call(M.GotoPos, Sci.Length);
            TypeText("for");
            Sci.Call(M.AutoCCancel);
            await Press(0x09);
            TypeText("n");
            ok("copies of a field are typed together", Sci.Text.Contains("for ($n = 0; $n < count; $n++)"), Sci.Text);
            _fields = null;

            Sci.ReplaceAllText("a\r\nb\r\nc\r\nd");
            Sci.Call(M.GotoPos, 0);
            Run("macroRecord");
            TypeText("- ");
            Sci.Call(M.LineEnd);
            TypeText(";");
            Sci.Call(M.LineDown);
            Sci.Call(M.Home);
            Run("macroRecord");
            SelfTest.Note("macro: " + string.Join(", ", _macro.Select(m => m.Command + m.Message + m.Text)));
            Run("macroPlay");
            eq("a macro is repeated", "- a;\r\n- b;\r\nc\r\nd", Sci.Text);
            Run("macroEnd");
            ok("to the end of the text", Sci.Text.StartsWith("- a;\r\n- b;\r\n- c;\r\n"), Sci.Text);
            Sci.Call(M.Undo);
            eq("undone at once", "- a;\r\n- b;\r\nc\r\nd", Sci.Text);

            Sci.ReplaceAllText("<?php\r\n$c = '#d4453c';\r\n$x = ");
            await Idle(800);
            ok("a colour is shown", Sci.Int(M.IndicatorValueAt, EditorStyle.IndColor, Sci.LineStart(1) + 7) != 0);
            Sci.Call(M.GotoPos, Sci.LineStart(1) + 8);
            ok("the colour under the cursor", ColorHere()?.rgb == 0xd4453c);
            Sci.Call(M.GotoPos, Sci.Length);
            Sci.Call(M.Colourise, 0, -1);
            TypeText("str_replace(");
            ok("the parameters of a function", _tip && Sci.Int(M.CallTipActive) != 0);
            TypeText("'a', ");
            ok("they stay for the second one", _tip);
            await Shot("11-dark-parameters");
            ok("functions of the installed PHP", Php.Count > 1500 && Php.Get("array_first") != null == Checks.VersionOf(_tools["php"]).StartsWith("8.5"), Php.Count);
            CloseTip();
            Sci.ReplaceAllText("<?php\r\nfunction f() {\r\n    $total = 1;\r\n    return $totl;\r\n}\r\n");
            for (int i = 0; i < 60 && n2.CheckedVersion != n2.Version; i++) await Task.Delay(200);
            ok("a misprint in a variable", n2.Problems.Count == 2 && n2.Problems.All(p => p.Warning) && n2.Problems.Any(p => p.Line == 4 && p.Message.Contains("$totl")) && n2.Problems.Any(p => p.Line == 3 && p.Message.Contains("$total")), string.Join(" | ", n2.Problems.Select(p => p.Line + " " + p.Message)));
            SetLanguage(n2, Languages.Get("markdown"), true);
            Sci.ReplaceAllText("# ArtCore Notepad\r\n\r\nТекст **жирный**, *курсив*, `код` и [ссылка](readme.txt).\r\n\r\n- [x] сравнение\r\n- [ ] ещё\r\n\r\n| Функция | Клавиша |\r\n|---|:-:|\r\n| Найти | Ctrl+F |\r\n\r\n> Цитата\r\n\r\n```php\r\necho 1;\r\n```\r\n");
            Run("preview");
            await Idle(700);
            ok("the Markdown preview", _md != null && _mdLines.Count == 6, _mdLines.Count);
            await Shot("12-dark-markdown");
            Run("preview");
            ok("the preview is closed", _md == null);
            answer = 1;
            CloseDoc(n2);

            Show(d);
            var pd = ((System.Windows.Documents.IDocumentPaginatorSource)PrintDocument(794, 1123)).DocumentPaginator;
            pd.ComputePageCount();
            ok("the pages for the printer", pd.PageCount == 1, pd.PageCount);
            ok("coloured HTML", Html(true).Contains("<span style=\"color:#1a4fc0\">function</span>"));

            int nl = Sci.LineCount;
            Open(P("details.php"));
            Sci.ReplaceAllText("<?php\r\necho category_name(1);\r\n");
            Sci.Call(M.GotoPos, Sci.LineStart(1) + 8);
            GoToDefinition();
            for (int i = 0; i < 40 && Cur!.Name != "functions.php"; i++) await Task.Delay(100);
            ok("F12 goes to the declaration", Cur!.Name == "functions.php" && Sci.CaretLine == 2, Cur.Name + ":" + (Sci.CaretLine + 1));
            GoBack();
            ok("and back", Cur!.Name == "details.php" && Sci.CaretLine == 1, Cur.Name);
            File.WriteAllText(P("admin/broken.php"), "<?php\necho 1\necho 2;\n");
            await CheckFolder();
            ok("the whole folder is checked", _ffHits.Any(h => h.Path.EndsWith("broken.php") && h.Line == 3 && h.Text.StartsWith("✕")), _resTitle.Text);
            File.Delete(P("admin/broken.php"));

            // ---------------------------------------------------------- history, comparing
            Save(Cur);
            S.SideView = "history"; S.SidePanel = true;
            ShowSide();
            await Idle(400);
            ok("the version before the save is kept", FileHistory.List(Cur.Path).Count == 1 && _history.Items.Count >= 2, _history.Items.Count);
            var old = TextFile.FromBytes(FileHistory.Read(FileHistory.List(Cur.Path)[0])).Text;
            Compare(new CompareSide("старая", "<?php\r\n// одна\r\necho 1;\r\n" + PhpSample, Cur.Lang), new CompareSide("новая", "<?php\r\necho 2;\r\n" + PhpSample.Replace("PER_PAGE", "LIMIT"), Cur.Lang, t1 => old = t1));
            await Idle(900);
            ok("comparing", _compare!.Differences == 4, _compare.Differences);
            if (_shots != null)
            {
                _compare.Left = 0; _compare.Top = 0;
                await Idle(500);
                var keep = Hwnd; Hwnd = new System.Windows.Interop.WindowInteropHelper(_compare).Handle;
                await Shot("13-dark-compare");
                Hwnd = keep;
            }
            _compare.Take(0);
            ok("a difference is taken over", _compare.Differences == 3 && old.StartsWith("<?php\r\n// одна\r\necho 1;"), _compare.Differences);
            _compare.Close();
            CloseDoc(Cur);
            CloseDoc(_docs.First(x => x.Name == "functions.php"));

            // ---------------------------------------------------------- git
            S.SideView = "git";
            if (Git.Exe.Length == 0) SelfTest.Note("no git here");
            else
            {
                ShowSide();
                await Idle(400);
                ok("a folder without git", _gitForm.Visibility != Visibility.Visible);
                await Git.Run(dir, "", "init", "-q", "-b", "main");
                await Git.Run(dir, "", "config", "user.name", "Тест");
                await Git.Run(dir, "", "config", "user.email", "test@example.com");
                await LoadGit();
                int all = _git.Files.Count;
                ok("new files are listed", all >= 12 && _git.Branch == "main", all);
                _gitOff.Add("readme.txt");
                _gitMessage.Text = "Первый коммит";
                await Commit();
                ok("a commit without the unticked file", _git.Files.Count == 1 && _git.Files[0].Path == "readme.txt", string.Join(" ", _git.Files.Select(f => f.Path)));
                File.AppendAllText(P("index.php"), "// новое\n");
                File.Move(P("upload.php"), P("загрузка файла.php"));
                await LoadGit();
                await Shot("14-dark-git");
                _gitOff.Clear();
                _gitMessage.Text = "Второй \"коммит\"";
                await Commit();
                ok("changed, moved and Russian names", _git.Files.Count == 0, string.Join(" ", _git.Files.Select(f => f.State + f.Path)) + _infos.Children.Count);
                Open(P("index.php"));
                S.SideView = "history";
                ShowSide();
                await Idle(900);
                ok("the commits of a file", _history.Items.Count == 5, _history.Items.Count);
                CloseDoc(Cur!);
            }
            _infos.Children.Clear();

            // ---------------------------------------------------------- servers (started by the CI beside the program)
            S.SideView = "server";
            ShowSide();
            foreach (var kind in new[] { "ftp", "ftps", "sftp" })
            {
                if (!int.TryParse(Environment.GetEnvironmentVariable("ACN_" + kind.ToUpperInvariant()), out var port)) { SelfTest.Note("no " + kind + " server here"); continue; }
                var site = new RemoteSite { Id = "test" + kind, Name = "Мой трекер (" + kind + ")", Protocol = kind, Host = "127.0.0.1", Port = port, User = kind == "sftp" ? Environment.GetEnvironmentVariable("ACN_SFTP_USER") ?? "" : "user",
                    Secret = kind == "sftp" ? "" : ServerLink.Hide("пароль1"), KeyFile = kind == "sftp" ? Environment.GetEnvironmentVariable("ACN_SFTP_KEY") ?? "" : "", Folder = kind == "sftp" ? Environment.GetEnvironmentVariable("ACN_SFTP_DIR") ?? "/" : "/" };
                Sites.Add(site);
                S.Server = site.Id;
                SaveSites();
                FillSites();
                answer = 0;
                int asks = answers.Count;
                var f = RemoteSite.Join(site.Folder, "index.php");
                try
                {
                    await Link(site).Do(c => { c.Write(f, TextEnc.Get("windows-1251").Encode("<?php\r\n// Сервер\r\n")); c.Write(RemoteSite.Join(site.Folder, "style.css"), new byte[] { 65 }); });
                    ok(kind + ": the key or certificate is asked about once", answers.Count - asks == (kind == "ftp" ? 0 : 1) && (kind == "ftp" || site.Trusted.Length > 20), answers.Count - asks);
                    LoadServer();
                    for (int i = 0; i < 50 && ((TreeViewItem)_serverTree.Items[0]).Items.Count < 2; i++) await Task.Delay(100);
                    ok(kind + ": the list of files", Items((TreeViewItem)_serverTree.Items[0]).Any(x => ((RemoteItem)x.Tag).Name == "index.php"));
                    await OpenRemote(site, (await Link(site).Do(c => c.Stat(f)))!);
                    var rd = Cur!;
                    ok(kind + ": opened", rd.Remote != null && rd.Name == "index.php" && rd.Encoding.Id == "windows-1251" && Sci.Text.Contains("Сервер"), rd.Name);
                    Sci.Str(M.AppendText, 2, ";;");
                    Save(rd);
                    for (int i = 0; i < 80 && rd.Remote!.Waiting; i++) await Task.Delay(100);
                    ok(kind + ": saved to the server", (await Link(site).Do(c => c.Read(f))).Length == rd.Encoding.Encode(TextOf(rd)).Length && TextOf(rd).EndsWith(";;"));
                    if (kind == "ftp") await Shot("15-dark-server");
                    await Task.Delay(1100);
                    await Link(site).Do(c => c.Write(f, new byte[] { 66, 66 }));
                    Sci.Str(M.AppendText, 1, "!");
                    _infos.Children.Clear();
                    Save(rd);
                    for (int i = 0; i < 50 && _infos.Children.Count == 0; i++) await Task.Delay(100);
                    ok(kind + ": somebody else's change is not overwritten", rd.Remote!.Waiting && _infos.Children.Count == 1 && (await Link(site).Do(c => c.Read(f))).Length == 2);
                    await SendRemote(rd, true);
                    ok(kind + ": overwritten when the user says so", !rd.Remote.Waiting && (await Link(site).Do(c => c.Read(f))).Length > 10);
                    ok(kind + ": kept in the session", RemoteFile.Parse(ToSession(rd).Remote)!.Path == f);
                    CloseDoc(rd);
                }
                catch (RemoteException ex) { ok(kind + " server", false, ex); }
                _infos.Children.Clear();
            }
            answer = 1;
            S.SideView = "folder";
            ShowSide();

            await Test3(dir, d);
            await Test31(dir, d);
            await Test32(dir, _docs.First(x => x.Name == "browse.php"));
            await Test34(dir);
            await TestWindow(dir);
            await TestCode(dir);
            await Test39(dir);
            await Test40(dir);
            await Test41(dir);
            await Test42(dir);
            d = _docs.First(x => x.Name == "browse.php");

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
            var set = ShowSettings();
            await Idle(300);
            ok("the settings in a tab", Cur!.Page == "settings" && set.IsVisible && set.Shown.Count == SettingsList.All.Count && !_ed1.IsVisible, set.Shown.Count);
            await Shot("07-dark-settings");
            set.GoTo("AiUrl");
            await Shot("28-dark-settings-model");
            CloseDoc(Cur!);
            ok("back to the text", Cur!.Page.Length == 0 && _view.IsVisible);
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

        static async Task<bool> Wait(Func<bool> f, int ms = 15000)
        {
            for (int i = 0; i < ms / 50; i++) { if (f()) return true; await Task.Delay(50); }
            return f();
        }

        static Task<string> Get(string url) => Task.Run(() => { try { using (var w = new System.Net.WebClient { Encoding = Encoding.UTF8, Proxy = null }) return w.DownloadString(url); } catch (System.Net.WebException ex) { return "! " + ex.Message; } });

        async Task Test3(string dir, Doc d)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            SetFolder(dir);
            Directory.CreateDirectory(Path.Combine(dir, "v3"));
            string P(string n) => Path.Combine(dir, "v3", n);
            void put(string n, string t) => File.WriteAllText(P(n), t.Replace("\n", "\r\n"), new UTF8Encoding(false));

            // ---------------------------------------------------------- the list of commands and files
            // the console window of a server of the CI may stand in front
            Topmost = true;
            Show(d);
            Activate();
            Native.SetForegroundWindow(Hwnd);
            _view.FocusEditor();
            await Idle();
            await Keys(0x11, 0x50);
            await Wait(() => _palette != null && _files.Count > 10);
            ok("Ctrl+P opens the list of files", _palette != null && _files.Count > 10, _files.Count);
            if (_palette != null)
            {
                _palette.Box.Text = "clator";
                await Idle(100);
                eq("a file by a few letters", "class_torrent.php", (_palette.List.SelectedItem as PaletteItem)?.Title ?? "-");
                await Shot("20-dark-quick-open");
                _palette.Box.Text = "@get";
                await Idle(100);
                eq("a function of the text", "get_torrents", (_palette.List.SelectedItem as PaletteItem)?.Title.Split('(')[0] ?? "-");
                _palette.Box.Text = ":7";
                await Idle(100);
                _palette.Press(System.Windows.Input.Key.Enter);
                await Idle();
                ok("a line", _palette == null && Sci.CaretLine == 6, Sci.CaretLine);
            }
            await Keys(0x70);
            await Idle();
            if (_palette != null)
            {
                _palette.Box.Text = ">" + Fuzzy.OtherLayout("терминал");
                await Idle(100);
                var first = (_palette.List.SelectedItem as PaletteItem)?.Title ?? "-";
                ok("a command typed in the wrong layout", first.ToLower().Contains("терминал"), first);
                _palette.Box.Text = ">тема";
                await Idle(100);
                await Shot("21-dark-commands");
                _palette.Press(System.Windows.Input.Key.Escape);
            }
            else ok("F1 opens the list of commands", false);
            await Idle();

            // ---------------------------------------------------------- headers at the top, brackets, the author
            Show(d);
            Sci.Call(M.SetFirstVisibleLine, 17);
            await Idle(400);
            ok("the header of the function stays at the top", _stickyLines.Count == 1 && Sci.LineText(_stickyLines[0]).StartsWith("function get_torrents") && _sticky.Visibility == Visibility.Visible && _sticky.Sci.Text.StartsWith("function get_torrents"), string.Join(",", _stickyLines) + " " + _sticky.Sci.Text);
            int br = TextByte("get_torrents($db, $category, $page);") + 12;
            ok("brackets have their colours", Sci.Int(M.IndicatorValueAt, EditorStyle.IndBracket, br) != 0);
            ok("not in strings", Sci.Int(M.IndicatorValueAt, EditorStyle.IndBracket, TextByte("ORDER BY")) == 0);
            if (Git.Exe.Length > 0)
            {
                S.SideView = "git";
                await LoadGit();
                S.SideView = "folder";
                ShowSide();
                Sci.Call(M.GotoPos, Sci.LineStart(22));
                var got = await Wait(() => _noteDoc == d && _noteLine == 22, 8000);
                ok("the author of the line", got && d.Blame != null && d.Blame[22].Author == "Тест", d.Blame?.Count + " " + _noRepo.Count + " " + _noteLine + " " + (d.Blame?.Count > 22 ? d.Blame[22].Author : ""));
            }
            await Shot("22-dark-sticky");
            Run("sticky");
            ok("the header is switched off", _sticky.Visibility != Visibility.Visible);
            Run("sticky");

            // ---------------------------------------------------------- Emmet, format
            var h = NewDoc("", "", Languages.Get("html"));
            TypeText("ul>li.item$*2");
            await Press(0x09);
            eq("Emmet", "<ul>|    <li class=\"item1\"></li>|    <li class=\"item2\"></li>|</ul>", Sci.Text.Replace("\r\n", "|"));
            TypeText("А");
            await Press(0x09);
            TypeText("Б");
            ok("Emmet: the fields", Sci.Text.Contains("item1\">А<") && Sci.Text.Contains("item2\">Б<"), Sci.Text);
            _fields = null;
            SetLanguage(h, Languages.Get("css"), true);
            Sci.ReplaceAllText("a {\r\n    m10-a\r\n}");
            Sci.Call(M.GotoPos, Sci.LineEnd(1));
            await Press(0x09);
            eq("Emmet for CSS", "a {|    margin: 10px auto;|}", Sci.Text.Replace("\r\n", "|"));
            SetLanguage(h, Languages.Get("php"), true);
            Sci.ReplaceAllText("<?php\r\nif($a==1){\r\nf($a,$b);\r\n}else{\r\ng();\r\n}");
            ToggleMark(4);
            Run("format");
            eq("format", "<?php|if ($a == 1) {|    f($a, $b);|} else {|    g();|}", Sci.Text.Replace("\r\n", "|"));
            ok("the bookmark stays", MarksOf(Sci).SequenceEqual(new[] { 4 }));
            Sci.Call(M.Undo);
            ok("one undo step", Sci.Text.Contains("if($a==1){"));
            Sci.ReplaceAllText("");
            answer = 1;

            // ---------------------------------------------------------- rename
            put("lib.php", "<?php\nfunction price_of($item, $count)\n{\n    $sum = $item['price'] * $count;\n    return $sum;\n}\n");
            put("use.php", "<?php\nrequire 'lib.php';\necho price_of(['price' => 2], 3);\nusort($a, 'price_of');\n");
            var lib = Open(P("lib.php"))!;
            Sci.Call(M.GotoPos, TextByte("price_of") + 3);
            RenameWindow? seen = null;
            AutoName = _ => "cost_of";
            AutoRename = w => { seen = w; return w.Rows.Where(r => r.box.IsChecked == true).Select(r => r.o).ToList(); };
            await RenameSymbol();
            ok("rename: the list", seen != null && seen.Rows.Count == 3 && seen.Rows.Count(r => r.box.IsChecked != true) == 1, seen?.Rows.Count);
            ok("rename: the open text, with undo", Sci.Text.Contains("function cost_of(") && lib.IsDirty);
            eq("rename: the other file on the disk", "<?php|require 'lib.php';|echo cost_of(['price' => 2], 3);|usort($a, 'price_of');|", File.ReadAllText(P("use.php")).Replace("\r\n", "|"));
            Sci.Call(M.GotoPos, TextByte("$sum") + 2);
            AutoName = _ => "$total";
            AutoRename = w =>
            {
                w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = 300; w.Top = 120;
                w.Show(); w.UpdateLayout();
                seen = w;
                return w.Rows.Select(r => r.o).ToList();
            };
            await RenameSymbol();
            ok("rename a variable", Sci.Text.Contains("$total = $item") && Sci.Text.Contains("return $total;"), Sci.Text);
            await Idle(1500);
            await Shot("23-dark-rename");
            seen!.Close();
            AutoName = null; AutoRename = null;
            Save(lib);

            // ---------------------------------------------------------- the terminal
            HideResults();
            Run("terminal");
            ok("a terminal", _terms.Count == 1 && _bottom == "terminal");
            if (_terms.Count == 1)
            {
                var t = _term!;
                ok("the shell answers", await Wait(() => t.Screen.ScreenText().Contains("PS "), 40000), t.Screen.ScreenText());
                ok("in the folder of the project", t.Screen.ScreenText().Replace("\n", "").Contains("tracker"), t.Screen.ScreenText());
                t.Send("Write-Host 'Привет, терминал' -ForegroundColor Green; 6*7\r");
                ok("commands, Russian, colours", await Wait(() => t.Screen.ScreenText().Split('\n').Any(l => l.Trim() == "42") && t.Screen.ScreenText().Contains("\nПривет, терминал")), t.Screen.ScreenText());
                Activate();
                Native.SetForegroundWindow(Hwnd);
                t.TakeFocus();
                await Idle();
                var before = Sci.Text;
                await Keys(0x39); await Keys(0xBD); await Keys(0x31); await Keys(0x0D);
                ok("the keyboard goes to the terminal", await Wait(() => t.Screen.ScreenText().Split('\n').Any(l => l.Trim() == "8"), 6000) && Sci.Text == before, t.Screen.ScreenText());
                if (Git.Exe.Length > 0) { t.Send("git log --oneline --color -3\r"); await Idle(1200); }
                await Shot("24-dark-terminal");
                SetTheme("light");
                await Shot("25-light-terminal");
                SetTheme("dark");
                NewTerminal("cmd");
                var c = _term!;
                ok("a second one, cmd", _terms.Count == 2 && await Wait(() => c.Screen.ScreenText().Contains(">")), c.Screen.ScreenText());
                c.Send("exit\r");
                ok("exit closes its tab", await Wait(() => _terms.Count == 1), _terms.Count);
                CloseTerminal(t);
                ok("the panel closes with the last one", _terms.Count == 0 && _results.Visibility != Visibility.Visible);
            }

            // ---------------------------------------------------------- the site and the debugger
            put("page.php", "<?php\nfunction total(array $rows, string $name)\n{\n    $sum = 0;\n    foreach ($rows as $row) {\n        $sum += $row['price'];\n    }\n    return $name . ': ' . $sum;\n}\n\n$goods = [['id' => 1, 'price' => 10], ['id' => 2, 'price' => 32]];\necho total($goods, $_GET['name'] ?? 'Итого');\n");
            var pg = Open(P("page.php"))!;
            var php = await Task.Run(() => Checks.Find("php", S.PhpPath));
            if (php.Length == 0) SelfTest.Note("no PHP here");
            else
            {
                ok("the site starts", await RunSite(false), _infos.Children.Count);
                eq("its page", "Итого: 42", await Get(LastUrl));
                ok("the address", LastUrl.EndsWith("/v3/page.php"), LastUrl);
                bool x = Checks.Ask(php, "-v", "").Contains("Xdebug");
                if (!x) { SelfTest.Note("no Xdebug here"); await StartDebug("page"); ok("without Xdebug it says so", _dbg == null && _infos.Children.Count > 0); _infos.Children.Clear(); }
                else
                {
                    ToggleBreak(pg, 5);
                    ok("a breakpoint", AllBreaks().Count == 1 && AllBreaks()[0].Line == 6);
                    S.Watches.Clear();
                    S.Watches.Add("count($rows)");
                    await StartDebug("page");
                    ok("the debugger waits", _dbg != null && _siteDebug, _dbgState.Text);
                    var page = Get(LastUrl + "?name=%D0%92%D1%81%D0%B5%D0%B3%D0%BE");
                    ok("PHP stops at the breakpoint", await Wait(() => _dbg?.Waiting == true && _locals.Count > 0), _dbgState.Text);
                    ok("at its line", Cur == pg && Sci.CaretLine == 5 && (Sci.Int(M.MarkerGet, 5) & 1 << EditorStyle.MarkStop) != 0, Sci.CaretLine);
                    string val(string n) => _locals.FirstOrDefault(l => l.Name == n)?.Show ?? "-";
                    eq("the values", "0 array(2) \"Всего\"", val("$sum") + " " + val("$row") + " " + val("$name"));
                    ok("the watched expression", ((TreeViewItem)_dbgVars.Items[0]).Tag as string == "2", ((TreeViewItem)_dbgVars.Items[0]).Tag);
                    foreach (var i in _dbgVars.Items.OfType<TreeViewItem>().Where(i => ((i.Header as TextBlock)!.Inlines.FirstInline as System.Windows.Documents.Run)!.Text == "$rows")) i.IsExpanded = true;
                    ok("the calls", _frames.Count == 2 && _dbgStack.Items.Count == 2, _frames.Count);
                    await Shot("26-dark-debug");
                    await Keys(0x74);
                    ok("F5 goes on to the next stop", await Wait(() => _dbg?.Waiting == true && _locals.Any(l => l.Name == "$sum" && l.Show == "10")), val("$sum"));
                    ToggleBreak(pg, 5);
                    await Idle(400);
                    Step("run");
                    eq("the page comes to its end", "Всего: 42", await page);
                    ok("and the mark goes away", await Wait(() => Sci.Int(M.MarkerNext, 0, 1 << EditorStyle.MarkStop) < 0));
                    StopDebug();
                    ok("the end of debugging", _dbg == null);
                }
                StopSite();
                ok("the server is stopped", _site == null && (await Get(LastUrl)).StartsWith("!"));
            }
            HideResults();
            CloseDoc(pg);

            // ---------------------------------------------------------- a local model (one that only pretends)
            var l0 = new System.Net.HttpListener();
            int port = SiteRun.FreePort(18900);
            l0.Prefixes.Add("http://127.0.0.1:" + port + "/");
            l0.Start();
            var _ = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = l0.GetContext();
                        var q = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd();
                        string say(string x) => "data: " + Json.Write(new JObj { ["choices"] = new List<object?> { new JObj { ["delta"] = new JObj { ["content"] = x } } } }, false) + "\n\n";
                        var a = c.Request.HttpMethod == "GET" ? "{\"data\":[{\"id\":\"test-model\"}]}"
                              : q.Contains("<before>") ? say("$total = 0;\n") + say("    foreach ($rows as $r) $total += $r;\n    return $total;") + "data: [DONE]\n\n"
                              : say("Функция **складывает** ") + say("числа.") + "data: [DONE]\n\n";
                        var b = Encoding.UTF8.GetBytes(a);
                        c.Response.OutputStream.Write(b, 0, b.Length);
                        c.Response.Close();
                    }
                }
                catch (Exception ex) when (ex is System.Net.HttpListenerException || ex is ObjectDisposedException || ex is InvalidOperationException) { }
            });
            S.AiUrl = "http://127.0.0.1:" + port + "/v1";
            S.AiModel = "";
            var m1 = NewDoc("", "", Languages.Get("php"));
            Sci.ReplaceAllText("<?php\r\nfunction sum_of(array $rows)\r\n{\r\n    \r\n}\r\n");
            Sci.Call(M.GotoPos, Sci.LineEnd(3));
            await AiComplete(true);
            ok("the model proposes", _ghost != null && Sci.Int(M.AnnotationGetLines, 3) == 2, _ghost?.Text);
            ok("nothing is in the text yet", !Sci.Text.Contains("$total"));
            await Shot("27-dark-model");
            await Press(0x09);
            eq("Tab takes it", "<?php|function sum_of(array $rows)|{|    $total = 0;|    foreach ($rows as $r) $total += $r;|    return $total;|}|", Sci.Text.Replace("\r\n", "|"));
            await AiComplete(true);
            await Press(0x1B);
            ok("Esc refuses it", _ghost == null && Sci.Int(M.AnnotationGetLines, 5) == 0);
            AutoName = n => "Что это?";
            await AiAsk();
            AutoName = null;
            await Idle();
            eq("a question and its answer", "# Что это?||Функция **складывает** числа.", TextOf(Cur!).Replace("\r\n", "|").Replace("\n", "|"));
            l0.Stop();
            S.AiUrl = S.AiModel = "";
            _infos.Children.Clear();
            answer = 1;
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            ok("3.0: nothing is left open", _docs.Count == keep.Count, _docs.Count);
            Show(d);
            Sci.Call(M.SetFirstVisibleLine, 0);
            Topmost = false;
        }

        async Task Test31(string dir, Doc d)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            Topmost = true;
            var v = Path.Combine(dir, "v31");
            Directory.CreateDirectory(v);
            string P(string n) => Path.Combine(v, n);
            void put(string n, string t) { Directory.CreateDirectory(Path.GetDirectoryName(P(n))!); File.WriteAllText(P(n), t.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(false)); }
            HideResults();
            _infos.Children.Clear();

            // ---------------------------------------------------------- members of a class
            put("Store.php", "<?php\nclass Store extends Base\n{\n    public int $size = 0;\n    private $secret;\n    public function rows(string $sql, int $limit = 50): array { return []; }\n    public function reset(): void {}\n    public static function open(): static { return new static; }\n}\nabstract class Base { public function close(): void {} }\n");
            put("work.php", "<?php\n$store = Store::open();\n");
            var wk = Open(P("work.php"))!;
            _indexedAt = DateTime.MinValue;
            await UpdateIndex();
            Sci.Call(M.GotoPos, Sci.Length);
            TypeText("$store->");
            ok("the list after ->", await Wait(() => Sci.Int(M.AutoCActive) != 0, 4000), TypesNow().At(Sci.Text, Sci.Text.Length)?.cls);
            TypeText("ro");
            await Idle(200);
            await Shot("30-dark-members");
            Sci.Call(M.AutoCComplete);
            await Idle();
            eq("a method is put in, the cursor between the brackets", "$store->rows()|1", Sci.LineText(2) + "|" + (Sci.LineEnd(2) - Sci.Caret));
            ok("its parameters are shown", Sci.Int(M.CallTipActive) != 0);
            Sci.Call(M.CallTipCancel); _tip = false;
            Sci.Call(M.GotoPos, Sci.LineStart(2) + 10);
            GoToDefinition();
            ok("F12 goes to the method of this class", await Wait(() => Cur!.Name == "Store.php" && Sci.CaretLine == 5, 5000), Cur!.Name + " " + Sci.CaretLine);

            // ---------------------------------------------------------- spelling
            put("text.php", "<?php\n// Эта функцыя возвращает список раздач\n$a = get_usr('abcd efgh');\n");
            var sp = Open(P("text.php"))!;
            int bad = TextByte("функцыя");
            ok("a misspelt word is marked", await Wait(() => Sci.Int(M.IndicatorValueAt, EditorStyle.IndSpell, bad + 2) != 0, 8000));
            ok("right words and code are not", Sci.Int(M.IndicatorValueAt, EditorStyle.IndSpell, TextByte("возвращает") + 2) == 0 && Sci.Int(M.IndicatorValueAt, EditorStyle.IndSpell, TextByte("get_usr") + 1) == 0 && Sci.Int(M.IndicatorValueAt, EditorStyle.IndSpell, TextByte("efgh") + 1) == 0);
            var items = SpellItems(bad + 2);
            ok("the right word is proposed", items.OfType<MenuItem>().Any(i => (i.Header as TextBlock)?.Text == "функция"), string.Join(", ", items.OfType<MenuItem>().Select(i => (i.Header as TextBlock)?.Text)));
            items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ok("and put in", Sci.Text.Contains("Эта функция "), Sci.LineText(1));

            // ---------------------------------------------------------- conflicts
            put("merge.php", "<?php\n<<<<<<< HEAD\n$limit = 50;\n=======\n$limit = 100;\n>>>>>>> dev\n$a = 1;\n<<<<<<< HEAD\n$b = 1;\n=======\n$b = 2;\n>>>>>>> dev\n");
            var mg = Open(P("merge.php"))!;
            ok("conflicts are seen", ConflictsOf(mg).Count == 2 && _conflictBar != null && (Sci.Int(M.MarkerGet, 2) & 1 << EditorStyle.MarkOurs) != 0 && (Sci.Int(M.MarkerGet, 4) & 1 << EditorStyle.MarkTheirs) != 0);
            var cw = new ConflictWindow(this, mg) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 260, Top = 160 };
            cw.Show();
            await Idle(1200);
            await Shot("31-dark-conflict");
            cw.Take("theirs");
            cw.Take("both");
            eq("conflicts resolved", "<?php|$limit = 100;|$a = 1;|$b = 1;|$b = 2;|", Sci.Text.Replace("\r\n", "|"));
            _infos.Children.Clear();

            // ---------------------------------------------------------- a picture
            using (var b = new System.Drawing.Bitmap(320, 200))
            {
                using (var g = System.Drawing.Graphics.FromImage(b)) { g.Clear(System.Drawing.Color.Transparent); g.FillRectangle(System.Drawing.Brushes.Crimson, 40, 30, 240, 140); }
                b.Save(P("logo.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            var pc = Open(P("logo.png"))!;
            await Idle(500);
            ok("a picture in a tab", pc.Picture.Length > 0 && _pic.Visibility == Visibility.Visible && _picSource?.PixelWidth == 320 && _picInfo!.Text.StartsWith("320 × 200"), _picInfo?.Text);
            ok("the colour of a pixel", PixelAt(_picSource!, 0.5, 0.5)?.rgb == 0xDC143C && PixelAt(_picSource!, 0.01, 0.01)?.a == 0);
            await Shot("32-dark-picture");
            var was = new FileInfo(pc.Path).Length;
            ok("it cannot be written over", !Save(pc) && new FileInfo(pc.Path).Length == was);
            Show(d);
            ok("back to a text", _pic.Visibility != Visibility.Visible && _view.IsVisible);

            // ---------------------------------------------------------- TODO, languages, regular expressions
            put("todo.php", "<?php\n// TODO: проверить права\n# FIXME: утечка памяти\n");
            S.SideView = "todo";
            ShowSide();
            ok("TODO", await Wait(() => _todo.Items.OfType<ListBoxItem>().Any(i => i.Tag is FileHit f && f.Text.Contains("утечка")), 8000), _todo.Items.Count);
            put("languages/english/main.php", "<?php\n$lang['hi'] = 'Hello, {1}!';\n$lang['bye'] = 'Good bye';\n$lang['new'] = 'A new string';\n");
            put("languages/russian/main.php", "<?php\n$lang['hi'] = 'Привет!';\n$lang['bye'] = 'Пока';\n");
            await CheckLanguages(P("languages\\english"), P("languages\\russian"));
            ok("language files", _ffHits.Count == 2 && _ffHits[0].Text.Contains("new"), string.Join(" | ", _ffHits.Select(h => h.Text)));
            await Shot("33-dark-todo-languages");
            AddMissing(new List<(string, string, string)> { (P("languages\\english\\main.php"), P("languages\\russian\\main.php"), "new") });
            ok("the missing string is added", Cur!.IsDirty && Sci.Text.TrimEnd().EndsWith("$lang['new'] = 'A new string';"), Sci.Text);
            Sci.Call(M.Undo);
            _infos.Children.Clear();
            HideResults();
            var php = PhpPath_();
            var rw = new RegexWindow(this, "/(?<имя>\\w+)@(\\w+)/u", "вася@mail и petya@site", php) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 300, Top = 60 };
            rw.Show();
            ok("a regular expression", await Wait(() => rw.Hits.Count == 2 && rw.Hits[0].Groups.Count == 2, 10000), rw.Hits.Count + " " + rw.Error + " " + php);
            await Idle(700);
            await Shot("34-dark-regex");
            rw.Close();

            // ---------------------------------------------------------- the log
            File.WriteAllText(P("error.log"), "[20-Dec-2026 13:22:05 UTC] PHP Warning:  Undefined variable $x in /home/site/www/v31/todo.php on line 3\n[20-Dec-2026 13:22:06 UTC] PHP Warning:  Undefined variable $x in /home/site/www/v31/todo.php on line 3\n");
            S.LogPath = P("error.log");
            StartLog();
            ok("the log", await Wait(() => _log.Count == 1 && _log[0].Times == 2, 5000), _log.Count + " " + _logNote.Text);
            File.AppendAllText(P("error.log"), "[20-Dec-2026 13:25:00 UTC] PHP Fatal error:  Uncaught Error: Call to undefined function nope() in /home/site/www/v31/text.php:3\nStack trace:\n#0 {main}\n");
            ok("what is added comes by itself", await Wait(() => _log.Any(l => l.Level == "error"), 6000), _log.Count);
            await Shot("35-dark-log");
            await OpenLogLine(_log[0]);
            ok("a line of the log opens its file", Cur!.Name == "todo.php" && Sci.CaretLine == 2, Cur!.Name);
            StopLog();
            S.LogPath = "";

            // ---------------------------------------------------------- sending to a server, its shell
            var ftp = Environment.GetEnvironmentVariable("ACN_FTP") ?? "";
            var ssh = Environment.GetEnvironmentVariable("ACN_SFTP") ?? "";
            if (ftp.Length == 0) SelfTest.Note("no FTP server here");
            else
            {
                var site = new RemoteSite { Id = "dep", Name = "Мой сайт", Protocol = "ftp", Host = "127.0.0.1", Port = int.Parse(ftp), User = "user", Secret = ServerLink.Hide("пароль1"), Folder = "/" };
                Sites.Add(site);
                var dw = new DeployWindow(this, v, Sites, "dep") { WindowStartupLocation = WindowStartupLocation.Manual, Left = 320, Top = 40 };
                dw.Show();
                answer = 0;
                await dw.Look();
                int n = dw.Rows.Count;
                ok("what is to be sent", n == 8 && !dw.Rows.Any(r => r.x.Path.EndsWith(".log")), n + " " + string.Join(" ", dw.Rows.Select(r => r.x.Path)));
                await Idle(700);
                await Shot("36-dark-deploy");
                await dw.Go();
                ok("sent", dw.Rows.Count == 0, dw.Rows.Count);
                await dw.Look();
                ok("the second time there is nothing to send", dw.Rows.Count == 0, dw.Rows.Count);
                put("todo.php", "<?php\n// другое\n");
                await dw.Look();
                ok("only the changed file", dw.Rows.Count == 1 && dw.Rows[0].x.Path == "todo.php" && !dw.Rows[0].x.Foreign, dw.Rows.Count);
                await dw.Go();
                ok("the old one is kept here", Directory.GetFiles(Path.Combine(AppPaths.DataDir, "deploy"), "todo.php", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains("FIXME")));
                dw.Close();
                Link(site).Close();
                Sites.Remove(site);
                answer = 1;
                _infos.Children.Clear();
            }
            if (ssh.Length == 0) SelfTest.Note("no SSH server here");
            else
            {
                var site = new RemoteSite { Id = "shell", Name = "Windows SSH", Protocol = "sftp", Host = "127.0.0.1", Port = int.Parse(ssh), User = Environment.GetEnvironmentVariable("ACN_SFTP_USER") ?? "", KeyFile = Environment.GetEnvironmentVariable("ACN_SFTP_KEY") ?? "", Folder = "" };
                Sites.Add(site);
                answer = 0;
                SshTerminal(site);
                ok("the shell of a server", await Wait(() => _term?.Kind == "ssh" && _term.Screen.ScreenText().Contains(">"), 20000), _term?.Screen.ScreenText() ?? (_infos.Children.Count + " infos"));
                if (_term?.Kind == "ssh")
                {
                    _term.Send("echo 6*7=%OS%\r");
                    ok("it answers", await Wait(() => _term.Screen.ScreenText().Contains("6*7=Windows_NT"), 8000), _term.Screen.ScreenText());
                    CloseTerminal(_term);
                }
                Sites.Remove(site);
                answer = 1;
                _infos.Children.Clear();
            }

            // ---------------------------------------------------------- the database
            var my = Environment.GetEnvironmentVariable("ACN_MYSQL") ?? "";
            if (my.Length == 0) SelfTest.Note("no MySQL here");
            else
            {
                var site = new DbSite { Id = "t", Name = "Трекер", Port = int.Parse(my.Split(',')[0]), User = "acn", Secret = ServerLink.Hide("па роль\"1") };
                DbSites.Add(site);
                answer = 0;
                var sq = NewDoc("", "tracker.sql", Languages.Get("sql"));
                Sci.ReplaceAllText("DROP DATABASE IF EXISTS acn_ui;\r\nCREATE DATABASE acn_ui CHARACTER SET utf8mb4;\r\nUSE acn_ui;\r\nCREATE TABLE torrents (id INT PRIMARY KEY AUTO_INCREMENT, name VARCHAR(200) NOT NULL, size BIGINT, seeders INT NOT NULL DEFAULT 0, added DATETIME NULL);\r\nINSERT INTO torrents (name, size, seeders, added) VALUES ('Ubuntu 26.04 Desktop', 6120328192, 152, '2026-12-01 10:00'), ('Debian 13 netinst', 702545920, 48, '2026-11-20 08:30'), ('Старая раздача', NULL, 0, NULL);\r\nSELECT id, name, seeders FROM torrents WHERE seeders > 0 ORDER BY seeders DESC;\r\n");
                _infos.Children.Clear();
                await SqlKey(true);
                ok("SQL from a file", _gridRows.Count == 2 && _bottom == "db" && DbCell.Show(_gridRows[0][1]) == "Ubuntu 26.04 Desktop", _gridRows.Count + " " + _dbNote.Text + " " + _infos.Children.Count);
                S.SideView = "db";
                ShowSide();
                ((TreeViewItem)_dbTree.Items[0]).IsExpanded = true;
                ok("the tree of the databases", await Wait(() => ((TreeViewItem)_dbTree.Items[0]).Items.OfType<TreeViewItem>().Any(i => (i.Tag as DbNode)?.Database == "acn_ui"), 8000));
                var node = ((TreeViewItem)_dbTree.Items[0]).Items.OfType<TreeViewItem>().FirstOrDefault(i => (i.Tag as DbNode)?.Database == "acn_ui");
                if (node != null)
                {
                    node.IsExpanded = true;
                    ok("its tables", await Wait(() => node.Items.OfType<TreeViewItem>().Any(i => (i.Tag as DbNode)?.Table == "torrents"), 8000));
                    foreach (var i in node.Items.OfType<TreeViewItem>()) i.IsExpanded = true;
                }
                await ShowTable(_db!, "acn_ui", "torrents");
                ok("a table", _gridRows.Count == 3 && Writable, _dbNote.Text);
                SetCell(_gridRows[2], 1, "Новое 'имя'");
                SetCell(_gridRows[2], 3, "7");
                AddRow();
                SetCell(_gridRows[3], 1, "Добавлено");
                _grid.SelectedItem = _gridRows[1];
                DeleteRows();
                await Idle(500);
                await Shot("37-dark-database");
                eq("the commands", "DELETE FROM `acn_ui`.`torrents` WHERE `id` = '2' LIMIT 1|UPDATE `acn_ui`.`torrents` SET `name` = 'Новое \\'имя\\'', `seeders` = '7' WHERE `id` = '3' LIMIT 1|INSERT INTO `acn_ui`.`torrents` (`name`) VALUES ('Добавлено')", string.Join("|", GridSql()));
                await ApplyRows();
                eq("written", "1:Ubuntu 26.04 Desktop:152 3:Новое 'имя':7 4:Добавлено:0", string.Join(" ", _gridRows.Select(r => r[0] + ":" + r[1] + ":" + r[3])));
                _dbWhere.Text = "seeders > 100";
                await Reread();
                ok("a filter", _gridRows.Count == 1, _gridRows.Count);
                Show(sq);
                Sci.ReplaceAllText("DELETE FROM torrents;\r\nSELECT COUNT(*) FROM torrents;");
                Sci.Call(M.GotoPos, 3);
                answer = 1;
                int asked = answers_.Count;
                await SqlKey(false);
                ok("a command for the whole table is asked about", answers_.Count == asked + 1);
                Sci.Call(M.GotoPos, Sci.Length);
                await SqlKey(false);
                eq("only the query under the cursor runs", "3", DbCell.Show(_gridRows[0][0]));
                Sci.ReplaceAllText("SELECT sea");
                Sci.Call(M.GotoPos, Sci.Length);
                Complete(true);
                ok("names of the columns while typing", Sci.Int(M.AutoCActive) != 0 || _dbWords.Contains("seeders"));
                Sci.Call(M.AutoCCancel);
                await _db!.Query("DROP DATABASE acn_ui", 0);
                CloseDbs();
                DbSites.Remove(site);
                _dbTree.Items.Clear();
                Sci.ReplaceAllText("");
            }
            _dbOpen = false; _gridData = null; _gridTable = ""; _gridRows.Clear();
            HideResults();

            // ---------------------------------------------------------- projects
            answer = 1;
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            var names = string.Join(" ", _docs.Select(x => x.Name));
            var one = NewDoc("", "черновик");
            Sci.ReplaceAllText("не сохранено");
            S.SiteUrl = "http://localhost/one";
            SwitchProject(v);
            ok("another project: its own tabs", Same(S.Folder, v) && _docs.Count == 1 && !_docs[0].IsDirty && S.SiteUrl == "" && S.Projects.Count == 2, _docs.Count + " " + S.Projects.Count);
            Open(P("Store.php"));
            SwitchProject(dir);
            eq("back: the same tabs", names + " черновик", string.Join(" ", _docs.Select(x => x.Name)));
            var dr = _docs.First(x => x.Name == "черновик");
            Show(dr);
            ok("with the text that was not saved", Sci.Text == "не сохранено" && dr.IsDirty && S.SiteUrl == "http://localhost/one", Sci.Text);
            SwitchProject(v);
            ok("the second one too", _docs.Any(x => x.Name == "Store.php"), string.Join(" ", _docs.Select(x => x.Name)));
            SwitchProject(dir);
            S.SiteUrl = "";
            dr = _docs.First(x => x.Name == "черновик");
            Show(dr);
            Sci.ReplaceAllText("");
            CloseDoc(dr);
            S.Projects.Clear();
            foreach (var f in Directory.GetFiles(AppPaths.DataDir, "project-*.json")) File.Delete(f);
            S.SideView = "folder";
            ShowSide();
            foreach (var f in new[] { "todo.php", "text.php", "work.php", "merge.php" }) File.Delete(P(f));
            _infos.Children.Clear();
            Topmost = false;
        }

        async Task Test32(string dir, Doc d)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            Topmost = true;
            var v = Path.Combine(dir, "v32");
            Directory.CreateDirectory(v);
            string P(string n) => Path.Combine(v, n);
            void put(string n, string t) => File.WriteAllText(P(n), t.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(false));
            void place(Window w, int x, int y) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = x; w.Top = y; }
            HideResults();
            _infos.Children.Clear();

            // ---------------------------------------------------------- PHP on a yellow ground, and without
            Show(d);
            int ground() => (int)Sci.Call(M.StyleGetBack, 118);
            int plain = (int)Sci.Call(M.StyleGetBack, C.STYLE_DEFAULT);
            ok("PHP has its ground", S.PhpTint && ground() != plain && Sci.Call(M.StyleGetEOLFilled, 118) == 1);
            await Shot("45-dark-php-ground");
            _cmd["phpTint"].Run();
            ok("and it can be taken away", !S.PhpTint && ground() == plain);
            _cmd["phpTint"].Run();
            ok("and back", S.PhpTint && ground() != plain);

            // ---------------------------------------------------------- what is selected is marked everywhere
            int hits()
            {
                int n = 0;
                for (int p = 0; p < Sci.Length;) { int e = Sci.Int(M.IndicatorEnd, EditorStyle.IndWord, p); if (Sci.Int(M.IndicatorValueAt, EditorStyle.IndWord, p) != 0) n++; if (e <= p) break; p = e; }
                return n;
            }
            List<int> where()
            {
                var l = new List<int>();
                for (int p = 0; p < Sci.Length;) { int e = Sci.Int(M.IndicatorEnd, EditorStyle.IndWord, p); if (Sci.Int(M.IndicatorValueAt, EditorStyle.IndWord, p) != 0) l.Add(p); if (e <= p) break; p = e; }
                return l;
            }
            var bt = Sci.Text;
            var um = new Utf8Map(bt);
            int row = bt.IndexOf("$row"), last = bt.LastIndexOf("$row");
            Sci.Select(um.ToByte(row), um.ToByte(row) + 4);
            HighlightWord();
            int want = System.Text.RegularExpressions.Regex.Matches(bt, @"\$row\b").Count + System.Text.RegularExpressions.Regex.Matches(bt, @"\$rows").Count;
            ok("a $variable is marked, also far below", hits() == want && Sci.Int(M.IndicatorValueAt, EditorStyle.IndWord, um.ToByte(last)) != 0, hits() + " of " + want + " at " + string.Join(",", where()));
            int st = bt.IndexOf("->");
            Sci.Select(um.ToByte(st), um.ToByte(st) + 2);
            HighlightWord();
            ok("and a sign", hits() > 1, hits());
            Sci.Select(um.ToByte(row), um.ToByte(row) + 1);
            HighlightWord();
            ok("not one letter", hits() == 0, hits());
            Sci.Select(Sci.Caret, Sci.Caret);
            HighlightWord();

            // ---------------------------------------------------------- the find window of Notepad++
            {
                var fw = ShowFindWindow("find");
                place(fw, 380, 120);
                fw.Take(new SearchQuery { Text = "$row" }, false);
                fw.SetOptions(false, true, true, false, "normal");
                var q = fw.Query();
                Sci.Select(0, 0);
                fw.Next();
                eq("find next", "$row", Sci.Selected);
                ok("the match is outlined", Sci.Int(M.IndicatorValueAt, EditorStyle.IndFound, Sci.SelStart) != 0 && Sci.Int(M.IndicatorValueAt, EditorStyle.IndFound, Sci.SelEnd) == 0);
                await Idle(300);
                await Shot("53-dark-find-outlined");
                eq("count", Loc.T("fw.counted", 5), WinCount(q, false));
                Sci.Select(Sci.Length, Sci.Length);
                fw.SetOptions(false, true, false, false, "normal");
                fw.Next();
                ok("without wrap it stops at the end", fw.State == Loc.T("fw.end", "$row") && !Sci.HasSelection, fw.State);
                fw.Next(true);
                ok("backward", Sci.Selected == "$row" && Sci.SelStart > Sci.LineStart(Sci.LineCount - 4), Sci.SelStart);
                int was = Sci.SelStart;
                Sci.Call(M.GotoPos, 0);
                await Idle(200);
                ok("the outline goes with the cursor", Sci.Int(M.IndicatorValueAt, EditorStyle.IndFound, was) == 0);
                fw.SetOptions(false, true, true, false, "ext");
                fw.What.Text = "\\x24row";
                eq("extended: \\x24 is $", Loc.T("fw.counted", 5), WinCount(fw.Query(), false));
                fw.SetOptions(false, true, true, false, "regex");
                fw.What.Text = "torrents.*?\\$row";
                eq("a regular expression", Loc.T("fw.counted", 1), WinCount(fw.Query(), false));
                fw.What.Text = "$row";
                fw.SetOptions(false, true, true, false, "normal");
                WinFindAll(fw.Query(), false);
                eq("find all in the document", "5", _ffHits.Count.ToString());
                await Idle(500);
                await Shot("46-dark-find-window");
                HideResults();
                fw.Show("mark");
                Sci.Call(M.MarkerDeleteAll, EditorStyle.MarkBookmark);
                eq("mark all", Loc.T("fw.marked", 5), WinMark(fw.Query(), false, true, true));
                int marked = 0;
                for (int l = Sci.Int(M.MarkerNext, 0, 1 << EditorStyle.MarkBookmark); l >= 0; l = Sci.Int(M.MarkerNext, l + 1, 1 << EditorStyle.MarkBookmark)) marked++;
                eq("with bookmarks", "5", marked.ToString());
                eq("copy what is marked", Loc.T("fw.copied", 5), WinCopyMarked());
                eq("all five", string.Join("\r\n", Enumerable.Repeat("$row", 5)), Clipboard.GetText());
                await Idle(400);
                await Shot("47-dark-find-mark");
                Sci.Call(M.MarkerDeleteAll, EditorStyle.MarkBookmark);
                ShowMarks();
                WinClearMarks();
                fw.Show("files");
                fw.Masks.Text = "*.php";
                fw.Dir.Text = Path.GetDirectoryName(d.Path)!;
                await WinFiles(fw.Query(), fw.Masks.Text, fw.Dir.Text, true, null);
                ok("find in the files of a folder", _ffHits.Count >= 5 && _ffHits.Any(h => Path.GetFileName(h.Path) == "browse.php"), _resTitle.Text);
                await Shot("48-dark-find-files");
                HideResults();
                fw.Close();
                await Idle();
                ok("closed", _findWin == null);
            }

            // ---------------------------------------------------------- shortcuts
            var kw = new KeysWindow(this);
            place(kw, 320, 60);
            kw.Show();
            kw.Choose("duplicate");
            kw.Take('M', Hotkey.Ctrl);
            eq("another shortcut", "Ctrl+M", KeysOf("duplicate"));
            kw.Take('F', Hotkey.Ctrl);
            ok("taken keys are asked about", KeysOf("duplicate") == "Ctrl+M" && KeysOf("find") == "Ctrl+F", kw.Note);
            kw.Take('F', Hotkey.Ctrl);
            ok("and taken the second time", KeysOf("duplicate") == "Ctrl+F" && KeysOf("find") == "", KeysOf("duplicate") + " " + KeysOf("find"));
            kw.Take('C', Hotkey.Ctrl);
            eq("copying cannot be taken away", "Ctrl+F", KeysOf("duplicate"));
            await Idle(600);
            await Shot("38-dark-shortcuts");
            kw.Close();
            put("keys.txt", "one");
            Open(P("keys.txt"));
            ok("the new keys work", OnKey('F', ModCtrl, true));
            await Idle();
            eq("a line is doubled", "one|one", Sci.Text.Replace("\r\n", "|"));
            ok("the old ones do not", !OnKey('D', ModCtrl, true));
            ok("kept in the settings", Core.Settings.FromJson(S.ToJson()).Keys.Contains("duplicate=Ctrl+F") && S.Keys.Contains("find="), string.Join(" ", S.Keys));
            ResetKeys();
            ok("back again", KeysOf("duplicate") == "Ctrl+D" && KeysOf("find") == "Ctrl+F" && S.Keys.Count == 0);
            Sci.Call(M.Undo);

            // ---------------------------------------------------------- security
            var folder = S.Folder;
            put("user.php", "<?php\n// карточка пользователя\n$id = $_GET['id'];\n$name = $db->escape_string($_POST['name']);\n\n$row = find_user($id);\n$db->query(\"UPDATE users SET seen = 1 WHERE id = $name\");\n$db->query(\"SELECT * FROM users WHERE name = '$name'\");\n\necho \"<h1>\" . $_GET['title'] . \"</h1>\";\necho htmlspecialchars($_GET['title']);\n");
            put("lib.php", "<?php\nfunction find_user($id)\n{\n    global $db;\n    return $db->query(\"SELECT * FROM users WHERE id = \" . $id);\n}\n");
            S.Folder = v;
            await CheckSecurity();
            eq("dangerous places", "sql:6 quote:7 html:10", string.Join(" ", _ffHits.Select(h => ((SecurityHit)h.Tag!).Kind + ":" + h.Line)));
            OpenHit(_ffHits.FirstOrDefault(), true);
            ok("what is wrong in words", Cur!.Name == "user.php" && Sci.CaretLine == 5 && _infos.Children.Count == 1, Cur!.Name + " " + Sci.CaretLine + " " + _infos.Children.Count);
            await Shot("39-dark-security");
            _infos.Children.Clear();
            S.Folder = folder;
            HideResults();

            // ---------------------------------------------------------- a request to a site
            var ls = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            ls.Start();
            string got = "";
            var serve = Task.Run(() =>
            {
                using (var c = ls.AcceptTcpClient())
                {
                    var b = new byte[8192];
                    var st = c.GetStream();
                    got = Encoding.UTF8.GetString(b, 0, st.Read(b, 0, b.Length));
                    var body = Encoding.ASCII.GetBytes("d8:completei12e10:incompletei3e8:intervali1800e5:peers12:").Concat(new byte[] { 10, 0, 0, 5, 0x1A, 0xE1, 10, 0, 0, 6, 0xC8, 0xD5 }).Concat(Encoding.ASCII.GetBytes("e")).ToArray();
                    var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nSet-Cookie: sid=abc; path=/\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    st.Write(h, 0, h.Length);
                    st.Write(body, 0, body.Length);
                }
            });
            var hw = new HttpWindow(this, new HttpCall { Url = "http://127.0.0.1:" + ((System.Net.IPEndPoint)ls.LocalEndpoint).Port + "/announce.php", Params = "passkey=0123456789abcdef\r\ninfo_hash=%01%0E%1B%28%35%42%4F%5C%69%76%83%90%9D%AA%B7%C4%D1%DE%EB%F8\r\npeer_id=-UT3550-123456789012\r\nport=51413\r\ncompact=1\r\nevent=started", Headers = "User-Agent: uTorrent/3.5.5" });
            place(hw, 260, 40);
            hw.Show();
            await hw.Send();
            await serve;
            ls.Stop();
            ok("the request", got.StartsWith("GET /announce.php?passkey=0123456789abcdef&info_hash=%01%0E%1B") && got.Contains("User-Agent: uTorrent/3.5.5"), got);
            ok("the answer of a tracker is readable", hw.Shown.Contains("complete: 12") && hw.Shown.Contains("10.0.0.5:6881, 10.0.0.6:51413") && hw.State.StartsWith("200"), hw.State + " " + hw.Shown);
            await Idle(600);
            await Shot("40-dark-request");
            hw.Close();
            ok("recent requests are encrypted", File.Exists(AppPaths.DataFile("requests.json")) && !File.ReadAllText(AppPaths.DataFile("requests.json")).Contains("passkey"));

            // ---------------------------------------------------------- the search on a server: the choice in the panel
            var far = new RemoteSite { Id = "far", Name = "Мой сайт", Protocol = "sftp", Host = "127.0.0.1", Port = 1, User = "x", Secret = ServerLink.Hide("x"), Folder = "/var/www" };
            Sites.Add(far);
            FindOnServer(far, "/var/www/tracker");
            await Idle();
            ok("a server to search on", FindSite == far && _ffRemote.IsVisible && !_ffReplace.IsVisible && _ffRemote.Text == "/var/www/tracker");
            _ffText.Text = "passkey";
            await Shot("41-dark-search-server");
            await FindFiles();
            ok("no connection is said in words", _ffHits.Count == 0 && _resTitle.Text.Length > 5, _resTitle.Text);
            Sites.Remove(far);
            FillWhere();
            ok("only this computer", FindSite == null && _ffLocal.Visibility == Visibility.Visible && _ffRemote.Visibility == Visibility.Collapsed);
            HideResults();

            // ---------------------------------------------------------- the database: why slow, copy, load
            var my = Environment.GetEnvironmentVariable("ACN_MYSQL") ?? "";
            if (my.Length == 0) SelfTest.Note("no MySQL here");
            else
            {
                // through SSH, when there is a server for it
                var ssh = Environment.GetEnvironmentVariable("ACN_SFTP") ?? "";
                RemoteSite? way = ssh.Length == 0 ? null : new RemoteSite { Id = "way", Name = "Windows SSH", Protocol = "sftp", Host = "127.0.0.1", Port = int.Parse(ssh), User = Environment.GetEnvironmentVariable("ACN_SFTP_USER") ?? "", KeyFile = Environment.GetEnvironmentVariable("ACN_SFTP_KEY") ?? "", Folder = "" };
                if (way != null) Sites.Add(way);
                var site = new DbSite { Id = "t2", Name = "Трекер", Port = int.Parse(my.Split(',')[0]), User = "acn", Secret = ServerLink.Hide("па роль\"1"), Through = way?.Id ?? "" };
                DbSites.Add(site);
                answer = 0;
                var sq = NewDoc("", "slow.sql", Languages.Get("sql"));
                var rows = string.Join(",", Enumerable.Range(0, 500).Select(i => "('Раздача " + i + "', " + i % 40 + ", " + i * 1000 + ", " + i + ")"));
                Sci.ReplaceAllText("DROP DATABASE IF EXISTS acn_v32;\r\nCREATE DATABASE acn_v32 CHARACTER SET utf8mb4;\r\nUSE acn_v32;\r\nCREATE TABLE torrents (id INT PRIMARY KEY AUTO_INCREMENT, name VARCHAR(200), category INT, size BIGINT, added INT);\r\nCREATE TABLE peers (id INT PRIMARY KEY AUTO_INCREMENT, torrent INT, ip VARCHAR(45));\r\nINSERT INTO peers (torrent, ip) VALUES (1, '10.0.0.1');\r\nINSERT INTO torrents (name, category, size, added) VALUES " + rows + ";\r\n" + string.Concat(Enumerable.Repeat("INSERT INTO torrents (name, category, size, added) SELECT name, category, size, added + 1 FROM torrents;\r\n", 5)) + "ANALYZE TABLE torrents;");
                await SqlKey(true);
                ok("a database" + (way != null ? " through SSH" : ""), _db?.Database == "acn_v32" && _infos.Children.Count == 0, _db?.Database + " " + string.Join(" | ", _infos.Children.OfType<Border>().Select(b => string.Join(" ", ((DockPanel)b.Child).Children.OfType<TextBlock>().Select(t => t.Text)))));
                _infos.Children.Clear();
                HideResults();
                // ---------------------------------------------------------- names of the database in a query of PHP
                put("names.php", "<?php\n$q = $db->query(\"SELECT * FROM \");\n$r = $db->query(\"SELECT t. FROM torrents t\");\n");
                Open(P("names.php"));
                Sci.Call(M.Colourise, 0, -1);
                Sci.Call(M.GotoPos, Sci.LineStart(1) + "$q = $db->query(\"SELECT * FROM ".Length);
                TypeText(" ");
                Sci.Call(M.DeleteBack);
                SqlOffered = new List<string>();
                Complete(true);
                ok("the tables in a query", await Wait(() => SqlOffered.Contains("torrents") && SqlOffered.Contains("peers"), 8000) && Sci.Int(M.AutoCActive) != 0, string.Join(",", SqlOffered));
                await Idle(300);
                await Shot("49-dark-sql-tables");
                Sci.Call(M.AutoCCancel);
                Sci.Call(M.GotoPos, Sci.LineStart(2) + "$r = $db->query(\"SELECT t.".Length);
                Complete(true);
                ok("the columns of t.", SqlOffered.Contains("category") && SqlOffered.Contains("size") && !SqlOffered.Contains("ip") && Sci.Int(M.AutoCActive) != 0, string.Join(",", SqlOffered));
                await Shot("50-dark-sql-columns");
                Sci.Call(M.AutoCCancel);
                // after a restart nothing is open: the database opened last in the panel is taken
                var used = _db;
                _db = null;
                _schemas.Clear();
                SqlOffered = new List<string>();
                Complete(true);
                // the server is opened in the panel again: the database that was used is still the one
                _dbs.Remove(site.Id);
                var opened = DbOf(site);
                ok("the database that was used last", opened.Database == "acn_v32" && DbTitle() == "acn_v32 @ Трекер", opened.Database + " | " + DbTitle());
                opened.Dispose();
                _dbs.Remove(site.Id);
                if (used != null) _dbs[site.Id] = used;
                var guide = Guide.All.First(x => x.Id == "mysql");
                ok("the steps are ticked by what was done", GuideFact("dbAdd").Length > 0 && guide.Done(S, guide.Steps[1]) && guide.Done(S, guide.Steps[2]), string.Join(" ", S.GuideSteps));
                ok("the names without an open database", S.NamesDb == site.Id + "/acn_v32" && await Wait(() => SqlOffered.Contains("category"), 8000), S.NamesDb + " " + string.Join(",", SqlOffered));
                Sci.Call(M.AutoCCancel);
                _db = used;
                // typed by hand, letter by letter: the letters are not coloured yet when the list is asked for
                _schemas.Clear();
                Sci.Call(M.GotoPos, Sci.Length);
                TypeText("$z = $db->query(\"SELECT * FROM to");
                ok("tables while typing", await Wait(() => Sci.Int(M.AutoCActive) != 0 && SqlOffered.Contains("torrents") && !SqlOffered.Contains("peers"), 5000), string.Join(",", SqlOffered));
                Sci.Call(M.AutoCCancel);
                put("list.php", "<?php\n$cat = (int)$_GET['cat'];\n$q = $db->query(\"SELECT * FROM torrents WHERE category = $cat ORDER BY added DESC LIMIT 50\");\n");
                Open(P("list.php"));
                Sci.Call(M.GotoPos, Sci.LineStart(2) + 30);
                var ew = await Explain();
                ok("why a query of PHP is slow", ew != null && _infos.Children.Count == 0, _stMsg.Text);
                if (ew != null)
                {
                    ew.Left = 300; ew.Top = 60;
                    await Idle(700);
                    await Shot("42-dark-explain");
                    ew.Close();
                }
                var bw = new BackupWindow(this, _db!, "acn_v32");
                place(bw, 320, 60);
                bw.Show();
                ok("the tables to copy", await Wait(() => bw.Rows.Count == 2, 10000), bw.Rows.Count);
                bw.Rows.First(r => r.t.Name == "peers").rows.IsChecked = false;
                await Idle(600);
                await Shot("43-dark-backup");
                await bw.Go(P("копия базы.sql.gz"));
                ok("a copy of the database", bw.Done && new FileInfo(P("копия базы.sql.gz")).Length > 10000, bw.Done);
                bw.Close();
                _infos.Children.Clear();
                await _db!.Query("DELETE FROM acn_v32.torrents WHERE id > 5; UPDATE acn_v32.torrents SET name = 'испорчено'", 0);
                var lw = new LoadWindow(this, _db!, "acn_v32", P("копия базы.sql.gz"));
                place(lw, 340, 90);
                lw.Show();
                ok("what the file will do", await Wait(() => lw.Ready, 10000) && lw.Note.Contains("torrents"), lw.Note);
                await Idle(600);
                await Shot("44-dark-load");
                await lw.Go();
                ok("loaded", lw.Done, lw.Note);
                var n = (await _db!.Query("SELECT COUNT(*), MAX(name) FROM acn_v32.torrents; SELECT COUNT(*) FROM acn_v32.peers", 9));
                eq("everything is back, the peers are empty", "16000 Раздача 99 0", n[0].Rows[0][0] + " " + n[0].Rows[0][1] + " " + n[1].Rows[0][0]);
                ok("the database as it was before is kept", File.Exists(lw.Safety), lw.Safety);
                var before = lw.Safety;
                lw.Close();
                lw = new LoadWindow(this, _db!, "acn_v32", before);
                lw.Show();
                await Wait(() => lw.Ready, 10000);
                await lw.Go();
                eq("and can be put back", "5 испорчено", string.Join(" ", (await _db!.Query("SELECT COUNT(*), MAX(name) FROM acn_v32.torrents", 9))[0].Rows[0]));
                lw.Close();
                await _db!.Query("DROP DATABASE acn_v32", 0);
                CloseDbs();
                DbSites.Remove(site);
                _dbTree.Items.Clear();
                if (way != null) Sites.Remove(way);
                Show(sq);
                Sci.ReplaceAllText("");
            }
            _dbOpen = false; _gridData = null; _gridTable = ""; _gridRows.Clear();
            HideResults();
            answer = 1;
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            Directory.Delete(v, true);
            S.SideView = "folder";
            ShowSide();
            _infos.Children.Clear();
            Topmost = false;
        }

        async Task Test34(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            Topmost = true;
            var v = Path.Combine(dir, "v34");
            Directory.CreateDirectory(v);
            string P(string n) => Path.Combine(v, n);
            void put(string n, string t) => File.WriteAllText(P(n), t.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(false));
            HideResults();
            _infos.Children.Clear();

            // ---------------------------------------------------------- PHP: never read, wrong number of arguments
            put("lib34.php", "<?php\nfunction add_peer($torrent, $ip, $port = 6881) { return 1; }\n");
            put("deep.php", "<?php\nfunction announce($passkey) {\n    $user = 1;\n    $left = strlen($passkey, 2);\n    add_peer($left);\n    return $left;\n}\nannounce();\n");
            var d = Open(P("deep.php"))!;
            await Task.WhenAny(UpdateIndex(), Task.Delay(5000));
            CheckAgain();
            for (int i = 0; i < 60 && (d.CheckedVersion != d.Version || d.Problems.Count < 4); i++) await Task.Delay(200);
            eq("never read, and calls", "3 4 5 8", string.Join(" ", d.Problems.Select(p => p.Line)));
            ok("all are warnings", d.Problems.All(p => p.Warning), string.Join(" | ", d.Problems.Select(p => p.Message)));
            ok("the words", d.Problems[0].Message.Contains("$user") && d.Problems[2].Message.Contains("add_peer()"), d.Problems[2].Message);
            Sci.Call(M.GotoPos, Sci.LineStart(3) + 18);
            await Idle(600);
            await Shot("51-dark-php-deeper");
            S.CheckUnused = false; S.CheckArgs = false;
            CheckAgain();
            for (int i = 0; i < 60 && d.Problems.Count != 0; i++) await Task.Delay(200);
            ok("both can be turned off", d.Problems.Count == 0, d.Problems.Count);
            S.CheckUnused = true; S.CheckArgs = true;

            // ---------------------------------------------------------- a .torrent
            byte[] B(string x) => Encoding.UTF8.GetBytes(x);
            var pieces = Enumerable.Range(0, 60).Select(i => (byte)(i * 13)).ToArray();
            string str(string x) => Encoding.UTF8.GetByteCount(x) + ":" + x;
            string file(string path, long len) => "d6:lengthi" + len + "e4:pathl" + string.Concat(path.Split('/').Select(str)) + "ee";
            var info = B("d5:filesl" + file("CD1/01 - Intro.flac", 31457280) + file("CD1/02 - Hardcore.flac", 52428800) + file("CD2/01 - Gabber.flac", 41943040) + file("cover.jpg", 524288) + file("info.nfo", 2048) + "e4:name" + str("Sample Records — Hardcore 2026") + "12:piece lengthi4194304e6:pieces60:").Concat(pieces).Concat(B("7:privatei1e6:source" + str("ACG") + "e")).ToArray();
            var bytes = B("d8:announce" + str("http://tracker-of.example/announce.php?passkey=old") + "7:comment" + str("Релиз для теста") + "10:created by" + str("ArtCore Client 1.0") + "13:creation datei1766000000e4:info").Concat(info).Concat(B("e")).ToArray();
            File.WriteAllBytes(P("hardcore.torrent"), bytes);
            var hash = TorrentFile.Load(bytes).InfoHash;
            ok("a .torrent does not open as text", Open(P("hardcore.torrent")) == null && Torrents.Count == 1 && !_docs.Any(x => x.Name == "hardcore.torrent"));
            var tw = Torrents.LastOrDefault();
            if (tw != null)
            {
                tw.WindowStartupLocation = WindowStartupLocation.Manual; tw.Left = 260; tw.Top = 30;
                await Idle(600);
                eq("its announce", "http://tracker-of.example/announce.php?passkey=old", tw.Announce.Text);
                var top = tw.Tree.Items.OfType<TreeViewItem>().FirstOrDefault();
                ok("the tree of files", top != null && top.Items.Count == 4, top?.Items.Count);
                tw.Announce.Text = "https://tracker-of.example/announce.php?passkey=new";
                tw.Trackers.Text = "https://tracker-of.example/announce.php?passkey=new\r\n\r\nudp://tracker.example:6969";
                await Idle(300);
                await Shot("52-dark-torrent");
                ok("saved", tw.Save(tw.Path), tw.State);
                var back = TorrentFile.Load(File.ReadAllBytes(P("hardcore.torrent")));
                ok("the info hash is the same", back.InfoHash == hash && back.Announce.EndsWith("passkey=new") && back.AnnounceList.Count == 2, back.InfoHash + " " + hash);
                tw.Trackers.Text = "not an address";
                ok("a bad address is not saved", !tw.Save(tw.Path) && TorrentFile.Load(File.ReadAllBytes(P("hardcore.torrent"))).AnnounceList.Count == 2, tw.State);
                ok("open again: the same window", Open(P("hardcore.torrent")) == null && Torrents.Count == 1);
                tw.Close();
                ok("closed", Torrents.Count == 0);
            }
            File.WriteAllText(P("broken.torrent"), "это не торрент");
            ok("a broken .torrent opens as text", Open(P("broken.torrent"))?.Name == "broken.torrent");

            HideResults();
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            Directory.Delete(v, true);
            _infos.Children.Clear();
            Topmost = false;
        }

        // ---------------------------------------------------------- 3.5: the window
        async Task TestWindow(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            string P(string n) => Path.Combine(dir, n.Replace('/', '\\'));
            var keep = _docs.ToList();
            var d = _docs.First(x => x.Name == "browse.php");
            SetTheme("light");
            SetFolder(dir);
            Topmost = true;
            Show(d);
            Activate();
            Native.SetForegroundWindow(Hwnd);
            _view.FocusEditor();
            await Idle(500);

            // the search field of the title bar
            ok("the field in the title bar", _center_.IsVisible && _center_.ActualWidth > 200 && _centerText.Text.StartsWith("tracker"), _center_.ActualWidth + " " + _centerText.Text);
            await Shot("54-light-window");
            async Task<List<PaletteItem>> ask(string q, int ms = 300)
            {
                if (_palette == null) { ShowPalette(""); await Wait(() => _palette != null && _files.Count > 10); }
                _palette!.Box.Text = q;
                await Idle(ms);
                return _palette.List.Items.OfType<PaletteItem>().ToList();
            }
            var l = await ask("func");
            ok("project files", l.Count > 0 && l[0].Title == "functions.php" && l[0].Head.Length > 0, l.FirstOrDefault()?.Title);
            await Shot("55-light-search");
            l = await ask("?");
            ok("the help of the field", l.Count == 5 && l.All(x => x.Fill != null), l.Count);
            l = await ask("#category_name", 1500);
            ok("text in all files", l.Count >= 2 && l.Skip(1).All(x => x.Title.Contains("category_name")), string.Join(" | ", l.Select(x => x.Title)));
            await Shot("56-light-search-text");
            _palette?.Press(System.Windows.Input.Key.Escape);
            await Idle();

            // where the panels are
            Lay(() => { S.SidePlace = "right"; S.PanelPlace = "right"; });
            ShowBottom("output");
            await Idle(300);
            double left(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), _root).X;
            ok("the side panel on the right", left(_side) > left(_center) && left(_railBox) > left(_side), left(_side));
            ok("the panel beside the text", left(_results) > left(_editors) + 100 && Math.Abs(_results.ActualHeight - _editors.ActualHeight) < 3, left(_results));
            Lay(() => MenuToTitle(true));
            await Idle(300);
            ok("the menu in the title bar", _titleMenu.Child is Menu && _menuRow.Visibility != Visibility.Visible && S.ClassicBars && _center_.ActualWidth > 100, _center_.ActualWidth);
            ShowLayout();
            await Shot("57-light-layout");
            _layoutPopup!.IsOpen = false;
            Lay(() => { S.ShowRail = false; S.ShowPath = false; S.MiniMap = false; });
            ok("without the icons, the path and the map", _railBox.Visibility != Visibility.Visible && _pathRow.Visibility != Visibility.Visible && _mapBox.Visibility != Visibility.Visible);
            HideBottom();
            ok("the panel is hidden", _results.Visibility != Visibility.Visible && _editors.ActualWidth > 300);
            Lay(() => { S.ShowRail = S.ShowPath = S.MiniMap = true; S.SidePlace = "left"; S.PanelPlace = "bottom"; S.ClassicBars = S.MenuInTitle = false; });

            // Ctrl+K Z, Esc Esc
            _view.FocusEditor();
            ok("Ctrl+K waits for the second key", OnKey('K', ModCtrl, true) && _chord.vk == 'K' && !_zen);
            OnKey('Z', 0, true);
            await Idle(700);
            ok("the Zen mode", _zen && _full && _tabRow.Visibility != Visibility.Visible && _side.Visibility != Visibility.Visible && _railBox.Visibility != Visibility.Visible && _ed1.Margin.Left >= 0);
            await Shot("58-light-zen");
            OnKey(0x1B, 0, true);
            ok("one Esc stays", _zen);
            OnKey(0x1B, 0, true);
            await Idle(500);
            ok("Esc Esc leaves", !_zen && !_full && _tabRow.Visibility == Visibility.Visible && _side.Visibility == Visibility.Visible);

            // a tab for a look, pinned tabs, rows
            int n = _docs.Count;
            OpenFromTree(P("announce.php"), true);
            var one = Cur!;
            ok("a click in the tree: a tab for a look", one.Preview && one.TabTitle!.FontStyle == FontStyles.Italic && _docs.Count == n + 1);
            OpenFromTree(P("details.php"), true);
            ok("the next file takes it", Cur!.Name == "details.php" && Cur.Preview && _docs.Count == n + 1 && !_docs.Contains(one), _docs.Count);
            Sci.Str(M.InsertText, 0, " ");
            await Idle(100);
            ok("a change keeps it", !Cur!.Preview);
            Sci.Call(M.Undo);
            OpenFromTree(P("index.php"), true);
            OpenFromTree(P("index.php"));
            ok("a double click keeps it", Cur!.Name == "index.php" && !Cur.Preview);
            OpenFromTree(P("announce.php"), true);
            ok("one more for a look", Cur!.Name == "announce.php" && Cur.Preview);
            var pin = _docs.First(x => x.Name == "details.php");
            Pin(pin);
            ok("pinned: the first one", _docs[0] == pin && _tabs.Children[0] == pin.Tab && pin.TabPin!.Visibility == Visibility.Visible);
            Show(d);
            Sci.Str(M.InsertText, 0, " ");
            await Idle(500);
            ok("the open editors", _openList.Items.Count == _docs.Count && _openBox.IsVisible, _openList.Items.Count);
            await Shot("59-light-tabs");
            Sci.Call(M.Undo);
            var many = Enumerable.Range(1, 14).Select(i => { File.WriteAllText(P("templates/part_" + i + ".html"), "<p>" + i + "</p>\r\n"); return Open(P("templates/part_" + i + ".html"))!; }).ToList();
            Lay(() => S.TabRows = true);
            await Idle(300);
            ok("several rows of tabs", _tabRow.ActualHeight > TabHeight * 1.8 && many.Last().Tab!.IsVisible, _tabRow.ActualHeight);
            await Shot("60-light-tab-rows");
            Lay(() => S.TabRows = false);
            foreach (var x in many) { CloseDoc(x); File.Delete(P("templates/part_" + many.IndexOf(x).ToString() + ".html")); }
            foreach (var f in Directory.GetFiles(P("templates"), "part_*.html")) File.Delete(f);
            await Idle(300);
            ok("one row again", Math.Abs(_tabRow.ActualHeight - TabHeight) < 3, _tabRow.ActualHeight);

            // the problems of all the open files
            File.WriteAllText(P("bad.json"), "{\r\n  \"a\": 1\r\n  \"b\": 2\r\n}\r\n");
            File.WriteAllText(P("bad.css"), "a { color: red;\r\nb { }\r\n");
            Open(P("bad.json")); Open(P("bad.css"));
            Show(d);
            ShowBottom("problems");
            await Wait(() => _docs.Count(x => x.Problems.Count > 0) >= 2, 20000);
            await Idle(300);
            var rows = _problems.Items.OfType<ProblemRow>().ToList();
            ok("problems of the files that are not on the screen", rows.Count(r => r.Problem == null) >= 2 && Cur == d, rows.Count);
            await Shot("61-light-problems");
            var js = rows.First(r => r.Problem != null && r.Doc.Name == "bad.json");
            OpenProblem(js);
            ok("a click goes to the line", Cur!.Name == "bad.json" && Sci.CaretLine == js.Problem!.Line - 1, Cur!.Name + ":" + Sci.CaretLine);
            foreach (var id in BottomIds) { ShowBottom(id); if (id == "output") ok("the output", _output.Text.Length > 0 && _output.IsVisible); }
            ok("an empty tab says how to fill it", _bottom == "log" && _botHint.IsVisible);
            await Shot("62-light-panel-empty");
            HideBottom();
            foreach (var x in _docs.Where(x => x.Name.StartsWith("bad.")).ToList()) CloseDoc(x);
            File.Delete(P("bad.json")); File.Delete(P("bad.css"));

            // the status bar
            Show(d);
            var pick = MenuOf(EncodingPick());
            ok("save as / read again as", pick.Items.OfType<MenuItem>().Count() >= 8);
            OpenMenu(pick, _docButtons[3]);
            await Shot("63-light-encoding");
            pick.IsOpen = false;
            ok("the zoom", ZoomItems().OfType<MenuItem>().Count() == 8);

            // the welcome page
            S.GuideSteps.Clear();
            var w = ShowWelcome();
            await Wait(() => w.Line!.Text.Contains("PHP") && !w.Line.Text.Contains("…"), 8000);
            await Idle(300);
            ok("the welcome page", Cur!.Page == "welcome" && w.IsVisible && !_ed1.IsVisible && w.Line!.Text.StartsWith(AppInfo.Version), w.Line!.Text);
            ok("the first page tells about this version", w.AllText().Contains(Loc.T("wel.news", AppInfo.Version)) && w.AllText().Contains(News.Short), AppInfo.Version);
            await Shot("64-light-welcome");
            var g = Guide.All[0];
            g.Mark(S, g.Steps[0], true); g.Mark(S, g.Steps[1], true);
            w.Go("first");
            ok("a walkthrough", w.At == "first" && g.Count(S) == 2);
            await Shot("65-light-guide");
            w.Go("mysql");
            ok("a step that is a fact", GuideFact("folder") == S.Folder && (GuideFact("dbAdd").Length > 0) == (DbSites.Count > 0));
            bool none = DbSites.Count == 0;
            if (none) DbSites.Add(new DbSite { Id = "guide", Name = "root@localhost", Database = "site" });
            w.Refresh();
            ok("the database is there: the step is done", GuideFact("dbAdd").Length > 0 && Guide.All.First(x => x.Id == "mysql").Count(S, x => GuideFact(x).Length > 0) > 0);
            await Shot("79-light-guide-database");
            if (none) DbSites.Clear();
            w.Go("news");
            ok("the news begin with this version", w.AllText().Contains(Loc.T("wel.news", AppInfo.Version)) && News.All.SelectMany(v => v.Things).All(t => w.AllText().Contains(Loc.T(t.TextKey))));
            await Shot("66-light-news");
            SetTheme("dark");
            w.Go("");
            await Shot("67-dark-welcome");
            ok("saving a page does nothing", Save(Cur!) && !Cur!.IsDirty);
            Run("split");
            await Idle(300);
            ok("a page in one half, a text in the other", w.IsVisible && _ed2.IsVisible && _ed2.Doc!.Page.Length == 0);
            Run("split");
            CloseDoc(_docs.First(x => x.Page == "welcome"));
            ok("the page is closed", _view.IsVisible && Cur!.Page.Length == 0 && !w.IsVisible);

            // the settings: search, changed, for the folder
            var set = ShowSettings();
            set.Find.Text = "шрифт";
            await Idle(300);
            ok("a search in the settings", set.Shown.Count == 2 && set.Shown.All(x => x.Id.StartsWith("Font")), string.Join(" ", set.Shown.Select(x => x.Id)));
            await Shot("68-dark-settings-search");
            set.Find.Text = "";
            int tab = S.TabSize;
            set.Set(SettingsList.All.First(x => x.Id == "FontSize"), 14);
            set.SetMode("changed");
            await Idle(300);
            ok("the changed ones", set.Shown.Any(x => x.Id == "FontSize"), string.Join(" ", set.Shown.Select(x => x.Id)));
            await Shot("69-dark-settings-changed");
            set.Reset(SettingsList.All.First(x => x.Id == "FontSize"));
            ok("reset", S.FontSize == new Settings().FontSize);
            set.SetMode("folder");
            set.Set(SettingsList.All.First(x => x.Id == "TabSize"), 8);
            await Idle(300);
            ok("a value for the folder", S.TabSize == 8 && (int)S.User("TabSize")! == tab);
            await Shot("70-dark-settings-folder");
            SetFolder(Path.Combine(dir, "include"));
            ok("another folder: the user's value again", S.TabSize == tab, S.TabSize);
            SetFolder(dir);
            ok("back: the folder's value", S.TabSize == 8, S.TabSize);
            set.SetMode("folder");
            set.Reset(SettingsList.All.First(x => x.Id == "TabSize"));
            ok("the folder has none any more", S.TabSize == tab && !S.IsForFolder("TabSize"));
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            _infos.Children.Clear();
            Show(d);
            ok("nothing is left", _docs.Count == keep.Count && !d.IsDirty, _docs.Count + " " + d.IsDirty);
            Topmost = false;
        }

        // ---------------------------------------------------------- 3.6: the description, the declaration under the line, the changes
        async Task TestCode(string dir)
        {
            void ok(string n, bool c, object? x = null) => SelfTest.Check(n, c, x);
            void eq(string n, string a, string b) => SelfTest.Eq(n, a, b);
            var keep = _docs.ToList();
            var was = S.Folder;
            var v = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_site", "code36");
            if (Directory.Exists(v)) { foreach (var f in Directory.GetFiles(v, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(v, true); }
            Directory.CreateDirectory(Path.Combine(v, "include"));
            string P(string n) => Path.Combine(v, n.Replace('/', '\\'));
            void put(string n, string t, string enc = "utf-8") => File.WriteAllBytes(P(n), TextEnc.Get(enc).Encode(t.Replace("\n", "\r\n")));
            put("include/lib.php", "<?php\n\n/**\n * Раздачи одной категории, новые сверху.\n *\n * @param mysqli $db соединение с базой\n * @param int $category номер категории, 0 = все\n * @param int $page страница, с первой\n * @return array<int, array> строки таблицы torrents\n * @throws RuntimeException если база не отвечает\n */\nfunction get_torrents(mysqli $db, int $category = 0, int $page = 1): array\n{\n    $limit = 50;\n    $from = ($page - 1) * $limit;\n    $sql = \"SELECT * FROM torrents WHERE category = $category LIMIT $from, $limit\";\n    return $db->query($sql)->fetch_all();\n}\n\nclass Tracker\n{\n    /** Адрес для клиента. @deprecated вместо него url() */\n    public function announce(string $key): string\n    {\n        return 'https://site/announce.php?passkey=' . $key;\n    }\n}\n");
            put("page.php", "<?php\nrequire 'include/lib.php';\n\n$t = new Tracker();\necho $t->announce('abc');\n$rows = get_torrents($db, 3);\n$n = strlen('abc');\n\nforeach ($rows as $row) {\n    echo $row['name'];\n}\n// конец\n", "windows-1251");
            SetTheme("dark");
            SetFolder(v);
            Topmost = true;
            Activate();
            Native.SetForegroundWindow(Hwnd);
            var d = Open(P("page.php"))!;
            await UpdateIndex();
            _types = null;
            await Idle(400);
            int At(string part, int plus = 1) => TextByte(part) + plus;

            string card() { var b = new StringBuilder(); void walk(DependencyObject o) { if (o is TextBlock t) b.Append(t.Text.Length > 0 && t.Inlines.Count < 2 ? t.Text : string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text))).Append('\n'); foreach (var k in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().Where(k => !(k is System.Windows.Documents.Inline))) walk(k); } if (_card?.Child != null) walk(_card.Child); return b.ToString(); }
            ok("the pointer on a function: its description", NameTip(_view, At("get_torrents(")) && card().Contains("новые сверху") && card().Contains("$category") && card().Contains("номер категории") && card().Contains("lib.php:12"), card());
            await Shot("71-dark-hover");
            LeaveCard();
            await Idle(700);
            ok("the pointer leaves, so does the card", _card == null);
            ok("a method, its class is known", NameTip(_view, At("announce(")) && card().Contains("Tracker::announce") && card().Contains(Loc.T("hover.deprecated")), card());
            CloseCard();
            ok("a class", NameTip(_view, At("Tracker()")) && card().Contains("class Tracker"), card());
            CloseCard();
            ok("a function of PHP", NameTip(_view, At("strlen(")) && card().Contains("strlen(string"), card());
            CloseCard();
            ok("nothing for a string and a comment", !NameTip(_view, At("abc')", 1)) && !NameTip(_view, At("// конец", 5)));

            // the declaration under the line
            Sci.Call(M.GotoPos, At("get_torrents("));
            var before = Sci.Text;
            Peek();
            ok("the declaration under the line", await Wait(() => _peek.IsVisible && _peek.ActualHeight > 50, 5000) && _peek.Sci.CaretLine == 11 && _peek.Sci.LineText(11).StartsWith("function get_torrents"), _peek.Sci.CaretLine);
            await Idle(300);
            ok("the text itself is not touched", Sci.Text == before && !d.IsDirty && Sci.Int(M.AnnotationGetLines, 5) == PeekLines + 1);
            Native.GetWindowRect(_peek.Sci.Handle, out var pr);
            Native.GetWindowRect(Sci.Handle, out var sr);
            ok("it stands inside of the editor", pr.Top > sr.Top && pr.Bottom <= sr.Bottom && pr.Left > sr.Left && pr.Right < sr.Right, pr.Top + " " + pr.Bottom + " / " + sr.Top + " " + sr.Bottom);
            await Shot("72-dark-peek");
            OnKey(0x1B, 0, true);
            ok("Esc closes it", _peekAt == null && !_peek.IsVisible && Sci.Int(M.AnnotationGetLines, 5) == 0);
            Peek();
            await Wait(() => _peek.IsVisible, 5000);
            GoToDefinition();
            ok("F12 goes there", await Wait(() => Cur!.Name == "lib.php" && Sci.CaretLine == 11, 3000), Cur!.Name + ":" + Sci.CaretLine);
            GoBack();
            ok("and back", Cur == d);
            Peek();
            await Wait(() => _peek.IsVisible, 5000);
            Sci.Str(M.InsertText, 0, "");
            Sci.Call(M.GotoPos, Sci.Length);
            TypeText("x");
            await Idle(200);
            ok("typing closes it", _peekAt == null);
            Sci.Call(M.Undo);

            // without git: against the disk
            Sci.ReplaceAllText(Sci.Text.Replace("$n = strlen('abc');", "$n = 5;"));
            ChangeAt(6);
            ok("without git: what is on the disk", d.Base == null && card().Contains("$n = strlen('abc');"), card());
            CloseCard();
            Sci.Call(M.Undo);

            // against the last commit
            if (Git.Exe.Length > 0)
            {
                async Task git(params string[] a) { var r = await Git.Run(v, "", a); if (r.Code != 0) SelfTest.Note(string.Join(" ", a) + ": " + r.Text); }
                await git("init", "-q", "-b", "main");
                await git("config", "user.name", "Тест"); await git("config", "user.email", "t@example.com"); await git("config", "core.autocrlf", "true");
                await git("add", "-A"); await git("commit", "-q", "-m", "Первый");
                await LoadGit();
                ok("the committed text", await Wait(() => d.Base != null, 5000) && d.Changes.Count == 0, d.Changes.Count);
                var t0 = Sci.Text;
                Sci.ReplaceAllText(t0.Replace("get_torrents($db, 3)", "get_torrents($db, 5)").Replace("// конец\r\n", "").Replace("$t = new", "$a = 1;\r\n$b = 2;\r\n$t = new"));
                ok("three changes", await Wait(() => d.Changes.Count == 3, 5000) && string.Concat(d.Changes.Select(c => c.Kind)) == "+~-", string.Join(" ", d.Changes.Select(c => "" + c.Kind + c.Line + "," + c.Count)));
                ok("the strip", (Sci.Int(M.MarkerGet, 3) & 1 << EditorStyle.MarkAdded) != 0 && (Sci.Int(M.MarkerGet, 7) & 1 << EditorStyle.MarkChanged) != 0 && (Sci.Int(M.MarkerGet, 12) & 1 << EditorStyle.MarkGone) != 0, Sci.Int(M.GetMarginMaskN, EditorStyle.MarginChanges));
                Sci.Call(M.GotoPos, 0);
                NextChange(1); NextChange(1);
                ok("to the next change", Sci.CaretLine == 7 && card().Contains("get_torrents($db, 3)") && card().Contains("2 из 3"), Sci.CaretLine + card());
                await Shot("73-dark-change");
                CloseCard();
                var l = ChangesNow();
                UndoChange(l[1], d.Version);
                ok("one place back, the others stay", Sci.Text.Contains("get_torrents($db, 3)") && Sci.Text.Contains("$b = 2;") && !Sci.Text.Contains("// конец"));
                UndoChange(ChangesNow().Last(), d.Version);
                UndoChange(ChangesNow().First(), d.Version);
                eq("all back", t0, Sci.Text);
                Sci.Call(M.Undo); Sci.Call(M.Undo); Sci.Call(M.Undo);
                ok("each is one step of Ctrl+Z", Sci.Text.Contains("get_torrents($db, 5)") && Sci.Text.Contains("$b = 2;"));
                // the first and the last lines, a file without an end of line
                foreach (var (a, b) in new[] { ("a\r\nb\r\nc", "b"), ("a\r\nb", "a\r\nb\r\nc"), ("a", "x\r\na"), ("a\r\nb\r\n", "a"), ("", "a\r\nb\r\n"), ("a\r\nb\r\nc\r\n", "c\r\n") })
                {
                    Sci.ReplaceAllText(b);
                    d.Base = LineChange.Cut(a);
                    for (int i = 0; i < 5 && ChangesNow().Count > 0; i++) UndoChange(ChangesNow().Last(), d.Version);
                    eq("back: " + b.Replace("\r\n", "/") + " to " + a.Replace("\r\n", "/"), a, Sci.Text);
                }
                Sci.ReplaceAllText(t0);
                Save(d);
                ChangesAgain();
                await Wait(() => d.BaseAsked && !_changesBusy && d.Changes.Count == 0, 5000);
                Sci.Str(M.AppendText, 6, "$z=1;\n");
                Save(d);
                await git("commit", "-q", "-am", "Второй");
                await LoadGit();
                ok("after a commit the strip is empty", await Wait(() => d.BaseAsked && !_changesBusy && d.Changes.Count == 0, 5000), d.Changes.Count);
                // one changed place goes into a commit, the other one and what is staged stay
                File.WriteAllText(P("staged.txt"), "x\n");
                await git("add", "staged.txt");
                Sci.ReplaceAllText(Sci.Text.Replace("get_torrents($db, 3)", "get_torrents($db, 7)").Replace("strlen('abc')", "strlen('кот')").Replace("echo $row['name'];", "echo $row['id'];"));
                var piece = ChangesNow();
                ok("two places", piece.Count == 2, piece.Count);
                ok("a commit of one place", await CommitChange(piece[1], "Только id"));
                var shown = d.Encoding.Decode((await Git.Run(v, "", "show", "HEAD:page.php")).Raw);
                ok("only it is in the commit", shown.Contains("$row['id']") && shown.Contains("get_torrents($db, 3)") && !shown.Contains("кот"), shown);
                var st = (await Git.Run(v, "", "status", "--porcelain")).Out.Replace("\n", " ");
                ok("the other place waits, the staged file too", st.Contains(" M page.php") && st.Contains("A  staged.txt") && ChangesNow().Count == 1, st);
                eq("one file in that commit", "page.php", (await Git.Run(v, "", "show", "--name-only", "--format=", "HEAD")).Out.Trim());
                ok("the text here has both", Sci.Text.Contains("$row['id']") && Sci.Text.Contains("strlen('кот')") && !d.IsDirty);
                _infos.Children.Clear();
                S.GitMarks = false;
                ChangesAgain();
                ok("switched off", await Wait(() => d.Base == null, 3000) && Sci.Int(M.GetMarginMaskN, EditorStyle.MarginChanges) == 0xF << C.SC_MARKNUM_HISTORY_REVERTED_TO_ORIGIN);
                S.GitMarks = true;
            }
            else SelfTest.Note("no git here");
            CloseCard();

            // ---------------------------------------------------------- 3.7: many cursors, own commands
            var n = NewDoc("", "", Languages.Get("php"));
            Sci.ReplaceAllText("<?php\r\n$кот = 1;\r\n$котик = $кот + 2;\r\necho $кот;\r\n");
            Sci.Call(M.GotoPos, At("$кот", 3));
            Run("addAll");
            ok("a cursor at every such word", Sci.Int(M.GetSelections) == 3, Sci.Int(M.GetSelections));
            await Shot("74-dark-cursors");
            TypeText("x");
            eq("typed at all of them", "<?php\r\n$x = 1;\r\n$котик = $x + 2;\r\necho $x;\r\n", Sci.Text);
            Sci.ReplaceAllText("abcdef\r\nab\r\nabcdef\r\nabcdef");
            Sci.Call(M.GotoPos, 4);
            Run("cursorDown"); Run("cursorDown"); Run("cursorDown"); Run("cursorDown");
            TypeText("|");
            eq("cursors one under another, past a short line", "abcd|ef\r\nab|\r\nabcd|ef\r\nabcd|ef", Sci.Text);
            Sci.ReplaceAllText("a\r\nbb\r\nccc");
            Sci.Call(M.SetSel, 0, Sci.LineStart(2));
            Run("cursorEnds");
            TypeText(";");
            eq("cursors at the ends of the lines", "a;\r\nbb;\r\nccc", Sci.Text);

            File.Delete(OwnCommand.FilePath);
            EditOwn();
            ok("the examples of own commands", Cur!.Path == OwnCommand.FilePath && _own.Count == 3 && _cmd.ContainsKey("own." + _own[0].Name) && OwnItems().Count() == 5, _own.Count);
            await Shot("75-dark-own-commands");
            Sci.ReplaceAllText("{\"commands\":[{\"name\":\"one\",\"run\":\"php\",\"keys\":\"A\"},{\"name\":\"two\",\"run\":\"php\",\"keys\":\"Ctrl+S\"},{\"name\":\"three\",\"run\":\"php\",\"keys\":\"Ctrl+Alt+Shift+F9\"}]}");
            Save(Cur!);
            ok("a letter and taken keys are refused, free ones work", KeysOf("own.one") == "" && KeysOf("own.two") == "" && KeysOf("own.three") == "Ctrl+Alt+Shift+F9" && _infos.Children.Count == 1, KeysOf("own.three"));
            Sci.ReplaceAllText("{ broken");
            Save(Cur!);
            ok("a broken file says so and breaks nothing", _own.Count <= 3 && _ownError.Length > 0 && OwnItems().Count() > 1, _ownError);
            Sci.ReplaceAllText(OwnCommand.Default);
            Save(Cur!);
            _infos.Children.Clear();
            CloseDoc(Cur!);
            Show(n);
            if (ExeOf("php").Length > 0)
            {
                Sci.ReplaceAllText("до\r\nодин\r\nдва 'три'\r\nпосле");
                Sci.Select(TextByte("один"), TextByte("\r\nпосле"));
                await RunOwn(_own[0]);
                eq("the lines became an array", "до\r\n'один',\r\n'два \\'три\\'',\r\nпосле", Sci.Text);
                Sci.Call(M.Undo);
                ok("one step back", Sci.Text.StartsWith("до\r\nодин"), Sci.Text);
                await RunOwn(new OwnCommand { Name = "bad", Run = "php", Args = new List<string> { "-r", "fwrite(STDERR, 'не вышло'); exit(3);" }, Output = "replace" });
                ok("an error does not touch the text", Sci.Text.StartsWith("до\r\nодин") && _infos.Children.Count == 1 && _output.Text.Contains("не вышло"), _infos.Children.Count);
                _infos.Children.Clear();
            }
            else SelfTest.Note("no php here");
            await RunOwn(new OwnCommand { Name = "file", Run = "php", Args = new List<string> { "{file}" }, Input = "none" });
            ok("a command that needs a file says so", _infos.Children.Count == 1);
            _infos.Children.Clear();
            await RunOwn(new OwnCommand { Name = "none", Run = "no-such-program-37" });
            ok("no such program", _infos.Children.Count == 1);
            File.Delete(OwnCommand.FilePath);
            OwnAgain();
            _infos.Children.Clear();

            // ---------------------------------------------------------- 3.8: translations, unused code, reviewed findings, scratch
            Directory.CreateDirectory(P("include/languages/english"));
            Directory.CreateDirectory(P("include/languages/russian"));
            put("include/languages/english/browse.lang.php", "<?php\n$language['browse'] = array\n(\n\t'title' => 'Torrents',\n\t'forgotten_text' => 'Nobody shows it',\n);\n?>\n");
            put("include/languages/russian/browse.lang.php", "<?php\n$language['browse'] = array\n(\n\t'title' => 'Раздачи',\n\t'forgotten_text' => 'Никто не показывает',\n);\n?>\n", "windows-1251");
            put("list.php", "<?php\n$lang->load('browse');\n$id = $_GET['id'];\necho '<h1>' . $lang->browse['title'] . '</h1>';\necho '<p>' . $lang->browse['new_text'] . '</p>';\n$db->query(\"SELECT * FROM torrents WHERE id = $id\");\n");
            var page = Open(P("list.php"))!;
            for (int i = 0; i < 60 && page.CheckedVersion != page.Version; i++) await Idle(100);
            if (page.CheckedVersion != page.Version)
            {
                // no php.exe here: only the strings
                _langs = LangIndex.Read(v, _langs);
                page.Problems = _langs.Check(TextOf(page));
                page.CheckedVersion = page.Version;
                MarkProblems(Sci, page);
            }
            ok("a missing translation is a warning", page.Problems.Count(p => p.Fix.Length > 0) == 1 && page.Problems.First(p => p.Fix.Length > 0).Line == 5, string.Join(" | ", page.Problems.Select(p => p.Line + " " + p.Message)));
            Sci.GoToLine(4);
            ok("it can be fixed from its line", FixOf()?.Fix == "lang\tbrowse\tnew_text");
            var tw = new TranslateWindow(this, _langs!, "browse", "new_text", "") { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left + 380, Top = Top + 300 };
            tw.Show();
            await Shot("76-dark-translation");
            tw.Close();
            ok("letters that the file cannot hold are refused", !AddStrings("browse", "new_text", new Dictionary<string, string> { ["russian"] = "日本", ["english"] = "x" }) && !File.ReadAllText(P("include/languages/english/browse.lang.php")).Contains("new_text"));
            _infos.Children.Clear();
            var ruDoc = Open(P("include/languages/russian/browse.lang.php"))!;
            Show(page);
            ok("added to both languages", AddStrings("browse", "new_text", new Dictionary<string, string> { ["russian"] = "Новое", ["english"] = "It's new" }) && Cur == page);
            var ruText = TextEnc.Get("windows-1251").Decode(File.ReadAllBytes(P("include/languages/russian/browse.lang.php")));
            ok("the open file keeps its encoding", ruText.Contains("\t'new_text' => 'Новое',\r\n);") && TextOf(ruDoc).Contains("Новое") && !ruDoc.IsDirty, ruText);
            ok("the other one is written on the disk", File.ReadAllText(P("include/languages/english/browse.lang.php")).Contains("\t'new_text' => 'It\\'s new',\r\n);"));
            ok("nothing is missing now", LangIndex.Read(v, _langs).Check(TextOf(page)).Count == 0);

            await FindDeadCode();
            ok("unused: a string and a class method", _ffHits.Any(h => h.Review == "dead:string" && h.Text.Contains("forgotten_text")) && !_ffHits.Any(h => h.Text.Contains("get_torrents") || h.Text.Contains("announce(")), string.Join(" | ", _ffHits.Select(h => h.Review + " " + h.Text)));
            await Shot("77-dark-unused");
            await CheckSecurity();
            int danger = _ffHits.Count;
            var first = _ffHits.First(h => h.Path.EndsWith("list.php"));
            ok("the menu of a finding", HitItems(first).Count == 4);
            Review(first, true);
            ok("a checked finding leaves the list", _ffHits.Count == danger - 1 && _resTitle.Text.Contains(Loc.T("rev.hidden", 1)), _resTitle.Text);
            await CheckSecurity();
            ok("and stays away the next time", _ffHits.Count == danger - 1 && !_ffHits.Any(h => h.Path.EndsWith("list.php")), _ffHits.Count);
            _resReviewed = true;
            RefreshHits(0);
            ok("it can be shown again", _ffHits.Count == danger);
            Review(_ffHits.First(h => h.Path.EndsWith("list.php")), false);
            ok("and taken back", Reviewed.Of(v).Count == 0);

            if (File.Exists(PhpScratch.FilePath)) File.Delete(PhpScratch.FilePath);
            OpenScratch();
            ok("the scratch is a tab", IsScratch(Cur) && Sci.Text.Contains("config.php"));
            if (ExeOf("php").Length > 0)
            {
                var got = await RunPhp();
                ok("the scratch runs", got.Contains("1.5 MB"), got);
                await Shot("78-dark-scratch");
                Sci.ReplaceAllText("<?php\necho getcwd(), \"\\n\", $_SERVER['REMOTE_ADDR'], \"\\nпривет\\n\";\n\nno_such_function();\n");
                got = await RunPhp();
                ok("in the folder of the project, mistakes name the line", got.Contains(v) && got.Contains("127.0.0.1") && got.Contains("привет") && got.Contains(Loc.T("scr.name") + ":4") && !got.Contains("acn-scratch"), got);
                Show(page);
                Sci.ReplaceAllText("<?php\n\n$a = strlen('кот');\n");
                Sci.Select(TextByte("strlen"), TextByte(";"));
                got = await RunPhp();
                ok("the value of a selected expression", got.Trim() == "int(6)", got);
                Sci.Call(M.GotoPos, 0);
                ok("a page is not run as a whole", await RunPhp() == "");
            }
            else SelfTest.Note("no php here: the scratch was not run");
            HideBottom();
            answer = 1;
            foreach (var x in _docs.Except(keep).ToList()) CloseDoc(x);
            SetFolder(was);
            _infos.Children.Clear();
            Topmost = false;
            ok("3.6: nothing is left open", _docs.Count == keep.Count, _docs.Count);
        }

        List<string> answers_ = new List<string>();

        int TextByte(string part) => new Utf8Map(Sci.Text).ToByte(Sci.Text.IndexOf(part, StringComparison.Ordinal));

        const string PhpSample = @"<?php
/**
 * Пример сайта - список раздач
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
