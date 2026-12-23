using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>Why a refactoring cannot be done; the text is for the user.</summary>
    public sealed class RefactorException : Exception { public RefactorException(string key, params object[] a) : base(Loc.T(key, a)) { } }

    /// <summary>
    /// The selected code as a function of its own, a selected expression as a variable, the comment over a function.
    /// What would change the meaning of the code is refused, with the reason.
    /// </summary>
    public sealed class PhpExtract
    {
        public string Text = "";
        /// <summary>Where the call (or the new variable) stands in the new text, and its length.</summary>
        public int Start, Length;
        /// <summary>The signature that was made up.</summary>
        public string Signature = "";

        static bool Op(List<PhpToken> t, int i, string s) => PhpName.Op(t, i, s);
        static bool Open(PhpToken t) => t.Kind == PhpTok.Op && (t.Text == "(" || t.Text == "[" || t.Text == "{");
        static bool Shut(PhpToken t) => t.Kind == PhpTok.Op && (t.Text == ")" || t.Text == "]" || t.Text == "}");
        static readonly HashSet<string> Compound = new HashSet<string> { "+=", "-=", "*=", "/=", ".=", "%=", "**=", "<<=", ">>=", "&=", "|=", "^=", "??=" };
        static readonly HashSet<string> Super = new HashSet<string> { "$GLOBALS", "$_SERVER", "$_GET", "$_POST", "$_FILES", "$_COOKIE", "$_SESSION", "$_REQUEST", "$_ENV", "$this" };

        [Flags] enum Use { None = 0, Read = 1, Write = 2, /* the old value is gone whatever happens */ Whole = 4, Unset = 8 }

        /// <summary>Function name, number of the argument → is it taken by reference?</summary>
        public delegate bool ByRef(string name, bool method, int arg);

        sealed class Code
        {
            public readonly string S;
            public readonly List<PhpToken> T;
            public readonly PhpName.Scopes Map;
            readonly ByRef _ref;
            public Code(string s, ByRef byRef) { S = s; T = PhpLexer.Cut(s); Map = new PhpName.Scopes(T); _ref = byRef; }

            /// <summary>What happens to the variable of this token.</summary>
            public Use Of(int k)
            {
                var name = T[k].Text;
                int n = k + 1;
                // an element: $x['a'][] = 1
                bool element = false;
                while (Op(T, n, "[")) { n = Map.Match(n) + 1; element = true; }
                var next = n < T.Count && T[n].Kind == PhpTok.Op ? T[n].Text : "";
                if (next == "=" ) return element ? Use.Read | Use.Write : Rhs(n, name) ? Use.Read | Use.Write : Use.Write | Use.Whole;
                if (Compound.Contains(next) || next == "++" || next == "--") return Use.Read | Use.Write;
                if (k > 0 && (Op(T, k - 1, "++") || Op(T, k - 1, "--"))) return Use.Read | Use.Write;
                // what is around: list(…) =, [ … ] =, foreach (… as …), catch (E $e), unset(…), f(…)
                int d = 0, arg = 0;
                bool behindAs = false;
                for (int i = k - 1; i >= 0; i--)
                {
                    if (Shut(T[i])) { d++; continue; }
                    if (Open(T[i]))
                    {
                        if (d > 0) { d--; continue; }
                        if (T[i].Text == "{") break;
                        var before = i > 0 ? T[i - 1] : default;
                        int end = Map.Match(i);
                        if (T[i].Text == "[" && (i == 0 || before.Kind == PhpTok.Op && (!Shut(before) || before.Is("}")) || before.Kind == PhpTok.Html || before.Word("as") || before.Word("return")) || before.Word("list") && i > 0)
                        {
                            if (Op(T, end + 1, "=")) return element || Rhs(end + 1, name) ? Use.Read | Use.Write : Use.Write | Use.Whole;
                            arg = 0;
                            continue;
                        }
                        if (T[i].Text == "[" || i == 0) { arg = 0; continue; }
                        if (before.Word("foreach")) return behindAs ? Use.Write : Each(k, end) ? Use.Read | Use.Write : Use.Read;
                        if (before.Word("catch")) return Use.Write | Use.Whole;
                        if (before.Word("unset")) return element ? Use.Read | Use.Write : Use.Write | Use.Unset;
                        if (before.Kind == PhpTok.Name && next != "->" && next != "?->" && next != "::" && next != "(")
                        {
                            bool alone = Op(T, n, ",") || Op(T, n, ")");
                            bool method = i > 1 && (T[i - 2].Is("->") || T[i - 2].Is("?->") || T[i - 2].Is("::"));
                            if (alone && Bound(T, k)) return Use.Write;
                            if (alone && (Op(T, k - 1, ",") || Op(T, k - 1, "(")) && _ref(before.Text, method, arg)) return element ? Use.Read | Use.Write : Use.Write;
                        }
                        arg = 0;
                        continue;
                    }
                    if (d > 0) continue;
                    if (T[i].Is(";")) break;
                    if (T[i].Is(",")) arg++;
                    if (T[i].Word("as")) behindAs = true;
                }
                return Use.Read;
            }

            /// <summary>foreach ($list as &amp;$x) writes to the list.</summary>
            bool Each(int k, int end) { for (int i = k; i < end; i++) if (Op(T, i, "&") && i + 1 < end && T[i + 1].Kind == PhpTok.Var) return true; return false; }

            /// <summary>The value that is assigned has the variable itself.</summary>
            bool Rhs(int eq, string name)
            {
                int d = 0;
                for (int i = eq + 1; i < T.Count; i++)
                {
                    if (Open(T[i])) d++;
                    else if (Shut(T[i])) { if (--d < 0) return false; }
                    else if (d == 0 && T[i].Is(";")) return false;
                    else if (T[i].Kind == PhpTok.Var && T[i].Text == name) return true;
                }
                return false;
            }

            /// <summary>A variable, not Foo::$x and not a property of a class.</summary>
            public bool Variable(int k) => T[k].Kind == PhpTok.Var && !Op(T, k - 1, "::") && !Map.Property(k);

            /// <summary>The loops and switches: from the word to the end of the body.</summary>
            public List<(int from, int to)> Loops(bool switches)
            {
                var r = new List<(int, int)>();
                for (int i = 0; i < T.Count; i++)
                {
                    if (T[i].Kind != PhpTok.Name || i > 0 && (T[i - 1].Is("->") || T[i - 1].Is("::"))) continue;
                    var w = T[i].Text.ToLowerInvariant();
                    if (w != "for" && w != "foreach" && w != "while" && w != "do" && !(switches && w == "switch")) continue;
                    int b = i + 1;
                    if (w != "do") { if (!Op(T, b, "(")) continue; b = Map.Match(b) + 1; }
                    r.Add((i, Body(b, "end" + w)));
                }
                return r;
            }

            int Body(int b, string end)
            {
                if (b >= T.Count) return T.Count - 1;
                if (Op(T, b, "{")) return Map.Match(b);
                if (Op(T, b, ":"))
                {
                    int n = 0;
                    var open = end.Substring(3);
                    for (int i = b; i < T.Count; i++) { if (T[i].Word(open)) n++; else if (T[i].Word(end) && n-- == 0) return i; }
                    return T.Count - 1;
                }
                return Statement(b);
            }

            /// <summary>The last token of the statement that begins here.</summary>
            public int Statement(int i)
            {
                if (Op(T, i, "{")) return Map.Match(i);
                var w = i < T.Count && T[i].Kind == PhpTok.Name ? T[i].Text.ToLowerInvariant() : "";
                if (w == "if" || w == "for" || w == "foreach" || w == "while" || w == "switch" || w == "elseif")
                {
                    int b = Op(T, i + 1, "(") ? Map.Match(i + 1) + 1 : i + 1;
                    int e = Body(b, "end" + (w == "elseif" ? "if" : w));
                    if (Op(T, b, ":")) return e + 1;
                    if (w == "if" || w == "elseif") while (e + 1 < T.Count && (T[e + 1].Word("else") || T[e + 1].Word("elseif"))) e = T[e + 1].Word("elseif") ? Statement(e + 1) : Statement(e + 2);
                    return e;
                }
                if (w == "do") { int e = Statement(i + 1); while (e < T.Count && !T[e].Is(";")) e++; return e; }
                if (w == "try")
                {
                    int e = Map.Match(i + 1);
                    while (e + 1 < T.Count && (T[e + 1].Word("catch") || T[e + 1].Word("finally"))) { int b = e + 2; if (Op(T, b, "(")) b = Map.Match(b) + 1; e = Map.Match(b); }
                    return e;
                }
                int d = 0;
                for (; i < T.Count; i++)
                {
                    if (Open(T[i])) d++;
                    else if (Shut(T[i])) { if (--d < 0) return i - 1; }
                    else if (d == 0 && T[i].Is(";")) return i;
                }
                return T.Count - 1;
            }
        }

        static string Indent(string s, int pos) { int a = pos > 0 ? s.LastIndexOf('\n', pos - 1) + 1 : 0, b = a; while (b < s.Length && (s[b] == ' ' || s[b] == '\t')) b++; return s.Substring(a, b - a); }

        static void Trim(string s, ref int a, ref int b)
        {
            while (a < b && char.IsWhiteSpace(s[a])) a++;
            while (b > a && char.IsWhiteSpace(s[b - 1])) b--;
        }

        static (int i0, int i1) Range(List<PhpToken> t, int a, int b)
        {
            int i0 = t.FindIndex(x => x.Start >= a && x.Length > 0), i1 = t.FindLastIndex(x => x.Start + x.Length <= b && x.Start >= a);
            if (i0 < 0 || i1 < i0 || t[i0].Start >= b) throw new RefactorException("ext.nothing");
            if (t.Any(x => x.Start < a && x.Start + x.Length > a || x.Start < b && x.Start + x.Length > b)) throw new RefactorException("ext.whole");
            int d = 0;
            for (int i = i0; i <= i1; i++) { if (Open(t[i])) d++; else if (Shut(t[i]) && --d < 0) break; }
            if (d != 0) throw new RefactorException("ext.whole");
            return (i0, i1);
        }

        /// <param name="a">The selection, in characters.</param>
        /// <param name="tab">One step of the indent.</param>
        /// <param name="known">Function names of the project and of PHP: the new one must not be among them.</param>
        public static PhpExtract Function(string s, int a, int b, string name, string tab, string eol, ByRef byRef, Func<string, bool>? known = null)
        {
            Trim(s, ref a, ref b);
            if (!PhpName.Good(name)) throw new RefactorException("ren.bad", name);
            var c = new Code(s, byRef);
            var t = c.T;
            var (i0, i1) = Range(t, a, b);
            var fn = c.Map.Around(i0);
            if (c.Map.Around(i1).from != fn.from) throw new RefactorException("ext.whole");
            if (fn.from < 0 && c.Map.ClassAround(i0).to > 0) throw new RefactorException("ext.notHere");
            if (t[i0].Kind == PhpTok.Html || t[i1].Kind == PhpTok.Html) throw new RefactorException("ext.whole");

            // whole statements only
            var before = i0 > 0 ? t[i0 - 1] : default;
            bool single = i0 > 0 && (before.Is(")") || before.Word("else") || before.Word("do"));
            bool begins = i0 == 0 || before.Kind == PhpTok.Html || before.Is(";") || before.Is("{") || before.Is("}") || before.Is(":") || single;
            int e = i0, count = 0;
            while (e <= i1) { count++; int z = c.Statement(e); if (z >= i1) { e = z; break; } if (z < e) break; e = z + 1; }
            if (!begins || e != i1 || !(t[i1].Is(";") && t[i1].Length == 1 || t[i1].Is("}"))) throw new RefactorException("ext.statements");
            if (single && count > 1) throw new RefactorException("ext.statements");
            if (i1 + 1 < t.Count && t[i1].Is("}") && (t[i1 + 1].Word("else") || t[i1 + 1].Word("elseif") || t[i1 + 1].Word("catch") || t[i1 + 1].Word("finally") || t[i1 + 1].Kind == PhpTok.Op && !t[i1 + 1].Is("}") && !Op(t, i1 + 1, "[") && !Op(t, i1 + 1, ";") && !Op(t, i1 + 1, "(") && !Op(t, i1 + 1, "++") && !Op(t, i1 + 1, "--"))) throw new RefactorException("ext.statements");

            int method = c.Map.Around(i0, true).from;
            bool inClass = method >= 0 && c.Map.ClassAround(i0).to > 0 && c.Map.ClassAround(i0).from < method;
            var loops = c.Loops(true);
            int returned = -1;
            for (int i = i0; i <= i1; i++)
            {
                var x = t[i];
                bool own = c.Map.Around(i).from == fn.from;          // not a closure inside of the selection
                if (Op(t, i, "$") || x.Kind == PhpTok.Op && x.Text == "$") throw new RefactorException("ext.cannot", "$$");
                if (Op(t, i, "=") && Op(t, i + 1, "&") && own && t[i - 1].Kind != PhpTok.Name) throw new RefactorException("ext.cannot", "= &");
                if (x.Kind != PhpTok.Name || i > 0 && (t[i - 1].Is("->") || t[i - 1].Is("?->") || t[i - 1].Is("::"))) continue;
                var w = x.Text.ToLowerInvariant().TrimStart('\\');
                bool call = Op(t, i + 1, "(");
                if (!own) continue;
                if (w == "compact" || w == "extract" || w == "get_defined_vars" || w == "func_get_args" || w == "func_get_arg" || w == "func_num_args") { if (call) throw new RefactorException("ext.cannot", w + "()"); continue; }
                if (w == "eval" || w == "include" || w == "include_once" || w == "require" || w == "require_once" || w == "yield" || w == "goto" || w == "__function__" || w == "__method__" || w == "namespace" || w == "declare" || w == "const" || w == "class" && i > 0 && !t[i - 1].Word("new") || w == "interface" || w == "trait" || w == "static" && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Var) throw new RefactorException("ext.cannot", x.Text);
                if (w == "use" && !(i > 0 && t[i - 1].Is(")"))) throw new RefactorException("ext.cannot", x.Text);
                if (w == "function" && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Name) throw new RefactorException("ext.cannot", "function " + t[i + 1].Text);
                if (w == "break" || w == "continue")
                {
                    int n = i + 1 < t.Count && t[i + 1].Kind == PhpTok.Number && int.TryParse(t[i + 1].Text, out var lv) ? lv : 1;
                    if (loops.Count(l => l.from >= i0 && l.from < i && l.to >= i) < n) throw new RefactorException("ext.break", x.Text);
                }
                if (w == "return")
                {
                    // only as the last statement of all
                    if (returned >= 0 || c.Statement(i) != i1 || Enumerable.Range(i0, i - i0).Sum(k => Open(t[k]) ? 1 : Shut(t[k]) ? -1 : 0) != 0 || i > i0 && !(t[i - 1].Is(";") || t[i - 1].Is("}"))) throw new RefactorException("ext.return");
                    returned = i;
                }
            }

            int scope = fn.from;
            int from = fn.from < 0 ? 0 : fn.from, to = fn.to;
            var all = Enumerable.Range(from, Math.Max(0, Math.Min(to, t.Count - 1) - from + 1)).Where(i => c.Variable(i) && (c.Map.Around(i).from == fn.from && !(c.Map.Of(i) is var o && o >= 0 && o > fn.body && o < fn.to) || fn.from >= 0 && i <= fn.body)).ToList();
            var loop = c.Loops(false).Where(l => l.from < i0 && l.to >= i1 && l.from > (fn.from < 0 ? -1 : fn.body)).Select(l => ((int from, int to)?)l).OrderBy(l => l!.Value.from).FirstOrDefault();

            bool wide = scope < 0 && (Enumerable.Range(i1 + 1, t.Count - i1 - 1).Any(i => t[i].Kind == PhpTok.Name && Regex.IsMatch(t[i].Text, "^(include|require)(_once)?$", RegexOptions.IgnoreCase)));
            // variables that somebody else sees too: global $x, static $x, &$x of the parameters
            var shared = new HashSet<string>();
            for (int i = from; i <= Math.Min(to, t.Count - 1); i++)
                if (t[i].Word("global") || t[i].Word("static") && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Var)
                    for (int k = i + 1; k < t.Count && !t[k].Is(";"); k++) if (t[k].Kind == PhpTok.Var) { shared.Add(t[k].Text); if (t[i].Word("global") && i >= i0 && i <= i1) shared.Add("global " + t[k].Text); }
            if (fn.from >= 0) for (int i = fn.from; i < fn.body; i++) if (t[i].Kind == PhpTok.Var && Op(t, i - 1, "&")) shared.Add(t[i].Text);
            if (scope < 0) for (int i = 0; i < t.Count; i++) if (t[i].Word("global")) for (int k = i + 1; k < t.Count && !t[k].Is(";"); k++) if (t[k].Kind == PhpTok.Var) shared.Add(t[k].Text);

            var inputs = new List<string>();
            var maybe = new HashSet<string>();                          // no value before the first round of the loop
            var outputs = new List<(string name, bool sure)>();
            foreach (var g in all.Where(i => i >= i0 && i <= i1 && !Super.Contains(t[i].Text)).GroupBy(i => t[i].Text))
            {
                var name1 = g.Key;
                var uses = g.OrderBy(x => x).Select(i => (i, u: c.Of(i))).ToList();
                var prior = all.Where(i => i < i0 && t[i].Text == name1).ToList();
                var after = all.Where(i => i > i1 && t[i].Text == name1).ToList();
                if (shared.Contains("global " + name1)) { if (prior.Count + after.Count > 0) throw new RefactorException("ext.cannot", "global " + name1); continue; }
                bool known1 = prior.Count > 0 || loop != null && after.Any(i => i <= loop.Value.to) || loop != null && uses.Any(x => (x.u & Use.Write) != 0);
                // is it given a whole new value first, whatever way the code goes?
                var first = uses[0];
                int nest = Enumerable.Range(i0, first.i - i0).Sum(k => Open(t[k]) && t[k].Text == "{" ? 1 : t[k].Is("}") ? -1 : 0);
                bool certain = nest == 0 && !Conditional(c, i0, first.i);
                bool fresh = (first.u & Use.Whole) != 0 && certain;
                if (!fresh && (known1 || scope < 0 && (first.u & Use.Read) != 0 && (first.u & Use.Write) == 0)) { inputs.Add(name1); if (prior.Count == 0 && scope >= 0) maybe.Add(name1); }
                if (!uses.Any(x => (x.u & Use.Write) != 0)) continue;
                bool needed = after.Count > 0 || loop != null && prior.Any(i => i >= loop.Value.from) || shared.Contains(name1) || wide || loop != null && inputs.Contains(name1);
                // the next one gives it a new value anyway
                if (needed && loop == null && !shared.Contains(name1) && !wide && after.Count > 0 && (c.Of(after[0]) & Use.Whole) != 0 && !Conditional(c, i1 + 1, after[0]) && Enumerable.Range(i1 + 1, after[0] - i1 - 1).Sum(k => Open(t[k]) && t[k].Text == "{" ? 1 : 0) == 0) needed = false;
                if (!needed) continue;
                if (uses.Any(x => (x.u & Use.Unset) != 0)) throw new RefactorException("ext.cannot", "unset(" + name1 + ")");
                if (g.Any(i => Bound(t, i))) throw new RefactorException("ext.cannot", "bind_result()");
                outputs.Add((name1, inputs.Contains(name1) || uses.Any(x => (x.u & Use.Whole) != 0 && Enumerable.Range(i0, x.i - i0).Sum(k => t[k].Is("{") ? 1 : t[k].Is("}") ? -1 : 0) == 0 && !Conditional(c, i0, x.i))));
            }
            if (returned >= 0 && outputs.Count > 0 && (shared.Overlaps(outputs.Select(o => o.name)) || wide)) throw new RefactorException("ext.return");
            if (returned >= 0) outputs.Clear();                        // the function is left here: nothing is read after

            bool uses1 = Enumerable.Range(i0, i1 - i0 + 1).Any(i => t[i].Kind == PhpTok.Var && t[i].Text == "$this");
            if (uses1 && !inClass) throw new RefactorException("ext.this");
            int word = method;
            while (word > 0 && !t[word].Word("function")) word--;
            bool stat = false;
            if (inClass) for (int i = word - 1; i > 0 && t[i].Kind == PhpTok.Name; i--) if (t[i].Word("static")) stat = true;
            if (inClass)
            {
                var cl = c.Map.ClassAround(i0);
                for (int i = cl.from; i < cl.to; i++) if (t[i].Word("function") && i + 1 < t.Count && t[i + 1].Word(name) && c.Map.ClassAround(i).from == cl.from) throw new RefactorException("ext.exists", name);
            }
            else if (known != null && known(name) || Enumerable.Range(0, t.Count - 1).Any(i => t[i].Word("function") && t[i + 1].Word(name) && c.Map.ClassAround(i).to == 0)) throw new RefactorException("ext.exists", name);

            // the types of the parameters of the function around, for the ones that are still as they came
            string typed(string v)
            {
                if (fn.from < 0) return v;
                for (int i = fn.from + 1; i < c.Map.Match(fn.from); i++)
                {
                    if (t[i].Kind != PhpTok.Var || t[i].Text != v) continue;
                    if (all.Any(k => k > fn.body && k < i0 && t[k].Text == v && (c.Of(k) & Use.Write) != 0) || loop != null && all.Any(k => k > fn.body && t[k].Text == v && (c.Of(k) & Use.Write) != 0)) return v;
                    int p = i - 1;
                    if (Op(t, p, "&")) p--;
                    if (Op(t, p, "...")) return v;
                    int q = p;
                    while (q > fn.from && !Op(t, q, ",") && !(q == fn.from)) q--;
                    var words = Enumerable.Range(q + 1, p - q).Where(k => !t[k].Word("public") && !t[k].Word("private") && !t[k].Word("protected") && !t[k].Word("readonly")).ToList();
                    if (words.Count == 0 || words.Any(k => t[k].Kind != PhpTok.Name && !Op(t, k, "?") && !Op(t, k, "|") && !Op(t, k, "&") && !Op(t, k, "(") && !Op(t, k, ")"))) return v;
                    var ty = string.Concat(words.Select(k => t[k].Text));
                    bool nul = Op(t, i + 1, "=") && i + 2 < t.Count && t[i + 2].Word("null") && !ty.StartsWith("?") && !Regex.IsMatch(ty, @"\b(null|mixed)\b", RegexOptions.IgnoreCase);
                    return (nul ? ty.Contains("|") ? ty + "|null" : "?" + ty : ty) + " " + v;
                }
                return v;
            }

            var r = new PhpExtract { Signature = name + "(" + string.Join(", ", inputs.Select(typed)) + ")" };
            var args = "(" + string.Join(", ", inputs.Select(x => maybe.Contains(x) ? x + " ?? null" : x)) + ")";
            var target = (inClass ? stat ? "self::" : "$this->" : "") + name + args;
            var callText = returned >= 0 ? Op(t, returned + 1, ";") ? target + ";" + eol + Indent(s, a) + "return;" : "return " + target + ";"
                         : outputs.Count == 0 ? target + ";" : outputs.Count == 1 ? outputs[0].name + " = " + target + ";" : "[" + string.Join(", ", outputs.Select(o => o.name)) + "] = " + target + ";";
            if (returned >= 0 && single && Op(t, returned + 1, ";")) callText = "{ " + target + "; return; }";

            // where it goes: behind the function (the method) around, or at the end of the file
            int put;
            string outer, tail = "";
            if (method >= 0) { int end = c.Map.Around(i0, true).to; put = t[end].Start + 1; outer = Indent(s, t[Head(t, word)].Start); }
            else
            {
                outer = "";
                if (t.Any(x => x.Word("__halt_compiler"))) throw new RefactorException("ext.cannot", "__halt_compiler");
                for (int i = 0; i < t.Count; i++) if (t[i].Word("namespace") && (Op(t, i + 1, "{") || Op(t, i + 2, "{"))) throw new RefactorException("ext.cannot", "namespace { }");
                int close = t.FindLastIndex(x => x.Is(";") && x.Length == 2);
                bool php = close < 0 || t.Skip(close + 1).Any(x => x.Kind != PhpTok.Html);
                if (php) { put = s.TrimEnd().Length; tail = s.Length > put ? "" : eol; }
                else if (s.Substring(t[close].Start + 2).Trim().Length == 0) { put = s.Substring(0, t[close].Start).TrimEnd().Length; tail = s.IndexOf('\n', put, t[close].Start - put) < 0 ? eol : ""; }
                else { put = s.TrimEnd().Length; tail = eol; }
                if (!php && s.Substring(t[close].Start + 2).Trim().Length > 0) outer = "\u0002";
            }
            bool sameLine = method >= 0 && s.Substring(t[c.Map.Match(method)].Start, t[c.Map.Around(i0, true).body].Start - t[c.Map.Match(method)].Start).IndexOf('\n') < 0;
            bool html = outer == "\u0002";
            if (html) outer = "";
            var body = Move(s, t, a, b, Indent(s, a), outer + tab);
            if (returned < 0 && outputs.Count > 0)
            {
                string val((string name, bool sure) o) => o.sure ? o.name : o.name + " ?? null";
                body += eol + eol + outer + tab + "return " + (outputs.Count == 1 ? val(outputs[0]) : "[" + string.Join(", ", outputs.Select(val)) + "]") + ";";
            }
            var f = (html ? eol + "<?php" : "") + eol + eol + outer + (inClass ? "private " + (stat ? "static " : "") : "") + "function " + r.Signature + (sameLine ? " {" : eol + outer + "{") + eol + body + eol + outer + "}" + tail;
            r.Text = s.Substring(0, a) + callText + s.Substring(b, put - b) + f + s.Substring(put);
            r.Start = a + callText.IndexOf(name + "(", StringComparison.Ordinal);
            r.Length = name.Length;
            return r;
        }

        /// <summary>The first word of a declaration: "public static function", with its attributes left out.</summary>
        static int Head(List<PhpToken> t, int word) { while (word > 0 && t[word - 1].Kind == PhpTok.Name && Regex.IsMatch(t[word - 1].Text, "^(public|private|protected|static|final|abstract)$", RegexOptions.IgnoreCase)) word--; return word; }

        /// <summary>->bind_result($a, $b): the variables are filled later.</summary>
        static bool Bound(List<PhpToken> t, int i)
        {
            for (int k = i - 1, d = 0; k > 0 && i - k < 200; k--)
            {
                if (Shut(t[k])) d++;
                else if (Open(t[k])) { if (d-- > 0) continue; return t[k - 1].Word("bind_result") || t[k - 1].Word("mysqli_stmt_bind_result"); }
                else if (t[k].Is(";")) return false;
            }
            return false;
        }

        /// <summary>Between the start of a statement and this token there is something that may leave it out: if (x) y; a &amp;&amp; b, a ? b : c.</summary>
        static bool Conditional(Code c, int from, int at)
        {
            var t = c.T;
            int st = from;
            while (st <= at) { int e = c.Statement(st); if (e >= at) break; st = Math.Max(st, e) + 1; }
            if (st > at || st >= t.Count) return false;
            var w = t[st].Kind == PhpTok.Name ? t[st].Text.ToLowerInvariant() : "";
            if (w == "if" || w == "while" || w == "for" || w == "foreach" || w == "switch")
            {
                // the first condition is always looked at, what is behind it is not
                int close = Op(t, st + 1, "(") ? c.Map.Match(st + 1) : st;
                if (at > close || w == "for" && Enumerable.Range(st, at - st).Any(i => t[i].Is(";"))) return true;
            }
            else if (w == "try") return true;
            for (int i = at - 1, d = 0; i > st; i--)
            {
                if (Shut(t[i])) d++;
                else if (Open(t[i])) { if (d > 0) d--; }
                else if (d == 0 && (t[i].Is("&&") || t[i].Is("||") || t[i].Is("??") || t[i].Is("?") || t[i].Is("??=") || t[i].Word("and") || t[i].Word("or") || t[i].Word("fn") || t[i].Is("?->"))) return true;
            }
            return false;
        }

        /// <summary>The selected lines with another indent; the lines inside of long strings and HTML stay as they are.</summary>
        static string Move(string s, List<PhpToken> t, int a, int b, string was, string now)
        {
            var solid = t.Where(x => (x.Kind == PhpTok.String || x.Kind == PhpTok.Html) && x.Length > 0 && x.Start < b && x.Start + x.Length > a).Select(x => (x.Start, End: x.Start + x.Length)).ToList();
            var r = new StringBuilder(now);
            for (int i = a; i < b;)
            {
                int e = s.IndexOf('\n', i, b - i);
                e = e < 0 ? b : e + 1;
                r.Append(s, i, e - i);
                i = e;
                if (i >= b || solid.Any(x => i > x.Start && i < x.End)) continue;
                int skip = 0;
                while (skip < was.Length && i + skip < b && s[i + skip] == was[skip]) skip++;
                i += skip;
                if (i < b && s[i] != '\r' && s[i] != '\n') r.Append(now);
            }
            return r.ToString();
        }

        // ------------------------------------------------------------------ an expression as a variable

        public static PhpExtract Variable(string s, int a, int b, string name, string eol)
        {
            Trim(s, ref a, ref b);
            if (!PhpName.Good(name)) throw new RefactorException("ren.bad", name);
            var c = new Code(s, (n, m, i) => false);
            var t = c.T;
            // the ; is not a part of the expression
            while (b > a && s[b - 1] == ';') b--;
            Trim(s, ref a, ref b);
            var (i0, i1) = Range(t, a, b);
            if (t[i0].Kind == PhpTok.Html || Enumerable.Range(i0, i1 - i0 + 1).Any(i => t[i].Is(";") && !InBraces(t, i0, i))) throw new RefactorException("ext.expression");
            bool binary(int i) => i >= 0 && i < t.Count && t[i].Kind == PhpTok.Op && !Open(t[i]) && !Shut(t[i]) && !t[i].Is(",") && !t[i].Is(";") && !t[i].Is("!") && !t[i].Is("@") && !t[i].Is("&") && !t[i].Is("++") && !t[i].Is("--") && !t[i].Is("-") && !t[i].Is("+") && !t[i].Is("~") && !t[i].Is("...");
            if (binary(i0) || binary(i1) || t[i0].Is(",") || t[i0].Is("&") || t[i0].Kind == PhpTok.Name && Regex.IsMatch(t[i0].Text, "^(echo|print|return|if|for|foreach|while|switch|case|default|break|continue|throw|global|static|unset|use|as|else|elseif|do|try|catch|function|class|public|private|protected)$", RegexOptions.IgnoreCase) && !t[i0].Word("function") && !t[i0].Word("static")) throw new RefactorException("ext.expression");
            // half of a name: $row in $row['id'], b() in $a->b()
            if (Op(t, i0 - 1, "->") || Op(t, i0 - 1, "?->") || Op(t, i0 - 1, "::") || i0 > 0 && t[i0 - 1].Word("new") || Op(t, i1 + 1, "(") || Op(t, i1 + 1, "::") && t[i1].Kind == PhpTok.Name) throw new RefactorException("ext.expression");
            for (int i = i0, d = 0; i <= i1; i++) { if (Open(t[i])) d++; else if (Shut(t[i])) d--; else if (d == 0 && (t[i].Is(",") || t[i].Is("=>") && !Enumerable.Range(i0, i - i0).Any(k => t[k].Word("fn")))) throw new RefactorException("ext.expression"); }
            // a sum inside of a product: a * [b + c] cannot be marked without its brackets, the tokens around tell
            int next = i1 + 1;
            if (next < t.Count && t[next].Kind == PhpTok.Op && (t[next].Is("=") || Compound.Contains(t[next].Text) || t[next].Is("++") || t[next].Is("--")) || Op(t, i0 - 1, "++") || Op(t, i0 - 1, "--") || Op(t, i0 - 1, "&") && (Op(t, i0 - 2, "=") || Op(t, i0 - 2, "("))) throw new RefactorException("ext.target");
            if (Loose(t, i0, i1)) throw new RefactorException("ext.expression");
            if (t.Any(x => x.Kind == PhpTok.String && x.Start < a && x.Start + x.Length > a)) throw new RefactorException("ext.expression");

            var fn = c.Map.Around(i0);
            if (fn.from < 0 && c.Map.ClassAround(i0).to > 0) throw new RefactorException("ext.notHere");
            // the statement around
            int st = i0, dd = 0;
            while (st > 0)
            {
                var p = t[st - 1];
                if (Shut(p)) { if (p.Is("}") && dd == 0 && Ends(t, c, st - 1)) break; dd++; }
                else if (Open(p)) { if (dd > 0) dd--; else if (p.Is("{")) break; }
                else if (dd == 0 && (p.Is(";") && !Header(t, st - 1) || p.Kind == PhpTok.Html || p.Is(":") && Label(t, st - 1))) break;
                st--;
            }
            var w = t[st].Kind == PhpTok.Name ? t[st].Text.ToLowerInvariant() : "";
            if (w == "while" || w == "for" || w == "do" || w == "else" || w == "elseif" || w == "case" || w == "const" || w == "global" || w == "static" && i0 != st || Conditional(c, st, i0)) throw new RefactorException("ext.sometimes");
            if (st > 0 && (t[st - 1].Is(")") || t[st - 1].Word("else"))) throw new RefactorException("ext.sometimes");
            // the variables of a closure or an arrow function do not exist outside of it
            for (int i = st; i < i0; i++) if (t[i].Word("fn") && c.Map.Around(i).from == fn.from || t[i].Word("match")) throw new RefactorException("ext.sometimes");
            // a value that changes earlier in the same statement
            for (int i = st; i < i0; i++) if (c.Variable(i) && (c.Of(i) & Use.Write) != 0 && Enumerable.Range(i0, i1 - i0 + 1).Any(k => t[k].Kind == PhpTok.Var && t[k].Text == t[i].Text)) throw new RefactorException("ext.sometimes");
            if (Enumerable.Range(0, t.Count).Any(i => t[i].Kind == PhpTok.Var && t[i].Text == "$" + name && c.Map.Around(i).from == fn.from)) throw new RefactorException("ext.exists", "$" + name);

            int at = t[st].Start;
            var ind = Indent(s, at);
            int ls = at > 0 ? s.LastIndexOf('\n', at - 1) + 1 : 0;
            bool own = s.Substring(ls, at - ls).Trim().Length == 0;
            var decl = "$" + name + " = " + s.Substring(a, b - a) + ";" + (own ? eol + ind : " ");
            bool echo = st > 0 && t[st - 1].Kind == PhpTok.Html && s.Substring(0, at).TrimEnd().EndsWith("<?=", StringComparison.Ordinal);
            if (echo) throw new RefactorException("ext.sometimes");
            bool statement = st == i0 && (Op(t, i1 + 1, ";"));
            var r = new PhpExtract { Signature = "$" + name };
            // the expression was the whole statement: only its value gets a name
            r.Text = statement ? s.Substring(0, a) + "$" + name + " = " + s.Substring(a) : s.Substring(0, at) + decl + s.Substring(at, a - at) + "$" + name + s.Substring(b);
            r.Start = statement ? a : a + decl.Length;
            r.Length = name.Length + 1;
            return r;
        }

        static bool InBraces(List<PhpToken> t, int from, int i) { int d = 0; for (int k = from; k < i; k++) if (Open(t[k])) d++; else if (Shut(t[k])) d--; return d > 0; }
        /// <summary>for (a; b; c): this ; does not end a statement.</summary>
        static bool Header(List<PhpToken> t, int i) { for (int k = i - 1, d = 0; k > 0; k--) { if (Shut(t[k])) d++; else if (Open(t[k])) { if (d-- > 0) continue; return t[k].Is("(") && t[k - 1].Word("for"); } } return false; }
        /// <summary>The } of a block, not of a closure or match inside of an expression.</summary>
        static bool Ends(List<PhpToken> t, Code c, int i) { int d = 0, o = i; for (; o >= 0; o--) { if (Shut(t[o])) d++; else if (Open(t[o]) && --d == 0) break; } var f = c.Map.Around(o + 1); if (f.closure && f.body == o) return false; if (o > 0 && t[o - 1].Is(")")) { int q = o - 1, e = 0; for (; q >= 0; q--) { if (Shut(t[q])) e++; else if (Open(t[q]) && --e == 0) break; } return !(q > 0 && t[q - 1].Word("match")); } return true; }
        /// <summary>"case 1:", "else:", "if (…):", not the : of a ? b : c or of a type.</summary>
        static bool Label(List<PhpToken> t, int i)
        {
            for (int k = i - 1, d = 0; k >= 0; k--)
            {
                if (Shut(t[k])) d++;
                else if (Open(t[k])) { if (d-- <= 0) return false; }
                else if (d == 0 && (t[k].Is("?") || t[k].Is(";"))) return false;
                else if (d == 0 && (t[k].Word("case") || t[k].Word("default") || t[k].Word("else") || t[k].Word("elseif") || t[k].Word("if") || t[k].Word("while") || t[k].Word("for") || t[k].Word("foreach") || t[k].Word("switch"))) return true;
            }
            return false;
        }

        static int Level(PhpToken t)
        {
            if (t.Kind == PhpTok.Name) return t.Word("or") ? 1 : t.Word("xor") ? 2 : t.Word("and") ? 3 : t.Word("instanceof") ? 20 : 0;
            if (t.Kind != PhpTok.Op) return 0;
            switch (t.Text)
            {
                case "=": return 4;
                case "?": case ":": return 5;
                case "??": return 6;
                case "||": return 7;
                case "&&": return 8;
                case "|": return 9;
                case "^": return 10;
                case "&": return 11;
                case "==": case "!=": case "===": case "!==": case "<>": case "<=>": return 12;
                case "<": case ">": case "<=": case ">=": return 13;
                case ".": return 14;
                case "<<": case ">>": return 15;
                case "+": case "-": return 16;
                case "*": case "/": case "%": return 17;
                case "**": return 21;
                case "->": case "?->": case "::": return 30;
                default: return Compound.Contains(t.Text) ? 4 : 0;
            }
        }

        /// <summary>"b + c" out of "a * b + c": the operators around hold stronger than the ones inside.</summary>
        static bool Loose(List<PhpToken> t, int i0, int i1)
        {
            int low = 99;
            for (int i = i0 + 1, d = 0; i < i1; i++) { if (Open(t[i])) d++; else if (Shut(t[i])) d--; else if (d == 0) { int l = Level(t[i]); if (l > 0) low = Math.Min(low, l); } }
            int left = i0 > 0 && !Open(t[i0 - 1]) ? Level(t[i0 - 1]) : 0, right = i1 + 1 < t.Count ? Op(t, i1 + 1, "[") ? 30 : Level(t[i1 + 1]) : 0;
            // a - [b - c]: the left one goes first
            return low < 99 && (left > 4 && left != 5 && low <= left || right > 4 && right != 5 && low < right) || low == 99 && right == 30 && t[i1].Kind != PhpTok.Var && !Shut(t[i1]);
        }

        // ------------------------------------------------------------------ the comment over a function

        /// <summary>The function whose head or body has this place gets a comment with its parameters, its result and its exceptions. One that is there gets the parameters it lacks.</summary>
        public static PhpExtract Doc(string s, int pos, string eol)
        {
            var c = new Code(s, (n, m, i) => false);
            var t = c.T;
            int line = s.LastIndexOf('\n', Math.Max(0, Math.Min(pos, s.Length) - 1)) + 1, lend = s.IndexOf('\n', line);
            if (lend < 0) lend = s.Length;
            // on the line of the head, on the next one (the cursor above it), or inside of the body
            int w = t.FindIndex(x => x.Word("function") && x.Start >= line && x.Start < lend);
            if (w < 0 && s.Substring(line, lend - line).Trim().Length == 0) { int k = t.FindIndex(x => x.Start >= lend && x.Length > 0); while (k >= 0 && k < t.Count && t[k].Kind == PhpTok.Name && !t[k].Word("function") && Regex.IsMatch(t[k].Text, "^(public|private|protected|static|final|abstract)$", RegexOptions.IgnoreCase)) k++; if (k >= 0 && k < t.Count && t[k].Word("function")) w = k; }
            if (w < 0) { int at = t.FindLastIndex(x => x.Start <= pos); int f = at < 0 ? -1 : c.Map.Around(at, true).from; for (w = f; w > 0 && !t[w].Word("function"); w--) { } }
            if (w < 0) throw new RefactorException("doc.noFunction");
            int n0 = w + 1;
            if (Op(t, n0, "&")) n0++;
            if (n0 >= t.Count || t[n0].Kind != PhpTok.Name || !Op(t, n0 + 1, "(")) throw new RefactorException("doc.noFunction");
            int open = n0 + 1, close = c.Map.Match(open), head = Head(t, w);
            var fn = c.Map.Around(Math.Min(t.Count - 1, Enumerable.Range(close, t.Count - close).FirstOrDefault(i => Op(t, i, "{") || Op(t, i, ";")) + 1), true);

            var ps = new List<(string type, string name)>();
            for (int i = open + 1, d = 0, from = open + 1; i <= close; i++)
            {
                if (Open(t[i])) d++;
                else if (Shut(t[i]) && i < close) d--;
                if (i < close && !(d == 0 && t[i].Is(","))) continue;
                int v = Enumerable.Range(from, Math.Max(0, i - from)).FirstOrDefault(k => t[k].Kind == PhpTok.Var);
                if (v > 0)
                {
                    var type = string.Concat(Enumerable.Range(from, v - from).Where(k => !Regex.IsMatch(t[k].Text, "^(public|private|protected|readonly|&|\\.\\.\\.)$", RegexOptions.IgnoreCase) && t[k].Kind != PhpTok.String).Select(k => t[k].Text));
                    var type0 = type;
                    if (type.StartsWith("?")) type = type.Substring(1) + "|null";
                    bool nul = Op(t, v + 1, "=") && t[v + 2].Word("null");
                    if (type.Length == 0) type = Op(t, v + 1, "=") && !nul ? Literal(s, t, c, v + 2, i) : "";
                    if (nul && type.Length > 0 && !type.Contains("null")) type += "|null";
                    ps.Add((type.Length == 0 ? "mixed" : type, (Op(t, v - 1, "...") ? "..." : "") + t[v].Text));
                }
                from = i + 1;
            }

            string ret = "";
            bool body = Op(t, fn.body, "{") && fn.from == open;
            if (Op(t, close + 1, ":"))
            {
                int k = close + 2;
                while (k < t.Count && !Op(t, k, "{") && !Op(t, k, ";")) ret += t[k++].Text;
                if (ret.StartsWith("?")) ret = ret.Substring(1) + "|null";
            }
            var thrown = new List<string>();
            if (body)
            {
                var kinds = new List<string>();
                bool yields = false;
                for (int i = fn.body; i < fn.to; i++)
                {
                    if (c.Map.Around(i).from != open) continue;
                    if (t[i].Word("yield")) yields = true;
                    if (t[i].Word("return")) kinds.Add(Op(t, i + 1, ";") ? "null" : Literal(s, t, c, i + 1, c.Statement(i)));
                    if (t[i].Word("throw") && i + 2 < t.Count && t[i + 1].Word("new") && t[i + 2].Kind == PhpTok.Name && !thrown.Contains(t[i + 2].Text)) thrown.Add(t[i + 2].Text);
                }
                if (ret.Length == 0) ret = yields ? "\\Generator" : kinds.Count == 0 || kinds.All(k => k == "null") && Enumerable.Range(fn.body, fn.to - fn.body).All(i => !t[i].Word("return") || Op(t, i + 1, ";")) ? "void" : kinds.Contains("") ? "mixed" : string.Join("|", kinds.Distinct().OrderBy(k => k == "null" || k == "false" ? 1 : 0));
                if (ret == "true|false" || ret == "false|true") ret = "bool";
            }
            var fname = t[n0].Text;
            if (Regex.IsMatch(fname, "^__(construct|destruct|clone)$", RegexOptions.IgnoreCase)) ret = "";

            int hs = t[head].Start, ls = s.LastIndexOf('\n', Math.Max(0, hs - 1)) + 1;
            var ind = Indent(s, hs);
            int lineNo = s.Take(ls).Count(ch => ch == '\n') + 1;
            var old = PhpDoc.Above(s, lineNo);
            int wide = ps.Count == 0 ? 0 : ps.Max(p => p.type.Length);
            string prm((string type, string name) p) => ind + " * @param " + p.type.PadRight(wide) + " " + p.name;
            var r = new PhpExtract();
            if (old.StartsWith("/**", StringComparison.Ordinal))
            {
                var have = PhpDoc.Parse(old).Params.Select(p => p.name).ToList();
                var add = ps.Where(p => !have.Contains(p.name.TrimStart('.'))).ToList();
                if (add.Count == 0) throw new RefactorException("doc.full");
                int end = s.LastIndexOf("*/", ls, StringComparison.Ordinal), start = s.LastIndexOf("/**", end, StringComparison.Ordinal);
                if (s.IndexOf('\n', start, end - start) < 0) throw new RefactorException("doc.oneLine");
                // behind the last @param, before @return, or at the end
                var doc = s.Substring(start, end - start);
                var last = Regex.Matches(doc, @"^[ \t]*\*[ \t]*@param\b.*$", RegexOptions.Multiline).Cast<Match>().LastOrDefault();
                int putAt = last != null ? s.IndexOf('\n', start + last.Index) + 1 : s.LastIndexOf('\n', end) + 1;
                if (last == null) { var other = Regex.Match(doc, @"^[ \t]*\*[ \t]*@", RegexOptions.Multiline); if (other.Success) putAt = start + other.Index; }
                var lines = string.Concat(add.Select(p => prm(p) + eol));
                r.Text = s.Substring(0, putAt) + lines + s.Substring(putAt);
                r.Start = putAt + lines.Length - eol.Length;
                return r;
            }
            // the comment goes over the attributes: #[Route] is a part of the declaration
            while (ls > 0) { int prev = s.LastIndexOf('\n', ls - 2 < 0 ? 0 : ls - 2) + 1; if (ls - 1 <= prev || !s.Substring(prev, ls - prev).TrimStart().StartsWith("#[", StringComparison.Ordinal)) break; ls = prev; }
            var b = new StringBuilder();
            b.Append(ind).Append("/**").Append(eol).Append(ind).Append(" * ").Append(eol);
            bool tags = ps.Count > 0 || ret.Length > 0 || thrown.Count > 0;
            if (tags) b.Append(ind).Append(" *").Append(eol);
            foreach (var p in ps) b.Append(prm(p)).Append(eol);
            if (ret.Length > 0) b.Append(ind).Append(" * @return ").Append(ret).Append(eol);
            foreach (var x in thrown) b.Append(ind).Append(" * @throws ").Append(x).Append(eol);
            b.Append(ind).Append(" */").Append(eol);
            if (s.Substring(ls, hs - ls).Trim().Length > 0 && !s.Substring(ls, hs - ls).TrimStart().StartsWith("#[")) throw new RefactorException("doc.noFunction");
            r.Text = s.Substring(0, ls) + b + s.Substring(ls);
            r.Start = ls + ind.Length + 3 + eol.Length + ind.Length + 3;
            return r;
        }

        /// <summary>The type of a value that can be seen at once; "" = not known.</summary>
        static string Literal(string s, List<PhpToken> t, Code c, int i, int end)
        {
            if (i >= t.Count) return "";
            bool alone(int k) => k + 1 >= end || Op(t, k + 1, ";") || Op(t, k + 1, ",") || Op(t, k + 1, ")");
            if (t[i].Is("(") && i + 2 < t.Count && Op(t, i + 2, ")") && t[i + 1].Kind == PhpTok.Name)
                switch (t[i + 1].Text.ToLowerInvariant()) { case "int": case "integer": return "int"; case "float": case "double": return "float"; case "string": return "string"; case "bool": case "boolean": return "bool"; case "array": return "array"; }
            int e = i;
            if (t[i].Is("[")) e = c.Map.Match(i);
            else if (t[i].Word("array") && Op(t, i + 1, "(")) e = c.Map.Match(i + 1);
            if (e > i) return alone(e) ? "array" : "";
            if (t[i].Kind == PhpTok.String && t[i].Length > 0)
            {
                // the variables of "a $b" are tokens behind it
                int k = i;
                while (k + 1 < t.Count && t[k + 1].Start < t[i].Start + t[i].Length) k++;
                return alone(k) || Op(t, k + 1, ".") ? "string" : "";
            }
            if (t[i].Is("-") && i + 1 < t.Count) i++;
            if (!alone(i)) return t[i].Word("new") && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Name && !t[i + 1].Word("class") && (Op(t, i + 2, "(") ? alone(c.Map.Match(i + 2)) : alone(i + 1)) ? t[i + 1].Text : t[i].Is("!") ? "bool" : "";
            if (t[i].Kind == PhpTok.Number) return Regex.IsMatch(t[i].Text, @"^(0x[\da-f_]+|0b[01_]+|[\d_]+)$", RegexOptions.IgnoreCase) ? "int" : "float";
            if (t[i].Word("true")) return "true";
            if (t[i].Word("false")) return "false";
            if (t[i].Word("null")) return "null";
            if (t[i].Kind == PhpTok.Var && t[i].Text == "$this") return "static";
            return "";
        }
    }
}
