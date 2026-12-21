using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Where a function is declared, what its parameters are, the check of a whole folder.
    sealed partial class MainWindow
    {
        readonly ProjectIndex _index = new ProjectIndex();
        PhpFunctions? _php;
        bool _phpOwn;

        /// <summary>The functions of PHP: first the list that comes with the program, then the ones of the installed php.exe.</summary>
        PhpFunctions Php
        {
            get
            {
                if (_php != null) return _php;
                _php = new PhpFunctions();
                try { _php.Load(File.ReadAllText(Path.Combine(AppPaths.AppDir, "data", "php-functions.txt"), Encoding.UTF8)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                return _php;
            }
        }

        async void OwnPhp(string exe)
        {
            if (_phpOwn || exe.Length == 0) return;
            _phpOwn = true;
            try
            {
                var text = await Task.Run(() =>
                {
                    var v = Checks.VersionOf(exe);
                    if (v.Length == 0) return "";
                    var cache = AppPaths.DataFile("php-functions-" + v + ".txt");
                    if (File.Exists(cache)) return File.ReadAllText(cache, Encoding.UTF8);
                    var t = Checks.Ask(exe, "", PhpFunctions.DumpScript);
                    if (!t.Contains("\nstrlen(")) return "";
                    File.WriteAllText(cache, t, new UTF8Encoding(false));
                    return t;
                });
                if (text.Length == 0) return;
                // a new list: the old one may be in use in the background
                var n = new PhpFunctions();
                n.Load(File.ReadAllText(Path.Combine(AppPaths.AppDir, "data", "php-functions.txt"), Encoding.UTF8));
                n.Load(text);
                _php = n;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is TimeoutException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { }
        }

        bool InPhp(SciWindow s, int pos)
        {
            if (Cur!.Lang.Id != "php") return false;
            // what was typed a moment ago has no style yet
            if (s.Int(M.GetEndStyled) < pos) s.Call(M.Colourise, s.LineStart(s.LineOf(s.Int(M.GetEndStyled))), pos);
            return s.Int(M.GetStyleIndexAt, Math.Max(0, pos - 1)) >= 104;
        }

        /// <summary>What php.exe does not see: variables with no value or never read, calls with a wrong number of arguments.</summary>
        static List<Problem> PhpDeep(string text, PhpFunctions php, Func<string, List<Definition>>? project, bool vars, bool unused, bool args)
        {
            var r = vars || unused ? PhpVars.Check(text, php, vars, unused) : new List<Problem>();
            if (args) r.AddRange(PhpCalls.Check(text, php, project));
            return r.OrderBy(p => p.Start).ToList();
        }

        string IndexRoot => S.Folder.Length > 0 && (Cur == null || Cur.Path.Length == 0 || Cur.Path.StartsWith(S.Folder, StringComparison.OrdinalIgnoreCase)) ? S.Folder
                          : Cur?.Path.Length > 0 && Cur.Remote == null ? Path.GetDirectoryName(Cur.Path)! : S.Folder;

        Task? _indexing;

        Task UpdateIndex()
        {
            var root = IndexRoot;
            if (root.Length == 0 || !Directory.Exists(root)) return Task.CompletedTask;
            if (_indexing != null && !_indexing.IsCompleted) return _indexing;
            return _indexing = Task.Run(() => { try { _index.Update(root, CancellationToken.None); } catch (OperationCanceledException) { } });
        }

        // ------------------------------------------------------------------ the parameters while typing

        bool _tip;

        void Signature()
        {
            var s = Sci;
            int pos = s.Caret;
            if (!S.PhpTips || Cur!.Lang.Id != "php" || !InPhp(s, pos)) { CloseTip(); return; }
            int from = Math.Max(0, pos - 6000);
            var text = s.Range(from, pos);
            var c = ProjectIndex.CallAt(text, text.Length);
            if (c == null) { CloseTip(); return; }
            var list = new List<string>();
            if (!c.Value.method && Php.Get(c.Value.name) is string f) list.Add(f);
            else
            {
                list.AddRange(ProjectIndex.Scan(s.Length < 1 << 20 ? TextOf(Cur) : "", "x.php").Where(d => Same(d.Name, c.Value.name) && d.Kind == "function").Concat(_index.Find(c.Value.name).Where(d => d.Kind == "function" && d.Signature.Length > 0))
                              .Where(d => c.Value.method == d.Class.Length > 0).Select(d => d.Title));
                if (c.Value.method) list.AddRange(Php.Methods(c.Value.name));
                // when the class is known, only its method
                int open = from + Encoding.UTF8.GetByteCount(text.Substring(0, Math.Max(0, Math.Min(text.Length, c.Value.open))));
                var exact = c.Value.method ? MemberAt(s, open - 1) : null;
                if (exact != null && exact.Signature.Length > 0) list = new List<string> { exact.Class + "::" + exact.Signature };
                list = list.Distinct().Take(4).ToList();
            }
            if (list.Count == 0) { CloseTip(); return; }
            var sig = Wrap(string.Join("\n", list));
            int at = from + Encoding.UTF8.GetByteCount(text.Substring(0, Math.Max(0, Math.Min(text.Length, c.Value.open))));
            s.Str(M.CallTipShow, at, sig);
            _tip = true;
            if (list.Count > 1) return;
            var p = PhpFunctions.ParamRanges(sig);
            if (p.Count == 0) return;
            var r = p[Math.Min(c.Value.arg, p.Count - 1)];
            if (c.Value.arg >= p.Count && !sig.Substring(r.start, r.len).Contains("...")) return;
            var inner = sig.Substring(r.start, r.len);
            int a = Encoding.UTF8.GetByteCount(sig.Substring(0, r.start + inner.Length - inner.TrimStart().Length));
            s.Call(M.CallTipSetHlt, a, a + Encoding.UTF8.GetByteCount(inner.Trim()));
        }

        void CloseTip() { if (_tip) { _tip = false; Sci.Call(M.CallTipCancel); } }

        static string Wrap(string sig) => string.Join("\n", sig.Split('\n').Select(l =>
        {
            var b = new StringBuilder();
            int col = 0;
            foreach (var w in Regex.Split(l, "(?<=, )")) { if (col + w.Length > 110 && col > 0) { b.Append("\n    "); col = 4; } b.Append(w); col += w.Length; }
            return b.ToString();
        }));

        /// <summary>The pointer rests on the name of a function.</summary>
        bool NameTip(EditorView v, int pos)
        {
            var s = v.Sci;
            if (!S.PhpTips || v.Doc?.Lang.Id != "php" || v != _view || !InPhp(s, pos + 1)) return false;
            int a = s.Int(M.WordStartPosition, pos, 1), b = s.Int(M.WordEndPosition, pos, 1);
            if (b - a < 2 || (char)s.ByteAt(b) != '(') return false;
            var known = MemberAt(s, pos);
            if (known != null && known.Signature.Length > 0) { s.Str(M.CallTipShow, a, Wrap(known.Class + "::" + known.Signature) + (known.Path.Length > 0 ? "\n" + Path.GetFileName(known.Path) + ":" + known.Line : "")); return true; }
            var w = s.Range(a, b);
            bool method = a > 1 && (s.Range(a - 2, a) == "->" || s.Range(a - 2, a) == "::");
            var l = method ? _index.Find(w).Where(d => d.Class.Length > 0).Select(d => d.Title).Concat(Php.Methods(w)).Distinct().Take(4).ToList()
                           : Php.Get(w) is string f ? new List<string> { f } : _index.Find(w).Where(d => d.Kind == "function" && d.Class.Length == 0).Select(d => d.Title + "\n" + Path.GetFileName(d.Path) + ":" + d.Line).Take(3).ToList();
            if (l.Count == 0) return false;
            s.Str(M.CallTipShow, a, Wrap(string.Join("\n", l)));
            return true;
        }

        // ------------------------------------------------------------------ F12

        readonly List<(Doc? doc, string path, int pos)> _back = new List<(Doc?, string, int)>();

        void Remember_Place()
        {
            if (Cur == null) return;
            _back.Add((Cur, Cur.Path, Sci.Caret));
            if (_back.Count > 100) _back.RemoveAt(0);
        }

        void GoBack()
        {
            while (_back.Count > 0)
            {
                var b = _back[_back.Count - 1];
                _back.RemoveAt(_back.Count - 1);
                var d = b.doc != null && _docs.Contains(b.doc) ? b.doc : b.path.Length > 0 && File.Exists(b.path) ? Open(b.path) : null;
                if (d == null) continue;
                Show(d);
                Sci.Select(Math.Min(b.pos, Sci.Length), Math.Min(b.pos, Sci.Length));
                Sci.Center();
                _view.FocusEditor();
                return;
            }
            Say(Loc.T("goto.noBack"));
        }

        string WordHere()
        {
            var s = Sci;
            if (s.HasSelection) return s.Selected.Length < 200 ? s.Selected.Trim() : "";
            int p = s.Caret;
            return s.Range(s.Int(M.WordStartPosition, p, 1), s.Int(M.WordEndPosition, p, 1));
        }

        async void GoToDefinition()
        {
            var w = WordHere();
            if (w.Length == 0) { Say(Loc.T("goto.noWord")); return; }
            var d = Cur!;
            if (d.Lang.Id == "php" && !Sci.HasSelection && MemberAt(Sci, Sci.Caret) != null)
            {
                // $db->query(): the class is known, so is the very method
                await UpdateIndex();
                _types = null;
                var mem = Cur == d ? MemberAt(Sci, Sci.Caret) : null;
                if (mem != null && mem.Path.Length > 0)
                {
                    Remember_Place();
                    if (Same(mem.Path, d.Path) || Open(mem.Path) != null) { Sci.GoToLine(mem.Line - 1); _view.FocusEditor(); }
                    return;
                }
            }
            var own = ProjectIndex.Scan(Sci.Length < 4 << 20 ? TextOf(d) : "", d.Lang.Id == "js" ? "x.js" : "x.php").Where(x => Same(x.Name, w)).Select(x => { x.Path = ""; return x; }).ToList();
            Say(Loc.T("goto.looking"));
            await UpdateIndex();
            _stMsg.Text = "";
            if (Cur != d) return;
            var all = own.Concat(_index.Find(w).Where(x => !Same(x.Path, d.Path))).Take(40).ToList();
            if (all.Count == 0)
            {
                if (d.Lang.Id == "php" && (Php.Get(w) != null || Php.Methods(w).Count > 0)) Info(Loc.T("goto.builtin", Php.Get(w) ?? Php.Methods(w)[0]), (Loc.T("cmd.manual"), () => Manual(w)));
                else Say(Loc.T("goto.notFound", w));
                return;
            }
            void go(Definition x)
            {
                Remember_Place();
                if (x.Path.Length > 0 && Open(x.Path) == null) return;
                Sci.GoToLine(x.Line - 1);
                _view.FocusEditor();
            }
            if (all.Count == 1) { go(all[0]); return; }
            var m = MenuOf(all.Select(x => (object)Item(x.Title + "   " + (x.Path.Length > 0 ? Path.GetFileName(x.Path) : d.Name) + ":" + x.Line, "", () => go(x))));
            m.Placement = PlacementMode.Relative;
            m.PlacementTarget = _editors;
            m.HorizontalOffset = 60;
            m.VerticalOffset = 20;
            m.IsOpen = true;
        }

        void Manual() { var w = WordHere(); if (w.Length > 0) Manual(w); else Say(Loc.T("goto.noWord")); }

        void Manual(string word)
        {
            var lang = Loc.Lang == "en" ? "en" : "ru";
            var m = Php.Get(word) == null ? Php.Methods(word).FirstOrDefault() : null;
            var page = Php.Get(word) != null ? "function." + word : m != null ? m.Substring(0, m.IndexOf('(')).Replace("::", ".") : "";
            Shell(page.Length > 0 ? "https://www.php.net/manual/" + lang + "/" + page.ToLowerInvariant().Replace("__", "").Replace('_', '-') + ".php" : "https://www.php.net/manual-lookup.php?lang=" + lang + "&pattern=" + Uri.EscapeDataString(word));
        }

        void Usages()
        {
            var w = WordHere();
            if (w.Length == 0) { Say(Loc.T("goto.noWord")); return; }
            bool folder = S.Folder.Length > 0;
            FindInFiles(w, !folder, true);
        }

        // ------------------------------------------------------------------ every file of the folder

        static string DangerShort(SecurityHit h) => Loc.T("secs." + h.Kind) + ": " + h.From;
        System.Windows.Controls.Border? _dangerBar;

        /// <summary>What is wrong in a whole sentence, and the way to the place where the data comes from.</summary>
        void ShowDanger(Doc d, SecurityHit h)
        {
            if (_dangerBar != null) _infos.Children.Remove(_dangerBar);
            var go = new List<(string, Action)>();
            if (h.FromPos > 0 && h.FromPos != h.Start) go.Add((Loc.T("sec.source"), () => { Show(d); var m = new Utf8Map(TextOf(d)); int a = m.ToByte(Math.Min(h.FromPos, TextOf(d).Length)); Sci.Select(a, a); Sci.Center(); _view.FocusEditor(); }));
            _dangerBar = Info(h.Message, go.ToArray());
        }

        /// <summary>Where data of visitors gets into queries, the page, files and commands without protection: the whole folder, or the text when there is none.</summary>
        public async Task CheckSecurity()
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            bool folder = Directory.Exists(S.Folder);
            var cur = Cur!;
            if (!folder && cur.Lang.Id != "php") { PickFolder(); folder = Directory.Exists(S.Folder); if (!folder) return; }
            var stop = _ffStop = new CancellationTokenSource();
            var root = S.Folder;
            var open = _docs.Where(d => d.Path.Length > 0 && d.Loaded).ToDictionary(d => d.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            var single = folder ? "" : TextOf(cur);
            var where = cur.Path.Length > 0 ? cur.Path : cur.Title;
            var errors = new List<string>();
            ShowResults(Loc.T("sec.running"), new List<FileHit>());
            try
            {
                var (hits, files) = await Task.Run(() =>
                {
                    var texts = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(8, Environment.ProcessorCount)), CancellationToken = stop.Token };
                    if (!folder) texts[where] = single;
                    else Parallel.ForEach(new FolderSearch { Root = root, Masks = "*.php;*.inc;*.phtml" }.EnumerateFiles(stop.Token).Where(f => f.IndexOf("\\vendor\\", StringComparison.OrdinalIgnoreCase) < 0), po, f =>
                    {
                        try
                        {
                            if (!open.TryGetValue(f, out var t)) { if (new FileInfo(f).Length > 4 << 20) return; var data = TextFile.ReadShared(f); if (TextFile.LooksBinary(data)) return; t = TextFile.Detect(data).Decode(data); }
                            texts[f] = t;
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { lock (errors) errors.Add(f + ": " + ex.Message); }
                    });
                    // twice: a function that calls another one that writes to the database
                    SecuritySummary? known = null;
                    for (int i = 0; i < 2; i++) { var now = new SecuritySummary(); var before = known; Parallel.ForEach(texts.Values, po, t => PhpSecurity.Learn(t, now, before)); known = now; }
                    var all = new List<FileHit>();
                    Parallel.ForEach(texts, po, x =>
                    {
                        foreach (var h in PhpSecurity.Check(x.Value, known))
                        {
                            var l = new List<FileHit>();
                            // the line as a result of the search shows it
                            int a = h.Start > 0 ? x.Value.LastIndexOf('\n', Math.Min(h.Start, x.Value.Length) - 1) + 1 : 0, b = x.Value.IndexOf('\n', h.Start);
                            if (b < 0) b = x.Value.Length;
                            while (a < h.Start && char.IsWhiteSpace(x.Value[a])) a++;
                            if (h.Start - a > 120) a = h.Start - 60;
                            var text = x.Value.Substring(a, Math.Min(300, b - a)).TrimEnd('\r');
                            int s = Math.Min(h.Start - a, text.Length);
                            int line = 1;
                            for (int i = 0; i < h.Start; i++) if (x.Value[i] == '\n') line++;
                            lock (all) all.Add(new FileHit { Path = x.Key, Line = line, Text = text, Start = s, Length = Math.Min(h.Length, text.Length - s), Index = h.Start, MatchLength = h.Length, Note = DangerShort(h), Tag = h });
                        }
                    });
                    return (all, texts.Count);
                });
                var order = new List<string> { "sql", "cmd", "code", "include", "object", "quote", "path", "html", "redirect" };
                var sorted = hits.OrderBy(h => order.IndexOf(((SecurityHit)h.Tag!).Kind)).ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Line).ToList();
                var counts = string.Join("  ·  ", sorted.GroupBy(h => ((SecurityHit)h.Tag!).Kind).Select(g => Loc.T("secs." + g.Key) + ": " + g.Count()));
                ShowResults(sorted.Count == 0 ? Loc.T("sec.none", files) : Loc.T("sec.found", files) + "  " + counts, sorted, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            finally { _ffStop = null; }
        }

        public async Task CheckFolder()
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            if (!Directory.Exists(S.Folder)) { PickFolder(); if (!Directory.Exists(S.Folder)) return; }
            if (!_tools.TryGetValue("php", out var php)) _tools["php"] = php = await Task.Run(() => Checks.Find("php", S.PhpPath));
            if (php.Length == 0) { Info(Loc.T("check.noPhp"), (Loc.T("cmd.settings"), () => new SettingsWindow(this).ShowDialog())); return; }
            var stop = _ffStop = new CancellationTokenSource();
            bool vars = S.CheckVars, unused = S.CheckUnused, args = S.CheckArgs;
            var functions = Php;
            var ix = new ProjectIndex();
            var root = S.Folder;
            var hits = new List<FileHit>();
            var errors = new List<string>();
            int done = 0, total = 0;
            ShowResults(Loc.T("chk.running", 0, "…"), hits);
            try
            {
                var files = await Task.Run(() => new FolderSearch { Root = root, Masks = "*.php;*.inc;*.phtml" }.EnumerateFiles(stop.Token).ToList());
                total = files.Count;
                if (args) await Task.Run(() => ix.Update(root, stop.Token));
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += (s, e) => _resTitle.Text = Loc.T("chk.running", done, total);
                timer.Start();
                try
                {
                    await Task.Run(() => Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(8, Environment.ProcessorCount)), CancellationToken = stop.Token }, f =>
                    {
                        try
                        {
                            var data = TextFile.ReadShared(f);
                            if (data.Length < Checks.MaxLength && !TextFile.LooksBinary(data))
                            {
                                var t = TextFile.Detect(data).Decode(data);
                                var p = Checks.Run(Languages.Get("php"), t, php);
                                if (!p.Any(x => !x.Warning)) p.AddRange(PhpDeep(t, functions, ix.Find, vars, unused, args));
                                lock (hits) foreach (var x in p) hits.Add(new FileHit { Path = f, Line = x.Line, Text = (x.Warning ? "" : "✕ ") + x.Message.Replace("\n", "  ·  "), Index = x.Start, MatchLength = x.Length });
                            }
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is TimeoutException) { lock (errors) errors.Add(f + ": " + ex.Message); }
                        Interlocked.Increment(ref done);
                    }));
                }
                finally { timer.Stop(); }
                var sorted = hits.OrderBy(h => !h.Text.StartsWith("✕")).ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Line).ToList();
                int bad = sorted.Count(h => h.Text.StartsWith("✕"));
                ShowResults(Loc.T("chk.done", total, bad, sorted.Count - bad) + (errors.Count > 0 ? "  ·  " + Loc.T("ff.errors", errors.Count) : ""), sorted, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), hits); }
            finally { _ffStop = null; }
        }
    }
}
