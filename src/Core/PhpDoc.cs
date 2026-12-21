using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>The comment over a declaration: what it does, its parameters, its result.</summary>
    public sealed class PhpDoc
    {
        public string Summary = "", Return = "", ReturnText = "", Deprecated = "";
        public bool IsDeprecated;
        public List<(string type, string name, string text)> Params = new List<(string, string, string)>();
        public List<string> Throws = new List<string>();
        public bool Empty => Summary.Length == 0 && Return.Length == 0 && Params.Count == 0 && Throws.Count == 0 && !IsDeprecated;

        /// <summary>The comment that stands straight above this line (from 1): /** … */, /* … */ or a few lines of // and #. "" = none.</summary>
        public static string Above(string text, int line)
        {
            var l = text.Split('\n');
            int i = Math.Min(line, l.Length) - 2;
            string at(int k) => l[k].Trim();
            // the attributes of PHP 8 stand between
            while (i >= 0 && at(i).StartsWith("#[", StringComparison.Ordinal)) i--;
            if (i < 0) return "";
            if (at(i).EndsWith("*/", StringComparison.Ordinal))
            {
                int e = i;
                while (i >= 0 && e - i < 200 && at(i).IndexOf("/*", StringComparison.Ordinal) < 0) i--;
                // "$a = 1; /* note */" belongs to the code before it
                return i < 0 || !at(i).StartsWith("/*", StringComparison.Ordinal) ? "" : string.Join("\n", l.Skip(i).Take(e - i + 1).Select(x => x.Trim()));
            }
            bool own(int k) => at(k).StartsWith("//", StringComparison.Ordinal) || at(k).StartsWith("#", StringComparison.Ordinal) && !at(k).StartsWith("#[", StringComparison.Ordinal);
            int last = i;
            while (i >= 0 && last - i < 40 && own(i)) i--;
            return string.Join("\n", l.Skip(i + 1).Take(last - i).Select(x => x.Trim()));
        }

        /// <summary>"array&lt;int, string&gt; $x text": the type ends at the first space outside of brackets.</summary>
        static (string first, string rest) Word(string s)
        {
            int d = 0, i = 0;
            for (; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '<' || c == '(' || c == '{' || c == '[') d++;
                else if (c == '>' || c == ')' || c == '}' || c == ']') d--;
                else if (char.IsWhiteSpace(c) && d <= 0) break;
            }
            return (s.Substring(0, i), s.Substring(i).Trim());
        }

        public static PhpDoc Parse(string comment)
        {
            var r = new PhpDoc();
            var parts = new List<StringBuilder> { new StringBuilder() };
            // "/** What it is. @deprecated */": a tag after the text, on one line
            comment = Regex.Replace(comment, @"(?<=\S)[ \t]+(?=@(?:param|returns?|throws|deprecated|since|see)\b)", "\n");
            foreach (var raw in comment.Split('\n'))
            {
                var x = Regex.Replace(raw.Trim(), @"^(?:/\*+|\*+/|\*+(?!/)|//+|#+)\s?|\s*\*+/$", "").TrimEnd();
                if (x.TrimStart().StartsWith("@", StringComparison.Ordinal)) parts.Add(new StringBuilder(x.Trim()));
                else if (Regex.IsMatch(x, @"^[\s\-=*#~_]{3,}$")) continue;                       // a line drawn for beauty
                else if (x.Trim().Length == 0) parts[parts.Count - 1].Append("\n\n");
                else { var b = parts[parts.Count - 1]; if (b.Length > 0 && b[b.Length - 1] != '\n') b.Append(Regex.IsMatch(x, @"^\s*(?:[-*•]|\d+[.)])\s") ? "\n" : " "); b.Append(x.Trim()); }
            }
            string clean(string s) => Regex.Replace(Regex.Replace(Regex.Replace(s, @"\{@\w+\s+([^}]*)\}", "$1"), @"</?(?:p|b|i|code|em|strong|br)\s*/?>", ""), @"\n{3,}", "\n\n").Trim();
            r.Summary = clean(parts[0].ToString());
            foreach (var p in parts.Skip(1))
            {
                var m = Regex.Match(p.ToString(), @"^@([\w-]+)\s*(.*)$", RegexOptions.Singleline);
                if (!m.Success) continue;
                var v = m.Groups[2].Value.Trim();
                switch (m.Groups[1].Value.ToLowerInvariant())
                {
                    case "param":
                    {
                        string type = "", rest = v;
                        if (!Regex.IsMatch(v, @"^(?:&|\.\.\.)*\$")) (type, rest) = Word(v);
                        var n = Regex.Match(rest, @"^(?:&|\.\.\.)*(\$\w+)\s*[-:]?\s*(.*)$", RegexOptions.Singleline);
                        if (n.Success) r.Params.Add((type, n.Groups[1].Value, clean(n.Groups[2].Value)));
                        break;
                    }
                    case "return": case "returns": { var (t, x) = Word(v); r.Return = t; r.ReturnText = clean(x); break; }
                    case "var": { var (t, x) = Word(v); r.Return = t; x = clean(Regex.Replace(x, @"^\$\w+\s*", "")); if (r.Summary.Length == 0) r.Summary = x; break; }
                    case "throws": case "throw": if (v.Length > 0) r.Throws.Add(clean(v)); break;
                    case "deprecated": r.IsDeprecated = true; r.Deprecated = clean(v); break;
                }
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ what changed since the last commit

    /// <summary>A changed place of a text: + lines were added, ~ changed, - taken away (Line is the one that stands before the gap).</summary>
    public sealed class LineChange
    {
        public char Kind;
        /// <summary>From 0; how many lines it has now.</summary>
        public int Line, Count;
        /// <summary>The lines as they were, without their ends.</summary>
        public List<string> Old = new List<string>();
        public int OldLine;

        public bool Has(int line) => Kind == '-' ? line == Math.Max(0, Line) : line >= Line && line < Line + Count;

        /// <summary>The lines of a text without their ends; the last one is there even when it is empty.</summary>
        public static string[] Cut(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        public static List<LineChange> Between(string[] old, string[] now) => Diff.Lines(old, now).Select(h => new LineChange
        {
            Kind = h.CountA == 0 ? '+' : h.CountB == 0 ? '-' : '~', Line = h.CountB == 0 ? h.B - 1 : h.B, Count = h.CountB, Old = old.Skip(h.A).Take(h.CountA).ToList(), OldLine = h.A,
        }).ToList();

        /// <summary>The old text with only this change made in it; every other letter stays, the ends of lines too.</summary>
        public string Apply(string oldText, IList<string> now, string eolOfFile)
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < oldText.Length; i++) if (oldText[i] == '\n' || oldText[i] == '\r' && (i + 1 >= oldText.Length || oldText[i + 1] != '\n')) starts.Add(i + 1);
            int nl = oldText.IndexOfAny(new[] { '\r', '\n' });
            var eol = nl < 0 ? eolOfFile : oldText[nl] == '\n' ? "\n" : nl + 1 < oldText.Length && oldText[nl + 1] == '\n' ? "\r\n" : "\r";
            int at = OldLine, end = at + Old.Count;
            int a = at < starts.Count ? starts[at] : oldText.Length, b = end < starts.Count ? starts[end] : oldText.Length;
            var text = string.Join(eol, now);
            if (now.Count > 0) { if (end < starts.Count) text += eol; else if (at >= starts.Count) text = eol + text; }
            else if (end >= starts.Count && at > 0) { a--; if (a > 0 && oldText[a] == '\n' && oldText[a - 1] == '\r') a--; }
            return oldText.Substring(0, a) + text + oldText.Substring(b);
        }

        /// <summary>The text with this place as it was. "lines" is the text now, cut into lines.</summary>
        public string[] Undo(string[] lines)
        {
            int at = Kind == '-' ? Line + 1 : Line;
            return lines.Take(at).Concat(Old).Concat(lines.Skip(at + Count)).ToArray();
        }
    }
}
