using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public enum JsTok { Name, Op, String, Number, Regex }

    public struct JsToken
    {
        public JsTok Kind;
        public int Start, Length;
        public string Text;
        public int End => Start + Length;
        public bool Is(string s) => Text == s && (Kind == JsTok.Op || Kind == JsTok.Name);
    }

    /// <summary>JavaScript and TypeScript as far as names go: where functions, methods and classes are declared, where a name is used.</summary>
    public static class JsCode
    {
        static readonly string[] Ops = { ">>>=", "===", "!==", "**=", "<<=", ">>=", ">>>", "...", "&&=", "||=", "??=", "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "**" };
        static readonly HashSet<string> BeforeRegex = new HashSet<string> { "return", "typeof", "case", "in", "of", "delete", "void", "throw", "new", "else", "do", "await", "yield" };
        static readonly HashSet<string> Reserved = new HashSet<string> { "if", "for", "while", "switch", "catch", "return", "function", "with", "else", "do", "try", "finally", "typeof", "new", "delete", "void", "throw", "await", "yield", "super", "import", "constructor", "async", "case", "in", "of", "instanceof", "default", "break", "continue", "var", "let", "const", "class", "extends", "this", "null", "true", "false", "undefined", "export", "from", "static" };

        public static bool IsJs(string id) => id == "js" || id == "ts";
        static bool Start(char c) => c == '_' || c == '$' || c == '#' || char.IsLetter(c);
        static bool Part(char c) => c == '_' || c == '$' || char.IsLetterOrDigit(c);

        /// <summary>Comments are left out; the code of `…${here}…` is there.</summary>
        public static List<JsToken> Cut(string s) { var r = new List<JsToken>(); Cut(s, 0, s.Length, r, false); return r; }

        static int Cut(string s, int i, int to, List<JsToken> r, bool inside)
        {
            int depth = 0;
            void add(JsTok k, int e) { r.Add(new JsToken { Kind = k, Start = i, Length = e - i, Text = k == JsTok.String || k == JsTok.Regex ? "" : s.Substring(i, e - i) }); i = e; }
            while (i < to)
            {
                char c = s[i], n = i + 1 < to ? s[i + 1] : '\0';
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && n == '/' || c == '<' && string.CompareOrdinal(s, i, "<!--", 0, 4) == 0) { while (i < to && s[i] != '\n' && s[i] != '\r') i++; continue; }
                if (c == '/' && n == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 || e + 2 > to ? to : e + 2; continue; }
                if (c == '"' || c == '\'') { int e = i + 1; while (e < to && s[e] != c && s[e] != '\n') e += s[e] == '\\' ? 2 : 1; add(JsTok.String, Math.Min(to, e + 1)); continue; }
                if (c == '`')
                {
                    int e = i + 1, open = i;
                    var code = new List<JsToken>();
                    while (e < to && s[e] != '`')
                    {
                        if (s[e] == '\\') { e += 2; continue; }
                        if (s[e] == '$' && e + 1 < to && s[e + 1] == '{') { e = Cut(s, e + 2, to, code, true); continue; }
                        e++;
                    }
                    add(JsTok.String, Math.Min(to, e + 1));
                    r.AddRange(code);
                    continue;
                }
                if (c == '/' && RegexHere(r))
                {
                    int e = i + 1;
                    bool set = false;
                    while (e < to && s[e] != '\n' && (set || s[e] != '/')) { if (s[e] == '\\') e++; else if (s[e] == '[') set = true; else if (s[e] == ']') set = false; e++; }
                    if (e < to && s[e] == '/') { e++; while (e < to && char.IsLetter(s[e])) e++; add(JsTok.Regex, e); continue; }
                }
                if (Start(c) && (c != '#' || Start(n))) { int e = i + 1; while (e < to && Part(s[e])) e++; add(JsTok.Name, e); continue; }
                if (char.IsDigit(c) || c == '.' && char.IsDigit(n)) { int e = i + 1; while (e < to && (char.IsLetterOrDigit(s[e]) || s[e] == '_' || s[e] == '.')) e++; add(JsTok.Number, e); continue; }
                if (inside && c == '}' && depth == 0) return i + 1;
                if (c == '{') depth++; else if (c == '}') depth--;
                var op = Ops.FirstOrDefault(o => string.CompareOrdinal(s, i, o, 0, o.Length) == 0);
                add(JsTok.Op, Math.Min(to, i + (op?.Length ?? 1)));
            }
            return i;
        }

        static bool RegexHere(List<JsToken> r)
        {
            if (r.Count == 0) return true;
            var p = r[r.Count - 1];
            if (p.Kind == JsTok.Name) return BeforeRegex.Contains(p.Text);
            return p.Kind == JsTok.Op && p.Text != ")" && p.Text != "]" && p.Text != "}" && p.Text != "++" && p.Text != "--";
        }

        static int Close(List<JsToken> t, int open)
        {
            int d = 0;
            for (int i = open; i < t.Count; i++)
            {
                if (t[i].Kind != JsTok.Op) continue;
                var x = t[i].Text;
                if (x == "(" || x == "[" || x == "{") d++;
                else if ((x == ")" || x == "]" || x == "}") && --d == 0) return i;
            }
            return -1;
        }

        static bool Op(List<JsToken> t, int i, string s) => i >= 0 && i < t.Count && t[i].Kind == JsTok.Op && t[i].Text == s;

        /// <summary>The parameters of a function whose value begins here: "function (a)", "(a, b) =>", "x =>", "async …". Null = not a function.</summary>
        static (int from, int to)? Function(List<JsToken> t, int i)
        {
            if (i < t.Count && t[i].Is("async") && i + 1 < t.Count && t[i + 1].Text != "=>") i++;
            if (i >= t.Count) return null;
            if (t[i].Is("function"))
            {
                i++;
                if (Op(t, i, "*")) i++;
                if (i < t.Count && t[i].Kind == JsTok.Name) i++;
                if (!Op(t, i, "(")) return null;
                int c = Close(t, i);
                return c < 0 ? ((int, int)?)null : (i, c);
            }
            if (t[i].Kind == JsTok.Name && Op(t, i + 1, "=>")) return (i, i);
            if (Op(t, i, "<")) { while (i < t.Count && !Op(t, i, "(") && !Op(t, i, ";")) i++; }          // <T>(a: T) =>
            if (!Op(t, i, "(")) return null;
            int e = Close(t, i);
            if (e < 0) return null;
            if (Op(t, e + 1, "=>")) return (i, e);
            // (a: string): Promise<number> =>
            if (Op(t, e + 1, ":")) for (int k = e + 2; k < t.Count && k < e + 30; k++) { if (Op(t, k, "=>")) return (i, e); if (Op(t, k, ";") || Op(t, k, "{") || Op(t, k, "?")) break; }
            return null;
        }

        /// <summary>The functions, classes and methods; code: only the scripts of a page (the rest is blank).</summary>
        public static List<Definition> Scan(string text, string path)
        {
            var r = new List<Definition>();
            var t = Cut(text);
            int line = 1, at = 0;
            void add(string name, int pos, string kind, (int from, int to)? p, string cls)
            {
                if (name.Length == 0 || Reserved.Contains(name) && kind != "class") return;
                // the outline goes back sometimes (a method after its class)
                if (pos < at) { line = 1; at = 0; }
                for (; at < pos; at++) if (text[at] == '\n') line++;
                var sig = "";
                if (p != null)
                {
                    var a = text.Substring(t[p.Value.from].Start, t[p.Value.to].End - t[p.Value.from].Start);
                    sig = Regex.Replace(name + (a.StartsWith("(") ? a : "(" + a + ")"), @"\s+", " ");
                    if (sig.Length > 300) sig = sig.Substring(0, 300) + "…";
                }
                r.Add(new Definition { Name = name, Kind = kind, Class = cls, Signature = sig, Line = line, Path = path, Js = true });
            }

            // what a "{" belongs to: the name of a class or an object, "" = a block or a function
            var stack = new Stack<(string name, bool cls)>();
            var opens = new Dictionary<int, (string, bool)>();
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == JsTok.Op)
                {
                    if (t[i].Text == "{") stack.Push(opens.TryGetValue(i, out var o) ? o : ("", false));
                    else if (t[i].Text == "}") { if (stack.Count > 0) stack.Pop(); }
                    continue;
                }
                if (t[i].Kind != JsTok.Name && t[i].Kind != JsTok.String) continue;
                var (owner, isClass) = stack.Count > 0 ? stack.Peek() : ("", false);
                var w = t[i].Text;
                bool dot = Op(t, i - 1, ".") || Op(t, i - 1, "?.");
                if (w == "class" && !dot && i + 1 < t.Count && !Op(t, i + 1, ":"))
                {
                    var name = t[i + 1].Kind == JsTok.Name && t[i + 1].Text != "extends" ? t[i + 1].Text : i > 1 && Op(t, i - 1, "=") ? t[i - 2].Text : "";
                    if (t[i + 1].Text == name) add(name, t[i + 1].Start, "class", null, ""); else if (name.Length > 0) add(name, t[i - 2].Start, "class", null, "");
                    int b = i + 1;
                    while (b < t.Count && !Op(t, b, "{") && !Op(t, b, ";")) b++;
                    if (Op(t, b, "{")) opens[b] = (name.Length > 0 ? name : "class", true);
                    if (name.Length > 0 && t[i + 1].Text == name) i++;
                    continue;
                }
                if ((w == "interface" || w == "enum" || w == "type") && !dot && stack.All(x => x.name.Length == 0) && i + 2 < t.Count && t[i + 1].Kind == JsTok.Name && (Op(t, i + 2, "{") || Op(t, i + 2, "=") || Op(t, i + 2, "<") || t[i + 2].Is("extends")))
                { add(t[i + 1].Text, t[i + 1].Start, "class", null, ""); i++; continue; }
                if (w == "function" && !dot)
                {
                    int k = i + 1;
                    if (Op(t, k, "*")) k++;
                    // var x = function y() {}: known as x
                    if (k < t.Count && t[k].Kind == JsTok.Name && Op(t, k + 1, "(") && !(i > 0 && (Op(t, i - 1, "=") || Op(t, i - 1, ":")))) { int c = Close(t, k + 1); add(t[k].Text, t[k].Start, "function", c < 0 ? null : (k + 1, c), ""); i = k; }
                    continue;
                }
                if ((w == "const" || w == "let" || w == "var") && !dot && i + 1 < t.Count && t[i + 1].Kind == JsTok.Name)
                {
                    int k = i + 2;
                    if (Op(t, k, ":")) while (k < t.Count && !Op(t, k, "=") && !Op(t, k, ";") && k < i + 30) k++;
                    var name = t[i + 1].Text;
                    if (Op(t, k, "="))
                    {
                        var f = Function(t, k + 1);
                        if (f != null) { add(name, t[i + 1].Start, "function", f, ""); i++; continue; }
                        if (Op(t, k + 1, "{")) opens[k + 1] = (name, false);
                    }
                    // the ones of the whole file, not the ones of a function
                    if (stack.Count == 0) add(name, t[i + 1].Start, "variable", null, "");
                    i++;
                    continue;
                }
                bool start = owner.Length > 0 && (Op(t, i - 1, "{") || Op(t, i - 1, ",") || isClass && (Op(t, i - 1, ";") || Op(t, i - 1, "}") || i > 0 && t[i - 1].Kind != JsTok.Op || Op(t, i - 1, "*")) || i > 0 && (t[i - 1].Is("async") || t[i - 1].Is("get") || t[i - 1].Is("set") || t[i - 1].Is("static")) || Op(t, i - 1, "*"));
                if (start)
                {
                    var name = t[i].Kind == JsTok.String ? text.Substring(t[i].Start + 1, Math.Max(0, t[i].Length - 2)) : w;
                    if (!Regex.IsMatch(name, @"^[#\w$]+$")) continue;
                    if (Op(t, i + 1, "(") && !Reserved.Contains(name))
                    {
                        int c = Close(t, i + 1);
                        int b = c + 1;
                        if (c > 0 && Op(t, b, ":")) while (b < t.Count && !Op(t, b, "{") && !Op(t, b, ";") && b < c + 30) b++;
                        if (c > 0 && Op(t, b, "{")) { add(name, t[i].Start, "function", (i + 1, c), owner); continue; }
                    }
                    if (Op(t, i + 1, isClass ? "=" : ":"))
                    {
                        var f = Function(t, i + 2);
                        if (f != null) add(name, t[i].Start, "function", f, owner);
                        else if (Op(t, i + 2, "{")) opens[i + 2] = (name, false);
                    }
                    continue;
                }
                // a.b = function, A.prototype.b = (x) =>, name = function, module.exports = { … }
                if (Op(t, i + 1, "=") && t[i].Kind == JsTok.Name)
                {
                    var from = i;
                    while (from > 1 && Op(t, from - 1, ".") && t[from - 2].Kind == JsTok.Name) from -= 2;
                    var chain = t.Skip(from).Take(i - from).Where(x => x.Kind == JsTok.Name && x.Text != "prototype" && x.Text != "window" && x.Text != "exports" && x.Text != "module" && x.Text != "this" && x.Text != "fn" && x.Text != "$" && x.Text != "jQuery").ToList();
                    var cls = chain.Count > 0 ? chain[chain.Count - 1].Text : "";
                    var f = Function(t, i + 2);
                    if (f != null) add(w, t[i].Start, "function", f, cls);
                    else if (Op(t, i + 2, "{")) opens[i + 2] = (w == "exports" || w == "prototype" ? cls.Length > 0 ? cls : w : w, false);
                }
            }
            return r;
        }

        /// <summary>The scripts of a page with everything else blank, and the code of onclick="…" (also blanked); a script file as it is.</summary>
        public static string CodeOf(string text, string path, out string handlers)
        {
            handlers = "";
            if (IsJs(Languages.Detect(path).Id)) return text;
            if (text.IndexOf('<') < 0) return "";
            var all = new StringBuilder(text.Length);
            foreach (var c in text) all.Append(c == '\n' || c == '\r' ? c : ' ');
            var on = new StringBuilder(all.ToString());
            foreach (Match m in Regex.Matches(text, @"<script\b(?<a>[^>]*)>(?<c>.*?)</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                if (Regex.IsMatch(m.Groups["a"].Value, @"\btype\s*=\s*[""']?(?!text/javascript|module|application/javascript|text/babel)[\w/+-]+", RegexOptions.IgnoreCase)) continue;
                var g = m.Groups["c"];
                // <?php … ?> inside of a script stands for a value
                var code = Regex.Replace(g.Value, @"<\?(?:php|=).*?(?:\?>|$)", x => Regex.Replace(x.Value, @"[^\r\n]", "0"), RegexOptions.Singleline | RegexOptions.IgnoreCase);
                for (int i = 0; i < g.Length; i++) all[g.Index + i] = code[i];
            }
            foreach (Match m in Regex.Matches(text, @"\son[a-z]+\s*=\s*\\?(?:""(?<c>[^""<>]*)""|'(?<c>[^'<>]*)')|\bhref\s*=\s*\\?[""']javascript:(?<c>[^""'<>]*)", RegexOptions.IgnoreCase))
                for (int i = 0, a = m.Groups["c"].Index; i < m.Groups["c"].Length; i++) on[a + i] = text[a + i];
            handlers = on.ToString();
            return all.ToString();
        }

        /// <summary>Every place where the name stands as a name: not in comments and not inside of ordinary strings.</summary>
        public static List<(int start, int length)> Uses(string text, string path, string name)
        {
            var r = new List<(int, int)>();
            if (text.IndexOf(name, StringComparison.Ordinal) < 0) return r;
            var code = CodeOf(text, path, out var handlers);
            foreach (var part in new[] { code, handlers })
                if (part.IndexOf(name, StringComparison.Ordinal) >= 0)
                    r.AddRange(Cut(part).Where(x => x.Kind == JsTok.Name && x.Text == name).Select(x => (x.Start, x.Length)));
            return r.Distinct().OrderBy(x => x.Item1).ToList();
        }

        /// <summary>The word before the point: "api." → api, "this." → the class around the place, "new Cart()." → Cart; "" = not after a point, null = after one, but of what is not clear.</summary>
        public static string? Before(string text, int pos)
        {
            int i = pos;
            while (i > 0 && Part(text[i - 1])) i--;
            if (i < 1 || text[i - 1] != '.') return "";
            i--;
            if (i > 0 && text[i - 1] == '?') i--;
            int e = i;
            while (i > 0 && Part(text[i - 1])) i--;
            var w = text.Substring(i, e - i);
            if (w.Length == 0) return null;
            if (w != "this")
            {
                // const cart = new Cart(…)
                var m = Regex.Match(text, @"(?<![\w$.])" + Regex.Escape(w) + @"\s*(?::\s*[\w$.]+\s*)?=\s*new\s+([\w$]+)");
                return m.Success ? m.Groups[1].Value : w;
            }
            var t = Cut(text.Substring(0, i));
            int d = 0;
            for (int k = t.Count - 1; k >= 0; k--)
            {
                if (Op(t, k, "}")) d++;
                else if (Op(t, k, "{"))
                {
                    if (d > 0) { d--; continue; }
                    int b = k - 1;
                    while (b >= 0 && t[b].Kind == JsTok.Name && t[b].Text != "class") b--;
                    if (b >= 0 && t[b].Is("class") && b + 1 < k && t[b + 1].Text != "extends") return t[b + 1].Text;
                    if (k > 1 && (Op(t, k - 1, "=") || Op(t, k - 1, ":")) && t[k - 2].Kind == JsTok.Name) return t[k - 2].Text;
                }
            }
            return null;
        }

        /// <summary>The call around the place: its name, what stands before its point, the number of the argument.</summary>
        public static (string name, string owner, int arg, int open)? CallAt(string text, int pos)
        {
            int from = Math.Max(0, pos - 6000);
            var t = Cut(text.Substring(from, pos - from));
            int d = 0, arg = 0;
            for (int i = t.Count - 1; i >= 0; i--)
            {
                if (t[i].Kind != JsTok.Op) continue;
                var x = t[i].Text;
                if (x == ")" || x == "]" || x == "}") d++;
                else if (x == "(" || x == "[" || x == "{")
                {
                    if (d > 0) { d--; continue; }
                    if (x == "{") { if (i > 0 && (Op(t, i - 1, "(") || Op(t, i - 1, ","))) { arg = 0; continue; } return null; }
                    if (x == "[") { arg = 0; continue; }
                    if (i == 0 || t[i - 1].Kind != JsTok.Name || Reserved.Contains(t[i - 1].Text)) { arg = 0; continue; }
                    if (i > 1 && t[i - 2].Is("function")) return null;
                    bool dot = Op(t, i - 2, ".") || Op(t, i - 2, "?.");
                    return (t[i - 1].Text, dot ? Before(text, from + t[i - 1].Start) ?? "?" : "", arg, from + t[i].Start);
                }
                else if (x == ";" && d == 0) return null;
                else if (x == "," && d == 0) arg++;
            }
            return null;
        }

    }
}
