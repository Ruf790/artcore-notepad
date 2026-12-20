using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>ul>li.item$*3 → HTML, m10 → margin: 10px; The result is a snippet with ${1} fields.</summary>
    public static class Emmet
    {
        sealed class Node
        {
            public string Tag = "", Id = "", Text = "";
            public List<string> Classes = new List<string>();
            public List<(string k, string? v)> Attrs = new List<(string, string?)>();
            public int Times = 1;
            public bool Close, Group;
            public List<Node> Children = new List<Node>();
            public Node? Parent;
        }

        static readonly HashSet<string> Tags = new HashSet<string>(("a abbr address article aside audio b blockquote body br button canvas caption code col colgroup datalist dd details dialog div dl dt em fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 head header hr html i iframe img input ins kbd label legend li link main mark meta nav noscript ol optgroup option p picture pre progress q s samp script section select small source span strong style sub summary sup svg table tbody td template textarea tfoot th thead time title tr u ul var video").Split(' '));
        static readonly HashSet<string> Void = new HashSet<string>("area base br col embed hr img input link meta source track wbr".Split(' '));
        static readonly HashSet<string> Inline = new HashSet<string>("a abbr b button code em i img input ins kbd label mark option q s samp select small span strong sub sup td textarea th time title u var dt dd li p h1 h2 h3 h4 h5 h6 legend caption summary figcaption".Split(' '));
        static readonly Dictionary<string, string[]> Default = new Dictionary<string, string[]>
        {
            ["a"] = new[] { "href" }, ["img"] = new[] { "src", "alt" }, ["input"] = new[] { "type=text", "name" }, ["link"] = new[] { "rel=stylesheet", "href" }, ["script"] = new[] { "src" }, ["form"] = new[] { "action", "method=post" },
            ["label"] = new[] { "for" }, ["iframe"] = new[] { "src" }, ["textarea"] = new[] { "name" }, ["select"] = new[] { "name" }, ["option"] = new[] { "value" }, ["button"] = new[] { "type=button" }, ["video"] = new[] { "src" }, ["audio"] = new[] { "src" },
        };

        /// <summary>The abbreviation that ends at this place of the line ("" = none).</summary>
        public static string Before(string line)
        {
            int i = line.Length, b = 0, c = 0;
            while (i > 0)
            {
                char x = line[i - 1];
                if (x == '}') c++;
                else if (x == '{') { if (--c < 0) break; }
                else if (c == 0)
                {
                    if (x == ']' || x == ')') b++;
                    else if (x == '[' || x == '(') { if (--b < 0) break; }
                    else if (b == 0 && !(char.IsLetterOrDigit(x) || ".#>+^*$-_:!@%".IndexOf(x) >= 0)) break;
                }
                i--;
            }
            var s = line.Substring(i);
            // <b>ul>li: what belongs to a tag that is there already is not a part of it
            var m = Regex.Match(line.Substring(0, i), @"</?[\w-]*$");
            if (m.Success) { int g = s.IndexOf('>'); s = g < 0 ? "" : s.Substring(g + 1); }
            return s;
        }

        public static string? Html(string abbr)
        {
            if (abbr.Length == 0 || abbr.Length > 300) return null;
            if (abbr == "!") return "<!DOCTYPE html>\n<html lang=\"${1:ru}\">\n<head>\n\t<meta charset=\"utf-8\">\n\t<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n\t<title>${2:Document}</title>\n</head>\n<body>\n\t$0\n</body>\n</html>";
            if (!Regex.IsMatch(abbr, @"[.#>+^*\[{(]") && !Tags.Contains(abbr) && !Regex.IsMatch(abbr, @"^[a-z]+:[a-z]+$")) return null;
            int p = 0;
            var root = new Node { Group = true };
            if (!Parse(abbr, ref p, root, 0) || p != abbr.Length || root.Children.Count == 0) return null;
            if (Count(root) > 2000) return null;
            int f = 1;
            var b = new StringBuilder();
            foreach (var n in root.Children) Write(b, n, 0, 1, ref f);
            return b.ToString().TrimEnd('\n') + "$0";
        }

        static int Count(Node n) => Math.Min(100000, Math.Max(1, n.Times) * (1 + n.Children.Sum(Count)));

        static bool Parse(string s, ref int p, Node root, int depth)
        {
            if (depth > 20) return false;
            var parent = root;
            while (p < s.Length)
            {
                var n = new Node { Parent = parent };
                if (s[p] == '(')
                {
                    p++;
                    n.Group = true;
                    if (!Parse(s, ref p, n, depth + 1) || p >= s.Length || s[p] != ')') return false;
                    p++;
                }
                else if (!Element(s, ref p, n)) return false;
                if (p < s.Length && s[p] == '*')
                {
                    var m = Regex.Match(s.Substring(p), @"^\*(\d{1,3})");
                    if (!m.Success) return false;
                    n.Times = int.Parse(m.Groups[1].Value);
                    p += m.Length;
                }
                parent.Children.Add(n);
                if (p >= s.Length || s[p] == ')') return true;
                char op = s[p++];
                if (op == '>') { if (n.Group) return false; parent = n; }
                else if (op == '^') { parent = parent.Parent ?? parent; while (p < s.Length && s[p] == '^') { p++; parent = parent.Parent ?? parent; } if (parent != root && parent.Group) parent = root; }
                else if (op != '+') return false;
            }
            return false;
        }

        static bool Element(string s, ref int p, Node n)
        {
            int from = p;
            var m = Regex.Match(s.Substring(p), @"^[A-Za-z][\w-]*(?::[a-z]+)?");
            if (m.Success)
            {
                n.Tag = m.Value;
                p += m.Length;
                int c = n.Tag.IndexOf(':');
                if (c > 0) { var kind = n.Tag.Substring(c + 1); n.Tag = n.Tag.Substring(0, c); n.Attrs.Add((n.Tag == "link" ? "href" : "type", n.Tag == "link" ? kind : kind)); }
            }
            while (p < s.Length)
            {
                if (s[p] == '.' || s[p] == '#')
                {
                    m = Regex.Match(s.Substring(p + 1), @"^[\w\-$@]+");
                    if (!m.Success) return false;
                    if (s[p] == '.') n.Classes.Add(m.Value); else n.Id = m.Value;
                    p += m.Length + 1;
                }
                else if (s[p] == '[')
                {
                    int e = s.IndexOf(']', p);
                    if (e < 0) return false;
                    foreach (Match a in Regex.Matches(s.Substring(p + 1, e - p - 1), @"([\w\-:$@]+)(?:=(?:""([^""]*)""|'([^']*)'|([^\s""']+)))?"))
                        n.Attrs.Add((a.Groups[1].Value, a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Success ? a.Groups[4].Value : null));
                    p = e + 1;
                }
                else if (s[p] == '{')
                {
                    int e = s.IndexOf('}', p);
                    if (e < 0) return false;
                    n.Text = s.Substring(p + 1, e - p - 1);
                    p = e + 1;
                }
                else break;
            }
            return p > from;
        }

        static string Number(string s, int i) => Regex.Replace(s, @"\$+", m => i.ToString().PadLeft(m.Length, '0'));

        static string Implied(string parent)
        {
            switch (parent)
            {
                case "ul": case "ol": return "li";
                case "table": case "tbody": case "thead": case "tfoot": return "tr";
                case "tr": return "td";
                case "select": case "datalist": case "optgroup": return "option";
                case "p": case "span": case "a": case "b": case "i": case "em": case "strong": case "label": case "button": case "h1": case "h2": case "h3": return "span";
                default: return "div";
            }
        }

        static void Write(StringBuilder b, Node n, int level, int outer, ref int f)
        {
            for (int i = 1; i <= n.Times; i++)
            {
                int no = n.Times > 1 ? i : outer;
                if (n.Group) { foreach (var c in n.Children) Write(b, c, level, no, ref f); continue; }
                var par = n.Parent;
                while (par != null && par.Group) par = par.Parent;
                var tag = n.Tag.Length > 0 ? n.Tag : Implied(par?.Tag ?? "");
                var pad = new string('\t', level);
                if (n.Tag.Length == 0 && n.Text.Length > 0 && n.Classes.Count == 0 && n.Id.Length == 0 && n.Attrs.Count == 0) { b.Append(pad).Append(Number(n.Text, no)).Append('\n'); continue; }
                b.Append(pad).Append('<').Append(tag);
                if (n.Id.Length > 0) b.Append(" id=\"").Append(Number(n.Id, no)).Append('"');
                if (n.Classes.Count > 0) b.Append(" class=\"").Append(Number(string.Join(" ", n.Classes), no)).Append('"');
                var have = new HashSet<string>(n.Attrs.Select(a => a.k));
                if (Default.TryGetValue(tag, out var def))
                    foreach (var d in def)
                    {
                        var kv = d.Split('=');
                        if (have.Contains(kv[0])) continue;
                        b.Append(' ').Append(kv[0]).Append("=\"").Append(kv.Length > 1 ? Field(ref f, kv[1]) : Field(ref f, "")).Append('"');
                    }
                foreach (var a in n.Attrs) b.Append(' ').Append(Number(a.k, no)).Append("=\"").Append(a.v == null ? Field(ref f, "") : Number(a.v, no)).Append('"');
                b.Append('>');
                if (Void.Contains(tag)) { b.Append('\n'); continue; }
                var text = Number(n.Text, no);
                if (tag == "lorem") text = "";
                if (n.Children.Count > 0)
                {
                    b.Append(text).Append('\n');
                    foreach (var c in n.Children) Write(b, c, level + 1, no, ref f);
                    b.Append(pad);
                }
                else if (text.Length > 0) b.Append(text);
                else if (Inline.Contains(tag) || tag == "div" || tag == "script" || tag == "option") b.Append(Field(ref f, ""));
                else b.Append('\n').Append(pad).Append('\t').Append(Field(ref f, "")).Append('\n').Append(pad);
                b.Append("</").Append(tag).Append(">\n");
            }
        }

        /// <summary>The snippets have nine fields; what is beyond them is plain text.</summary>
        static string Field(ref int f, string text) => f > 9 ? text : "${" + f++ + (text.Length > 0 ? ":" + text : "") + "}";

        static readonly Dictionary<string, string> Css1 = new Dictionary<string, string>
        {
            ["m"] = "margin", ["mt"] = "margin-top", ["mr"] = "margin-right", ["mb"] = "margin-bottom", ["ml"] = "margin-left", ["p"] = "padding", ["pt"] = "padding-top", ["pr"] = "padding-right", ["pb"] = "padding-bottom", ["pl"] = "padding-left",
            ["w"] = "width", ["h"] = "height", ["maw"] = "max-width", ["miw"] = "min-width", ["mah"] = "max-height", ["mih"] = "min-height", ["t"] = "top", ["r"] = "right", ["b"] = "bottom", ["l"] = "left", ["fz"] = "font-size", ["lh"] = "line-height",
            ["fw"] = "font-weight", ["z"] = "z-index", ["op"] = "opacity", ["bdrs"] = "border-radius", ["g"] = "gap", ["ls"] = "letter-spacing",
        };
        static readonly Dictionary<string, string> Css2 = new Dictionary<string, string>
        {
            ["dn"] = "display: none", ["db"] = "display: block", ["dib"] = "display: inline-block", ["df"] = "display: flex", ["dg"] = "display: grid", ["aic"] = "align-items: center", ["jcc"] = "justify-content: center", ["jcsb"] = "justify-content: space-between",
            ["fdc"] = "flex-direction: column", ["fww"] = "flex-wrap: wrap", ["poa"] = "position: absolute", ["por"] = "position: relative", ["pof"] = "position: fixed", ["pos"] = "position: sticky", ["tac"] = "text-align: center", ["tar"] = "text-align: right",
            ["tal"] = "text-align: left", ["tdn"] = "text-decoration: none", ["ttu"] = "text-transform: uppercase", ["ovh"] = "overflow: hidden", ["ova"] = "overflow: auto", ["curp"] = "cursor: pointer", ["fwb"] = "font-weight: bold", ["wsnw"] = "white-space: nowrap",
            ["c"] = "color: ${1:#000}", ["bg"] = "background: ${1:#fff}", ["bgc"] = "background-color: ${1:#fff}", ["bd"] = "border: ${1:1px} ${2:solid} ${3:#000}", ["bxz"] = "box-sizing: border-box", ["trs"] = "transition: ${1:all} ${2:.2s}", ["ff"] = "font-family: ${1:sans-serif}",
            ["bxsh"] = "box-shadow: ${1:0} ${2:2px} ${3:6px} ${4:#0004}", ["cnt"] = "content: '${1}'",
        };

        /// <summary>m10-20a → margin: 10px 20px auto; c#f00 → color: #f00; df → display: flex;</summary>
        public static string? Css(string a)
        {
            if (Css2.TryGetValue(a, out var v)) return v + ";$0";
            var m = Regex.Match(a, @"^(c|bg|bgc)#([0-9a-fA-F]{3,8})$");
            if (m.Success) return (m.Groups[1].Value == "c" ? "color" : m.Groups[1].Value == "bg" ? "background" : "background-color") + ": #" + m.Groups[2].Value + ";$0";
            m = Regex.Match(a, @"^([a-z]+)((?:-?\d+(?:\.\d+)?(?:px|em|rem|vh|vw|p|e|r)?|a)(?:-{0,2}(?:\d+(?:\.\d+)?(?:px|em|rem|vh|vw|p|e|r)?|a))*)?$");
            if (!m.Success || !Css1.TryGetValue(m.Groups[1].Value, out var prop)) return null;
            if (!m.Groups[2].Success) return prop + ": ${1};$0";
            bool plain = prop == "font-weight" || prop == "z-index" || prop == "opacity" || prop == "line-height";
            var values = Regex.Matches(m.Groups[2].Value, @"(?<![\d\w.%])-\d[\d.]*[a-z]*|(?<=-)-\d[\d.]*[a-z]*|\d[\d.]*(?:px|em|rem|vh|vw|p|e|r)?|a").Cast<Match>().Select(x =>
            {
                var t = x.Value;
                if (t == "a") return "auto";
                var u = Regex.Match(t, @"^(-?[\d.]+)([a-z]*)$");
                var unit = u.Groups[2].Value == "p" ? "%" : u.Groups[2].Value == "e" ? "em" : u.Groups[2].Value == "r" ? "rem" : u.Groups[2].Value;
                return u.Groups[1].Value + (unit.Length > 0 ? unit : plain || u.Groups[1].Value == "0" ? "" : u.Groups[1].Value.Contains(".") ? "em" : "px");
            });
            return prop + ": " + string.Join(" ", values) + ";$0";
        }
    }
}
