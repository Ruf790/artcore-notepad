using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    /// <summary>One file of two folders.</summary>
    public sealed class FolderPair
    {
        /// <summary>From the folder, with "/".</summary>
        public string Path = "";
        /// <summary>'&lt;' only on the left, '&gt;' only on the right, '!' differs, '=' the same, 'e' the same but for the line ends.</summary>
        public char State;
        public long LeftSize, RightSize;
        public DateTime LeftTime, RightTime;
    }

    public static class FolderCompare
    {
        public static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg", "node_modules", ".vs", "__pycache__" };

        static Dictionary<string, FileInfo> Files(string root, List<string> errors, CancellationToken ct)
        {
            var r = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            var todo = new Stack<string>();
            todo.Push("");
            while (todo.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var d = todo.Pop();
                try
                {
                    foreach (var x in new DirectoryInfo(Path.Combine(root, d)).GetFileSystemInfos())
                    {
                        var rel = d.Length > 0 ? d + "/" + x.Name : x.Name;
                        // a link to a folder may lead back here
                        if (x is DirectoryInfo) { if (!Skip.Contains(x.Name) && (x.Attributes & FileAttributes.ReparsePoint) == 0) todo.Push(rel); }
                        else r[rel] = (FileInfo)x;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { errors.Add(d + ": " + ex.Message); }
            }
            return r;
        }

        public static List<FolderPair> Run(string left, string right, List<string> errors, CancellationToken ct, Action<int, int>? progress = null)
        {
            var a = Files(left, errors, ct);
            var b = Files(right, errors, ct);
            var names = a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            var r = new List<FolderPair>();
            for (int i = 0; i < names.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i % 50 == 0) progress?.Invoke(i, names.Count);
                a.TryGetValue(names[i], out var x);
                b.TryGetValue(names[i], out var y);
                var p = new FolderPair { Path = names[i], State = x == null ? '>' : y == null ? '<' : '=' };
                if (x != null) { p.LeftSize = x.Length; p.LeftTime = x.LastWriteTime; }
                if (y != null) { p.RightSize = y.Length; p.RightTime = y.LastWriteTime; }
                if (x != null && y != null)
                    try { p.State = Same(x.FullName, y.FullName); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { errors.Add(names[i] + ": " + ex.Message); p.State = '!'; }
                r.Add(p);
            }
            return r;
        }

        /// <summary>'=', '!' or 'e': only \r differs.</summary>
        public static char Same(string a, string b)
        {
            using (var f = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            using (var g = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                if (f.Length == g.Length)
                {
                    var x = new byte[1 << 16];
                    var y = new byte[1 << 16];
                    while (true)
                    {
                        int n = Fill(f, x), m = Fill(g, y);
                        if (n != m) return '!';
                        if (n == 0) return '=';
                        for (int i = 0; i < n; i++) if (x[i] != y[i]) return '!';
                    }
                }
                if (Math.Max(f.Length, g.Length) > 8 << 20 || Math.Abs(f.Length - g.Length) > Math.Max(f.Length, g.Length) / 2 + 2) return '!';
                byte[] p = new byte[f.Length], q = new byte[g.Length];
                Fill(f, p); Fill(g, q);
                return !TextFile.LooksBinary(p) && p.Where(c => c != 13).SequenceEqual(q.Where(c => c != 13)) ? 'e' : '!';
            }
        }

        static int Fill(Stream s, byte[] b) { int n = 0; while (n < b.Length) { int k = s.Read(b, n, b.Length - n); if (k == 0) break; n += k; } return n; }

        /// <summary>Copies one file; what is overwritten goes to the history of versions first.</summary>
        public static void Copy(string from, string to)
        {
            if (File.Exists(to)) FileHistory.Add(to, TextFile.ReadShared(to));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, true);
        }
    }

    // ------------------------------------------------------------------ .editorconfig

    /// <summary>What .editorconfig says about one file (editorconfig.org).</summary>
    public sealed class EditorConfig
    {
        /// <summary>Null = says nothing.</summary>
        public bool? Tabs, Trim, FinalNewLine;
        public int Indent, Tab;
        public Eol? LineEnd;
        public string Charset = "";
        public bool Empty => Tabs == null && Trim == null && FinalNewLine == null && Indent == 0 && Tab == 0 && LineEnd == null && Charset.Length == 0;
        /// <summary>How wide one step is: indent_size, else tab_width.</summary>
        public int Size => Indent > 0 ? Indent : Tab;

        public static EditorConfig For(string path)
        {
            var files = new List<string>();
            try
            {
                for (var d = Path.GetDirectoryName(Path.GetFullPath(path)); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                {
                    var f = Path.Combine(d, ".editorconfig");
                    if (!File.Exists(f)) continue;
                    files.Insert(0, f);
                    if (Regex.IsMatch(TextFile.Load(f).Text, @"\A(?:\s*(?:[#;].*)?\r?\n)*\s*root\s*=\s*true\b", RegexOptions.IgnoreCase)) break;
                }
                var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in files) foreach (var x in Read(TextFile.Load(f).Text, path.Substring(Path.GetDirectoryName(f)!.TrimEnd('\\', '/').Length + 1).Replace('\\', '/'))) all[x.Key] = x.Value;
                return From(all);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return new EditorConfig(); }
        }

        static EditorConfig From(Dictionary<string, string> p)
        {
            var r = new EditorConfig();
            string v(string k) => p.TryGetValue(k, out var x) && !x.Equals("unset", StringComparison.OrdinalIgnoreCase) ? x.ToLowerInvariant() : "";
            bool? b(string k) => v(k) == "true" ? true : v(k) == "false" ? false : (bool?)null;
            r.Tabs = v("indent_style") == "tab" ? true : v("indent_style") == "space" ? false : (bool?)null;
            r.Trim = b("trim_trailing_whitespace");
            r.FinalNewLine = b("insert_final_newline");
            int n(string k) => int.TryParse(v(k), out var x) && x > 0 && x <= 16 ? x : 0;
            r.Tab = n("tab_width");
            r.Indent = v("indent_size") == "tab" ? r.Tab : n("indent_size");
            var e = v("end_of_line");
            r.LineEnd = e == "lf" ? Eol.Lf : e == "crlf" ? Eol.CrLf : e == "cr" ? Eol.Cr : (Eol?)null;
            var c = v("charset");
            r.Charset = c == "utf-8" ? "utf-8" : c == "utf-8-bom" ? "utf-8-bom" : c == "latin1" ? "windows-1252" : c == "utf-16le" ? "utf-16le" : c == "utf-16be" ? "utf-16be" : "";
            return r;
        }

        /// <summary>The values of the sections that fit; a later one is stronger.</summary>
        public static Dictionary<string, string> Read(string text, string relative)
        {
            var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool on = false;
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l[0] == '#' || l[0] == ';') continue;
                if (l[0] == '[') { int e = l.LastIndexOf(']'); on = e > 1 && Fits(l.Substring(1, e - 1), relative); continue; }
                int q = l.IndexOf('=');
                if (!on || q < 1) continue;
                r[l.Substring(0, q).Trim()] = Regex.Replace(l.Substring(q + 1), @"\s[#;].*$", "").Trim();
            }
            return r;
        }

        /// <summary>*.php, *.{js,ts}, src/**, [abc], {1..5}.</summary>
        public static bool Fits(string glob, string relative)
        {
            var rx = new System.Text.StringBuilder();
            int brace = 0;
            var g = glob.StartsWith("/", StringComparison.Ordinal) ? glob.Substring(1) : glob;
            for (int i = 0; i < g.Length; i++)
            {
                char c = g[i];
                if (c == '\\' && i + 1 < g.Length) rx.Append(Regex.Escape(g[++i].ToString()));
                else if (c == '*') { if (i + 1 < g.Length && g[i + 1] == '*') { i++; if (i + 1 < g.Length && g[i + 1] == '/') { i++; rx.Append("(?:.*/)?"); } else rx.Append(".*"); } else rx.Append("[^/]*"); }
                else if (c == '?') rx.Append("[^/]");
                else if (c == '[') { int e = g.IndexOf(']', i + 1); if (e < 0) { rx.Append("\\["); continue; } var set = g.Substring(i + 1, e - i - 1); rx.Append(set.StartsWith("!") ? "[^" + set.Substring(1).Replace("\\", "\\\\") + "]" : "[" + set.Replace("\\", "\\\\") + "]"); i = e; }
                else if (c == '{')
                {
                    var m = Regex.Match(g.Substring(i), @"^\{([+-]?\d+)\.\.([+-]?\d+)\}");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out var lo) && int.TryParse(m.Groups[2].Value, out var hi) && Math.Abs((long)hi - lo) < 2000) { rx.Append("(?:" + string.Join("|", Enumerable.Range(Math.Min(lo, hi), Math.Abs(hi - lo) + 1)) + ")"); i += m.Length - 1; continue; }
                    int end = g.IndexOf('}', i);
                    // {single} without a comma is itself
                    if (end < 0 || g.IndexOf(',', i, end - i) < 0) { rx.Append("\\{"); continue; }
                    brace++; rx.Append("(?:");
                }
                else if (c == '}' && brace > 0) { brace--; rx.Append(")"); }
                else if (c == ',' && brace > 0) rx.Append("|");
                else rx.Append(Regex.Escape(c.ToString()));
            }
            while (brace-- > 0) rx.Append(")");
            // without a slash the name counts, in whatever folder
            var p = glob.IndexOf('/') < 0 ? "^(?:.*/)?" + rx + "$" : "^" + rx + "$";
            try { return Regex.IsMatch(relative, p, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); }
            catch (Exception ex) when (ex is ArgumentException || ex is RegexMatchTimeoutException) { return false; }
        }

        /// <summary>The text as it is to be written: no spaces at the ends, one line break at the end, the right kind of them.</summary>
        public string Apply(string text)
        {
            if (Trim == true) text = LineOps.TrimEnd(text);
            if (LineEnd != null) text = Regex.Replace(text, "\r\n|\n|\r", TextFile.EolString(LineEnd.Value));
            if (FinalNewLine == true && text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal) && !text.EndsWith("\r", StringComparison.Ordinal)) text += TextFile.EolString(LineEnd ?? TextFile.DetectEol(text, Eol.CrLf));
            return text;
        }
    }

    // ------------------------------------------------------------------ numbers down the lines

    public static class Numbering
    {
        /// <summary>1, 2, 3 … for so many lines; "01" gives leading zeros, "a" letters, "1)" keeps what stands around the number.</summary>
        /// <param name="align">Numbers of one width: spaces before the short ones.</param>
        public static List<string> Make(string first, int step, int count, bool align = false)
        {
            var m = Regex.Match(first, @"^(.*?)((?:(?<![^\s(\[,;:=])-)?\d+|[A-Za-z](?![A-Za-z]))(\D*)$", RegexOptions.Singleline);
            if (!m.Success) throw new FormatException(Loc.T("num.bad"));
            string a = m.Groups[1].Value, n = m.Groups[2].Value, b = m.Groups[3].Value;
            var r = new List<string>();
            if (char.IsLetter(n[0]))
            {
                // a … z, aa, ab …
                bool big = char.IsUpper(n[0]);
                for (int i = 0, v = char.ToLowerInvariant(n[0]) - 'a' + 1; i < count; i++, v += step)
                {
                    if (v < 1) throw new FormatException(Loc.T("num.bad"));
                    var s = "";
                    for (int x = v; x > 0; x = (x - 1) / 26) s = (char)('a' + (x - 1) % 26) + s;
                    r.Add(a + (big ? s.ToUpperInvariant() : s) + b);
                }
                return r;
            }
            if (!long.TryParse(n, out var from)) throw new FormatException(Loc.T("num.bad"));
            var digits = n.TrimStart('-');
            int zeros = digits.Length > 1 && digits[0] == '0' ? digits.Length : 0;
            for (int i = 0; i < count; i++) { long v = from + (long)step * i; r.Add((v < 0 ? "-" : "") + Math.Abs(v).ToString().PadLeft(zeros, '0')); }
            int wide = align ? r.Max(x => x.Length) : 0;
            return r.Select(x => a + x.PadLeft(wide) + b).ToList();
        }
    }

    // ------------------------------------------------------------------ bytes

    /// <summary>A file as bytes, whatever its size: read in pieces.</summary>
    public sealed class HexFile : IDisposable
    {
        readonly FileStream _f;
        readonly byte[] _page = new byte[1 << 16];
        long _at = -1;
        int _have;
        public const int Width = 16;
        public long Length { get; }
        public string Name => _f.Name;
        public int Rows => (int)Math.Min(int.MaxValue, (Length + Width - 1) / Width);
        public HexFile(string path) { _f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); Length = _f.Length; }
        public void Dispose() => _f.Dispose();

        public byte[] Read(long at, int count)
        {
            count = (int)Math.Max(0, Math.Min(count, Length - at));
            var r = new byte[count];
            for (int i = 0; i < count;)
            {
                long page = (at + i) / _page.Length * _page.Length;
                if (page != _at) { _f.Position = page; _have = 0; int k; while (_have < _page.Length && (k = _f.Read(_page, _have, _page.Length - _have)) > 0) _have += k; _at = page; }
                int o = (int)(at + i - page), n = Math.Min(count - i, _have - o);
                if (n <= 0) break;
                Buffer.BlockCopy(_page, o, r, i, n);
                i += n;
            }
            return r;
        }

        public (string offset, string hex, string text) Row(int row)
        {
            long at = (long)row * Width;
            var b = Read(at, Width);
            var h = new System.Text.StringBuilder();
            for (int i = 0; i < Width; i++) { if (i == 8) h.Append(' '); h.Append(i < b.Length ? b[i].ToString("X2") + " " : "   "); }
            return (at.ToString(Length > 0xFFFFFFFFL ? "X12" : "X8"), h.ToString(), string.Concat(b.Select(c => c >= 32 && c < 127 ? (char)c : '·')));
        }

        /// <summary>"89 50 4E 47" or "0x8950" as bytes, anything else as text in UTF-8.</summary>
        public static byte[] Pattern(string s)
        {
            var h = Regex.Replace(s.Trim(), @"^0x|\s", "", RegexOptions.IgnoreCase);
            if (h.Length > 0 && h.Length % 2 == 0 && Regex.IsMatch(h, @"\A[0-9a-fA-F]+\z") && (Regex.IsMatch(s.Trim(), @"^0x|^[0-9a-fA-F]{2}(\s+[0-9a-fA-F]{2})+$", RegexOptions.IgnoreCase))) return Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray();
            return System.Text.Encoding.UTF8.GetBytes(s);
        }

        /// <summary>The next place of these bytes from here on, then from the beginning; -1 = nowhere.</summary>
        public long Find(byte[] p, long from, CancellationToken ct)
        {
            if (p.Length == 0 || p.Length > Length) return -1;
            long look(long a, long to)
            {
                const int Step = 1 << 20;
                for (long at = a; at < to; at += Step)
                {
                    ct.ThrowIfCancellationRequested();
                    var b = Read(at, (int)Math.Min(Step + p.Length - 1, Length - at));
                    for (int i = Array.IndexOf(b, p[0]); i >= 0 && i + p.Length <= b.Length; i = i + 1 < b.Length ? Array.IndexOf(b, p[0], i + 1) : -1)
                    {
                        if (at + i >= to) return -1;
                        int k = 1;
                        while (k < p.Length && b[i + k] == p[k]) k++;
                        if (k == p.Length) return at + i;
                    }
                }
                return -1;
            }
            long r = look(from, Length);
            return r >= 0 || from == 0 ? r : look(0, Math.Min(Length, from));
        }
    }
}
