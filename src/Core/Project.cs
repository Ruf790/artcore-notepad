using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    // ------------------------------------------------------------------ sending a folder to the server

    public sealed class DeployItem
    {
        /// <summary>From the folder, with "/".</summary>
        public string Path = "", Hash = "";
        public long Size;
        public bool New;
        /// <summary>The file on the server is not the one that was sent last: somebody changed it there.</summary>
        public bool Foreign;
        public RemoteItem? There;
    }

    /// <summary>Which files differ from the ones on the server; remembers what was sent, so the next time is quick and exact.</summary>
    public sealed class Deploy
    {
        public string Local = "", Remote = "", Site = "";
        /// <summary>Masks of names and folders that stay here, one per line.</summary>
        public string Skip = DefaultSkip;
        public const string DefaultSkip = ".git\n.gitignore\n.svn\n.vs\n.vscode\n.idea\nnode_modules\n*.log\n*.bak\n*.tmp\nThumbs.db\n.DS_Store";
        sealed class Sent { public string Hash = ""; public long Size, Time, LocalTime; }
        readonly Dictionary<string, Sent> _sent = new Dictionary<string, Sent>(StringComparer.Ordinal);
        public bool First => _sent.Count == 0;

        static string FileOf(string local, string site)
        {
            using (var h = SHA1.Create()) return AppPaths.DataFile("deploy-" + string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(local.ToLowerInvariant() + "|" + site)).Take(8).Select(b => b.ToString("x2"))) + ".json");
        }

        public static Deploy Load(string local, string site)
        {
            var d = new Deploy { Local = local, Site = site };
            try
            {
                var f = FileOf(local, site);
                if (!File.Exists(f)) return d;
                var o = Json.ParseObject(File.ReadAllText(f, Encoding.UTF8));
                d.Remote = o.Str("remote");
                d.Skip = o.Str("skip", DefaultSkip);
                foreach (var x in o.Arr("sent").OfType<JObj>()) d._sent[x.Str("p")] = new Sent { Hash = x.Str("h"), Size = long.Parse(x.Str("s", "0")), Time = long.Parse(x.Str("t", "0")), LocalTime = long.Parse(x.Str("l", "0")) };
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { }
            return d;
        }

        public void Save() => AppPaths.WriteAtomic(FileOf(Local, Site), new UTF8Encoding(false).GetBytes(Json.Write(new JObj
        {
            ["local"] = Local, ["remote"] = Remote, ["skip"] = Skip,
            ["sent"] = _sent.Select(x => (object?)new JObj { ["p"] = x.Key, ["h"] = x.Value.Hash, ["s"] = x.Value.Size.ToString(), ["t"] = x.Value.Time.ToString(), ["l"] = x.Value.LocalTime.ToString() }).ToList(),
        }, false)));

        /// <summary>Another folder on the server: what was sent before says nothing about it.</summary>
        public void Target(string remote) { if (remote != Remote) { Remote = remote; _sent.Clear(); } }

        static string Hash(byte[] d) { using (var h = SHA1.Create()) return string.Concat(h.ComputeHash(d).Select(b => b.ToString("x2"))); }

        IEnumerable<string> Files(CancellationToken ct)
        {
            var masks = Skip.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var names = masks.Where(m => !m.Contains("/")).ToList();
            var exact = new HashSet<string>(names.Where(n => n.IndexOf('*') < 0), StringComparer.OrdinalIgnoreCase);
            var stars = names.Where(n => n.IndexOf('*') >= 0).ToList();
            var rx = stars.Count > 0 ? FolderSearch.MaskRegex(string.Join(";", stars)) : null;
            var paths = masks.Where(m => m.Contains("/")).Select(m => m.Trim('/')).ToList();
            bool skip(string rel) => exact.Contains(Path.GetFileName(rel)) || rx != null && rx.IsMatch(Path.GetFileName(rel)) || paths.Any(p => string.Equals(rel, p, StringComparison.OrdinalIgnoreCase) || rel.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
            var stack = new Stack<string>();
            stack.Push("");
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var dir = stack.Pop();
                var full = Path.Combine(Local, dir.Replace('/', Path.DirectorySeparatorChar));
                foreach (var f in Directory.GetFiles(full).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) { var rel = (dir.Length > 0 ? dir + "/" : "") + Path.GetFileName(f); if (!skip(rel)) yield return rel; }
                foreach (var d in Directory.GetDirectories(full).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    var rel = (dir.Length > 0 ? dir + "/" : "") + Path.GetFileName(d);
                    if (!skip(rel) && (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) stack.Push(rel);
                }
            }
        }

        string Full(string rel) => Path.Combine(Local, rel.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>The files to send. The first time (nothing is remembered) sizes are compared, and files of one size by their content.</summary>
        public List<DeployItem> Compare(IRemote r, Action<string> progress, CancellationToken ct)
        {
            var all = new List<DeployItem>();
            foreach (var rel in Files(ct).ToList())
            {
                var i = new FileInfo(Full(rel));
                if (_sent.TryGetValue(rel, out var s) && s.Size == i.Length && s.LocalTime == i.LastWriteTimeUtc.Ticks) continue;
                var data = TextFile.ReadShared(i.FullName);
                var h = Hash(data);
                if (s != null && s.Hash == h) { s.LocalTime = i.LastWriteTimeUtc.Ticks; continue; }
                all.Add(new DeployItem { Path = rel, Hash = h, Size = data.Length });
            }
            var lists = new Dictionary<string, Dictionary<string, RemoteItem>>(StringComparer.Ordinal);
            var missing = new HashSet<string>();
            foreach (var x in all.ToList())
            {
                ct.ThrowIfCancellationRequested();
                int c = x.Path.LastIndexOf('/');
                var dir = c < 0 ? "" : x.Path.Substring(0, c);
                if (!lists.TryGetValue(dir, out var l))
                {
                    progress(dir);
                    l = new Dictionary<string, RemoteItem>(StringComparer.Ordinal);
                    if (!missing.Any(m => dir == m || dir.StartsWith(m + "/")))
                        try { foreach (var y in r.List(dir.Length > 0 ? RemoteSite.Join(Remote, dir) : Remote)) l[y.Name] = y; }
                        catch (RemoteException ex) when (ex.Code == 550 && dir.Length > 0) { missing.Add(dir); }
                    lists[dir] = l;
                }
                if (!l.TryGetValue(x.Path.Substring(c + 1), out var there)) { x.New = true; continue; }
                x.There = there;
                if (_sent.TryGetValue(x.Path, out var s)) x.Foreign = there.Size != s.Size || s.Time != 0 && there.Time != DateTime.MinValue && there.Time.Ticks != s.Time;
                else if (there.Size == x.Size)
                {
                    // the same size: only the content tells
                    progress(x.Path);
                    if (Hash(r.Read(RemoteSite.Join(Remote, x.Path))) == x.Hash) { Remember(x, there); all.Remove(x); }
                }
            }
            return all;
        }

        void Remember(DeployItem x, RemoteItem? there)
        {
            var i = new FileInfo(Full(x.Path));
            _sent[x.Path] = new Sent { Hash = x.Hash, Size = x.Size, Time = there != null && there.Time != DateTime.MinValue ? there.Time.Ticks : 0, LocalTime = i.LastWriteTimeUtc.Ticks };
        }

        /// <summary>Sends one file. The old one is put into "backup" first.</summary>
        public void Send(IRemote r, DeployItem x, string backup)
        {
            var to = RemoteSite.Join(Remote, x.Path);
            var data = TextFile.ReadShared(Full(x.Path));
            x.Hash = Hash(data);
            x.Size = data.Length;
            if (x.There != null)
            {
                var old = r.Read(to);
                var keep = Path.Combine(backup, x.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
                File.WriteAllBytes(keep, old);
            }
            else if (x.Path.Contains("/"))
            {
                var dir = Remote;
                foreach (var p in x.Path.Split('/').Reverse().Skip(1).Reverse())
                {
                    dir = RemoteSite.Join(dir, p);
                    if (_made.Contains(dir)) continue;
                    if (r.Stat(dir) == null) r.MakeDir(dir);
                    _made.Add(dir);
                }
            }
            r.Write(to, data);
            var now = r.Stat(to);
            if (now != null && now.Size >= 0 && now.Size != data.Length) throw new RemoteException(Loc.T("server.notWhole", now.Size, data.Length));
            Remember(x, now);
        }

        readonly HashSet<string> _made = new HashSet<string>();
    }

    // ------------------------------------------------------------------ the log of errors

    public sealed class LogLine
    {
        public string Text = "", File = "", Level = "";
        public int Line, Times = 1;
        public DateTime? Time;

        static readonly Regex Where = new Regex(@"(?: in |\bat |^#\d+ |thrown in )(?<f>(?:[A-Za-z]:[\\/]|/)[^:()<>|""\n]*?\.(?:php\d?|phtml|inc))(?:\((?<l>\d+)\)|:(?<l>\d+)| on line (?<l>\d+))", RegexOptions.CultureInvariant);
        static readonly Regex Stamp = new Regex(@"^\[(?<t>[^\]]{10,60})\]\s*", RegexOptions.CultureInvariant);

        public static LogLine Parse(string s)
        {
            var r = new LogLine { Text = s };
            var t = Stamp.Match(s);
            if (t.Success)
            {
                r.Text = s.Substring(t.Length);
                var v = Regex.Replace(t.Groups["t"].Value, @"\s+(?:[A-Z][A-Za-z]+(?:/[A-Za-z_]+)+|UTC|GMT|[A-Z]{3,4})$", "");
                if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || DateTime.TryParseExact(v, new[] { "ddd MMM dd HH:mm:ss.ffffff yyyy", "ddd MMM dd HH:mm:ss yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d)) r.Time = d;
            }
            var m = Where.Match(s);
            if (m.Success) { r.File = m.Groups["f"].Value; int.TryParse(m.Groups["l"].Value, out r.Line); }
            r.Level = Regex.IsMatch(s, @"\b(?:Fatal error|Parse error|Uncaught|\[(?:crit|emerg|alert)\]|:error\]|\[error\]|ERROR)\b|:error\]|\[error\]", RegexOptions.CultureInvariant) ? "error"
                    : Regex.IsMatch(s, @"\bWarning\b|\[warn\]|:warn\]", RegexOptions.IgnoreCase) ? "warning" : Regex.IsMatch(s, @"\b(?:Notice|Deprecated)\b", RegexOptions.IgnoreCase) ? "notice" : "";
            return r;
        }

        /// <summary>The same thing again and again becomes one line with a number.</summary>
        public static void Add(List<LogLine> all, LogLine x)
        {
            if (all.Count > 0 && all[all.Count - 1].Text == x.Text) { all[all.Count - 1].Times++; all[all.Count - 1].Time = x.Time; return; }
            all.Add(x);
        }

        /// <summary>/home/me/site/browse.php → the file of the folder here: by the longest end of the path that exists.</summary>
        public static string Find(string file, string folder)
        {
            if (File_(file)) return file;
            var p = file.Split('/', '\\').Where(x => x.Length > 0).ToArray();
            for (int i = 0; i < p.Length && folder.Length > 0; i++)
            {
                var f = Path.Combine(new[] { folder }.Concat(p.Skip(i)).ToArray());
                if (p.Skip(i).All(x => x != "..") && File_(f)) return f;
            }
            return "";
        }

        static bool File_(string f) { try { return System.IO.File.Exists(f); } catch (ArgumentException) { return false; } }
    }

    // ------------------------------------------------------------------ conflicts of Git

    public sealed class Conflict
    {
        public int Start, End, Line;
        public string Ours = "", Theirs = "", OurName = "", TheirName = "";

        static readonly Regex Rx = new Regex(@"^<{7}(?: ([^\r\n]*))?\r?\n((?:(?!={7}|\|{7}|<{7})[^\n]*\n)*?)(?:\|{7}[^\n]*\n(?:(?!={7})[^\n]*\n)*?)?={7}[^\n]*\n((?:(?!>{7})[^\n]*\n)*?)>{7}(?: ([^\r\n]*))?(?:\r?\n|$)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        public static List<Conflict> Find(string t)
        {
            if (t.IndexOf("<<<<<<<", StringComparison.Ordinal) < 0) return new List<Conflict>();
            return Rx.Matches(t).Cast<Match>().Select(m => new Conflict
            {
                Start = m.Index, End = m.Index + m.Length, OurName = m.Groups[1].Value.Trim(), Ours = m.Groups[2].Value, Theirs = m.Groups[3].Value, TheirName = m.Groups[4].Value.Trim(),
                Line = t.Take(m.Index).Count(c => c == '\n') + 1,
            }).ToList();
        }

        public string Result(string choice) => choice == "ours" ? Ours : choice == "theirs" ? Theirs : Ours + Theirs;
    }

    // ------------------------------------------------------------------ language files

    public sealed class LangProblem
    {
        public string File = "", Key = "", Kind = "", Text = "";
        public int Line;
    }

    /// <summary>Compares the files of one language with the files of another: what is not translated, what is too much.</summary>
    public static class LangFiles
    {
        /// <summary>Key → (value, line) of a PHP file ($lang['a'] = '…', 'a' => '…', define('A', '…')) or a JSON one.</summary>
        public static Dictionary<string, (string value, int line)> Read(string text, bool json)
        {
            var r = new Dictionary<string, (string, int)>(StringComparer.Ordinal);
            if (json)
            {
                void walk(JObj o, string pre) { foreach (var k in o.Keys.ToList()) if (o[k] is JObj x) walk(x, pre + k + "."); else if (o[k] is string s) r[pre + k] = (s, 1 + text.Substring(0, Math.Max(0, text.IndexOf("\"" + k + "\"", StringComparison.Ordinal))).Count(c => c == '\n')); }
                walk(Json.ParseObject(text), "");
                return r;
            }
            var t = PhpLexer.Cut(text).Where(x => x.Kind != PhpTok.Html).ToList();
            int line = 1, at = 0;
            int lineOf(int p) { for (; at < p; at++) if (text[at] == '\n') line++; return line; }
            bool op(int i, string s) => i >= 0 && i < t.Count && t[i].Kind == PhpTok.Op && t[i].Text == s;
            bool str(int i) => i >= 0 && i < t.Count && t[i].Kind == PhpTok.String && t[i].Length > 1;
            string val(int i) => Unquote(text.Substring(t[i].Start, t[i].Length));
            string whole(int i, out bool simple)
            {
                // 'a' . $b . 'c': the pieces, as they are written
                int e = i, d = 0;
                while (e < t.Count && !(d == 0 && (op(e, ";") || op(e, ",") || op(e, ")") || op(e, "]")))) { if (op(e, "(") || op(e, "[")) d++; else if (op(e, ")") || op(e, "]")) d--; e++; }
                simple = e == i + 1 && str(i) || str(i) && Enumerable.Range(i, e - i).All(k => str(k) || t[k].Kind == PhpTok.Var || t[k].Kind == PhpTok.String);
                return simple ? val(i) : e > i ? text.Substring(t[i].Start, t[e - 1].Start + t[e - 1].Length - t[i].Start) : "";
            }
            var path = new Stack<string>();
            var kinds = new Stack<bool>();
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == PhpTok.Var && op(i + 1, "["))
                {
                    int k = i + 1;
                    var key = new List<string>();
                    while (op(k, "[") && k + 2 < t.Count && op(k + 2, "]")) { key.Add(str(k + 1) ? val(k + 1) : t[k + 1].Text); k += 3; }
                    if (op(k, "=") && key.Count > 0 && k + 1 < t.Count)
                    {
                        if (op(k + 1, "[") || t[k + 1].Word("array")) continue;
                        r[string.Join(".", key)] = (whole(k + 1, out _), lineOf(t[i].Start));
                        i = k;
                    }
                    continue;
                }
                if (op(i, "[") || op(i, "(")) { bool named = op(i - 1, "=>") || op(i, "(") && i > 1 && t[i - 1].Word("array") && op(i - 2, "=>"); int b = op(i, "(") ? i - 3 : i - 2; kinds.Push(named && str(b)); if (named && str(b)) path.Push(val(b)); continue; }
                if (op(i, "]") || op(i, ")")) { if (kinds.Count > 0 && kinds.Pop()) path.Pop(); continue; }
                if (str(i) && op(i + 1, "=>") && i + 2 < t.Count)
                {
                    if (op(i + 2, "[") || t[i + 2].Word("array")) continue;
                    var key = string.Join(".", path.Reverse().Concat(new[] { val(i) }));
                    r[key] = (whole(i + 2, out _), lineOf(t[i].Start));
                }
                else if (t[i].Word("define") && op(i + 1, "(") && str(i + 2) && op(i + 3, ",")) r[val(i + 2)] = (whole(i + 4, out _), lineOf(t[i].Start));
            }
            return r;
        }

        static string Unquote(string s)
        {
            if (s.StartsWith("<<<")) { var l = s.Split('\n'); return string.Join("\n", l.Skip(1).Take(Math.Max(0, l.Length - 2))); }
            char q = s[0];
            s = s.Length > 1 ? s.Substring(1, s.Length - 2) : "";
            return q == '\'' ? s.Replace("\\'", "'").Replace("\\\\", "\\") : s.Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\$", "$").Replace("\\\\", "\\");
        }

        static readonly Regex Holes = new Regex(@"\{\d+\}|%(?:\d+\$)?[-+0]*\d*(?:\.\d+)?[sdufxc]|\{\$?[A-Za-z_][\w\->\[\]'""]*\}|(?<![\w:]):[a-z_]\w*\b", RegexOptions.CultureInvariant);
        static string HolesOf(string s) => string.Join(" ", Holes.Matches(s).Cast<Match>().Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));

        public static List<LangProblem> Compare(string file, Dictionary<string, (string value, int line)> a, Dictionary<string, (string value, int line)> b)
        {
            var r = new List<LangProblem>();
            foreach (var k in a)
            {
                if (!b.TryGetValue(k.Key, out var v)) { r.Add(new LangProblem { File = file, Key = k.Key, Kind = "missing", Text = k.Value.value, Line = 1 }); continue; }
                if (v.value.Trim().Length == 0 && k.Value.value.Trim().Length > 0) r.Add(new LangProblem { File = file, Key = k.Key, Kind = "empty", Text = k.Value.value, Line = v.line });
                else if (HolesOf(k.Value.value) != HolesOf(v.value)) r.Add(new LangProblem { File = file, Key = k.Key, Kind = "holes", Text = HolesOf(k.Value.value) + " ≠ " + HolesOf(v.value), Line = v.line });
                else if (v.value == k.Value.value && v.value.Count(char.IsLetter) > 3 && v.value.Contains(" ")) r.Add(new LangProblem { File = file, Key = k.Key, Kind = "same", Text = v.value, Line = v.line });
            }
            foreach (var k in b) if (!a.ContainsKey(k.Key)) r.Add(new LangProblem { File = file, Key = k.Key, Kind = "extra", Text = k.Value.value, Line = k.Value.line });
            return r;
        }

        /// <summary>The folders with languages of a project: {english, russian} next to each other, the fullest one first.</summary>
        public static List<string> Guess(string folder)
        {
            foreach (var n in new[] { "languages", "language", "lang", "locale", "locales", "i18n", "translations", "inc/languages", "include/languages", "app/lang", "resources/lang" })
            {
                var d = Path.Combine(folder, n.Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(d)) continue;
                var l = Directory.GetDirectories(d).ToList();
                if (l.Count > 1) return l.OrderByDescending(x => Directory.GetFiles(x, "*", SearchOption.AllDirectories).Length).ToList();
            }
            return new List<string>();
        }
    }

    // ------------------------------------------------------------------ TODO

    public static class Todo
    {
        static readonly Regex Rx = new Regex(@"(?://|\#|/\*|\*|<!--|--|;)[^\n]{0,200}?\b(TODO|FIXME|HACK|XXX|BUG)\b[: ]*([^\r\n]*)", RegexOptions.CultureInvariant);

        public static List<FileHit> Find(string text, string path)
        {
            var r = new List<FileHit>();
            if (text.IndexOf("TODO", StringComparison.Ordinal) < 0 && text.IndexOf("FIXME", StringComparison.Ordinal) < 0 && text.IndexOf("HACK", StringComparison.Ordinal) < 0 && text.IndexOf("XXX", StringComparison.Ordinal) < 0 && text.IndexOf("BUG", StringComparison.Ordinal) < 0) return r;
            int line = 1, at = 0;
            foreach (Match m in Rx.Matches(text))
            {
                int p = m.Groups[1].Index;
                for (; at < p; at++) if (text[at] == '\n') line++;
                var t = m.Groups[2].Value.Replace("*/", "").Replace("-->", "").Trim();
                r.Add(new FileHit { Path = path, Line = line, Index = p, MatchLength = m.Groups[1].Length, Start = 0, Length = m.Groups[1].Length, Text = m.Groups[1].Value + (t.Length > 0 ? "  " + (t.Length > 200 ? t.Substring(0, 200) + "…" : t) : "") });
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ trying a regular expression

    public sealed class RegexHit
    {
        public int Start, Length;
        public List<(string name, int start, string text)> Groups = new List<(string, int, string)>();
    }

    public static class RegexLab
    {
        /// <summary>/…/iu as it stands in PHP, or only the expression.</summary>
        public static (string pattern, string flags) Cut(string s)
        {
            s = s.Trim();
            if (s.Length > 2 && "/#~!@%|".IndexOf(s[0]) >= 0)
            {
                int e = s.LastIndexOf(s[0]);
                if (e > 0 && Regex.IsMatch(s.Substring(e + 1), "^[a-zA-Z]*$")) return (s.Substring(1, e - 1), s.Substring(e + 1));
            }
            return (s, "");
        }

        /// <summary>The same expression as a string of PHP code.</summary>
        public static string PhpString(string pattern, string flags)
        {
            char d = "/#~!@%".FirstOrDefault(c => pattern.IndexOf(c) < 0);
            if (d == 0) { d = '/'; pattern = Regex.Replace(pattern, @"(?<!\\)/", "\\/"); }
            return "'" + (d + pattern + d + flags).Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        }

        public static List<RegexHit> Net(string pattern, string flags, string text)
        {
            var o = RegexOptions.CultureInvariant;
            foreach (var c in flags) o |= c == 'i' ? RegexOptions.IgnoreCase : c == 'm' ? RegexOptions.Multiline : c == 's' ? RegexOptions.Singleline : c == 'x' ? RegexOptions.IgnorePatternWhitespace : 0;
            var rx = new Regex(pattern, o, TimeSpan.FromSeconds(2));
            var r = new List<RegexHit>();
            for (var m = rx.Match(text); m.Success && r.Count < 1000; m = m.NextMatch())
            {
                var h = new RegexHit { Start = m.Index, Length = m.Length };
                for (int i = 1; i < m.Groups.Count; i++) h.Groups.Add((rx.GroupNameFromNumber(i), m.Groups[i].Success ? m.Groups[i].Index : -1, m.Groups[i].Value));
                r.Add(h);
            }
            return r;
        }

        const string Script = @"<?php error_reporting(0); ini_set('pcre.jit', '0');
$p = base64_decode('@P@'); $t = base64_decode('@T@');
$n = preg_match_all($p, $t, $m, PREG_SET_ORDER | PREG_OFFSET_CAPTURE);
if ($n === false) { $e = error_get_last(); echo json_encode(['error' => $e ? preg_replace('~^preg_match_all\(\): ~', '', $e['message']) : preg_last_error_msg()]); exit; }
$r = [];
foreach (array_slice($m, 0, 1000) as $x) { $g = []; foreach ($x as $k => $v) $g[] = [(string)$k, is_array($v) ? $v[1] : -1, base64_encode(is_array($v) ? (string)$v[0] : '')]; $r[] = $g; }
echo json_encode(['m' => $r, 'r' => @W@ === null ? null : base64_encode((string)preg_replace($p, @W@, $t))]);";

        /// <summary>Asks the real PCRE of php.exe. Throws FormatException with its message.</summary>
        public static (List<RegexHit> hits, string? replaced) Php(string exe, string pattern, string flags, string text, string? with)
        {
            string b(string s) => Convert.ToBase64String(new UTF8Encoding(false).GetBytes(s));
            char d = "/#~!@%".FirstOrDefault(c => pattern.IndexOf(c) < 0);
            if (d == 0) d = '\x01';
            var a = Checks.Ask(exe, "", Script.Replace("@P@", b(d + pattern + d + flags)).Replace("@T@", b(text)).Replace("@W@", with == null ? "null" : "base64_decode('" + b(with) + "')"));
            int at = a.IndexOf('{');
            if (at < 0) throw new FormatException(a.Trim().Length > 0 ? a.Trim() : "php");
            var o = Json.ParseObject(a.Substring(at));
            if (o.Str("error").Length > 0) throw new FormatException(o.Str("error"));
            var bytes = new UTF8Encoding(false).GetBytes(text);
            int lastB = 0, lastC = 0;
            int chr(int x) { if (x < lastB) { lastB = 0; lastC = 0; } lastC += Encoding.UTF8.GetCharCount(bytes, lastB, x - lastB); lastB = x; return lastC; }
            var r = new List<RegexHit>();
            foreach (var m in o.Arr("m").OfType<List<object?>>())
            {
                RegexHit? h = null;
                string name = "";
                foreach (var g in m.OfType<List<object?>>())
                {
                    var k = (string)g[0]!; int p = (int)(double)g[1]!; var t = Encoding.UTF8.GetString(Convert.FromBase64String((string)g[2]!));
                    if (h == null) { h = new RegexHit { Start = chr(p), Length = t.Length }; continue; }
                    if (!int.TryParse(k, out _)) { name = k; continue; }            // a named group comes twice
                    h.Groups.Add((name.Length > 0 ? name : k, p < 0 ? -1 : chr(p), t));
                    name = "";
                }
                if (h != null) r.Add(h);
            }
            return (r, o.TryGetValue("r", out var w) && w is string ws ? Encoding.UTF8.GetString(Convert.FromBase64String(ws)) : null);
        }
    }
}
