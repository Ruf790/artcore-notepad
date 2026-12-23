using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>A class or an id in a selector of a style sheet.</summary>
    public sealed class CssName
    {
        /// <summary>With its sign: ".btn", "#top".</summary>
        public string Name = "";
        public string Selector = "", Path = "";
        /// <summary>From 1.</summary>
        public int Line;
        public int Start, Length;
        /// <summary>The first rule of the selector is only about this name: ".btn {", not ".panel .btn:hover {".</summary>
        public bool Main;
        /// <summary>A library or a minimised file: known, but not looked at for unused classes.</summary>
        public bool Foreign;
    }

    /// <summary>Classes and ids: where the styles declare them, where pages and scripts name them.</summary>
    public static class CssCode
    {
        static readonly Regex NameRx = new Regex(@"[.#](-?[A-Za-z_\u0080-\uffff](?:\\.|[\w\u0080-\uffff-])*)", RegexOptions.CultureInvariant);

        public static bool IsStyle(string path) => Regex.IsMatch(path, @"\.(css|scss|less)$", RegexOptions.IgnoreCase);
        public static bool IsForeign(string path) => Regex.IsMatch(path, @"\.min\.css$|[\\/](vendor|node_modules|bower_components)[\\/]|[\\/](bootstrap|font-?awesome|fontawesome|jquery|animate|normalize)[^\\/]*\.css$", RegexOptions.IgnoreCase);

        /// <summary>The names in the selectors of a style sheet, or of the &lt;style&gt; parts of a page.</summary>
        public static List<CssName> Scan(string text, string path)
        {
            var r = new List<CssName>();
            if (!IsStyle(path))
            {
                if (text.IndexOf("<style", StringComparison.OrdinalIgnoreCase) < 0) return r;
                foreach (Match m in Regex.Matches(text, @"<style\b[^>]*>(.*?)</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)) Sheet(text, m.Groups[1].Index, m.Groups[1].Index + m.Groups[1].Length, path, false, r);
                return r;
            }
            Sheet(text, 0, text.Length, path, !path.EndsWith(".css", StringComparison.OrdinalIgnoreCase), r);
            return r;
        }

        static void Sheet(string s, int from, int to, string path, bool scss, List<CssName> r)
        {
            bool foreign = IsForeign(path);
            var up = new Stack<string>();               // the selectors around, for "&-title"
            int i = from, start = from, line = 1, at = 0;
            var clean = new StringBuilder();            // the text since "start" without comments, same length
            void reset(int p) { start = p; clean.Clear(); }
            while (i < to)
            {
                char c = s[i];
                if (c == '/' && i + 1 < to && s[i + 1] == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); e = e < 0 || e + 2 > to ? to : e + 2; clean.Append(' ', e - i); i = e; continue; }
                if (scss && c == '/' && i + 1 < to && s[i + 1] == '/' && (i == 0 || s[i - 1] != ':')) { int e = i; while (e < to && s[e] != '\n') e++; clean.Append(' ', e - i); i = e; continue; }
                if (c == '"' || c == '\'') { int e = i + 1; while (e < to && s[e] != c && s[e] != '\n') e += s[e] == '\\' ? 2 : 1; e = Math.Min(to, e + 1); clean.Append(' ', e - i); i = e; continue; }
                if (c == '#' && scss && i + 1 < to && s[i + 1] == '{') { int e = s.IndexOf('}', i); e = e < 0 || e >= to ? to : e + 1; clean.Append('\u0001', e - i); i = e; continue; }
                if (c == ';') { i++; reset(i); continue; }
                if (c == '}') { if (up.Count > 0) up.Pop(); i++; reset(i); continue; }
                if (c != '{') { clean.Append(c); i++; continue; }
                var sel = clean.ToString();
                var plain = Regex.Replace(sel, @"\s+", " ").Trim();
                if (!plain.StartsWith("@", StringComparison.Ordinal))
                {
                    var parent = up.FirstOrDefault(x => x.Length > 0) ?? "";
                    foreach (Match m in NameRx.Matches(sel))
                    {
                        // 50.5% of a keyframe, .5s
                        var name = m.Value[0] + Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1");
                        if (m.Index > 0 && sel[m.Index - 1] == '\u0001' || m.Index + m.Length < sel.Length && sel[m.Index + m.Length] == '\u0001') continue;
                        int pos = start + m.Index;
                        for (; at < pos; at++) if (s[at] == '\n') line++;
                        int comma = sel.LastIndexOf(',', m.Index), next = sel.IndexOf(',', m.Index);
                        var one = sel.Substring(comma + 1, (next < 0 ? sel.Length : next) - comma - 1).Trim();
                        r.Add(new CssName { Name = name, Selector = plain.Length > 200 ? plain.Substring(0, 200) + "…" : plain, Path = path, Line = line, Start = pos, Length = m.Length, Main = one == m.Value && parent.Length == 0, Foreign = foreign });
                    }
                    if (scss && parent.Length > 0)
                        foreach (Match m in Regex.Matches(sel, @"&([\w-]+)"))
                            foreach (Match p in Regex.Matches(parent, @"[.#][\w-]+(?=\s*(?:,|$))"))
                            {
                                int pos = start + m.Index;
                                for (; at < pos; at++) if (s[at] == '\n') line++;
                                r.Add(new CssName { Name = p.Value + m.Groups[1].Value, Selector = plain, Path = path, Line = line, Start = pos, Length = m.Length, Main = true, Foreign = foreign });
                            }
                    up.Push(plain.Contains("&") ? Regex.Replace(plain, "&", Regex.Match(parent, @"[.#][\w-]+(?=\s*(?:,|$))").Value) : plain);
                }
                else up.Push("");
                i++;
                reset(i);
            }
        }

        static readonly Regex Attr = new Regex(@"\b(class|id|className|for)\s*=\s*\{?\s*\\?([""'])", RegexOptions.CultureInvariant);
        static readonly Regex Call = new Regex(@"(?<![\w$])(?:(?<c>addClass|removeClass|toggleClass|hasClass|getElementsByClassName|classList\s*\.\s*(?:add|remove|toggle|contains|replace))|(?<i>getElementById)|(?<s>querySelector|querySelectorAll|closest|matches|find|is|children|\$|jQuery))\s*\(\s*(?<a>[^()\r\n]*)", RegexOptions.CultureInvariant);

        /// <summary>The class or the id at this place of a page, a script or a style sheet, with its sign; "" = there is none.</summary>
        public static string NameAt(string text, int pos, string path)
        {
            int a = pos, b = pos;
            bool part(char c) => c == '-' || c == '_' || char.IsLetterOrDigit(c);
            while (a > 0 && part(text[a - 1])) a--;
            while (b < text.Length && part(text[b])) b++;
            if (b == a) return "";
            var w = text.Substring(a, b - a);
            char before = a > 0 ? text[a - 1] : ' ';
            if (IsStyle(path)) return before == '.' && !char.IsDigit(w[0]) || before == '#' && Scan(text, path).Any(x => x.Start == a - 1) ? before + w : "";
            var kind = PlaceAt(text, a);
            if (kind == 's') return before == '.' || before == '#' ? before + w : "";
            return kind == 'c' ? "." + w : kind == 'i' ? "#" + w : "";
        }

        /// <summary>What a word at this place would be: 'c' a class, 'i' an id, 's' a part of a selector, ' ' nothing of these.</summary>
        public static char PlaceAt(string text, int pos)
        {
            int from = Math.Max(0, pos - 600);
            var s = text.Substring(from, pos - from);
            foreach (Match m in Attr.Matches(s))
            {
                char q = m.Groups[2].Value[0];
                var inside = s.Substring(m.Index + m.Length);
                // <?php … ?> and ${…} in the value do not end it
                inside = Regex.Replace(inside, @"<\?.*?(\?>|$)|\$\{[^}]*\}|\{\$?[^}]*\}", "", RegexOptions.Singleline);
                if (inside.IndexOf(q) >= 0 || inside.IndexOf('>') >= 0 || inside.IndexOf('<') >= 0) continue;
                return m.Groups[1].Value.StartsWith("class", StringComparison.Ordinal) ? 'c' : 'i';
            }
            int nl = s.LastIndexOf('\n') + 1;
            var l = s.Substring(nl);
            foreach (Match m in Call.Matches(l).Cast<Match>().Reverse())
            {
                int quotes = m.Groups["a"].Value.Count(c => c == '\'' || c == '"' || c == '`');
                if (m.Index + m.Length != l.Length || quotes % 2 == 0) continue;
                return m.Groups["c"].Success ? 'c' : m.Groups["i"].Success ? 'i' : 's';
            }
            return ' ';
        }

        /// <summary>The places of a page or a script that name the class (".x") or the id ("#x").</summary>
        public static List<(int start, int length)> Uses(string text, string name)
        {
            var r = new List<(int, int)>();
            var w = name.Substring(1);
            for (int i = text.IndexOf(w, StringComparison.Ordinal); i >= 0; i = text.IndexOf(w, i + w.Length, StringComparison.Ordinal))
            {
                bool part(int k) => k >= 0 && k < text.Length && (text[k] == '-' || text[k] == '_' || char.IsLetterOrDigit(text[k]));
                if (part(i - 1) || part(i + w.Length)) continue;
                var p = PlaceAt(text, i);
                if (p == (name[0] == '.' ? 'c' : 'i') || p == 's' && i > 0 && text[i - 1] == name[0]) r.Add((i, w.Length));
            }
            return r;
        }

        static readonly Regex AnyWord = new Regex(@"[A-Za-z_\u0080-\uffff][\w\u0080-\uffff-]*", RegexOptions.CultureInvariant);

        /// <summary>
        /// Classes that no page and no script has as a word anywhere. A class put together while running ("state-" + x) counts as used when its beginning is somewhere.
        /// </summary>
        /// <param name="texts">Path → text of everything that is not a style sheet; the style sheets are in names.</param>
        public static List<CssName> Unused(IEnumerable<CssName> names, IEnumerable<string> texts)
        {
            var words = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in texts)
                foreach (Match m in AnyWord.Matches(t))
                    words.Add(m.Value);                 // "btn-" of "btn-" . $x is one too: a beginning
            bool begun(string w)
            {
                for (int i = 1; i < w.Length; i++) if ((w[i] == '-' || w[i] == '_') && words.Contains(w.Substring(0, i + 1))) return true;
                return false;
            }
            return names.Where(n => !n.Foreign && n.Name[0] == '.').GroupBy(n => n.Name, StringComparer.Ordinal)
                        .Where(g => !words.Contains(g.Key.Substring(1)) && !begun(g.Key.Substring(1)))
                        .Select(g => g.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Start).First()).ToList();
        }
    }
}
