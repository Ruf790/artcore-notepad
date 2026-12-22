using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>
    /// The strings of the languages of a site. Four ways to write them are known, told apart by the name of the group:
    ///   "browse"    $language['browse'] = array('title' => …)      used as $lang->browse['title']
    ///   "$l"        $l['title'] = …            (MyBB)              used as $lang->title
    ///   "$lang"     $lang['title'] = …         (phpBB, CodeIgniter) used as $lang['title']
    ///   "@messages" messages.php: return ['title' => …] (Laravel)  used as __('messages.title')
    /// </summary>
    public sealed class LangIndex
    {
        public sealed class LangFile { public string Path = "", Language = "", Relative = ""; public long Stamp; public Dictionary<string, Dictionary<string, int>> Groups = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal); }

        static readonly Regex Head = new Regex(@"\$(\w+)\s*\[\s*['""](\w+)['""]\s*\]\s*=\s*(?:array\s*\(|\[)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        static readonly Regex Use = new Regex(@"\G\$lang->(\w+)\s*\[\s*(?:'([^'\\]+)'|""([^""\\$]+)"")\s*\]", RegexOptions.CultureInvariant);

        static readonly Regex Single = new Regex(@"^[ \t]*(\$\w+)\s*\[\s*(?:'([^'\\]+)'|""([^""\\$]+)"")\s*\]\s*=(?![=>])\s*(?!array\b|\[)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        static readonly Regex Returns = new Regex(@"^[ \t]*return\s*(?:array\s*\(|\[)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        /// <summary>Names that are used for texts; $row['title'] = … in a file of a language is not one.</summary>
        static readonly Regex TextVar = new Regex(@"^\$_?(l|L|LNG|LANG|lang\w*|txt|phrases?|translations?|strings?|messages?)$", RegexOptions.CultureInvariant);
        static readonly Regex UseProperty = new Regex(@"\G\$lang->([A-Za-z_]\w*)(?!\w|\s*[\[(]|->)", RegexOptions.CultureInvariant);
        static readonly Regex UseCall = new Regex(@"(?<![\w>$:])(?:__|trans|trans_choice|@lang|Lang::get)\(\s*(?:'([\w./-]+)'|""([\w./-]+)"")\s*[,)]", RegexOptions.CultureInvariant);
        /// <summary>What $lang has besides texts.</summary>
        static readonly HashSet<string> Own = new HashSet<string>(StringComparer.Ordinal) { "language", "path", "settings", "fallback", "fallbackLanguage", "version" };

        /// <summary>How the string is written in the code.</summary>
        public static string Show(string group, string key) => group == "$l" ? "$lang->" + key : group[0] == '$' ? group + "['" + key + "']" : group[0] == '@' ? "__('" + group.Substring(1) + "." + key + "')" : "$lang->" + group + "['" + key + "']";

        /// <summary>$l['x'] counts for $lang->x only where it is the way of the whole site.</summary>
        bool _properties;
        Dictionary<string, LangFile> _files = new Dictionary<string, LangFile>(StringComparer.OrdinalIgnoreCase);
        public List<string> Languages = new List<string>();
        public IEnumerable<LangFile> Files => _files.Values;
        public bool Empty => _files.Count == 0;

        /// <summary>A new index; the files that did not change are taken from the old one.</summary>
        public static LangIndex Read(string folder, LangIndex? old = null)
        {
            var r = new LangIndex();
            foreach (var dir in LangFiles.Guess(folder))
            {
                var name = Path.GetFileName(dir);
                bool any = false;
                foreach (var f in Directory.GetFiles(dir, "*.php", SearchOption.AllDirectories))
                {
                    try
                    {
                        var i = new FileInfo(f);
                        long stamp = i.LastWriteTimeUtc.Ticks ^ i.Length;
                        if (old == null || !old._files.TryGetValue(f, out var x) || x.Stamp != stamp)
                        {
                            if (i.Length > 4 << 20) continue;
                            var data = TextFile.ReadShared(f);
                            x = new LangFile { Path = f, Language = name, Relative = f.Substring(dir.Length + 1), Stamp = stamp, Groups = Groups(TextFile.Detect(data).Decode(data), Path.ChangeExtension(f.Substring(dir.Length + 1), null).Replace('\\', '/')) };
                        }
                        r._files[f] = x;
                        any |= x.Groups.Count > 0;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                }
                if (any) r.Languages.Add(name);
            }
            int single = r._files.Values.Sum(f => f.Groups.TryGetValue("$l", out var g) ? g.Count : 0), arrays = r._files.Values.Sum(f => f.Groups.Where(g => g.Key[0] != '$' && g.Key[0] != '@').Sum(g => g.Value.Count));
            r._properties = single > arrays;
            return r;
        }

        /// <summary>Group → key → line.</summary>
        public static Dictionary<string, Dictionary<string, int>> Groups(string text, string file = "")
        {
            var r = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            Dictionary<string, int> of(string g) { if (!r.TryGetValue(g, out var x)) r[g] = x = new Dictionary<string, int>(StringComparer.Ordinal); return x; }
            if (file.Length > 0 && Returns.IsMatch(text)) { foreach (var x in LangFiles.Read(text, false)) of("@" + file)[x.Key] = x.Value.line; return r; }
            int l1 = 1, p1 = 0;
            foreach (Match m in Single.Matches(text))
            {
                if (!TextVar.IsMatch(m.Groups[1].Value)) continue;
                int start = m.Groups[1].Index;
                for (; p1 < start; p1++) if (text[p1] == '\n') l1++;
                of(m.Groups[1].Value)[m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value] = l1;
            }
            foreach (var a in Arrays(text))
            {
                var g = of(a.group);
                int line = 1, at = 0;
                for (int i = a.open + 1; i + 1 < a.close; i++)
                {
                    if (a.t[i].Is("(") || a.t[i].Is("[")) { int d = 0; for (; i < a.close; i++) { if (a.t[i].Is("(") || a.t[i].Is("[")) d++; else if ((a.t[i].Is(")") || a.t[i].Is("]")) && --d == 0) break; } continue; }
                    if (a.t[i].Kind != PhpTok.String || a.t[i].Length < 3 || !a.t[i + 1].Is("=>")) continue;
                    for (; at < a.t[i].Start; at++) if (text[at] == '\n') line++;
                    g[text.Substring(a.t[i].Start + 1, a.t[i].Length - 2)] = line;
                }
            }
            return r;
        }

        /// <summary>$language['browse'] = array( … ): the tokens and where the brackets are.</summary>
        static List<(string group, List<PhpToken> t, int open, int close)> Arrays(string text)
        {
            var r = new List<(string, List<PhpToken>, int, int)>();
            if (!Head.IsMatch(text)) return r;
            var t = PhpLexer.Cut(text);
            for (int i = 0; i + 6 < t.Count; i++)
            {
                if (t[i].Kind != PhpTok.Var || !t[i + 1].Is("[") || t[i + 2].Kind != PhpTok.String || !t[i + 3].Is("]") || !t[i + 4].Is("=")) continue;
                int open = t[i + 5].Is("[") ? i + 5 : t[i + 5].Word("array") && t[i + 6].Is("(") ? i + 6 : -1;
                if (open < 0) continue;
                int d = 0, e = open;
                for (; e < t.Count; e++) { if (t[e].Is("(") || t[e].Is("[")) d++; else if ((t[e].Is(")") || t[e].Is("]")) && --d == 0) break; }
                if (e >= t.Count) break;
                r.Add((text.Substring(t[i + 2].Start + 1, Math.Max(0, t[i + 2].Length - 2)), t, open, e));
                i = e;
            }
            return r;
        }

        public bool HasGroup(string group) => _files.Values.Any(f => f.Groups.ContainsKey(group));

        /// <summary>The languages that do not have this string.</summary>
        public List<string> Without(string group, string key) => Languages.Where(l => !_files.Values.Any(f => f.Language == l && f.Groups.TryGetValue(group, out var g) && (g.ContainsKey(key) || group[0] == '@' && g.Keys.Any(k => k.StartsWith(key + ".", StringComparison.Ordinal))))).ToList();

        /// <summary>The file of a language where the group is. One that is spread over many files: where another language has the string, then the file that the code names, then the fullest one.</summary>
        public LangFile? FileOf(string language, string group, string key = "", string code = "")
        {
            var l = _files.Values.Where(f => f.Language == language && f.Groups.ContainsKey(group)).OrderByDescending(f => f.Groups[group].Count).ThenBy(f => f.Relative, StringComparer.Ordinal).ToList();
            if (l.Count < 2) return l.FirstOrDefault();
            var twin = _files.Values.FirstOrDefault(f => f.Language != language && f.Groups.TryGetValue(group, out var g) && g.ContainsKey(key));
            if (twin != null && l.FirstOrDefault(f => string.Equals(f.Relative, twin.Relative, StringComparison.OrdinalIgnoreCase)) is LangFile same) return same;
            foreach (Match m in Regex.Matches(code, @"(?:load|lang|language|setup)\s*\(\s*['""]([\w/-]+)['""]").Cast<Match>().Reverse())
                if (l.FirstOrDefault(f => Regex.Replace(f.Relative.Replace('\\', '/'), @"(\.lang|_lang)?\.php$", "").EndsWith(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) is LangFile named) return named;
            return l[0];
        }

        /// <summary>Strings that the text uses and a language does not have. What is asked about first (isset, ??) may be missing.</summary>
        public List<Problem> Check(string text)
        {
            var r = new List<Problem>();
            if (Languages.Count == 0) return r;
            void look(int start, int length, string group, string key)
            {
                var rest = text.Substring(start + length, Math.Min(20, text.Length - start - length)).TrimStart();
                if (rest.StartsWith("??", StringComparison.Ordinal) || Regex.IsMatch(rest, @"^\.?=(?!=)")) return;
                if (Regex.IsMatch(text.Substring(Math.Max(0, start - 12), Math.Min(12, start)), @"\b(isset|empty|unset)\s*\(\s*$", RegexOptions.IgnoreCase)) return;
                var no = Without(group, key);
                if (no.Count == 0) return;
                var p = Checks.At(text, start, length, no.Count == Languages.Count ? Loc.T("lang.nowhere", Show(group, key)) : Loc.T("lang.without", Show(group, key), string.Join(", ", no)), true);
                p.Fix = "lang\t" + group + "\t" + key;
                r.Add(p);
            }
            bool calls = _files.Values.Any(f => f.Groups.Keys.Any(k => k[0] == '@'));
            if (!calls && text.IndexOf('$') < 0) return r;
            var vars = new HashSet<string>(_files.Values.SelectMany(f => f.Groups.Keys).Where(k => k[0] == '$' && k != "$l"), StringComparer.Ordinal);
            var tokens = PhpLexer.Cut(text);
            foreach (var t in tokens)
            {
                if (t.Kind != PhpTok.Var) continue;
                if (t.Text == "$lang" && string.CompareOrdinal(text, t.Start + t.Length, "->", 0, 2) == 0)
                {
                    var m = Use.Match(text, t.Start);
                    if (m.Success) { if (HasGroup(m.Groups[1].Value)) look(t.Start, m.Length, m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value); }
                    else if (_properties && (m = UseProperty.Match(text, t.Start)).Success && !Own.Contains(m.Groups[1].Value) && !HasGroup(m.Groups[1].Value)) look(t.Start, m.Length, "$l", m.Groups[1].Value);
                }
                else if (vars.Contains(t.Text))
                {
                    var m = Regex.Match(text.Substring(t.Start + t.Length, Math.Min(200, text.Length - t.Start - t.Length)), @"^\[\s*(?:'([^'\\]+)'|""([^""\\$]+)"")\s*\](?!\s*\[)");
                    if (m.Success) look(t.Start, t.Length + m.Length, t.Text, m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                }
            }
            if (!calls) return r;
            // in templates the calls stand in the HTML; in the code they are names, so that a comment does not count
            var names = new HashSet<int>(tokens.Where(t => t.Kind == PhpTok.Name).Select(t => t.Start));
            var html = tokens.Where(t => t.Kind == PhpTok.Html).ToList();
            foreach (Match m in UseCall.Matches(text))
            {
                if (!names.Contains(m.Index) && !html.Any(h => m.Index >= h.Start && m.Index < h.Start + h.Length)) continue;
                var id = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                int dot = id.IndexOf('.');
                if (dot > 0 && dot < id.Length - 1 && HasGroup("@" + id.Substring(0, dot))) look(m.Index, m.Length, "@" + id.Substring(0, dot), id.Substring(dot + 1));
            }
            return r;
        }

        /// <summary>The text of a language file with one more string at the end of the group, written like the line before it. Null = no such group.</summary>
        public static string? Add(string text, string group, string key, string value, string eol)
        {
            string q(string s) => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
            if (group[0] == '$')
            {
                // behind the last $lang['…'] = …;
                var t = PhpLexer.Cut(text);
                int last = -1;
                for (int i = 0; i + 4 < t.Count; i++) if (t[i].Kind == PhpTok.Var && t[i].Text == group && t[i + 1].Is("[") && t[i + 3].Is("]") && t[i + 4].Is("=")) last = i;
                if (last < 0) return null;
                while (last < t.Count && !t[last].Is(";")) last++;
                if (last >= t.Count || t[last].Length != 1) return null;
                int end = text.IndexOf('\n', t[last].Start);
                end = end < 0 ? text.Length : end > 0 && text[end - 1] == '\r' ? end - 1 : end;
                if (text.IndexOf("?>", t[last].Start, end - t[last].Start, StringComparison.Ordinal) >= 0) end = t[last].Start + 1;
                return text.Substring(0, end) + eol + group + "[" + q(key) + "] = " + q(value) + ";" + text.Substring(end);
            }
            if (group[0] == '@')
            {
                var t = PhpLexer.Cut(text);
                int r = t.FindIndex(x => x.Word("return"));
                if (r < 0 || r + 2 >= t.Count) return null;
                int open = t[r + 1].Is("[") ? r + 1 : t[r + 1].Word("array") ? r + 2 : -1, close;
                if (open < 0 || (close = Close(t, open)) < 0) return null;
                // 'form.title': into the array 'form', when there is one
                var parts = key.Split('.').ToList();
                while (parts.Count > 1)
                {
                    int at = -1;
                    for (int i = open + 1; i + 2 < close; i++)
                    {
                        if (t[i].Kind == PhpTok.String && t[i].Length == parts[0].Length + 2 && string.CompareOrdinal(text, t[i].Start + 1, parts[0], 0, parts[0].Length) == 0 && t[i + 1].Is("=>")) { at = t[i + 2].Is("[") ? i + 2 : t[i + 2].Word("array") ? i + 3 : -2; break; }
                        if (t[i].Is("[") || t[i].Is("(")) i = Close(t, i);
                    }
                    if (at == -2) return null;
                    if (at < 0) break;
                    open = at; close = Close(t, at); parts.RemoveAt(0);
                }
                var line = q(value);
                for (int i = parts.Count - 1; i > 0; i--) line = "[" + q(parts[i]) + " => " + line + "]";
                return Insert(text, t, open, close, q(parts[0]) + " => " + line, eol);
            }
            var a = Arrays(text).FirstOrDefault(x => x.group == group);
            return a.t == null ? null : Insert(text, a.t, a.open, a.close, q(key) + " => " + q(value), eol);
        }

        static int Close(List<PhpToken> t, int open)
        {
            int d = 0;
            for (int e = open; e < t.Count; e++) { if (t[e].Is("(") || t[e].Is("[")) d++; else if ((t[e].Is(")") || t[e].Is("]")) && --d == 0) return e; }
            return -1;
        }

        static string Insert(string text, List<PhpToken> t, int open, int close, string entry, string eol)
        {
            var last = t[close - 1];
            int at = last.Start + last.Length;
            string indent = "\t";
            for (int i = open + 1; i < close; i++)
            {
                if (t[i].Is("(") || t[i].Is("[")) { i = Close(t, i); continue; }
                if (t[i].Kind != PhpTok.String || !t[i + 1].Is("=>")) continue;
                int b = text.LastIndexOf('\n', t[i].Start) + 1;
                var s = text.Substring(b, t[i].Start - b);
                if (s.Trim().Length == 0) indent = s;
            }
            bool comma = last.Is(",") || close - 1 == open;
            // a comment behind the last line stays with that line
            int end = at;
            var tail = Regex.Match(text.Substring(at, t[close].Start - at), @"^[ \t]*(?://|#|/\*)[^\r\n]*");
            if (tail.Success) end = at + tail.Length;
            bool glued = text.Substring(end, t[close].Start - end).IndexOf('\n') < 0;
            return text.Substring(0, at) + (comma ? "" : ",") + text.Substring(at, end - at) + eol + indent + entry + "," + (glued ? eol : "") + text.Substring(end);
        }
    }

    /// <summary>What nobody in the project mentions: functions, methods, files, strings of the languages.</summary>
    public static class DeadCode
    {
        public sealed class Found { public string Kind = "", Name = "", Path = ""; public int Line, Start, Length; }

        static readonly Regex Word = new Regex(@"[\p{L}_][\p{L}\p{N}_]*", RegexOptions.CultureInvariant);
        static readonly Regex FileName = new Regex(@"[\w.-]*[\w-]\.(?:php|inc)\b", RegexOptions.CultureInvariant);
        static string Show(string g, string k) => LangIndex.Show(g, k);
        static readonly HashSet<string> Entry = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "index.php", "install.php", "config.php" };

        sealed class Seen
        {
            /// <summary>Word → how often in the code and the strings of PHP.</summary>
            public Dictionary<string, int> Words = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase), Any = new HashSet<string>(StringComparer.Ordinal);
            public Dictionary<string, HashSet<string>> Keys = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            /// <summary>Groups whose keys are also made up while running: $lang->x[$key], $texts = $lang->x;</summary>
            public HashSet<string> Loose = new HashSet<string>(StringComparer.Ordinal);
            public bool AllLoose;
        }

        /// <param name="texts">Path → text: PHP, JS, HTML and whatever else can name a file; without vendor.</param>
        public static List<Found> Find(string root, IDictionary<string, string> texts, LangIndex? lang)
        {
            var seen = new Seen();
            var langFiles = new HashSet<string>(lang?.Files.Select(f => f.Path) ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var own = new List<(Found f, int count)>();
            foreach (var x in texts)
            {
                var name = System.IO.Path.GetFileName(x.Key);
                foreach (Match m in FileName.Matches(x.Value)) if (!string.Equals(m.Value, name, StringComparison.OrdinalIgnoreCase)) seen.Files.Add(m.Value);
                if (langFiles.Contains(x.Key)) continue;
                bool php = IsPhp(x.Key);
                if (!php) { foreach (Match m in Word.Matches(x.Value)) seen.Any.Add(m.Value); continue; }
                own.AddRange(Php(x.Key, x.Value, seen));
            }
            var r = new List<Found>();
            // a function that only calls itself is not used either
            foreach (var g in own.GroupBy(o => o.f.Name, StringComparer.OrdinalIgnoreCase))
                // "update_" . $x: a name that is put together while running
                if ((seen.Words.TryGetValue(g.Key, out var n) ? n : 0) <= g.Sum(o => o.count) && !Enumerable.Range(1, g.Key.Length - 1).Any(i => g.Key[i] == '_' && seen.Words.ContainsKey(g.Key.Substring(0, i + 1)))) r.AddRange(g.Select(o => o.f));
            foreach (var p in texts.Keys)
            {
                var name = System.IO.Path.GetFileName(p);
                if (!IsPhp(p) || langFiles.Contains(p) || Entry.Contains(name) || seen.Files.Contains(name)) continue;
                // include $dir . '/' . $name . '.php', load('browse')
                var bare = Regex.Replace(name, @"\.(class|inc|lang)?\.?(php|inc|phtml)$|\.\w+$", "", RegexOptions.IgnoreCase);
                if (seen.Any.Contains(bare) && !string.Equals(System.IO.Path.GetDirectoryName(p)!.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
                r.Add(new Found { Kind = "file", Name = name, Path = p, Line = 1 });
            }
            if (lang != null && lang.Languages.Count > 0)
                foreach (var f in lang.Files.Where(f => f.Language == lang.Languages[0]))
                    foreach (var g in f.Groups)
                    {
                        seen.Keys.TryGetValue(g.Key, out var used);
                        bool loose = g.Key[0] == '$' || g.Key[0] == '@' || seen.AllLoose || seen.Loose.Contains(g.Key);
                        foreach (var k in g.Value)
                            if (!(used != null && used.Contains(k.Key)) && !(loose && Loose(seen, k.Key.Substring(k.Key.LastIndexOf('.') + 1)))) r.Add(new Found { Kind = "string", Name = Show(g.Key, k.Key), Path = f.Path, Line = k.Value });
                    }
            return r;
        }

        /// <summary>A key made of pieces, 'state_' . $x: its beginning is somewhere.</summary>
        static bool Loose(Seen s, string key)
        {
            if (s.Any.Contains(key) || !Word.IsMatch(key)) return true;
            for (int i = key.IndexOf('_'); i >= 0 && i + 1 < key.Length; i = key.IndexOf('_', i + 1)) if (s.Any.Contains(key.Substring(0, i + 1)) || s.Any.Contains(key.Substring(i))) return true;
            return char.IsDigit(key[key.Length - 1]) && s.Any.Contains(key.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'));
        }

        static bool IsPhp(string p) => p.EndsWith(".php", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".inc", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".phtml", StringComparison.OrdinalIgnoreCase);

        static List<(Found f, int count)> Php(string path, string text, Seen seen)
        {
            var t = PhpLexer.Cut(text);
            var r = new List<(Found, int)>();
            var words = new List<(string w, int at)>();
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == PhpTok.Name) foreach (var w in t[i].Text.Split('\\')) words.Add((w, t[i].Start));
                else if (t[i].Kind == PhpTok.String && t[i].Length > 2) foreach (Match m in Word.Matches(text.Substring(t[i].Start, t[i].Length))) words.Add((m.Value, t[i].Start + m.Index));
                if (t[i].Kind == PhpTok.Var && t[i].Text == "$lang" && string.CompareOrdinal(text, t[i].Start + 5, "->", 0, 2) == 0)
                {
                    var m = Regex.Match(text.Substring(t[i].Start + 7, Math.Min(200, text.Length - t[i].Start - 7)), @"^(\w+)\s*(?:(\[)\s*(?:'([^'\\]+)'|""([^""\\$]+)"")\s*\])?");
                    if (!m.Success) { seen.AllLoose = true; continue; }
                    var g = m.Groups[1].Value;
                    if (m.Groups[2].Success) { if (!seen.Keys.TryGetValue(g, out var k)) seen.Keys[g] = k = new HashSet<string>(StringComparer.Ordinal); k.Add(m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value); }
                    else seen.Loose.Add(g);
                }
            }
            // comments do not count, the page around the code does
            foreach (var h in t.Where(x => x.Kind == PhpTok.Html)) foreach (Match m in Word.Matches(text.Substring(h.Start, h.Length))) seen.Any.Add(m.Value);
            foreach (var w in words) seen.Any.Add(w.w);
            foreach (var w in words) seen.Words[w.w] = seen.Words.TryGetValue(w.w, out var n) ? n + 1 : 1;

            // the functions, with the range of their body
            var classes = new Stack<(int depth, bool skip)>();
            int depth = 0, line = 1, at = 0;
            bool skip = false, inClass = false;
            for (int i = 0; i + 2 < t.Count; i++)
            {
                if (t[i].Is("{")) { depth++; continue; }
                if (t[i].Is("}")) { depth--; if (classes.Count > 0 && classes.Peek().depth == depth) { classes.Pop(); inClass = classes.Count > 0; skip = inClass && classes.Peek().skip; } continue; }
                if (t[i].Kind != PhpTok.Name || i > 0 && (t[i - 1].Is("->") || t[i - 1].Is("::") || t[i - 1].Is("?->"))) continue;
                if ((t[i].Word("class") || t[i].Word("trait") || t[i].Word("interface") || t[i].Word("enum")) && (t[i + 1].Kind == PhpTok.Name || t[i + 1].Is("{") || t[i + 1].Is("(")))
                {
                    // the parent may call the methods of its children
                    bool child = t[i].Word("interface") || t[i].Word("enum");
                    for (int k = i + 1; k < t.Count && !t[k].Is("{") && !t[k].Is(";"); k++) if (t[k].Word("extends") || t[k].Word("implements")) child = true;
                    classes.Push((depth, child)); inClass = true; skip = child;
                    continue;
                }
                if (!t[i].Word("function")) continue;
                int q = t[i + 1].Is("&") ? i + 2 : i + 1;
                if (q + 1 >= t.Count || t[q].Kind != PhpTok.Name || !t[q + 1].Is("(")) continue;
                if (skip || t[q].Text.StartsWith("__", StringComparison.Ordinal)) continue;
                int e = q + 1, d = 0;
                for (; e < t.Count; e++) { if (t[e].Is("(")) d++; else if (t[e].Is(")") && --d == 0) break; }
                while (e < t.Count && !t[e].Is("{") && !t[e].Is(";")) e++;
                int to = e;
                if (e < t.Count && t[e].Is("{")) { d = 0; for (; to < t.Count; to++) { if (t[to].Is("{")) d++; else if (t[to].Is("}") && --d == 0) break; } }
                int a = t[q].Start, b = to < t.Count ? t[to].Start : text.Length;
                for (; at < a; at++) if (text[at] == '\n') line++;
                var name = t[q].Text;
                r.Add((new Found { Kind = inClass ? "method" : "function", Name = name, Path = path, Line = line, Start = a, Length = t[q].Length }, words.Count(w => w.at >= a && w.at < b && string.Equals(w.w, name, StringComparison.OrdinalIgnoreCase))));
            }
            return r;
        }
    }

    /// <summary>Findings that the user has looked at: "all is well". A line that changes later is shown again.</summary>
    public static class Reviewed
    {
        public static string FilePath => AppPaths.DataFile("reviewed.json");

        public static string Id(string root, FileHit h, string kind)
        {
            var p = root.Length > 0 && h.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? h.Path.Substring(root.Length).TrimStart('\\', '/') : h.Path;
            return p.Replace('\\', '/').ToLowerInvariant() + "|" + kind + "|" + Regex.Replace(h.Text, @"\s+", " ").Trim();
        }

        static JObj All()
        {
            try { return File.Exists(FilePath) ? Json.ParseObject(File.ReadAllText(FilePath, Encoding.UTF8)) : new JObj(); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { return new JObj(); }
        }

        static string Name(string folder) => folder.TrimEnd('\\', '/').ToLowerInvariant();
        public static HashSet<string> Of(string folder) => new HashSet<string>(All().Strings(Name(folder)), StringComparer.Ordinal);

        public static void Set(string folder, string id, bool well)
        {
            var all = All();
            var l = all.Strings(Name(folder)).Where(x => x != id).ToList();
            if (well) l.Add(id);
            all.Remove(Name(folder));
            if (l.Count > 0) all[Name(folder)] = l.Cast<object?>().ToList();
            AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(Json.Write(all)));
        }
    }

    /// <summary>A few lines of PHP to try something: run by php.exe in the folder of the project.</summary>
    public static class PhpScratch
    {
        public static string FilePath => AppPaths.DataFile("scratch.php");

        public static string Default => "<?php\n" + string.Concat(Loc.T("scr.text").Split('\n').Select(l => "// " + l + "\n")) + "\n// require 'config.php';\n\n$bytes = 1536 * 1024;\necho round($bytes / 1024 / 1024, 2), \" MB\\n\";\nvar_dump(date('d.m.Y H:i'));\n";

        /// <summary>What the pages of a site expect of a visitor. php.exe reads it before the text.</summary>
        public const string Prelude = "<?php\n$_SERVER += ['REMOTE_ADDR' => '127.0.0.1', 'HTTP_HOST' => 'localhost', 'SERVER_NAME' => 'localhost', 'HTTP_USER_AGENT' => 'ArtCore Notepad', 'SERVER_PORT' => '80', 'QUERY_STRING' => ''];\n$_SERVER['REQUEST_METHOD'] = 'GET'; $_SERVER['REQUEST_URI'] = $_SERVER['SCRIPT_NAME'] = $_SERVER['PHP_SELF'] = '/scratch.php'; $_SERVER['DOCUMENT_ROOT'] = getcwd();\n";

        /// <summary>The selected code as a whole file; a single expression shows its value. line = where the first line of the code is in the file, from 1.</summary>
        public static string Code(string text, out int line)
        {
            line = 1;
            if (text.IndexOf("<?php", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("<?=", StringComparison.Ordinal) >= 0) return text;
            line = 2;
            var t = PhpLexer.Cut("<?php " + text);
            bool one = t.Count > 1 && !t.Any(x => x.Is(";")) && !(t[1].Kind == PhpTok.Name && Regex.IsMatch(t[1].Text, "^(echo|print|return|if|for|foreach|while|switch|function|class|include|require|include_once|require_once|use|namespace|throw|exit|die|unset|global)$", RegexOptions.IgnoreCase));
            return one ? "<?php\nvar_dump(" + text.Trim() + "\n);" : "<?php\n" + text + (text.TrimEnd().EndsWith(";", StringComparison.Ordinal) || text.TrimEnd().EndsWith("}", StringComparison.Ordinal) ? "" : ";");
        }
    }
}
