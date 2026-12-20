using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    // ------------------------------------------------------------------ copies of every saved version

    public sealed class FileVersion
    {
        public string Store = "";
        public DateTime Time;
        public long Size;
    }

    /// <summary>What was in the file before each save: packed copies in the data folder, up to 60 per file, for 90 days.</summary>
    public static class FileHistory
    {
        const int Keep = 60, Days = 90, MaxSize = 8 << 20;

        static string Dir(string path)
        {
            using (var h = SHA1.Create())
                return Path.Combine(AppPaths.DataDir, "history", string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant())).Take(10).Select(b => b.ToString("x2"))));
        }

        public static void Add(string path, byte[] data) => Add(path, data, DateTime.UtcNow);

        public static void Add(string path, byte[] data, DateTime now)
        {
            if (data.Length == 0 || data.Length > MaxSize) return;
            var last = List(path).FirstOrDefault();
            if (last != null && last.Size == data.Length && Read(last).SequenceEqual(data)) return;
            var dir = Dir(path);
            Directory.CreateDirectory(dir);
            var name = Path.Combine(dir, now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + data.Length + ".gz");
            using (var m = new MemoryStream())
            {
                using (var z = new GZipStream(m, CompressionMode.Compress, true)) z.Write(data, 0, data.Length);
                AppPaths.WriteAtomic(name, m.ToArray());
            }
            File.WriteAllText(Path.Combine(dir, "path.txt"), path);
            var all = List(path);
            foreach (var v in all.Skip(Keep).Concat(all.Skip(5).Where(v => now - v.Time > TimeSpan.FromDays(Days))).Distinct().ToList())
                try { File.Delete(v.Store); } catch (IOException) { }
        }

        /// <summary>The newest first.</summary>
        public static List<FileVersion> List(string path)
        {
            var r = new List<FileVersion>();
            var dir = Dir(path);
            if (!Directory.Exists(dir)) return r;
            foreach (var f in Directory.GetFiles(dir, "*.gz"))
            {
                var m = Regex.Match(Path.GetFileName(f), @"^(\d{8}-\d{6}-\d{3})-(\d+)\.gz$");
                if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t))
                    r.Add(new FileVersion { Store = f, Time = t, Size = long.Parse(m.Groups[2].Value) });
            }
            return r.OrderByDescending(v => v.Time).ToList();
        }

        public static byte[] Read(FileVersion v)
        {
            using (var f = File.OpenRead(v.Store))
            using (var z = new GZipStream(f, CompressionMode.Decompress))
            using (var m = new MemoryStream()) { z.CopyTo(m); return m.ToArray(); }
        }
    }

    // ------------------------------------------------------------------ snippets

    public sealed class SnippetText
    {
        public string Text = "";
        /// <summary>Fields in the order of their numbers, the last is $0 (where the cursor ends). Places in Text, in characters.</summary>
        public List<(int start, int len)> Fields = new List<(int, int)>();
        /// <summary>Every field with all the places where it stands: they are typed together.</summary>
        public List<List<(int start, int len)>> All = new List<List<(int, int)>>();
    }

    /// <summary>snippets.json: language → short word → text with ${1:name} fields and $0. "*" is for every language.</summary>
    public static class Snippets
    {
        public const string Default = @"{
  ""*"": {
    ""date"": ""$DATE""
  },
  ""php"": {
    ""fore"": ""foreach ($${1:items} as $${2:item}) {\n\t$0\n}"",
    ""forek"": ""foreach ($${1:items} as $${2:key} => $${3:value}) {\n\t$0\n}"",
    ""for"": ""for ($${1:i} = 0; $${1:i} < ${2:count}; $${1:i}++) {\n\t$0\n}"",
    ""if"": ""if (${1:condition}) {\n\t$0\n}"",
    ""ife"": ""if (${1:condition}) {\n\t$2\n} else {\n\t$0\n}"",
    ""while"": ""while (${1:condition}) {\n\t$0\n}"",
    ""switch"": ""switch ($${1:value}) {\n\tcase ${2:1}:\n\t\t$0\n\t\tbreak;\n\tdefault:\n}"",
    ""fun"": ""function ${1:name}(${2}): ${3:void}\n{\n\t$0\n}"",
    ""pub"": ""public function ${1:name}(${2}): ${3:void}\n{\n\t$0\n}"",
    ""class"": ""class ${1:Name}\n{\n\tpublic function __construct(${2})\n\t{\n\t\t$0\n\t}\n}"",
    ""try"": ""try {\n\t$0\n} catch (${1:Exception} $${2:e}) {\n\t\n}"",
    ""prep"": ""$stmt = $${1:db}->prepare('${2:SELECT * FROM table WHERE id = ?}');\n$stmt->bind_param('${3:i}', $${4:id});\n$stmt->execute();\n$${5:row} = $stmt->get_result()->fetch_assoc();\n$0"",
    ""hsc"": ""htmlspecialchars($${1:text}, ENT_QUOTES)$0"",
    ""vd"": ""var_dump($${1:value});$0""
  },
  ""html"": {
    ""html5"": ""<!DOCTYPE html>\n<html lang=\""${1:ru}\"">\n<head>\n\t<meta charset=\""utf-8\"">\n\t<meta name=\""viewport\"" content=\""width=device-width, initial-scale=1\"">\n\t<title>${2:Title}</title>\n</head>\n<body>\n\t$0\n</body>\n</html>"",
    ""link"": ""<link rel=\""stylesheet\"" href=\""${1:style.css}\"">$0"",
    ""script"": ""<script src=\""${1:main.js}\""></script>$0"",
    ""table"": ""<table>\n\t<tr><th>${1}</th></tr>\n\t<tr><td>$0</td></tr>\n</table>""
  },
  ""js"": {
    ""fun"": ""function ${1:name}(${2}) {\n\t$0\n}"",
    ""afun"": ""async function ${1:name}(${2}) {\n\t$0\n}"",
    ""log"": ""console.log(${1});$0"",
    ""qs"": ""document.querySelector('${1:#id}')$0"",
    ""on"": ""${1:element}.addEventListener('${2:click}', (e) => {\n\t$0\n});"",
    ""fetch"": ""const ${1:data} = await (await fetch('${2:url}')).json();\n$0"",
    ""for"": ""for (const ${1:item} of ${2:items}) {\n\t$0\n}""
  },
  ""css"": {
    ""media"": ""@media (max-width: ${1:768px}) {\n\t$0\n}"",
    ""flex"": ""display: flex;\nalign-items: ${1:center};\njustify-content: ${2:space-between};\n$0""
  },
  ""sql"": {
    ""sel"": ""SELECT ${1:*} FROM ${2:table} WHERE ${3:id = 1};$0"",
    ""ins"": ""INSERT INTO ${1:table} (${2:columns}) VALUES (${3:values});$0"",
    ""upd"": ""UPDATE ${1:table} SET ${2:column = value} WHERE ${3:id = 1};$0""
  }
}
";
        public static string FilePath => AppPaths.DataFile("snippets.json");

        static Dictionary<string, Dictionary<string, string>> _all = new Dictionary<string, Dictionary<string, string>>();

        /// <summary>Throws FormatException when the user's file is broken (the old list stays).</summary>
        public static void Load()
        {
            var o = Json.ParseObject(File.Exists(FilePath) ? File.ReadAllText(FilePath, Encoding.UTF8) : Default);
            _all = o.Keys.ToDictionary(k => k, k => o.Obj(k).Where(p => p.Value is string).ToDictionary(p => p.Key, p => (string)p.Value!));
        }

        public static string? Get(string lang, string word)
        {
            foreach (var l in Chain(lang)) if (_all.TryGetValue(l, out var d) && d.TryGetValue(word, out var s)) return s;
            return null;
        }

        public static IEnumerable<string> Words(string lang) => Chain(lang).Where(_all.ContainsKey).SelectMany(l => _all[l].Keys).Distinct();

        static string[] Chain(string lang) => lang == "ts" ? new[] { "ts", "js", "*" } : lang == "scss" ? new[] { "scss", "css", "*" } : new[] { lang, "*" };

        public static SnippetText Expand(string s, string indent, string tab, string eol)
        {
            s = s.Replace("$DATE", DateTime.Now.ToString("d", Loc.Culture)).Replace("\r\n", "\n");
            var sb = new StringBuilder();
            var f = new Dictionary<int, (int, int)>();
            var all = new Dictionary<int, List<(int, int)>>();
            var names = new Dictionary<int, string>();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\n') { sb.Append(eol).Append(indent); continue; }
                if (s[i] == '\t') { sb.Append(tab); continue; }
                if (s[i] == '$' && i + 1 < s.Length)
                {
                    var m = Regex.Match(s.Substring(i), @"^\$(?:(\d)|\{(\d)(?::([^}]*))?\})");
                    if (m.Success)
                    {
                        int n = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                        var name = m.Groups[3].Success ? m.Groups[3].Value : names.TryGetValue(n, out var old) ? old : "";
                        if (!f.ContainsKey(n)) { f[n] = (sb.Length, name.Length); names[n] = name; }
                        if (!all.TryGetValue(n, out var places)) all[n] = places = new List<(int, int)>();
                        places.Add((sb.Length, name.Length));
                        sb.Append(name);
                        i += m.Length - 1;
                        continue;
                    }
                }
                sb.Append(s[i]);
            }
            var r = new SnippetText { Text = sb.ToString() };
            foreach (var k in f.Keys.Where(k => k > 0).OrderBy(k => k)) r.Fields.Add(f[k]);
            r.Fields.Add(f.TryGetValue(0, out var z) ? z : (sb.Length, 0));
            r.All = all.Keys.Where(k => k > 0).OrderBy(k => k).Select(k => all[k]).ToList();
            r.All.Add(new List<(int, int)> { r.Fields[r.Fields.Count - 1] });
            return r;
        }
    }

    // ------------------------------------------------------------------ colours

    public static class CssColors
    {
        static readonly Regex Rx = new Regex(@"#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})(?![\w-])|\b(rgba?|hsla?)\(\s*([\d.]+)(?:deg)?\s*[, ]\s*([\d.]+)%?\s*[, ]\s*([\d.]+)%?[^()\n]{0,20}\)", RegexOptions.CultureInvariant);

        public static List<(int start, int len, int rgb)> Find(string text, int max = 5000)
        {
            var r = new List<(int, int, int)>();
            for (var m = Rx.Match(text); m.Success && r.Count < max; m = m.NextMatch())
                if (Value(m) is int v) r.Add((m.Index, m.Length, v));
            return r;
        }

        static int? Value(Match m)
        {
            if (m.Value[0] == '#')
            {
                var h = m.Value.Substring(1);
                if (h.Length < 6) h = string.Concat(h.Select(c => "" + c + c));
                return int.Parse(h.Substring(0, 6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            }
            double n(int g) => double.TryParse(m.Groups[g].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
            double a = n(2), b = n(3), c2 = n(4);
            if (m.Groups[1].Value.StartsWith("rgb")) return a > 255 || b > 255 || c2 > 255 ? (int?)null : (int)a << 16 | (int)b << 8 | (int)c2;
            if (b > 100 || c2 > 100) return null;
            double s = b / 100, l = c2 / 100, q = s * Math.Min(l, 1 - l);
            int f(double k) { k = (k + a / 30) % 12; return (int)Math.Round(255 * (l - q * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
            return f(0) << 16 | f(8) << 8 | f(4);
        }

        /// <summary>The colour in the form the old one had: #abc stays short when it can, rgb() stays rgb(), the transparency stays.</summary>
        public static string Replace(string old, int rgb)
        {
            if (old.StartsWith("#"))
            {
                var h = old.Substring(1);
                var alpha = h.Length == 4 ? h.Substring(3) + h.Substring(3) : h.Length == 8 ? h.Substring(6) : "";
                var v = rgb.ToString("x6");
                if (h.Any(char.IsUpper) && !h.Any(char.IsLower)) v = v.ToUpperInvariant();
                return "#" + v + alpha;
            }
            var t = Regex.Match(old, @"^rgba?\([^,/]*,[^,/]*,[^,/]*(,[^)]*)\)$");
            return (t.Success ? "rgba(" : "rgb(") + (rgb >> 16 & 255) + ", " + (rgb >> 8 & 255) + ", " + (rgb & 255) + (t.Success ? t.Groups[1].Value : "") + ")";
        }
    }

    // ------------------------------------------------------------------ Git: what its answers mean

    public sealed class GitFile
    {
        public string Path = "", From = "";
        /// <summary>M changed, A new, D deleted, R renamed, ? not under git, U conflict.</summary>
        public char State;
        public bool Staged;
    }

    public sealed class GitStatus
    {
        public string Branch = "", Upstream = "";
        public int Ahead, Behind;
        public List<GitFile> Files = new List<GitFile>();

        /// <summary>The answer of "git status --porcelain=v1 -b -z".</summary>
        public static GitStatus Parse(string s)
        {
            var r = new GitStatus();
            var p = s.Split('\0');
            for (int i = 0; i < p.Length; i++)
            {
                var x = p[i];
                if (x.StartsWith("## "))
                {
                    var m = Regex.Match(x, @"^## (?:No commits yet on |Initial commit on )?(.+?)(?:\.\.\.(\S+))?(?: \[(.*)\])?$");
                    r.Branch = m.Groups[1].Value;
                    r.Upstream = m.Groups[2].Value;
                    var a = Regex.Match(m.Groups[3].Value, @"ahead (\d+)");
                    var b = Regex.Match(m.Groups[3].Value, @"behind (\d+)");
                    if (a.Success) r.Ahead = int.Parse(a.Groups[1].Value);
                    if (b.Success) r.Behind = int.Parse(b.Groups[1].Value);
                    continue;
                }
                if (x.Length < 4) continue;
                char st = x[0], w = x[1];
                var f = new GitFile { Path = x.Substring(3), Staged = st != ' ' && st != '?' };
                f.State = st == 'U' || w == 'U' || st == 'A' && w == 'A' || st == 'D' && w == 'D' ? 'U' : st == '?' ? '?' : st == 'R' || st == 'C' ? 'R' : st == 'A' ? 'A' : st == 'D' || w == 'D' ? 'D' : 'M';
                if (st == 'R' || st == 'C') f.From = ++i < p.Length ? p[i] : "";
                r.Files.Add(f);
            }
            return r;
        }
    }

    public sealed class GitCommit
    {
        public string Id = "", Author = "", Subject = "", Path = "";
        public DateTime Time;
        public const string Format = "%x01%H%x02%an%x02%ct%x02%s";

        /// <summary>The answer of "git log --follow --name-only -z --format=…": the file may have had another name then.</summary>
        public static List<GitCommit> Parse(string s)
        {
            var r = new List<GitCommit>();
            foreach (var x in s.Split('\x01').Skip(1))
            {
                var z = x.Split('\x02');
                if (z.Length < 4) continue;
                var rest = z[3].Split(new[] { '\0', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                long.TryParse(z[2], out var t);
                r.Add(new GitCommit { Id = z[0], Author = z[1], Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t), Subject = rest.Length > 0 && rest.Length != 1 || z[3].StartsWith(rest.FirstOrDefault() ?? "\0") ? rest.FirstOrDefault() ?? "" : "", Path = rest.Length > 1 ? rest[rest.Length - 1].Trim() : "" });
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ macros

    public sealed class MacroStep
    {
        /// <summary>A Scintilla message with its text, or a command of the program.</summary>
        public int Message;
        public long W;
        public string? Text;
        public string Command = "";
    }

    public static class Macros
    {
        public static string FilePath => AppPaths.DataFile("macros.json");

        public static Dictionary<string, List<MacroStep>> Load()
        {
            var r = new Dictionary<string, List<MacroStep>>();
            try
            {
                if (!File.Exists(FilePath)) return r;
                foreach (var m in Json.ParseObject(File.ReadAllText(FilePath, Encoding.UTF8)))
                    r[m.Key] = (m.Value as List<object?> ?? new List<object?>()).OfType<JObj>().Select(o => new MacroStep { Message = o.Int("m"), W = o.Long("w"), Text = o.ContainsKey("t") ? o.Str("t") : null, Command = o.Str("c") }).ToList();
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException) { }
            return r;
        }

        public static void Save(Dictionary<string, List<MacroStep>> all)
        {
            var o = new JObj();
            foreach (var m in all)
                o[m.Key] = m.Value.Select(s =>
                {
                    var x = new JObj();
                    if (s.Command.Length > 0) x["c"] = s.Command; else { x["m"] = s.Message; if (s.W != 0) x["w"] = s.W; if (s.Text != null) x["t"] = s.Text; }
                    return (object?)x;
                }).ToList();
            AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(Json.Write(o)));
        }
    }

    // ------------------------------------------------------------------ Markdown

    public enum MdKind { Paragraph, Heading, Code, Quote, List, Item, Table, Row, Cell, Rule }

    public sealed class MdBlock
    {
        public MdKind Kind;
        public int Level;
        /// <summary>Numbered list, checked item, header row.</summary>
        public bool Flag;
        public bool? Checked;
        public string Text = "", Info = "";
        public List<MdBlock> Children = new List<MdBlock>();
        /// <summary>From 1: the preview can follow the text.</summary>
        public int Line;
    }

    public sealed class MdSpan
    {
        public string Text = "", Link = "", Image = "";
        public bool Bold, Italic, Code, Strike;
    }

    public static class Markdown
    {
        public static List<MdBlock> Parse(string text)
        {
            var lines = LineOps.Split(text).Select(l => l.Replace("\t", "    ")).ToList();
            return Blocks(lines, Enumerable.Range(1, lines.Count).ToList(), 0);
        }

        static readonly Regex ListRx = new Regex(@"^( {0,3})([-*+]|\d{1,9}[.)])( +|$)(.*)$");
        static readonly Regex RuleRx = new Regex(@"^ {0,3}(?:(?:- *){3,}|(?:\* *){3,}|(?:_ *){3,})$");

        static List<MdBlock> Blocks(List<string> s, List<int> no, int depth)
        {
            var r = new List<MdBlock>();
            int i = 0;
            while (i < s.Count)
            {
                var l = s[i];
                var t = l.Trim();
                int at = no[i];
                if (t.Length == 0) { i++; continue; }
                Match m;
                if ((m = Regex.Match(l, @"^ {0,3}(`{3,}|~{3,})\s*([^`]*)$")).Success)
                {
                    var f = m.Groups[1].Value;
                    var code = new List<string>();
                    for (i++; i < s.Count && !Regex.IsMatch(s[i], @"^ {0,3}" + Regex.Escape(f) + f[0] + @"*\s*$"); i++) code.Add(s[i]);
                    i++;
                    r.Add(new MdBlock { Kind = MdKind.Code, Text = string.Join("\n", code), Info = m.Groups[2].Value.Trim(), Line = at });
                }
                else if (l.StartsWith("    "))
                {
                    var code = new List<string>();
                    for (; i < s.Count && (s[i].StartsWith("    ") || s[i].Trim().Length == 0); i++) code.Add(s[i].Length > 4 ? s[i].Substring(4) : "");
                    r.Add(new MdBlock { Kind = MdKind.Code, Text = string.Join("\n", code).TrimEnd(), Line = at });
                }
                else if ((m = Regex.Match(l, @"^ {0,3}(#{1,6})(?:\s+(.*?))?(?:\s+#+)?\s*$")).Success) { r.Add(new MdBlock { Kind = MdKind.Heading, Level = m.Groups[1].Length, Text = m.Groups[2].Value, Line = at }); i++; }
                else if (RuleRx.IsMatch(l)) { r.Add(new MdBlock { Kind = MdKind.Rule, Line = at }); i++; }
                else if (t[0] == '>' && depth < 8)
                {
                    var q = new List<string>(); var qn = new List<int>();
                    for (; i < s.Count && s[i].Trim().Length > 0 && (s[i].TrimStart().StartsWith(">") || !Starts(s[i])); i++) { q.Add(Regex.Replace(s[i], @"^\s*> ?", "")); qn.Add(no[i]); }
                    r.Add(new MdBlock { Kind = MdKind.Quote, Children = Blocks(q, qn, depth + 1), Line = at });
                }
                else if ((m = ListRx.Match(l)).Success && depth < 8)
                {
                    bool num = char.IsDigit(m.Groups[2].Value[0]);
                    var list = new MdBlock { Kind = MdKind.List, Flag = num, Line = at, Level = num ? int.Parse(Regex.Match(m.Groups[2].Value, @"\d+").Value) : 0 };
                    while (i < s.Count && (m = ListRx.Match(s[i])).Success && char.IsDigit(m.Groups[2].Value[0]) == num && !RuleRx.IsMatch(s[i]))
                    {
                        int ind = m.Groups[1].Length + m.Groups[2].Length + Math.Max(1, Math.Min(4, m.Groups[3].Length));
                        var it = new List<string> { m.Groups[4].Value }; var itn = new List<int> { no[i] };
                        for (i++; i < s.Count; i++)
                        {
                            if (s[i].Trim().Length == 0)
                            {
                                int k = i; while (k < s.Count && s[k].Trim().Length == 0) k++;
                                if (k >= s.Count || s[k].Length - s[k].TrimStart().Length < ind) break;
                                it.Add(""); itn.Add(no[i]); continue;
                            }
                            int lead = s[i].Length - s[i].TrimStart().Length;
                            if (lead >= ind) it.Add(s[i].Substring(ind));
                            else if (Starts(s[i])) break;
                            else it.Add(s[i].TrimStart());
                            itn.Add(no[i]);
                        }
                        var item = new MdBlock { Kind = MdKind.Item, Line = itn[0] };
                        var task = Regex.Match(it[0], @"^\[([ xX])\] ");
                        if (task.Success) { item.Checked = task.Groups[1].Value != " "; it[0] = it[0].Substring(4); }
                        item.Children = Blocks(it, itn, depth + 1);
                        list.Children.Add(item);
                        int b = i; while (b < s.Count && s[b].Trim().Length == 0) b++;
                        if (b < s.Count && ListRx.IsMatch(s[b])) i = b;
                    }
                    r.Add(list);
                }
                else if (l.Contains("|") && i + 1 < s.Count && Regex.IsMatch(s[i + 1], @"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$") && s[i + 1].Contains("-") && Cells(l).Count == Cells(s[i + 1]).Count)
                {
                    var tb = new MdBlock { Kind = MdKind.Table, Line = at };
                    tb.Info = string.Join("", Cells(s[i + 1]).Select(c => c.StartsWith(":") && c.EndsWith(":") ? "c" : c.EndsWith(":") ? "r" : "l"));
                    void row(string x, bool head, int ln) => tb.Children.Add(new MdBlock { Kind = MdKind.Row, Flag = head, Line = ln, Children = Cells(x).Select(c => new MdBlock { Kind = MdKind.Cell, Text = c }).ToList() });
                    row(l, true, at);
                    for (i += 2; i < s.Count && s[i].Trim().Length > 0 && s[i].Contains("|"); i++) row(s[i], false, no[i]);
                    r.Add(tb);
                }
                else
                {
                    var p = new List<string> { l.TrimStart() };
                    for (i++; i < s.Count && s[i].Trim().Length > 0; i++)
                    {
                        var u = Regex.Match(s[i], @"^ {0,3}(=+|-+)\s*$");
                        if (u.Success) { r.Add(new MdBlock { Kind = MdKind.Heading, Level = u.Groups[1].Value[0] == '=' ? 1 : 2, Text = string.Join(" ", p.Select(x => x.Trim())), Line = at }); p.Clear(); i++; break; }
                        if (Starts(s[i]) && !Regex.IsMatch(s[i], @"^ {0,3}(?!1[.)])\d+[.)]")) break;
                        p.Add(s[i].TrimStart());
                    }
                    if (p.Count == 0) continue;
                    var txt = string.Join("\n", p);
                    if (Regex.IsMatch(txt, @"^<!--[\s\S]*-->\s*$")) continue;
                    r.Add(new MdBlock { Kind = MdKind.Paragraph, Text = txt, Line = at });
                }
            }
            return r;
        }

        static bool Starts(string l) => Regex.IsMatch(l, @"^ {0,3}(#{1,6}\s|>|`{3}|~{3})") || ListRx.IsMatch(l) || RuleRx.IsMatch(l);

        static List<string> Cells(string l)
        {
            l = l.Trim();
            if (l.StartsWith("|")) l = l.Substring(1);
            if (l.EndsWith("|") && !l.EndsWith("\\|")) l = l.Substring(0, l.Length - 1);
            return Regex.Split(l, @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|")).ToList();
        }

        static readonly Regex InlineRx = new Regex(@"\\([\\`*_{}\[\]()#+\-.!~|<>])|(`+)(.+?)(?<!`)\2(?!`)|!\[([^\]]*)\]\(\s*<?([^)\s>]*)>?[^)]*\)|\[((?:[^\[\]]|!\[[^\]]*\]\([^)]*\)|\[[^\]]*\])*)\]\(\s*<?([^)\s>]*)>?[^)]*\)|<((?:https?|mailto):[^>\s]+)>|(?<![\w""'=])(https?://[^\s<>()]+[^\s<>().,;:!?'""])|(\*\*\*|___|\*\*|__|\*|_|~~)|( {2,}\n|<br\s*/?>)", RegexOptions.Singleline);

        /// <summary>Bold, italic, code, links of one paragraph; a line break is a span "\n".</summary>
        public static List<MdSpan> Inline(string s)
        {
            var r = new List<MdSpan>();
            Inline(s, new MdSpan(), r, 0);
            return r;
        }

        static void Inline(string s, MdSpan st, List<MdSpan> r, int depth)
        {
            bool b = st.Bold, it = st.Italic, sk = st.Strike;
            void put(string x, string image = "", bool code = false, string? link = null)
            {
                if (x.Length == 0 && image.Length == 0) return;
                r.Add(new MdSpan { Text = x, Image = image, Code = code, Bold = b, Italic = it, Strike = sk, Link = link ?? st.Link });
            }
            int pos = 0;
            for (var m = InlineRx.Match(s); m.Success; m = InlineRx.Match(s, pos))
            {
                var plain = s.Substring(pos, m.Index - pos).Replace("\n", " ");
                pos = m.Index + m.Length;
                if (m.Groups[10].Success)
                {
                    var k = m.Groups[10].Value;
                    char before = m.Index > 0 ? s[m.Index - 1] : ' ', after = pos < s.Length ? s[pos] : ' ';
                    bool on = k == "~~" ? sk : k.Length == 3 ? b && it : k.Length == 2 ? b : it;
                    bool closes = on && !char.IsWhiteSpace(before), opens = !on && !char.IsWhiteSpace(after) && s.IndexOf(k, pos, StringComparison.Ordinal) > pos;
                    if (k[0] == '_' && (char.IsLetterOrDigit(before) && !closes || closes && char.IsLetterOrDigit(after))) opens = closes = false;
                    if (!opens && !closes) { put(plain + k); continue; }
                    put(plain);
                    if (k == "~~") sk = !sk; else { if (k.Length >= 2) b = !b; if (k.Length != 2) it = !it; }
                    continue;
                }
                put(plain);
                if (m.Groups[1].Success) put(m.Groups[1].Value);
                else if (m.Groups[3].Success) put(m.Groups[3].Value.Length > 2 && m.Groups[3].Value[0] == ' ' && m.Groups[3].Value.EndsWith(" ") ? m.Groups[3].Value.Trim() : m.Groups[3].Value, code: true);
                else if (m.Groups[5].Success) put(m.Groups[4].Value, m.Groups[5].Value);
                else if (m.Groups[7].Success) { if (depth < 4) Inline(m.Groups[6].Value, new MdSpan { Bold = b, Italic = it, Strike = sk, Link = m.Groups[7].Value }, r, depth + 1); else put(m.Groups[6].Value); }
                else if (m.Groups[8].Success) put(m.Groups[8].Value, link: m.Groups[8].Value);
                else if (m.Groups[9].Success) put(m.Groups[9].Value, link: m.Groups[9].Value);
                else r.Add(new MdSpan { Text = "\n" });
            }
            put(s.Substring(pos).Replace("\n", " "));
        }
    }
}
