using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    /// <summary>What to look for. Plain text, plain text with \n \t \x41 ("extended") or a regular expression.</summary>
    public sealed class SearchQuery
    {
        public string Text = "";
        public bool Case, Word, Regex, Extended;
        /// <summary>In a regular expression "." takes the line breaks too.</summary>
        public bool Dot;

        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

        /// <summary>Throws ArgumentException for a wrong regular expression.</summary>
        public Regex Build()
        {
            var p = Regex ? FixPattern(Text, Dot) : System.Text.RegularExpressions.Regex.Escape(Extended ? Unescape(Text) : Text);
            if (Word) p = @"(?<![\p{L}\p{N}_])(?:" + p + @")(?![\p{L}\p{N}_])";
            var o = RegexOptions.Multiline | RegexOptions.CultureInvariant;
            if (!Case) o |= RegexOptions.IgnoreCase;
            if (Regex && Dot) o |= RegexOptions.Singleline;
            return new Regex(p, o, Timeout);
        }

        /// <summary>In .NET "." takes \r and "$" stands only before \n; in an editor both must stop at any line end.</summary>
        static string FixPattern(string p, bool dot = false)
        {
            var sb = new StringBuilder();
            bool cls = false;
            for (int i = 0; i < p.Length; i++)
            {
                char c = p[i];
                if (c == '\\' && i + 1 < p.Length) { sb.Append(c).Append(p[++i]); continue; }
                if (cls) { if (c == ']') cls = false; sb.Append(c); continue; }
                if (c == '[')
                {
                    cls = true;
                    sb.Append(c);
                    if (i + 1 < p.Length && p[i + 1] == '^') sb.Append(p[++i]);
                    if (i + 1 < p.Length && p[i + 1] == ']') sb.Append(p[++i]);
                    continue;
                }
                if (c == '.') sb.Append(dot ? "." : @"[^\r\n]");
                else if (c == '$') sb.Append(@"(?=\r|\n|\z)(?<!\r(?=\n))");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char c = s[++i];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case '0': sb.Append('\0'); break;
                    case '\\': sb.Append('\\'); break;
                    case 'x': case 'u':
                        int n = c == 'x' ? 2 : 4;
                        if (i + n < s.Length + 0 && int.TryParse(s.Substring(i + 1, n), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)) { sb.Append((char)v); i += n; }
                        else sb.Append('\\').Append(c);
                        break;
                    default: sb.Append('\\').Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>The text that replaces this match: as typed, or with $1 / \1 groups and \n \t in the regex mode.</summary>
        public string Replacement(Match m, string with)
        {
            if (Regex) return m.Result(FixReplacement(with));
            return Extended ? Unescape(with) : with;
        }

        static string FixReplacement(string r)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < r.Length; i++)
            {
                if (r[i] == '\\' && i + 1 < r.Length)
                {
                    char c = r[++i];
                    if (c >= '0' && c <= '9') sb.Append("${").Append(c).Append('}');
                    else if (c == 'n') sb.Append('\n');
                    else if (c == 'r') sb.Append('\r');
                    else if (c == 't') sb.Append('\t');
                    else if (c == '$') sb.Append("$$");
                    else if (c == '\\') sb.Append('\\');
                    else sb.Append('\\').Append(c);
                }
                else sb.Append(r[i]);
            }
            return sb.ToString();
        }

        public string ReplaceAll(string text, string with, out int count)
        {
            int n = 0;
            var r = Build().Replace(text, m => { n++; return Replacement(m, with); });
            count = n;
            return r;
        }
    }

    /// <summary>Turns positions of a .NET string into byte positions of the same text in UTF-8 (Scintilla's). Ask in growing order.</summary>
    public sealed class Utf8Map
    {
        readonly string _s;
        int _char, _byte;
        public Utf8Map(string s) { _s = s; }

        public int ToByte(int index)
        {
            if (index < _char) { _char = 0; _byte = 0; }
            for (int i = _char; i < index; i++)
            {
                char c = _s[i];
                _byte += c < 0x80 ? 1 : c < 0x800 ? 2 : c >= 0xD800 && c <= 0xDFFF ? 2 : 3;
            }
            _char = index;
            return _byte;
        }

        /// <summary>The character that starts at (or covers) this byte.</summary>
        public static int ToChar(string s, int byteIndex)
        {
            int b = 0, i = 0;
            while (i < s.Length && b < byteIndex)
            {
                char c = s[i];
                if (c >= 0xD800 && c <= 0xDBFF) { b += 4; i += 2; }
                else { b += c < 0x80 ? 1 : c < 0x800 ? 2 : 3; i++; }
            }
            return Math.Min(i, s.Length);
        }
    }

    public sealed class FileHit
    {
        public string Path = "";
        /// <summary>From 1.</summary>
        public int Line;
        /// <summary>The line without its indent, cut when it is very long; Start / Length point into it.</summary>
        public string Text = "";
        public int Start, Length;
        /// <summary>Where the match is in the whole text, in characters.</summary>
        public int Index, MatchLength;
        /// <summary>A result of a server: its id, and the path as it is shown. Index counts from the beginning of the line then.</summary>
        public string Site = "", Shown = "";
        /// <summary>What is to be said about the line, shown before it.</summary>
        public string Note = "";
        /// <summary>A finding that can be marked as looked at: its kind; "" = an ordinary result.</summary>
        public string Review = "";
        public object? Tag;
    }

    public sealed class FolderSearch
    {
        public string Root = "";
        public string Masks = "*.*";
        public bool Subfolders = true;
        public const int MaxHits = 20000;
        public const long MaxSize = 32L << 20;
        public static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg", ".vs", "node_modules", "__pycache__" };

        public int Files, Skipped;
        public readonly List<string> Errors = new List<string>();

        public static Regex MaskRegex(string masks)
        {
            var parts = masks.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                             .Select(m => m == "*.*" || m == "*" ? ".*" : Regex.Escape(m.StartsWith(".") ? "*" + m : m).Replace(@"\*", ".*").Replace(@"\?", ".")).ToList();
            if (parts.Count == 0) parts.Add(".*");
            return new Regex("^(?:" + string.Join("|", parts) + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public IEnumerable<string> EnumerateFiles(CancellationToken ct)
        {
            var mask = MaskRegex(Masks);
            var stack = new Stack<string>();
            stack.Push(Root);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var dir = stack.Pop();
                string[] files, dirs;
                try
                {
                    files = Directory.GetFiles(dir);
                    dirs = Subfolders ? Directory.GetDirectories(dir) : new string[0];
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Errors.Add(dir + ": " + ex.Message); continue; }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files) if (mask.IsMatch(Path.GetFileName(f))) yield return f;
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                foreach (var d in dirs.Reverse())
                {
                    if (SkipDirs.Contains(Path.GetFileName(d))) continue;
                    try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; }      // a link could lead in a circle
                    catch (Exception) { continue; }
                    stack.Push(d);
                }
            }
        }

        /// <summary>Looks through the files; "open" gives the text of a tab that is not saved yet (null = read the disk).</summary>
        public List<FileHit> Find(SearchQuery q, Func<string, string?> open, CancellationToken ct)
        {
            var rx = q.Build();
            var hits = new List<FileHit>();
            foreach (var f in EnumerateFiles(ct))
            {
                try
                {
                    var text = open(f);
                    if (text == null)
                    {
                        if (new FileInfo(f).Length > MaxSize) { Skipped++; continue; }
                        var data = TextFile.ReadShared(f);
                        if (TextFile.LooksBinary(data)) { Skipped++; continue; }
                        text = TextFile.Detect(data).Decode(data);
                    }
                    Files++;
                    FindIn(f, text, rx, hits);
                }
                catch (RegexMatchTimeoutException) { Errors.Add(f + ": timeout"); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Errors.Add(f + ": " + ex.Message); }
                if (hits.Count >= MaxHits) break;
            }
            return hits;
        }

        public static void FindIn(string path, string text, Regex rx, List<FileHit> hits)
        {
            int line = 1, pos = 0, lineStart = 0;
            for (var m = rx.Match(text); m.Success && hits.Count < MaxHits; m = m.NextMatch())
            {
                if (m.Length == 0) continue;
                for (; pos < m.Index; pos++)
                    if (text[pos] == '\n' || text[pos] == '\r' && (pos + 1 >= text.Length || text[pos + 1] != '\n')) { line++; lineStart = pos + 1; }
                int end = text.IndexOfAny(new[] { '\r', '\n' }, m.Index);
                if (end < 0) end = text.Length;
                int a = lineStart;
                while (a < m.Index && (text[a] == ' ' || text[a] == '\t')) a++;
                if (m.Index - a > 120) a = m.Index - 60;
                int b = Math.Min(end, Math.Max(a + 300, m.Index + 1));
                hits.Add(new FileHit
                {
                    Path = path, Line = line, Text = text.Substring(a, Math.Max(0, b - a)), Start = m.Index - a,
                    Length = Math.Max(0, Math.Min(m.Length, b - m.Index)), Index = m.Index, MatchLength = m.Length,
                });
            }
        }

        /// <summary>Replaces in one file on the disk, keeping its encoding. 0 = nothing to replace (the file is not touched).</summary>
        public static int ReplaceInFile(string path, SearchQuery q, string with)
        {
            if (new FileInfo(path).Length > MaxSize) return 0;
            var data = TextFile.ReadShared(path);
            if (TextFile.LooksBinary(data)) return 0;
            var t = TextFile.FromBytes(data);
            var r = q.ReplaceAll(t.Text, with, out int n);
            if (n == 0 || r == t.Text) return 0;
            if (t.Lossy) throw new IOException(Loc.T("files.lossy"));
            if (!t.Encoding.CanEncode(r)) throw new IOException(Loc.T("files.cantEncode", t.Encoding.Title));
            TextFile.Save(path, r, t.Encoding);
            return n;
        }
    }
}
