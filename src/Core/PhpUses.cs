using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public sealed class PhpUse { public string Key = ""; public int Start, Length; }

    /// <summary>Where functions, methods and classes are used: real places in the code, no comments and no other words with the same letters.</summary>
    public static class PhpUses
    {
        static readonly HashSet<string> Plain = new HashSet<string>("if elseif while for foreach switch match return echo print and or xor declare exit die array list include require include_once require_once catch isset empty unset eval function fn new clone use static self parent global as instanceof insteadof extends implements namespace class interface trait enum const public private protected abstract final readonly var do else try finally throw break continue goto case default yield from true false null int float string bool mixed void never iterable callable object".Split(' '), StringComparer.OrdinalIgnoreCase);

        /// <summary>f:name a function, m:name a method (of any class), c:name a class; the letters are small.</summary>
        public static string KeyOf(Definition d) => (d.Kind == "function" ? d.Class.Length > 0 ? "m:" : "f:" : d.Kind == "const" ? "" : "c:") is var k && k.Length > 0 ? k + d.Name.ToLowerInvariant() : "";

        public static List<PhpUse> Scan(string text)
        {
            var r = new List<PhpUse>();
            var t = PhpLexer.Cut(text);
            void add(string kind, string name, int a, int n) => r.Add(new PhpUse { Key = kind + name.ToLowerInvariant(), Start = a, Length = n });
            for (int i = 0; i < t.Count; i++)
            {
                var k = t[i];
                PhpToken prev = i > 0 ? t[i - 1] : default, next = i + 1 < t.Count ? t[i + 1] : default;
                if (k.Kind == PhpTok.String && k.Length > 3 && k.Length < 80 && (next.Kind != PhpTok.Op || !next.Is("=>")))
                {
                    // a name in a string: call_user_func('name'), [$this, 'name'], 'Class::name'
                    var w = text.Substring(k.Start + 1, k.Length - 2);
                    if (!Regex.IsMatch(w, @"^\\?[A-Za-z_][\w\\]*(::\w+)?$")) continue;
                    int cc = w.IndexOf("::", StringComparison.Ordinal);
                    if (cc > 0) { add("m:", w.Substring(cc + 2), k.Start + 1 + cc + 2, w.Length - cc - 2); w = w.Substring(0, cc); add("c:", Last(w), k.Start + 1 + w.Length - Last(w).Length, Last(w).Length); }
                    else if (prev.Is(",") && (next.Is("]") || next.Is(")")) && i > 1 && (t[i - 2].Kind == PhpTok.Var || t[i - 2].Kind == PhpTok.String || t[i - 2].Word("class"))) add("m:", w, k.Start + 1, w.Length);
                    else if (prev.Is("(") || prev.Is(",") || prev.Is("=") || prev.Is("=>")) add("f:", Last(w), k.Start + 1 + w.Length - Last(w).Length, Last(w).Length);
                    continue;
                }
                if (k.Kind != PhpTok.Name || Plain.Contains(k.Text)) continue;
                var name = Last(k.Text);
                int at = k.Start + k.Length - name.Length;
                if (prev.Word("function") || prev.Is("&") && i > 1 && t[i - 2].Word("function") || prev.Word("const")) continue;                   // declared here
                if (prev.Word("class") && !(i > 1 && t[i - 2].Is("::")) || prev.Word("interface") || prev.Word("trait") || prev.Word("enum")) continue;
                if (prev.Is("->") || prev.Is("?->")) { if (next.Is("(")) add("m:", name, at, name.Length); continue; }
                if (prev.Is("::")) { if (next.Is("(")) add("m:", name, at, name.Length); continue; }
                if (prev.Word("new") || next.Is("::")) { add("c:", name, at, name.Length); continue; }
                if (next.Is("(")) { add(prev.Is("[") && i > 1 && t[i - 2].Is("#") ? "c:" : "f:", name, at, name.Length); continue; }
                // extends X, implements X, X $param, ): X, catch (X $e), instanceof X, use X
                if (next.Is(":") && !prev.Is(")") && !prev.Is(":")) continue;                                                                        // f(name: 1), a label
                if (next.Kind == PhpTok.Var || prev.Word("extends") || prev.Word("implements") || prev.Word("instanceof") || prev.Word("use") || prev.Is(":") || prev.Is("|") || next.Is("|") || prev.Is("?") || prev.Is(",") && Inherits(t, i)) add("c:", name, at, name.Length);
            }
            return r;
        }

        static bool Inherits(List<PhpToken> t, int i)
        {
            for (i--; i >= 0; i--)
            {
                if (t[i].Word("implements") || t[i].Word("extends") || t[i].Word("use")) return true;
                if (!t[i].Is(",") && t[i].Kind != PhpTok.Name) return false;
            }
            return false;
        }

        static string Last(string s) => s.Substring(s.LastIndexOf('\\') + 1);

        public static Dictionary<string, int> Count(string text) => Scan(text).GroupBy(u => u.Key).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    }

    /// <summary>What the values of a call mean: "category: 3 · page: 1". Only for values that say nothing themselves.</summary>
    public static class PhpHints
    {
        /// <summary>By lines (from 0).</summary>
        public static Dictionary<int, string> Find(string text, PhpFunctions php, Func<string, List<Definition>>? project)
        {
            var r = new Dictionary<int, string>();
            int line = 0, at = 0;
            var t = PhpLexer.Cut(text);
            foreach (var c in PhpCalls.Calls(text, t, php, project).OrderBy(c => c.At.Start))
            {
                var sigs = c.Definitions != null ? c.Definitions.Select(d => d.Signature).ToList() : c.Builtin.Length > 0 ? new List<string> { c.Builtin } : new List<string>();
                if (sigs.Count == 0 || sigs.Any(s => s.EndsWith("…"))) continue;
                var args = Args(t, c.Open);
                if (args == null) continue;
                var pars = sigs.Select(s => PhpFunctions.Params(s)).ToList();
                for (int i = 0; i < args.Count; i++)
                {
                    var (a, b) = args[i];
                    if (b < a || !Literal(t, a, b, c.Definitions == null)) continue;
                    // what a function of PHP itself does with its first value is known from its name
                    if (c.Definitions == null && i == 0 || pars.Any(p => i >= p.Count || p[i].Contains("..."))) continue;
                    if (c.Definitions != null && args.Count == 1 && pars.All(p => p.Count == 1)) continue;
                    var names = pars.Select(p => Regex.Match(p[i], @"\$(\w+)").Groups[1].Value).Distinct().ToList();
                    if (names.Count != 1 || names[0].Length == 0) continue;
                    var value = text.Substring(t[a].Start, t[b].Start + t[b].Length - t[a].Start);
                    if (string.Equals(value.Trim('"', '\''), names[0], StringComparison.OrdinalIgnoreCase)) continue;
                    for (; at < t[a].Start; at++) if (text[at] == '\n') line++;
                    if (value.Length > 18) value = value.Substring(0, 17) + "…";
                    r[line] = (r.TryGetValue(line, out var was) ? was + "  ·  " : "") + names[0] + ": " + value.Replace('\n', ' ').Replace("\r", "");
                }
            }
            return r;
        }

        static bool Literal(List<PhpToken> t, int a, int b, bool strict)
        {
            if (a == b) return t[a].Kind == PhpTok.Number || !strict && t[a].Kind == PhpTok.String && t[a].Length > 0 || t[a].Word("true") || t[a].Word("false") || t[a].Word("null");
            if (b != a + 1) return false;
            return t[a].Is("-") && t[b].Kind == PhpTok.Number || !strict && t[a].Is("[") && t[b].Is("]");
        }

        /// <summary>First and last token of every argument; null = something that cannot be counted.</summary>
        static List<(int a, int b)>? Args(List<PhpToken> t, int open)
        {
            var r = new List<(int, int)>();
            int d = 0, from = open + 1;
            for (int k = open + 1; k < t.Count; k++)
            {
                var x = t[k];
                if (x.Kind == PhpTok.Html) return null;
                if (d == 0 && x.Kind == PhpTok.Name && k + 1 < t.Count && t[k + 1].Is(":") && (t[k - 1].Is("(") || t[k - 1].Is(","))) return null;
                if (x.Kind != PhpTok.Op) continue;
                if (x.Text == "(" || x.Text == "[" || x.Text == "{") d++;
                else if (x.Text == ")" || x.Text == "]" || x.Text == "}") { if (d-- == 0) { if (k > from) r.Add((from, k - 1)); return r; } }
                else if (d == 0 && (x.Text == "..." || x.Text == ";")) return null;
                else if (d == 0 && x.Text == ",") { r.Add((from, k - 1)); from = k + 1; }
            }
            return null;
        }
    }
}
