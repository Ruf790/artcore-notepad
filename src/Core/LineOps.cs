using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>Operations on whole lines. Every one takes a block of text and gives the new block back; the last line break stays as it was.</summary>
    public static class LineOps
    {
        static string Map(string block, Func<List<string>, IEnumerable<string>> f)
        {
            if (block.Length == 0) return block;
            var nl = block.Contains("\r\n") ? "\r\n" : block.Contains("\n") ? "\n" : block.Contains("\r") ? "\r" : "\r\n";
            var lines = Split(block);
            bool tail = lines.Count > 1 && lines[lines.Count - 1].Length == 0;
            if (tail) lines.RemoveAt(lines.Count - 1);
            var r = f(lines).ToList();
            return string.Join(nl, r) + (tail && r.Count > 0 ? nl : "");
        }

        public static List<string> Split(string s) => Regex.Split(s, "\r\n|\n|\r").ToList();

        static readonly StringComparer Cmp = StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true);

        public static string SortAsc(string b) => Map(b, l => l.OrderBy(x => x, Cmp).ThenBy(x => x, StringComparer.Ordinal));
        public static string SortDesc(string b) => Map(b, l => l.OrderByDescending(x => x, Cmp).ThenByDescending(x => x, StringComparer.Ordinal));

        /// <summary>By the first number of the line; the lines without a number go last in their old order.</summary>
        public static string SortNumeric(string b) => Map(b, l => l.OrderBy(FirstNumber));

        static double FirstNumber(string s)
        {
            var m = Regex.Match(s, @"-?\d+(?:[.,]\d+)?");
            return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.PositiveInfinity;
        }

        public static string Reverse(string b) => Map(b, l => Enumerable.Reverse(l));
        public static string Unique(string b) => Map(b, l => l.Distinct(StringComparer.Ordinal));
        public static string RemoveEmpty(string b) => Map(b, l => l.Where(x => x.Trim().Length > 0));
        public static string TrimEnd(string b) => Regex.Replace(b, @"[ \t]+(?=\r|\n|\z)", "");
        public static string TrimBoth(string b) => Map(b, l => l.Select(x => x.Trim()));
        public static string Join(string b) => Map(b, l => new[] { string.Join(" ", l.Select((x, i) => i == 0 ? x.TrimEnd() : x.Trim()).Where((x, i) => i == 0 || x.Length > 0)) });

        public static string TabsToSpaces(string b, int tab) => Map(b, l => l.Select(x =>
        {
            if (x.IndexOf('\t') < 0) return x;
            var sb = new StringBuilder();
            foreach (var c in x)
            {
                if (c == '\t') sb.Append(' ', tab - sb.Length % tab);
                else sb.Append(c);
            }
            return sb.ToString();
        }));

        /// <summary>Only the indent of a line: spaces inside the text stay.</summary>
        public static string SpacesToTabs(string b, int tab) => Map(b, l => l.Select(x =>
        {
            int i = 0, col = 0;
            while (i < x.Length && (x[i] == ' ' || x[i] == '\t')) { col = x[i] == '\t' ? (col / tab + 1) * tab : col + 1; i++; }
            return new string('\t', col / tab) + new string(' ', col % tab) + x.Substring(i);
        }));

        public static string TitleCase(string s) => CultureInfo.GetCultureInfo("ru-RU").TextInfo.ToTitleCase(s.ToLower(CultureInfo.CurrentCulture));

        public static string InvertCase(string s) => new string(s.Select(c => char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c)).ToArray());

        /// <summary>Puts the line comment before every line, or takes it away when every line has it already.</summary>
        public static string ToggleComment(string b, string mark) => Map(b, l =>
        {
            var full = l.Where(x => x.Trim().Length > 0).ToList();
            if (full.Count == 0) return l;
            if (full.All(x => x.TrimStart().StartsWith(mark, StringComparison.OrdinalIgnoreCase)))
                return l.Select(x =>
                {
                    int i = x.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
                    if (i < 0 || x.Substring(0, i).Trim().Length > 0) return x;
                    int n = i + mark.Length;
                    if (n < x.Length && x[n] == ' ' && !mark.EndsWith(" ")) n++;
                    return x.Substring(0, i) + x.Substring(n);
                });
            int ind = full.Min(x => x.Length - x.TrimStart().Length);
            return l.Select(x => x.Trim().Length == 0 ? x : x.Substring(0, ind) + mark + (mark.EndsWith(" ") ? "" : " ") + x.Substring(ind));
        });

        /// <summary>/* … */ or &lt;!-- … --&gt; around the block, or off when it is there.</summary>
        public static string ToggleBlockComment(string b, string open, string close)
        {
            var t = b.Trim();
            if (t.Length == 0) return b;
            int lead = b.IndexOf(t, StringComparison.Ordinal);
            string pre = b.Substring(0, lead), post = b.Substring(lead + t.Length);
            if (t.StartsWith(open) && t.EndsWith(close) && t.Length >= open.Length + close.Length)
                return pre + t.Substring(open.Length, t.Length - open.Length - close.Length).Trim(' ') + post;
            return pre + open + " " + t + " " + close + post;
        }
    }

    /// <summary>The Tools menu: conversions of the selected text.</summary>
    public static class TextTools
    {
        public static string Base64Encode(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        public static string Base64Decode(string s)
        {
            s = Regex.Replace(s, @"\s+", "").Replace('-', '+').Replace('_', '/');
            return new UTF8Encoding(false, true).GetString(Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '=')));
        }
        public static string UrlEncode(string s) => WebUtility.UrlEncode(s)!.Replace("+", "%20");
        public static string UrlDecode(string s) => WebUtility.UrlDecode(s)!;
        public static string HtmlEncode(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#039;");
        public static string HtmlDecode(string s) => WebUtility.HtmlDecode(s)!;

        static string Hex(byte[] b) => string.Concat(b.Select(x => x.ToString("x2")));
        public static string Md5(string s) { using (var h = MD5.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
        public static string Sha1(string s) { using (var h = SHA1.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
        public static string Sha256(string s) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
    }
}
