using System;
using System.Collections.Generic;
using System.Linq;

namespace ArtCore.Notepad.Core
{
    /// <summary>The tags of a page: which one closes which. PHP, comments and scripts between them are looked over.</summary>
    public static class HtmlTags
    {
        public sealed class Tag
        {
            public string Name = "";
            /// <summary>The "&lt;", the first letter of the name, behind the "&gt;" (-1 = it has none yet).</summary>
            public int Start, At, End;
            public bool Closing, Alone;
            public Tag? Pair;
        }

        static readonly HashSet<string> Void = new HashSet<string>("area base br col embed hr img input link meta param source track wbr !doctype".Split(' '), StringComparer.OrdinalIgnoreCase);
        /// <summary>HTML lets these stay open.</summary>
        static readonly HashSet<string> Loose = new HashSet<string>("p li dt dd option optgroup tr td th thead tbody tfoot colgroup rt rp html head body".Split(' '), StringComparer.OrdinalIgnoreCase);

        static bool NameStart(char c) => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z';
        static bool NamePart(char c) => NameStart(c) || c >= '0' && c <= '9' || c == '-' || c == ':' || c == '_' || c == '.';

        public static List<Tag> Scan(string s, bool xml = false)
        {
            var r = new List<Tag>();
            int i = 0;
            int php(int at) { int e = s.IndexOf("?>", at, StringComparison.Ordinal); return e < 0 ? s.Length : e + 2; }
            while (i < s.Length)
            {
                i = s.IndexOf('<', i);
                if (i < 0 || i + 1 >= s.Length) break;
                char n = s[i + 1];
                if (n == '?') { i = php(i); continue; }
                if (n == '!')
                {
                    if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0) { int e = s.IndexOf("-->", i + 4, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 3; }
                    else if (string.CompareOrdinal(s, i, "<![CDATA[", 0, 9) == 0) { int e = s.IndexOf("]]>", i, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 3; }
                    else i++;
                    continue;
                }
                bool close = n == '/';
                int a = close ? i + 2 : i + 1;
                if (a >= s.Length || !NameStart(s[a])) { i++; continue; }
                int b = a;
                while (b < s.Length && NamePart(s[b])) b++;
                var t = new Tag { Name = s.Substring(a, b - a), Start = i, At = a, End = -1, Closing = close };
                int p = b;
                for (; p < s.Length; p++)
                {
                    char c = s[p];
                    if (c == '>') { t.End = p + 1; t.Alone = s[p - 1] == '/' && !close; break; }
                    if (c == '<') { if (p + 1 < s.Length && s[p + 1] == '?') { p = php(p) - 1; continue; } break; }        // the tag is not finished
                    if (c != '"' && c != '\'') continue;
                    int q = p + 1;
                    while (q < s.Length && s[q] != c) q = s[q] == '<' && q + 1 < s.Length && s[q + 1] == '?' ? php(q) : q + 1;
                    if (q >= s.Length) { p = s.Length; break; }
                    p = q;
                }
                r.Add(t);
                i = t.End > 0 ? t.End : Math.Max(b, Math.Min(p, s.Length));
                if (!xml && t.End > 0 && !close && !t.Alone && (Is(t, "script") || Is(t, "style") || Is(t, "textarea")))
                {
                    int e = s.IndexOf("</" + t.Name, i, StringComparison.OrdinalIgnoreCase);
                    i = e < 0 ? s.Length : e;
                }
            }
            var open = new List<Tag>();
            foreach (var t in r)
            {
                if (!t.Closing) { if (!t.Alone && (xml || !Void.Contains(t.Name))) open.Add(t); continue; }
                int k = open.FindLastIndex(o => Same(o.Name, t.Name, xml));
                if (k < 0) continue;
                t.Pair = open[k];
                open[k].Pair = t;
                open.RemoveRange(k, open.Count - k);
            }
            return r;
        }

        static bool Is(Tag t, string name) => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase);
        static bool Same(string a, string b, bool xml) => string.Equals(a, b, xml ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

        /// <summary>What to write behind a "&gt;" typed just before pos: "&lt;/div&gt;" or nothing.</summary>
        public static string Close(string s, int pos, bool xml = false)
        {
            var l = Scan(s, xml);
            var t = l.FirstOrDefault(x => x.End == pos);
            if (t == null || t.Closing || t.Alone || !xml && Void.Contains(t.Name)) return "";
            // a page that has as many ends as beginnings needs no more of them
            return l.Any(x => !x.Closing && !x.Alone && x.Pair == null && Same(x.Name, t.Name, xml)) ? "</" + t.Name + ">" : "";
        }

        /// <summary>What to write behind a "&lt;/" typed just before pos: "div&gt;" of the block that is open there.</summary>
        public static string End(string s, int pos, bool xml = false)
        {
            // what stands before decides; the tags behind it are not finished yet
            var l = Scan(s.Substring(0, Math.Max(0, pos - 2)), xml);
            var t = l.LastOrDefault(x => !x.Closing && !x.Alone && x.Pair == null && x.End > 0 && (xml || !Void.Contains(x.Name) && !Loose.Contains(x.Name)))
                    ?? l.LastOrDefault(x => !x.Closing && !x.Alone && x.Pair == null && x.End > 0 && !Void.Contains(x.Name));
            return t == null ? "" : t.Name + ">";
        }

        /// <summary>The name that pos stands in (or at the end of) and the name of the other tag of the pair.</summary>
        public static (int at, int other, int length)? Partner(string s, int pos, bool xml = false)
        {
            var t = Scan(s, xml).FirstOrDefault(x => pos >= x.At && pos <= x.At + x.Name.Length);
            return t?.Pair == null || t.Name.Length != t.Pair.Name.Length ? ((int, int, int)?)null : (t.At, t.Pair.At, t.Name.Length);
        }
    }
}
