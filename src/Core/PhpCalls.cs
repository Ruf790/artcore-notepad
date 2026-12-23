using System;
using System.Collections.Generic;
using System.Linq;

namespace ArtCore.Notepad.Core
{
    /// <summary>Calls of functions with too few or too many arguments.</summary>
    public static class PhpCalls
    {
        static readonly HashSet<string> NotCalls = new HashSet<string>("if elseif while for foreach switch match return echo print and or xor declare exit die array list include require include_once require_once catch isset empty unset eval function fn new clone use static self parent global".Split(' '), StringComparer.OrdinalIgnoreCase);

        /// <summary>How many a signature takes: (fewest, most; -1 = any number).</summary>
        public static (int min, int max)? Takes(string sig)
        {
            if (sig.Length == 0 || sig.EndsWith("…")) return null;
            sig = System.Text.RegularExpressions.Regex.Replace(sig, @"/\*.*?\*/|(//|#(?!\[))[^\n]*", " ");
            int min = 0, n = 0;
            foreach (var p in PhpFunctions.Params(sig))
            {
                if (p.Length == 0) continue;
                if (p.Contains("...")) return (min, -1);
                n++;
                if (!p.Contains("=")) min = n;
            }
            return (min, n);
        }

        static string Expected((int min, int max) w) =>
            w.max < 0 ? Loc.T("check.argsAtLeast", w.min) : w.min == w.max ? w.min.ToString() : Loc.T("check.argsRange", w.min, w.max);

        public sealed class Call
        {
            public PhpToken At;
            /// <summary>The number of the token "(".</summary>
            public int Open;
            public string Show = "";
            /// <summary>All the places where it is declared in the project; null = a function of PHP itself.</summary>
            public List<Definition>? Definitions;
            public string Builtin = "";
        }

        /// <summary>project(name) = the functions of the project with this name, null = no project.</summary>
        public static List<Problem> Check(string text, PhpFunctions php, Func<string, List<Definition>>? project)
        {
            var t = PhpLexer.Cut(text);
            // one answer from all the places the name is declared, or none
            (int min, int max)? agree(List<Definition> all)
            {
                if (all.Count == 0 || all.Any(d => d.AnyArgs)) return null;
                var w = all.Select(d => Takes(d.Signature)).Distinct().ToList();
                return w.Count == 1 ? w[0] : null;
            }
            var r = new List<Problem>();
            foreach (var c in Calls(text, t, php, project))
            {
                var want = c.Definitions != null ? agree(c.Definitions) : Takes(c.Builtin);
                if (want == null) continue;
                var got = Count(t, c.Open);
                if (got == null) continue;
                if (got < want.Value.min || want.Value.max >= 0 && got > want.Value.max)
                    r.Add(Checks.At(text, c.At.Start, c.At.Length, Loc.T("check.args", c.Show, got.Value, Expected(want.Value)), true));
            }
            return r.Take(200).ToList();
        }

        /// <summary>The calls whose function is known for certain.</summary>
        public static List<Call> Calls(string text, List<PhpToken> t, PhpFunctions php, Func<string, List<Definition>>? project)
        {
            var own = ProjectIndex.Scan(text, "x.php");
            List<Definition> defs(string name)
            {
                var l = own.Where(d => d.Kind == "function" && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (project != null) l.AddRange(project(name).Where(d => d.Kind == "function" && !own.Any(o => o.Line == d.Line && o.Class == d.Class && string.Equals(o.Name, d.Name, StringComparison.OrdinalIgnoreCase))));
                return l;
            }
            // a class name that means exactly one class of the project, not of PHP itself
            bool single(string c)
            {
                if (php.Class(c).Count > 0) return false;
                var l = own.Where(d => d.Kind != "function" && d.Kind != "const" && string.Equals(d.Name, c, StringComparison.OrdinalIgnoreCase)).ToList();
                if (project != null) l.AddRange(project(c).Where(d => d.Kind != "function" && d.Kind != "const" && !own.Any(o => o.Line == d.Line && string.Equals(o.Name, d.Name, StringComparison.OrdinalIgnoreCase))));
                return l.Count == 1;
            }
            var r = new List<Call>();
            var classes = new Stack<(string name, int depth)>();
            string cls = "";
            int depth = 0;
            for (int i = 0; i < t.Count; i++)
            {
                var k = t[i];
                if (k.Kind == PhpTok.Op)
                {
                    if (k.Text == "{") depth++;
                    else if (k.Text == "}") { depth--; if (classes.Count > 0 && classes.Peek().depth == depth) { classes.Pop(); cls = classes.Count > 0 ? classes.Peek().name : ""; } }
                    continue;
                }
                if (k.Kind != PhpTok.Name || i + 1 >= t.Count) continue;
                if ((k.Word("class") || k.Word("trait") || k.Word("interface") || k.Word("enum")) && !(i > 0 && t[i - 1].Is("::")) && t[i + 1].Kind == PhpTok.Name)
                {
                    int b = i + 1;
                    while (b < t.Count && !t[b].Is("{") && !t[b].Is(";")) b++;
                    if (b < t.Count && t[b].Is("{")) { classes.Push((t[i + 1].Text, depth)); cls = t[i + 1].Text; }
                    continue;
                }
                if (!t[i + 1].Is("(")) continue;
                var prev = i > 0 ? t[i - 1] : default;
                string name = k.Text.TrimStart('\\');
                List<Definition>? want = null;
                var builtin = "";
                if (prev.Kind == PhpTok.Name && (prev.Word("function") || prev.Word("fn") || prev.Word("use") || prev.Word("const"))) continue;
                if (prev.Is("&") && i > 1 && t[i - 2].Word("function")) continue;
                if (prev.Is("->") || prev.Is("?->"))
                {
                    // $this->name(): a method of this class
                    if (i < 2 || t[i - 2].Kind != PhpTok.Var || t[i - 2].Text != "$this" || cls.Length == 0) continue;
                    want = defs(name).Where(d => string.Equals(d.Class, cls, StringComparison.OrdinalIgnoreCase)).ToList();
                    name = "$this->" + name;
                }
                else if (prev.Is("::"))
                {
                    if (i < 2 || t[i - 2].Kind != PhpTok.Name || t[i - 2].Word("parent")) continue;
                    var c = t[i - 2].Word("self") || t[i - 2].Word("static") ? cls : t[i - 2].Text.TrimStart('\\').Split('\\').Last();
                    if (c.Length == 0 || !single(c)) continue;
                    want = defs(name).Where(d => string.Equals(d.Class, c, StringComparison.OrdinalIgnoreCase)).ToList();
                    name = t[i - 2].Text + "::" + name;
                }
                else if (prev.Word("new"))
                {
                    var c = name.Split('\\').Last();
                    if (!single(c)) continue;
                    want = defs("__construct").Where(d => string.Equals(d.Class, c, StringComparison.OrdinalIgnoreCase)).ToList();
                    name = "new " + name;
                }
                else
                {
                    if (NotCalls.Contains(name) || prev.Is("$")) continue;
                    var p = defs(name.Split('\\').Last()).Where(d => d.Class.Length == 0).ToList();
                    if (p.Count > 0) want = p;
                    else builtin = php.Get(name) ?? "";
                }
                if (want == null ? builtin.Length == 0 : want.Count == 0) continue;
                r.Add(new Call { At = k, Open = i + 1, Show = name, Definitions = want, Builtin = builtin });
            }
            return r;
        }

        /// <summary>The arguments between the "(" at open and its ")"; null = cannot tell (…$spread, name: value, no end).</summary>
        static int? Count(List<PhpToken> t, int open)
        {
            int d = 0, n = 0;
            bool any = false, lastComma = false;
            for (int k = open + 1; k < t.Count; k++)
            {
                var x = t[k];
                if (x.Kind == PhpTok.Op)
                {
                    if (x.Text == "(" || x.Text == "[" || x.Text == "{") d++;
                    else if (x.Text == ")" || x.Text == "]" || x.Text == "}")
                    {
                        if (d-- == 0) return !any ? 0 : n + (lastComma ? 0 : 1);
                    }
                    else if (d == 0 && x.Text == ",") { n++; lastComma = true; continue; }
                    else if (d == 0 && x.Text == "...") return null;
                    else if (d == 0 && x.Text == ";") return null;
                }
                // f(name: 1)
                if (d == 0 && x.Kind == PhpTok.Name && k + 1 < t.Count && t[k + 1].Is(":") && (t[k - 1].Is("(") || t[k - 1].Is(","))) return null;
                if (x.Kind == PhpTok.Html) return null;
                any = true;
                lastComma = false;
            }
            return null;
        }
    }
}
