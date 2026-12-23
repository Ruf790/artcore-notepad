using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public sealed class Occurrence
    {
        public string Path = "", Text = "";
        public int Start, Length, Line;
        /// <summary>The same word, but it may mean something else (a name in quotes, a method of an unknown class).</summary>
        public bool Doubt;
    }

    /// <summary>What stands under the cursor in PHP, and all the places that mean the same.</summary>
    public sealed class PhpName
    {
        public enum Kinds { Variable, Function, Class, Const, Method, Property }
        public Kinds Kind;
        public string Name = "";
        int _scope;

        static readonly HashSet<string> Fixed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "$this", "$GLOBALS", "$_SERVER", "$_GET", "$_POST", "$_FILES", "$_COOKIE", "$_SESSION", "$_REQUEST", "$_ENV", "self", "static", "parent", "true", "false", "null" };

        /// <summary>The same thing under another name: is there one already?</summary>
        public PhpName Named(string name) { var n = (PhpName)MemberwiseClone(); n.Name = name; return n; }

        public static bool Good(string name) => Regex.IsMatch(name, @"^[\p{L}_][\p{L}\p{N}_]*$");

        static bool Member(List<PhpToken> t, int i) => i > 0 && (t[i - 1].Is("->") || t[i - 1].Is("?->") || t[i - 1].Is("::"));
        internal static bool Op(List<PhpToken> t, int i, string s) => i >= 0 && i < t.Count && t[i].Kind == PhpTok.Op && t[i].Text == s;

        /// <summary>Null = not a name that can be changed.</summary>
        public static PhpName? At(string text, int pos)
        {
            var t = PhpLexer.Cut(text);
            int i = t.FindIndex(x => (x.Kind == PhpTok.Var || x.Kind == PhpTok.Name) && pos >= x.Start && pos <= x.Start + x.Length);
            if (i < 0 || Fixed.Contains(t[i].Text)) return null;
            var map = new Scopes(t);
            return Describe(t, i, map);
        }

        static PhpName? Describe(List<PhpToken> t, int i, Scopes map)
        {
            var n = new PhpName { Name = t[i].Text.Split('\\').Last().TrimStart('$') };
            if (t[i].Kind == PhpTok.Var)
            {
                if (Op(t, i - 1, "::") || map.Property(i)) { n.Kind = Kinds.Property; return n; }
                n.Kind = Kinds.Variable;
                n._scope = map.Of(i);
                return n;
            }
            bool call = Op(t, i + 1, "(");
            if (i > 0 && (t[i - 1].Word("function") || Op(t, i - 1, "&") && i > 1 && t[i - 2].Word("function"))) { n.Kind = map.InClass(i) ? Kinds.Method : Kinds.Function; return n; }
            if (Member(t, i)) { n.Kind = call ? Kinds.Method : Op(t, i - 1, "::") ? Kinds.Const : Kinds.Property; return n; }
            if (i > 0 && (t[i - 1].Word("new") || t[i - 1].Word("class") || t[i - 1].Word("interface") || t[i - 1].Word("trait") || t[i - 1].Word("enum") || t[i - 1].Word("extends") || t[i - 1].Word("implements") || t[i - 1].Word("instanceof"))) n.Kind = Kinds.Class;
            else if (call) n.Kind = Kinds.Function;
            else if (Op(t, i + 1, "::") || i + 1 < t.Count && t[i + 1].Kind == PhpTok.Var) n.Kind = Kinds.Class;
            else if (i > 0 && t[i - 1].Word("const") || n.Name.ToUpperInvariant() == n.Name) n.Kind = Kinds.Const;
            else n.Kind = Kinds.Class;
            if (Regex.IsMatch(n.Name, "^(?:" + Keywords + ")$", RegexOptions.IgnoreCase)) return null;
            return n;
        }

        const string Keywords = "abstract|and|array|as|break|callable|case|catch|class|clone|const|continue|declare|default|do|echo|else|elseif|empty|endfor|endforeach|endif|endswitch|endwhile|enum|eval|exit|extends|final|finally|fn|for|foreach|function|global|goto|if|implements|include|include_once|instanceof|insteadof|interface|isset|list|match|namespace|new|or|print|private|protected|public|readonly|require|require_once|return|static|switch|throw|trait|try|unset|use|var|while|xor|yield|int|string|bool|float|void|mixed|never|object|iterable";

        /// <summary>Variables stay in their function, so only the text they come from has them.</summary>
        public bool Local => Kind == Kinds.Variable;

        public List<Occurrence> Find(string text, string path)
        {
            var r = new List<Occurrence>();
            if (text.IndexOf(Name, StringComparison.OrdinalIgnoreCase) < 0) return r;
            var t = PhpLexer.Cut(text);
            var map = new Scopes(t);
            var cmp = Kind == Kinds.Variable || Kind == Kinds.Property || Kind == Kinds.Const ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int line = 1, at = 0, ls = 0;
            var calls = new Stack<string>();
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == PhpTok.Op)
                {
                    if (t[i].Text == "(") calls.Push(i > 0 && t[i - 1].Kind == PhpTok.Name ? t[i - 1].Text.ToLowerInvariant() : "");
                    else if (t[i].Text == ")" && calls.Count > 0) calls.Pop();
                    continue;
                }
                int start, len = Name.Length;
                bool doubt = false;
                if (t[i].Kind == PhpTok.String)
                {
                    // 'name' in quotes: a callback, a key of compact()
                    if (t[i].Length != len + 2 || string.Compare(text, t[i].Start + 1, Name, 0, len, cmp) != 0) continue;
                    start = t[i].Start + 1;
                    if (Kind == Kinds.Variable) { if (calls.Count == 0 || calls.Peek() != "compact" || map.Of(i) != _scope) continue; }
                    else if (Kind == Kinds.Property) continue;
                    else doubt = true;
                }
                else if (t[i].Kind == PhpTok.Var || t[i].Kind == PhpTok.Name)
                {
                    var last = t[i].Text.Split('\\').Last().TrimStart('$');
                    if (!string.Equals(last, Name, cmp)) continue;
                    var d = Describe(t, i, map);
                    if (d == null) continue;
                    bool same = d.Kind == Kind || Kind == Kinds.Class && d.Kind == Kinds.Const && !Member(t, i);
                    if (!same || Kind == Kinds.Variable && d._scope != _scope) continue;
                    start = t[i].Start + t[i].Length - len;
                }
                else continue;
                for (; at < start; at++) if (text[at] == '\n') { line++; ls = at + 1; }
                int le = text.IndexOfAny(new[] { '\r', '\n' }, start);
                if (le < 0) le = text.Length;
                r.Add(new Occurrence { Path = path, Start = start, Length = len, Line = line, Doubt = doubt, Text = text.Substring(ls, Math.Min(300, le - ls)).Trim() });
            }
            return r;
        }

        /// <summary>Which function a variable belongs to.</summary>
        internal sealed class Scopes
        {
            sealed class Fn { public int From, Body, To; public bool Arrow, Closure; public HashSet<string> Params = new HashSet<string>(), Use = new HashSet<string>(); public int UseFrom = -1, UseTo = -1; }
            readonly List<Fn> _f = new List<Fn>();
            readonly List<(int from, int to)> _classes = new List<(int, int)>();
            readonly List<PhpToken> _t;

            public Scopes(List<PhpToken> t)
            {
                _t = t;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t[i].Kind != PhpTok.Name || i > 0 && Member(t, i)) continue;
                    if ((t[i].Word("class") || t[i].Word("trait") || t[i].Word("interface") || t[i].Word("enum")) && i + 1 < t.Count)
                    {
                        int b = i + 1;
                        if (Op(t, b, "(")) b = Match(b) + 1;
                        while (b < t.Count && !Op(t, b, "{") && !Op(t, b, ";") && !Op(t, b, ")")) b++;
                        if (Op(t, b, "{")) _classes.Add((b, Match(b)));
                        continue;
                    }
                    bool arrow = t[i].Word("fn");
                    if (!arrow && !t[i].Word("function")) continue;
                    int p = i + 1;
                    if (Op(t, p, "&")) p++;
                    bool named = p < t.Count && t[p].Kind == PhpTok.Name;
                    if (named) p++;
                    if (!Op(t, p, "(")) continue;
                    int e = Match(p);
                    var f = new Fn { From = p, Arrow = arrow, Closure = !named && !arrow };
                    for (int k = p; k < e; k++) if (t[k].Kind == PhpTok.Var) f.Params.Add(t[k].Text);
                    int q = e + 1;
                    if (f.Closure && q < t.Count && t[q].Word("use") && Op(t, q + 1, "("))
                    {
                        f.UseFrom = q + 1;
                        f.UseTo = Match(q + 1);
                        for (int k = f.UseFrom; k < f.UseTo; k++) if (t[k].Kind == PhpTok.Var) f.Use.Add(t[k].Text);
                        q = f.UseTo + 1;
                    }
                    if (arrow)
                    {
                        // to the end of the expression
                        int d = 0;
                        for (q = e + 1; q < t.Count; q++)
                        {
                            if (t[q].Kind != PhpTok.Op) continue;
                            var x = t[q].Text;
                            if (x == "(" || x == "[" || x == "{") d++;
                            else if (x == ")" || x == "]" || x == "}") { if (--d < 0) break; }
                            else if (d == 0 && (x == ";" || x == ",")) break;
                        }
                        f.To = q;
                    }
                    else
                    {
                        while (q < t.Count && !Op(t, q, "{") && !Op(t, q, ";")) q++;
                        f.Body = q;
                        f.To = Op(t, q, "{") ? Match(q) : q;
                    }
                    _f.Add(f);
                }
            }

            public int Match(int i)
            {
                int d = 0;
                for (int k = i; k < _t.Count; k++)
                {
                    if (_t[k].Kind != PhpTok.Op) continue;
                    var x = _t[k].Text;
                    if (x == "(" || x == "[" || x == "{") d++;
                    else if ((x == ")" || x == "]" || x == "}") && --d == 0) return k;
                }
                return _t.Count;
            }

            /// <summary>The smallest function (arrow functions are a part of what is around them) whose body has this token: where its brackets, its body and its end are; from = -1 for the code of the file.</summary>
            public (int from, int body, int to, bool closure) Around(int i, bool named = false)
            {
                var f = _f.Where(x => !x.Arrow && (!named || !x.Closure) && x.Body < i && i < x.To).OrderBy(x => x.To - x.From).FirstOrDefault();
                return f == null ? (-1, -1, _t.Count, false) : (f.From, f.Body, f.To, f.Closure);
            }

            public (int from, int to) ClassAround(int i) => _classes.Where(x => i > x.from && i < x.to).OrderBy(x => x.to - x.from).FirstOrDefault();

            public bool InClass(int i)
            {
                var c = _classes.Where(x => i > x.from && i < x.to).OrderBy(x => x.to - x.from).FirstOrDefault();
                return c.to > 0 && !_f.Any(f => f.Body > c.from && i > f.Body && i < f.To);
            }

            /// <summary>private $name; in the body of a class.</summary>
            public bool Property(int i) => InClass(i) && !_f.Any(f => i >= f.From && i <= f.To);

            public int Of(int i)
            {
                var name = _t[i].Kind == PhpTok.Var ? _t[i].Text : "";
                foreach (var f in _f.Where(f => i >= f.From && i <= f.To).OrderBy(f => f.To - f.From))
                {
                    if (f.Arrow && !f.Params.Contains(name)) continue;                  // sees the variables around it
                    if (f.Closure && (f.Use.Contains(name) || i >= f.UseFrom && i <= f.UseTo && f.UseFrom >= 0) && !f.Params.Contains(name)) continue;
                    return f.From;
                }
                return -1;
            }
        }
    }

    // ------------------------------------------------------------------ formatting

    /// <summary>Puts the indents and the simplest spaces in order. Never changes anything but white space: checked before the result is given out.</summary>
    public static class Formatter
    {
        struct Tk { public int Start, End; public string T; public bool Long; }      // Long = comment, string, HTML: its inside is not touched

        public static bool Can(Language l) => l.Id == "php" || l.Id == "js" || l.Id == "ts" || l.Id == "css" || l.Id == "scss" || l.Id == "json" || l.Id == "cs" || l.Id == "java" || l.Id == "cpp";

        /// <summary>Throws FormatException when the text has a mistake that makes the structure unclear.</summary>
        public static string Format(Language l, string s, string tab, string eol)
        {
            if (l.Id == "json") return Json.Format(s).Replace("  ", tab).Replace("\n", eol);
            var source = s;
            bool php = l.Id == "php", css = l.Id == "css" || l.Id == "scss";
            var t = php ? Php(s) : CLike(s, css, l.Id == "js" || l.Id == "ts");
            var t0 = t;
            s = Spaces(s, t, php, css);
            t = php ? Php(s) : CLike(s, css, l.Id == "js" || l.Id == "ts");
            bool mixed = php && t.Count(x => x.T == "\x01" && x.End > x.Start && s.Substring(x.Start, x.End - x.Start).Trim().Length > 0) > 0;
            var r = mixed ? s : Indent(s, t, tab, php, css);
            List<Tk> cut(string x) => php ? Php(x) : CLike(x, css, l.Id == "js" || l.Id == "ts");
            var fewer = Regex.Replace(r, @"(\r\n|\n|\r)(?:[ \t]*(?:\r\n|\n|\r)){3,}", m => m.Groups[1].Value + m.Groups[1].Value + m.Groups[1].Value);
            if (Same(source, t0, fewer, cut(fewer))) return fewer;
            if (!Same(source, t0, r, cut(r))) throw new FormatException(Loc.T("fmt.unsafe"));
            return r;
        }

        /// <summary>The same pieces in the same order, strings letter by letter; only the indent inside of comments may differ.</summary>
        static bool Same(string a, List<Tk> ta, string b, List<Tk> tb)
        {
            bool ok = ta.Count == tb.Count;
            for (int i = 0; ok && i < ta.Count; i++)
            {
                string x = a.Substring(ta[i].Start, ta[i].End - ta[i].Start), y = b.Substring(tb[i].Start, tb[i].End - tb[i].Start);
                if (ta[i].T == "\x02") { x = Regex.Replace(x, @"\s+", ""); y = Regex.Replace(y, @"\s+", ""); }
                else if (ta[i].T == "\x01") { x = x.Trim(); y = y.Trim(); }
                ok = x == y;
            }
            return ok;
        }

        static List<Tk> Php(string s)
        {
            var r = new List<Tk>();
            int at = 0;
            void gap(int to)
            {
                // the lexer leaves comments out: what is not white space between the tokens is one of them (or <?php)
                int i = at;
                while (i < to)
                {
                    while (i < to && char.IsWhiteSpace(s[i])) i++;
                    if (i >= to) break;
                    int e = i;
                    if (string.CompareOrdinal(s, i, "/*", 0, 2) == 0) { e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); e = e < 0 ? to : Math.Min(to, e + 2); }
                    else if (s[i] == '#' || s[i] == '/') { while (e < to && s[e] != '\n' && s[e] != '\r') e++; }
                    else while (e < to && !char.IsWhiteSpace(s[e])) e++;
                    r.Add(new Tk { Start = i, End = e, T = s[i] == '<' ? "<?" : "\x02", Long = true });
                    i = e;
                }
            }
            foreach (var x in PhpLexer.Cut(s))
            {
                if (x.Start < at) continue;                   // a variable inside of a string
                gap(x.Start);
                r.Add(new Tk { Start = x.Start, End = x.Start + x.Length, T = x.Kind == PhpTok.Html ? "\x01" : x.Kind == PhpTok.String ? "\x03" : x.Text == ";" && x.Length == 2 ? "?>" : x.Text, Long = x.Kind == PhpTok.String || x.Kind == PhpTok.Html });
                at = x.Start + x.Length;
            }
            gap(s.Length);
            return r;
        }

        static readonly string[] COps = { ">>>=", "===", "!==", "**=", "<<=", ">>=", ">>>", "...", "&&=", "||=", "??=", "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "->", "::" };

        static List<Tk> CLike(string s, bool css, bool js)
        {
            var r = new List<Tk>();
            int i = 0;
            void add(int e, string t, bool lng) { r.Add(new Tk { Start = i, End = e, T = t, Long = lng }); i = e; }
            while (i < s.Length)
            {
                char c = s[i], n = i + 1 < s.Length ? s[i + 1] : '\0';
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && n == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); add(e < 0 ? s.Length : e + 2, "\x02", true); continue; }
                if (c == '/' && n == '/' && !(css && i > 0 && s[i - 1] == ':')) { int e = i; while (e < s.Length && s[e] != '\n' && s[e] != '\r') e++; add(e, "\x02", true); continue; }
                if (c == '#' && !css && !js) { int e = i; while (e < s.Length && s[e] != '\n' && s[e] != '\r') e++; add(e, "\x02", true); continue; }
                if (c == '"' || c == '\'') { int e = i + 1; while (e < s.Length && s[e] != c && s[e] != '\n') e += s[e] == '\\' ? 2 : 1; add(Math.Min(s.Length, e + 1), "\x03", true); continue; }
                if (css && c == 'u' && string.Compare(s, i, "url(", 0, 4, StringComparison.OrdinalIgnoreCase) == 0) { int e = i + 4; while (e < s.Length && s[e] != ')' && s[e] != '\n') e++; add(Math.Min(s.Length, e + 1), "\x03", true); continue; }
                if (c == '`' && js) { add(Template(s, i), "\x03", true); continue; }
                if (c == '/' && js && RegexHere(r, s))
                {
                    int e = i + 1;
                    bool cls = false;
                    while (e < s.Length && s[e] != '\n' && (cls || s[e] != '/')) { if (s[e] == '\\') e++; else if (s[e] == '[') cls = true; else if (s[e] == ']') cls = false; e++; }
                    e = Math.Min(s.Length, e + 1);
                    while (e < s.Length && char.IsLetter(s[e])) e++;
                    add(e, "\x03", true);
                    continue;
                }
                if (char.IsLetterOrDigit(c) || c == '_' || c == '$' || c == '@' || css && (c == '-' || c == '#' || c == '.') && (char.IsLetterOrDigit(n) || n == '-'))
                {
                    int e = i + 1;
                    while (e < s.Length && (char.IsLetterOrDigit(s[e]) || s[e] == '_' || s[e] == '$' || css && s[e] == '-')) e++;
                    add(e, s.Substring(i, e - i), false);
                    continue;
                }
                var op = css ? null : COps.FirstOrDefault(o => string.CompareOrdinal(s, i, o, 0, o.Length) == 0);
                add(i + (op?.Length ?? 1), op ?? c.ToString(), false);
            }
            return r;
        }

        static int Template(string s, int i)
        {
            for (i++; i < s.Length; i++)
            {
                if (s[i] == '\\') i++;
                else if (s[i] == '`') return i + 1;
                else if (s[i] == '$' && i + 1 < s.Length && s[i + 1] == '{')
                {
                    int d = 0;
                    for (i++; i < s.Length; i++)
                    {
                        if (s[i] == '{') d++;
                        else if (s[i] == '}') { if (--d == 0) break; }
                        else if (s[i] == '`') i = Template(s, i) - 1;
                        else if (s[i] == '"' || s[i] == '\'') { char q = s[i]; for (i++; i < s.Length && s[i] != q && s[i] != '\n'; i++) if (s[i] == '\\') i++; }
                    }
                }
            }
            return s.Length;
        }

        static bool RegexHere(List<Tk> r, string s)
        {
            for (int k = r.Count - 1; k >= 0; k--)
            {
                var t = r[k].T;
                if (t == "\x02") continue;
                return t != ")" && t != "]" && t != "}" && t != "\x03" && !(char.IsLetterOrDigit(t[0]) || t[0] == '_' || t[0] == '$') || t == "return" || t == "typeof" || t == "case" || t == "in" || t == "of" || t == "delete" || t == "void";
            }
            return true;
        }

        static readonly HashSet<string> Before = new HashSet<string> { "if", "for", "foreach", "while", "switch", "catch", "elseif", "match" };
        static readonly HashSet<string> Around = new HashSet<string> { "=", "==", "===", "!=", "!==", "=>", "&&", "||", "??", "+=", "-=", ".=", "*=", "/=", "<=", ">=", "<=>", "??=", "%=" };

        static string Spaces(string s, List<Tk> t, bool php, bool css)
        {
            var b = new StringBuilder();
            int at = 0, declare = 0;
            for (int i = 0; i + 1 < t.Count; i++)
            {
                var x = t[i];
                var y = t[i + 1];
                if (x.T == "declare") declare = 3;
                else if (x.T == ")" && declare > 0) declare = 0;
                b.Append(s, at, x.End - at);
                at = x.End;
                var gap = s.Substring(x.End, y.Start - x.End);
                if (gap.IndexOf('\n') >= 0 || gap.IndexOf('\r') >= 0 || x.T == "\x01" || y.T == "\x01" || x.T == "\x02" || y.T == "\x02" || x.T == "<?" || y.T == "?>") continue;
                string want = gap;
                if (css) { if (y.T == "{") want = " "; else if (x.T == "{" || x.T == "}" || x.T == ";") want = gap; }
                else if (x.T == "(" || y.T == ")") want = "";
                else if (y.T == ",") want = "";
                else if (x.T == ",") want = y.T == "]" ? gap : gap.Length > 1 ? gap : " ";
                else if (y.T == "(" && Before.Contains(x.T.ToLowerInvariant()) && !(i > 0 && (t[i - 1].T == "->" || t[i - 1].T == "." && !php || t[i - 1].T == "::" || t[i - 1].T == "function"))) want = " ";
                else if (y.T == "{" && (x.T == ")" || x.T == "else" || x.T == "try" || x.T == "do" || x.T == "finally" || x.T == "=>")) want = " ";
                else if (x.T == "}" && (y.T == "else" || y.T == "catch" || y.T == "finally" || y.T == "elseif")) want = " ";
                else if (declare == 0 && gap.Length == 0 && (Around.Contains(x.T) || Around.Contains(y.T)) && !(x.T == "=" && y.T == "&") && x.T != "operator") want = " ";
                b.Append(want);
                at = y.Start;
            }
            b.Append(s, at, s.Length - at);
            return b.ToString();
        }

        sealed class Open { public int Level; public string T = ""; public bool Switch; }

        static string Indent(string s, List<Tk> t, string tab, bool php, bool css)
        {
            var b = new StringBuilder();
            var stack = new List<Open>();
            int k = 0, pos = 0, cur = 0;
            string prev = "";
            // where "if (…):" opens a block and where a "switch (…) {" does
            var alt = new HashSet<int>();
            var sw = new HashSet<int>();
            for (int i = 0; i < t.Count; i++)
            {
                var w = t[i].T.ToLowerInvariant();
                if (w != "if" && w != "elseif" && w != "for" && w != "foreach" && w != "while" && w != "switch" && w != "else") continue;
                if (i > 0 && (t[i - 1].T == "->" || t[i - 1].T == "." && !php || t[i - 1].T == "::")) continue;
                int e = i + 1;
                if (w != "else") { if (e >= t.Count || t[e].T != "(") continue; int d = 0; for (; e < t.Count; e++) { if (t[e].T == "(") d++; else if (t[e].T == ")" && --d == 0) break; } e++; }
                while (e < t.Count && t[e].T == "\x02") e++;
                if (e >= t.Count) continue;
                if (php && t[e].T == ":") alt.Add(e);
                if (w == "switch") sw.Add(e);
            }
            while (pos < s.Length)
            {
                int end = pos;
                while (end < s.Length && s[end] != '\n' && s[end] != '\r') end++;
                int next = end < s.Length && s[end] == '\r' && end + 1 < s.Length && s[end + 1] == '\n' ? end + 2 : Math.Min(s.Length, end + 1);
                while (k < t.Count && t[k].End <= pos) k++;
                bool inside = k < t.Count && t[k].Long && t[k].Start < pos;
                int first = pos;
                while (first < end && (s[first] == ' ' || s[first] == '\t')) first++;
                int f = k;
                if (inside)
                {
                    // the lines of /** … */ go under its first one, strings and HTML stay as they are
                    if (t[k].T == "\x02" && first < end && s[first] == '*') b.Append(Rep(tab, cur)).Append(' ').Append(s, first, end - first);
                    else b.Append(s, pos, end - pos);
                    if (t[k].End <= end) f = k + 1; else f = t.Count;
                }
                else if (first < end)
                {
                    int level = stack.Count > 0 ? stack[stack.Count - 1].Level + 1 : 0;
                    var w = f < t.Count ? t[f].T : "";
                    var lw = w.ToLowerInvariant();
                    bool closer = w == "}" || w == ")" || w == "]";
                    if (closer)
                    {
                        // }) at the beginning: the line where the last of them was opened
                        int d = stack.Count;
                        for (int q = f; q < t.Count && t[q].Start < end && (t[q].T == "}" || t[q].T == ")" || t[q].T == "]") && d > 0; q++) d--;
                        level = d < stack.Count ? stack[d].Level : 0;
                        if (d < stack.Count && stack[d].T == ":" ) level = stack[d].Level;
                    }
                    else if (stack.Count > 0 && stack[stack.Count - 1].T == ":" && (lw == "endif" || lw == "endforeach" || lw == "endfor" || lw == "endwhile" || lw == "endswitch" || lw == "else" || lw == "elseif")) level = stack[stack.Count - 1].Level;
                    else if (stack.Count > 0 && stack[stack.Count - 1].Switch) { if (lw != "case" && lw != "default") level++; }
                    if (!closer && w != "{" && w != "\x02" && w != "<?" && Continues(prev, w, php, css)) level++;
                    cur = level;
                    b.Append(Rep(tab, level)).Append(s, first, end - first);
                }
                b.Append(s, end, next - end);
                // the brackets of this line
                for (; f < t.Count && t[f].Start < end; f++)
                {
                    var x = t[f].T;
                    if (x == "\x02") continue;
                    var lx = x.ToLowerInvariant();
                    if (x == "{" || x == "(" || x == "[" || alt.Contains(f)) stack.Add(new Open { Level = cur, T = alt.Contains(f) ? ":" : x, Switch = sw.Contains(f) });
                    else if (x == "}" || x == ")" || x == "]")
                    {
                        if (stack.Count == 0) throw new FormatException(Loc.T("check.extra", x));
                        var o = stack[stack.Count - 1];
                        if (o.T != (x == "}" ? "{" : x == ")" ? "(" : "[")) throw new FormatException(Loc.T("check.unclosed", o.T));
                        stack.RemoveAt(stack.Count - 1);
                    }
                    else if (php && stack.Count > 0 && stack[stack.Count - 1].T == ":" && (lx == "endif" || lx == "endforeach" || lx == "endfor" || lx == "endwhile" || lx == "endswitch" || lx == "else" || lx == "elseif")) stack.RemoveAt(stack.Count - 1);
                    prev = x;
                }
                pos = next;
            }
            if (stack.Count > 0) throw new FormatException(Loc.T("check.unclosed", stack[stack.Count - 1].T));
            return b.ToString();
        }

        static string Rep(string tab, int n) => string.Concat(Enumerable.Repeat(tab, n));

        /// <summary>Is this line the rest of the one before?</summary>
        static bool Continues(string prev, string w, bool php, bool css)
        {
            if (prev == "" || prev == ";" || prev == "{" || prev == "}" || prev == ":" || prev == "," || prev == "(" || prev == "[" || prev == "?>" || prev == "<?" || prev == "\x01") return false;
            if (css) return prev != ")" || w != "}";
            if (php) return prev != "]" || w.Length == 0 || !(char.IsLetter(w[0]) || w == "#");
            // JavaScript may do without ";": only when an operator says so
            return w == "." || w == "?." || w == "?" || w == ":" || w == "&&" || w == "||" || w == "??" || w == "+" || w == "=>" || Around.Contains(prev) || prev == "+" || prev == "-" || prev == "?" || prev == "&&" || prev == "||" || prev == "return" && false;
        }
    }
}
