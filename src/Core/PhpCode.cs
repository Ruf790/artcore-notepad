using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    public enum PhpTok { Var, Name, Op, String, Number, Html }

    public struct PhpToken
    {
        public PhpTok Kind;
        public int Start, Length;
        public string Text;
        public bool Is(string s) => Text == s && (Kind == PhpTok.Op || Kind == PhpTok.Name);
        public bool Word(string s) => Kind == PhpTok.Name && string.Equals(Text, s, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Cuts a PHP text into tokens; comments are left out, variables inside "strings" are there.</summary>
    public static class PhpLexer
    {
        static readonly string[] Ops = { "<<<", "===", "!==", "<=>", "**=", "...", "<<=", ">>=", "??=", "?->", "->", "=>", "::", "++", "--", "==", "!=", "<>", "<=", ">=", "&&", "||", "??", "+=", "-=", "*=", "/=", ".=", "%=", "&=", "|=", "^=", "<<", ">>", "**" };

        static bool Start(char c) => c == '_' || c >= 0x80 || char.IsLetter(c);
        static bool Part(char c) => Start(c) || char.IsDigit(c);

        public static List<PhpToken> Cut(string s)
        {
            var r = new List<PhpToken>();
            void add(PhpTok k, int a, int b) => r.Add(new PhpToken { Kind = k, Start = a, Length = b - a, Text = k == PhpTok.String || k == PhpTok.Html ? "" : s.Substring(a, b - a) });
            int i = 0;
            void html()
            {
                int e = i;
                while (true)
                {
                    e = s.IndexOf("<?", e, StringComparison.Ordinal);
                    if (e < 0) { e = s.Length; break; }
                    if (string.Compare(s, e, "<?xml", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { e += 5; continue; }
                    break;
                }
                add(PhpTok.Html, i, e);
                i = e;
                if (i >= s.Length) return;
                bool echo = string.CompareOrdinal(s, i, "<?=", 0, 3) == 0;
                i += echo ? 3 : string.Compare(s, i, "<?php", 0, 5, StringComparison.OrdinalIgnoreCase) == 0 ? 5 : 2;
            }
            html();
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                char n = i + 1 < s.Length ? s[i + 1] : '\0';
                if (c == '?' && n == '>') { add(PhpTok.Op, i, i); r[r.Count - 1] = new PhpToken { Kind = PhpTok.Op, Start = i, Length = 2, Text = ";" }; i += 2; html(); continue; }
                if (c == '#' && n != '[' || c == '/' && n == '/')
                {
                    while (i < s.Length && s[i] != '\n' && s[i] != '\r' && !(s[i] == '?' && i + 1 < s.Length && s[i + 1] == '>')) i++;
                    continue;
                }
                if (c == '/' && n == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; continue; }
                if (c == '$' && Start(n)) { int e = i + 2; while (e < s.Length && Part(s[e])) e++; add(PhpTok.Var, i, e); i = e; continue; }
                if (Start(c) || c == '\\' && Start(n)) { int e = i + 1; while (e < s.Length && (Part(s[e]) || s[e] == '\\' && e + 1 < s.Length && Start(s[e + 1]))) e++; add(PhpTok.Name, i, e); i = e; continue; }
                if (char.IsDigit(c) || c == '.' && char.IsDigit(n))
                {
                    int e = i + 1;
                    while (e < s.Length && (char.IsLetterOrDigit(s[e]) || s[e] == '_' || s[e] == '.' && e + 1 < s.Length && char.IsDigit(s[e + 1]) || (s[e] == '+' || s[e] == '-') && (s[e - 1] == 'e' || s[e - 1] == 'E') && !s.Substring(i, e - i).StartsWith("0x"))) e++;
                    add(PhpTok.Number, i, e); i = e; continue;
                }
                if (c == '\'') { int e = i + 1; while (e < s.Length && s[e] != '\'') e += s[e] == '\\' ? 2 : 1; e = Math.Min(s.Length, e + 1); add(PhpTok.String, i, e); i = e; continue; }
                if (c == '"' || c == '`')
                {
                    int e = i + 1;
                    while (e < s.Length && s[e] != c) e += s[e] == '\\' ? 2 : 1;
                    e = Math.Min(s.Length, e + 1);
                    add(PhpTok.String, i, e);
                    Inside(s, i + 1, e - 1, r);
                    i = e; continue;
                }
                if (c == '<' && string.CompareOrdinal(s, i, "<<<", 0, 3) == 0)
                {
                    var m = Here.Match(s, i);
                    if (m.Success && m.Index == i)
                    {
                        var end = new Regex(@"^[ \t]*" + Regex.Escape(m.Groups[2].Value) + @"(?![\p{L}\p{N}_])", RegexOptions.Multiline).Match(s, m.Index + m.Length);
                        int e = end.Success ? end.Index : s.Length;
                        add(PhpTok.String, i, end.Success ? end.Index + end.Length : s.Length);
                        if (m.Groups[1].Value != "'") Inside(s, m.Index + m.Length, e, r);
                        i = end.Success ? end.Index + end.Length : s.Length;
                        continue;
                    }
                }
                var op = Ops.FirstOrDefault(o => string.CompareOrdinal(s, i, o, 0, o.Length) == 0);
                int l = op?.Length ?? 1;
                add(PhpTok.Op, i, i + l);
                i += l;
            }
            return r;
        }

        static readonly Regex Here = new Regex(@"<<<[ \t]*(['""]?)([\p{L}_][\p{L}\p{N}_]*)\1[ \t]*\r?\n", RegexOptions.CultureInvariant);

        /// <summary>The variables of "a $b {$c['d']} ${e}".</summary>
        static void Inside(string s, int a, int b, List<PhpToken> r)
        {
            for (int i = a; i < b; i++)
            {
                if (s[i] == '\\') { i++; continue; }
                if (s[i] != '$' || i + 1 >= b) continue;
                int st = Start(s[i + 1]) ? i + 1 : s[i + 1] == '{' && i + 2 < b && Start(s[i + 2]) ? i + 2 : -1;
                if (st < 0) continue;
                int e = st + 1;
                while (e < b && Part(s[e])) e++;
                r.Add(new PhpToken { Kind = PhpTok.Var, Start = i, Length = e - i, Text = "$" + s.Substring(st, e - st) });
                r.Add(new PhpToken { Kind = PhpTok.String, Start = e, Length = 0, Text = "" });
                i = e - 1;
            }
        }
    }

    /// <summary>The functions that come with PHP: "strlen(string $string): int", one per line.</summary>
    public sealed class PhpFunctions
    {
        readonly Dictionary<string, string> _sig = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Method name → signatures of all the classes that have it.</summary>
        readonly Dictionary<string, List<string>> _methods = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, List<string>> _classes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The methods of one class of PHP.</summary>
        public List<string> Class(string name) => _classes.TryGetValue(name, out var l) ? l : new List<string>();
        public int Count => _sig.Count;
        public IEnumerable<string> Names => _sig.Keys;

        public void Load(string text)
        {
            foreach (var line in text.Split('\n'))
            {
                var l = line.Trim();
                int p = l.IndexOf('(');
                if (p <= 0) continue;
                var name = l.Substring(0, p);
                int c = name.IndexOf("::", StringComparison.Ordinal);
                if (c < 0) { _sig[name] = l; continue; }
                var m = name.Substring(c + 2);
                var cn = name.Substring(0, c);
                if (!_classes.TryGetValue(cn, out var own)) _classes[cn] = own = new List<string>();
                own.RemoveAll(x => x.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase));
                own.Add(l);
                if (!_methods.TryGetValue(m, out var list)) _methods[m] = list = new List<string>();
                if (!list.Contains(l)) { list.RemoveAll(x => x.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase)); list.Add(l); }
            }
        }

        public string? Get(string name) => _sig.TryGetValue(name.TrimStart('\\'), out var s) ? s : null;
        public List<string> Methods(string name) => _methods.TryGetValue(name, out var l) ? l : new List<string>();

        /// <summary>Null = not a function of PHP; otherwise whether this argument (from 0) is taken by reference.</summary>
        public bool? ByRef(string name, int arg)
        {
            var s = Get(name);
            if (s == null) return null;
            var p = Params(s);
            if (p.Count == 0) return false;
            var x = arg < p.Count ? p[arg] : p[p.Count - 1].Contains("...") ? p[p.Count - 1] : "";
            return x.Contains("&");
        }

        /// <summary>The parameters of a signature as they are written; brackets and quotes inside do not divide.</summary>
        public static List<string> Params(string sig) => ParamRanges(sig).Select(r => sig.Substring(r.start, r.len).Trim()).ToList();

        public static List<(int start, int len)> ParamRanges(string sig)
        {
            var r = new List<(int, int)>();
            int i = sig.IndexOf('(') + 1, from = i, depth = 0;
            char q = '\0';
            for (; i < sig.Length; i++)
            {
                char c = sig[i];
                if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                if (c == '\'' || c == '"') q = c;
                else if (c == '(' || c == '[' || c == '{') depth++;
                else if (depth > 0 && (c == ')' || c == ']' || c == '}')) depth--;
                else if (c == ',' && depth == 0) { r.Add((from, i - from)); from = i + 1; }
                else if (c == ')' && depth == 0) break;
            }
            if (sig.Substring(from, Math.Max(0, Math.Min(i, sig.Length) - from)).Trim().Length > 0) r.Add((from, i - from));
            return r;
        }

        /// <summary>Asked from php.exe itself: exactly the functions of the version and the extensions that are installed.</summary>
        public const string DumpScript = @"<?php
error_reporting(0);
function acn_sig($f, $name) {
  $p = [];
  foreach ($f->getParameters() as $a) {
    $t = $a->getType();
    $s = ($t ? $t . ' ' : '') . ($a->isPassedByReference() ? '&' : '') . ($a->isVariadic() ? '...' : '') . '$' . $a->getName();
    if ($a->isOptional() && !$a->isVariadic()) {
      $d = '';
      try { if ($a->isDefaultValueAvailable()) $d = $a->isDefaultValueConstant() ? $a->getDefaultValueConstantName() : json_encode($a->getDefaultValue(), JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE); } catch (Throwable $e) {}
      $s .= ' = ' . ($d === '' || $d === false ? '?' : $d);
    }
    $p[] = $s;
  }
  $r = $f->getReturnType() ?: (method_exists($f, 'getTentativeReturnType') ? $f->getTentativeReturnType() : null);
  return $name . '(' . implode(', ', $p) . ')' . ($r ? ': ' . $r : '');
}
$all = get_defined_functions();
sort($all['internal']);
foreach ($all['internal'] as $n) echo acn_sig(new ReflectionFunction($n), $n), ""\n"";
foreach (['mysqli','mysqli_stmt','mysqli_result','PDO','PDOStatement','DateTime','DateTimeImmutable','DateInterval','DateTimeZone','Exception','DOMDocument','DOMElement','DOMNode','DOMXPath','SimpleXMLElement','XMLReader','XMLWriter','ZipArchive','ArrayObject','ArrayIterator','SplFileObject','SplFileInfo','DirectoryIterator','SQLite3','SQLite3Stmt','SQLite3Result','Memcached','Redis','Closure','Generator','IntlDateFormatter','NumberFormatter','finfo','Phar','ReflectionClass','ReflectionMethod','SessionHandler','SoapClient'] as $c) {
  if (!class_exists($c, false)) continue;
  $rc = new ReflectionClass($c);
  foreach ($rc->getMethods(ReflectionMethod::IS_PUBLIC) as $m) if ($m->isInternal()) echo acn_sig($m, $rc->getName() . '::' . $m->getName()), ""\n"";
}
";
    }

    /// <summary>Variables that are used in a function but never get a value there: most often a misprint.</summary>
    public static class PhpVars
    {
        static readonly HashSet<string> Known = new HashSet<string> { "$this", "$GLOBALS", "$_SERVER", "$_GET", "$_POST", "$_FILES", "$_COOKIE", "$_SESSION", "$_REQUEST", "$_ENV", "$php_errormsg", "$http_response_header", "$argc", "$argv" };

        sealed class Scope
        {
            public bool Function, Dynamic;
            public int Depth;
            public readonly HashSet<string> Set = new HashSet<string>();
            public readonly Dictionary<string, PhpToken> Used = new Dictionary<string, PhpToken>();
            /// <summary>For the unused ones: the first "$x =", what was read, and what is never reported (parameters, global, foreach…).</summary>
            public readonly Dictionary<string, PhpToken> Assigned = new Dictionary<string, PhpToken>();
            public readonly HashSet<string> Read = new HashSet<string>(), Skip = new HashSet<string>();
            public Scope? Parent;
        }

        sealed class Paren
        {
            public string? Call;
            public bool Method, Isset;
            public int Arg;
            public char Open;
        }

        public static List<Problem> Check(string text, PhpFunctions php, bool undefined = true, bool unused = true)
        {
            var t = PhpLexer.Cut(text);
            var found = new List<PhpToken>();
            var idle = new List<PhpToken>();
            var scope = new Scope();
            var parens = new Stack<Paren>();
            int depth = 0;
            var define = new HashSet<int>();       // tokens that were recognised ahead as places that give a value
            var neutral = new HashSet<int>();
            // bodies of functions that begin at the "{" with this index
            var bodies = new Dictionary<int, Scope>();

            int match(int i)
            {
                int d = 0;
                for (int k = i; k < t.Count; k++)
                {
                    if (t[k].Kind != PhpTok.Op) continue;
                    var x = t[k].Text;
                    if (x == "(" || x == "[" || x == "{") d++;
                    else if (x == ")" || x == "]" || x == "}") { if (--d == 0) return k; }
                }
                return t.Count;
            }
            string op(int i) => i >= 0 && i < t.Count && t[i].Kind == PhpTok.Op ? t[i].Text : "";
            void close(Scope s)
            {
                if (!s.Function || s.Dynamic) return;
                foreach (var u in s.Used) if (!s.Set.Contains(u.Key)) found.Add(u.Value);
                foreach (var a in s.Assigned) if (!s.Read.Contains(a.Key) && !s.Skip.Contains(a.Key) && a.Key != "$_") idle.Add(a.Value);
            }

            for (int i = 0; i < t.Count; i++)
            {
                var k = t[i];
                if (k.Kind == PhpTok.Name)
                {
                    var w = k.Text.ToLowerInvariant();
                    bool member = op(i - 1) == "->" || op(i - 1) == "?->" || op(i - 1) == "::";
                    if (member) continue;
                    if (w == "function" || w == "fn")
                    {
                        int p = i + 1;
                        if (op(p) == "&") p++;
                        if (p < t.Count && t[p].Kind == PhpTok.Name) p++;
                        if (op(p) != "(") continue;
                        int e = match(p);
                        var s = new Scope { Function = true, Parent = scope };
                        for (int q = p; q < e; q++) if (t[q].Kind == PhpTok.Var) s.Set.Add(t[q].Text);
                        s.Skip.UnionWith(s.Set);
                        if (w == "fn") { scope.Set.UnionWith(s.Set); i = e; continue; }      // sees the variables around: their names simply join
                        i = e;
                        int b = e + 1;
                        if (b < t.Count && t[b].Word("use") && op(b + 1) == "(")
                        {
                            int ue = match(b + 1);
                            for (int q = b + 2; q < ue; q++)
                            {
                                if (t[q].Kind != PhpTok.Var) continue;
                                s.Set.Add(t[q].Text);
                                s.Skip.Add(t[q].Text);
                                scope.Read.Add(t[q].Text);
                                if (op(q - 1) == "&") scope.Set.Add(t[q].Text);
                                else if (!scope.Used.ContainsKey(t[q].Text) && !Known.Contains(t[q].Text)) scope.Used[t[q].Text] = t[q];
                            }
                            i = ue;
                            b = ue + 1;
                        }
                        while (b < t.Count && op(b) != "{" && op(b) != ";") b++;
                        if (op(b) == "{") { bodies[b] = s; i = b - 1; }
                        continue;
                    }
                    if ((w == "class" || w == "interface" || w == "trait" || w == "enum") && op(i - 1) != "::" && i + 1 < t.Count)
                    {
                        int b = i + 1;
                        if (op(b) == "(")                   // new class(…) {: its arguments are ordinary code
                        {
                            int o = match(b) + 1;
                            while (o < t.Count && t[o].Kind == PhpTok.Name || op(o) == ",") o++;
                            if (op(o) == "{") bodies[o] = new Scope { Parent = scope };
                            continue;
                        }
                        while (b < t.Count && t[b].Kind != PhpTok.Html && op(b) != "{" && op(b) != ";" && op(b) != "(") b++;
                        if (op(b) == "{") { bodies[b] = new Scope { Parent = scope }; i = b - 1; }
                        continue;
                    }
                    if (w == "include" || w == "include_once" || w == "require" || w == "require_once" || w == "eval" || (w == "extract" || w == "parse_str" || w == "get_defined_vars") && op(i + 1) == "(") scope.Dynamic = true;
                    else if (w == "compact" && op(i + 1) == "(")
                    {
                        // compact('a', 'b') reads $a and $b
                        int e = match(i + 1);
                        for (int q = i + 2; q < e; q++) if (t[q].Kind == PhpTok.String && t[q].Length > 2) scope.Read.Add("$" + text.Substring(t[q].Start + 1, t[q].Length - 2));
                    }
                    else if (w == "global" || w == "static" && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Var)
                    {
                        for (int q = i + 1; q < t.Count && op(q) != ";"; q++) if (t[q].Kind == PhpTok.Var && (op(q - 1) == "," || q == i + 1)) define.Add(q);
                    }
                    else if (w == "as") { int d = 0; for (int q = i + 1; q < t.Count; q++) { var x = op(q); if (x == "(" || x == "[") d++; else if (x == ")" || x == "]") { if (--d < 0) break; } else if (x == ";") break; if (t[q].Kind == PhpTok.Var) define.Add(q); } }
                    else if (w == "catch" && op(i + 1) == "(") { int e = match(i + 1); for (int q = i + 2; q < e; q++) if (t[q].Kind == PhpTok.Var) define.Add(q); }
                    else if (w == "list" && op(i + 1) == "(") { int e = match(i + 1); if (op(e + 1) == "=") for (int q = i + 2; q < e; q++) if (t[q].Kind == PhpTok.Var) define.Add(q); }
                    continue;
                }
                if (k.Kind == PhpTok.Op)
                {
                    switch (k.Text)
                    {
                        case "{":
                            depth++;
                            parens.Push(new Paren { Open = '{' });
                            if (bodies.TryGetValue(i, out var body)) { body.Depth = depth; scope = body; }
                            break;
                        case "}":
                            if (scope.Parent != null && scope.Depth == depth) { close(scope); scope = scope.Parent; }
                            depth--;
                            while (parens.Count > 0 && parens.Pop().Open != '{') { }
                            break;
                        case "(":
                        {
                            var p = new Paren { Open = '(' };
                            if (i > 0 && t[i - 1].Kind == PhpTok.Name)
                            {
                                var w = t[i - 1].Text.ToLowerInvariant();
                                var before = op(i - 2);
                                if (before == "->" || before == "?->" || before == "::" || i > 1 && t[i - 2].Word("new")) { p.Method = true; p.Call = w; }
                                else if (w == "isset" || w == "empty" || w == "unset") p.Isset = true;
                                else if (!"if while for foreach switch match return echo print and or xor declare exit die array list elseif include require include_once require_once catch".Split(' ').Contains(w)) p.Call = w;
                            }
                            else if (i > 0 && (t[i - 1].Kind == PhpTok.Var || op(i - 1) == ")" || op(i - 1) == "]" || op(i - 1) == "}")) { p.Method = true; p.Call = "?"; }
                            parens.Push(p);
                            break;
                        }
                        case "[":
                        {
                            // [$a, $b] = …
                            bool value = i > 0 && (t[i - 1].Kind == PhpTok.Var || t[i - 1].Kind == PhpTok.String && t[i - 1].Length > 0 || op(i - 1) == "]" || op(i - 1) == ")" || t[i - 1].Kind == PhpTok.Name && !t[i - 1].Word("return"));
                            if (!value) { int e = match(i); if (op(e + 1) == "=") for (int q = i + 1; q < e; q++) if (t[q].Kind == PhpTok.Var) define.Add(q); }
                            parens.Push(new Paren { Open = '[' });
                            break;
                        }
                        case ")": case "]": if (parens.Count > 0 && parens.Peek().Open != '{') parens.Pop(); break;
                        case ",": if (parens.Count > 0) parens.Peek().Arg++; break;
                        case "$": scope.Dynamic = true; break;             // $$name, ${expression}
                                            }
                    continue;
                }
                if (k.Kind != PhpTok.Var || Known.Contains(k.Text)) continue;
                if (op(i - 1) == "::" ) continue;                          // Class::$property
                if (define.Contains(i)) { scope.Set.Add(k.Text); scope.Skip.Add(k.Text); continue; }
                var prev = op(i - 1);
                // past the [index] and ->property that follow
                int n = i + 1;
                bool prop = false;
                while (op(n) == "[" || op(n) == "->" || op(n) == "?->")
                {
                    if (op(n) == "[") n = match(n) + 1;
                    else { prop = true; n += op(n + 1) == "{" ? match(n + 1) - n + 1 : 2; }
                }
                var next = op(n);
                if ((next == "=" || next == "??=") && !prop)
                {
                    scope.Set.Add(k.Text);
                    if (next == "??=") scope.Read.Add(k.Text);
                    else if (op(n + 1) == "&") scope.Skip.Add(k.Text);       // $a = &$b: a name for another variable
                    else if (!scope.Assigned.ContainsKey(k.Text)) scope.Assigned[k.Text] = k;
                    continue;
                }
                scope.Read.Add(k.Text);
                if (prev == "&" && (i < 2 || t[i - 2].Kind == PhpTok.Op && t[i - 2].Text != ")" && t[i - 2].Text != "]")) { scope.Set.Add(k.Text); continue; }
                var pr = parens.Count > 0 ? parens.Peek() : null;
                if (parens.Any(x => x.Isset) && parens.TakeWhile(x => x.Open != '{').Any(x => x.Isset) || next == "??") continue;
                if (pr != null && pr.Open == '(' && pr.Call != null && !prop && (prev == "(" || prev == "," || prev == ":" ) && (next == "," || next == ")"))
                {
                    // a whole argument: the function may fill the variable
                    bool? r = pr.Method ? null : php.ByRef(pr.Call, pr.Arg);
                    if (r != false) { scope.Set.Add(k.Text); continue; }
                }
                if (!scope.Used.ContainsKey(k.Text)) scope.Used[k.Text] = k;
            }
            for (var s = scope; s != null; s = s.Parent) close(s);
            return (undefined ? found.Select(x => (x, "check.undefined")) : Enumerable.Empty<(PhpToken, string)>())
                .Concat(unused ? idle.Select(x => (x, "check.unused")) : Enumerable.Empty<(PhpToken, string)>())
                .OrderBy(x => x.Item1.Start).Take(200).Select(x => Checks.At(text, x.Item1.Start, x.Item1.Length, Loc.T(x.Item2, x.Item1.Text), true)).ToList();
        }
    }

    // ------------------------------------------------------------------ the functions of a project

    public sealed class Definition
    {
        public string Name = "", Kind = "", Signature = "", Class = "", Path = "";
        /// <summary>A function that takes what it is given itself: func_get_args().</summary>
        public bool AnyArgs;
        /// <summary>Of JavaScript: a function of PHP with the same name is something else.</summary>
        public bool Js;
        /// <summary>From 1.</summary>
        public int Line;
        public string Title => (Class.Length > 0 && Kind == "function" ? Class + "::" : "") + (Signature.Length > 0 ? Signature : Name);
    }

    /// <summary>Where the functions, classes and constants of the folder are declared. Only changed files are read again.</summary>
    public sealed class ProjectIndex
    {
        readonly Dictionary<string, (long stamp, List<Definition> defs, PhpFileTypes types, List<CssName> css, Dictionary<string, int> uses)> _files = new Dictionary<string, (long, List<Definition>, PhpFileTypes, List<CssName>, Dictionary<string, int>)>(StringComparer.OrdinalIgnoreCase);
        public string Root = "";
        Dictionary<string, List<Definition>> _byName = new Dictionary<string, List<Definition>>(StringComparer.OrdinalIgnoreCase);
        public int Files => _files.Count;

        public void Update(string root, CancellationToken ct)
        {
            lock (_files)
            {
                if (!string.Equals(root, Root, StringComparison.OrdinalIgnoreCase)) { _files.Clear(); Root = root; }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in new FolderSearch { Root = root, Masks = "*.php;*.inc;*.phtml;*.js;*.mjs;*.jsx;*.ts;*.tsx;*.vue;*.html;*.htm;*.tpl;*.css;*.scss;*.less" }.EnumerateFiles(ct))
                {
                    if (seen.Count >= 20000) break;
                    seen.Add(f);
                    try
                    {
                        var i = new FileInfo(f);
                        long stamp = i.LastWriteTimeUtc.Ticks ^ i.Length;
                        if (_files.TryGetValue(f, out var old) && old.stamp == stamp) continue;
                        if (i.Length > 2 << 20 || f.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase)) { _files[f] = (stamp, new List<Definition>(), new PhpFileTypes(), new List<CssName>(), NoUses); continue; }
                        var data = TextFile.ReadShared(f);
                        var text = TextFile.Detect(data).Decode(data);
                        bool php = IsPhp(f);
                        _files[f] = (stamp, CssCode.IsStyle(f) ? new List<Definition>() : Scan(text, f), php ? PhpTypes.Scan(text, f) : new PhpFileTypes(), CssCode.Scan(text, f), php ? PhpUses.Count(text) : NoUses);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                }
                foreach (var gone in _files.Keys.Where(k => !seen.Contains(k)).ToList()) _files.Remove(gone);
                var uses = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var v in _files.Values) foreach (var u in v.uses) uses[u.Key] = (uses.TryGetValue(u.Key, out var n) ? n : 0) + u.Value;
                _uses = uses;
                _usesOf = _files.Where(v => v.Value.uses.Count > 0).ToDictionary(v => v.Key, v => v.Value.uses, StringComparer.OrdinalIgnoreCase);
                _classes = _files.Values.SelectMany(v => v.types.Classes).GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                var fn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var gl = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var hints = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (var v in _files.Values)
                {
                    foreach (var x in v.types.Functions) fn[x.Key] = x.Value;
                    foreach (var x in v.types.Globals) { if (!gl.TryGetValue(x.Key, out var l)) gl[x.Key] = l = new List<string>(); l.Add(x.Value); }
                    foreach (var x in v.types.Hints) { if (!hints.TryGetValue(x.Key, out var l)) hints[x.Key] = l = new List<string>(); l.Add(x.Value); }
                }
                foreach (var x in hints) if (!gl.ContainsKey(x.Key)) gl[x.Key] = x.Value;
                _functionTypes = fn;
                // $db is a new Database in one place and something else in another: the most frequent one
                _globals = gl.ToDictionary(x => x.Key, x => x.Value.GroupBy(y => y, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).First().Key, StringComparer.Ordinal);
                _css = _files.Values.SelectMany(v => v.css).GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Foreign).ThenByDescending(c => c.Main).ToList(), StringComparer.Ordinal);
                _byName = _files.Values.SelectMany(v => v.defs).GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            }
        }

        static readonly Dictionary<string, int> NoUses = new Dictionary<string, int>();
        volatile Dictionary<string, int> _uses = NoUses;
        volatile Dictionary<string, Dictionary<string, int>> _usesOf = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>How many places of the project use it; the text being edited counts as it is now, not as it is on the disk.</summary>
        public int Uses(string key, string path, Dictionary<string, int> now) =>
            (_uses.TryGetValue(key, out var n) ? n : 0) - (_usesOf.TryGetValue(path, out var f) && f.TryGetValue(key, out var o) ? o : 0) + (now.TryGetValue(key, out var x) ? x : 0);

        Dictionary<string, List<PhpClass>> _classes = new Dictionary<string, List<PhpClass>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> _functionTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), _globals = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The knowledge of the project, the text being edited before the one on the disk.</summary>
        public PhpTypes Types(PhpFileTypes now, string path, PhpFunctions php) => new PhpTypes
        {
            Classes = n => now.Classes.Where(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)).Concat(_classes.TryGetValue(n, out var l) ? l.Where(c => !string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase)) : Enumerable.Empty<PhpClass>()).Take(3).ToList(),
            FunctionType = n => now.Functions.TryGetValue(n, out var a) ? a : _functionTypes.TryGetValue(n, out var b) ? b : "",
            GlobalType = n => now.Globals.TryGetValue(n, out var a) ? a : _globals.TryGetValue(n, out var b) ? b : "",
            Builtin = php.Class,
        };

        static bool IsPhp(string f) => Regex.IsMatch(f, @"\.(php\d?|inc|phtml)$", RegexOptions.IgnoreCase);
        static readonly List<Definition> Nothing = new List<Definition>();

        /// <summary>What PHP declares under this name.</summary>
        public List<Definition> Find(string name) => _byName.TryGetValue(name.TrimStart('\\').Split('\\').Last(), out var l) ? l.Where(d => !d.Js).ToList() : new List<Definition>();
        /// <summary>What the scripts declare; the letters are big or small as they are written.</summary>
        public List<Definition> FindJs(string name) => (_byName.TryGetValue(name, out var l) ? l : Nothing).Where(d => d.Js && d.Name == name).ToList();
        public IEnumerable<string> Names => _byName.Where(x => x.Value.Any(d => !d.Js)).Select(x => x.Key);
        public IEnumerable<Definition> Js => _byName.Values.SelectMany(l => l).Where(d => d.Js);

        Dictionary<string, List<CssName>> _css = new Dictionary<string, List<CssName>>(StringComparer.Ordinal);
        /// <summary>The rules for ".btn" or "#top": the own ones first, the ones only about it before the others.</summary>
        public List<CssName> FindCss(string name) => _css.TryGetValue(name, out var l) ? l : new List<CssName>();
        public IEnumerable<string> CssNames => _css.Keys;
        public IEnumerable<CssName> Css => _css.Values.SelectMany(l => l);

        public static List<Definition> Scan(string text, string path)
        {
            var r = new List<Definition>();
            if (JsCode.IsJs(Languages.Detect(path).Id)) return JsCode.Scan(text, path);
            if (text.IndexOf("<script", StringComparison.OrdinalIgnoreCase) >= 0) r.AddRange(JsCode.Scan(JsCode.CodeOf(text, path, out _), path));
            var t = PhpLexer.Cut(text);
            int line = 1, at = 0;
            int lineOf(int pos) { for (; at < pos; at++) if (text[at] == '\n') line++; return line; }
            string cls = "";
            int depth = 0, clsDepth = -1;
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == PhpTok.Op)
                {
                    if (t[i].Text == "{") depth++;
                    else if (t[i].Text == "}") { depth--; if (depth == clsDepth) { cls = ""; clsDepth = -1; } }
                    continue;
                }
                if (t[i].Kind != PhpTok.Name || i + 1 >= t.Count) continue;
                if (i > 0 && (t[i - 1].Is("::") || t[i - 1].Is("->"))) continue;
                var w = t[i].Text.ToLowerInvariant();
                var n = t[i + 1];
                if ((w == "class" || w == "interface" || w == "trait" || w == "enum") && n.Kind == PhpTok.Name && !n.Word("extends") && !n.Word("implements"))
                {
                    r.Add(new Definition { Name = n.Text, Kind = w, Line = lineOf(n.Start), Path = path });
                    cls = n.Text;
                    clsDepth = depth;
                }
                else if (w == "function")
                {
                    int k = i + 1;
                    if (t[k].Is("&")) k++;
                    if (k + 1 >= t.Count || t[k].Kind != PhpTok.Name || !t[k + 1].Is("(")) continue;
                    int d = 0, e = k + 1;
                    for (; e < t.Count; e++) { if (t[e].Is("(")) d++; else if (t[e].Is(")") && --d == 0) break; }
                    // the return type
                    int z = e;
                    while (z + 1 < t.Count && !t[z + 1].Is("{") && !t[z + 1].Is(";") && z - e < 12) z++;
                    int end = Math.Min(t.Count - 1, z);
                    var sig = Regex.Replace(text.Substring(t[k].Start, t[end].Start + t[end].Length - t[k].Start), @"\s+", " ");
                    bool any = false;
                    if (z + 1 < t.Count && t[z + 1].Is("{"))
                        for (int q = z + 2, bd = 1; q < t.Count && bd > 0; q++)
                        {
                            if (t[q].Is("{")) bd++; else if (t[q].Is("}")) bd--;
                            else if (t[q].Kind == PhpTok.Name && t[q].Text.StartsWith("func_", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(t[q].Text, "^func_(get_args|num_args|get_arg)$", RegexOptions.IgnoreCase)) { any = true; break; }
                        }
                    r.Add(new Definition { Name = t[k].Text, Kind = "function", Class = cls, AnyArgs = any, Signature = sig.Length > 400 ? sig.Substring(0, 400) + "…" : sig, Line = lineOf(t[k].Start), Path = path });
                }
                else if (w == "const" && n.Kind == PhpTok.Name)
                {
                    var c = i + 2 < t.Count && t[i + 2].Kind == PhpTok.Name ? t[i + 2] : n;       // const string X = …
                    r.Add(new Definition { Name = c.Text, Kind = "const", Class = cls, Line = lineOf(c.Start), Path = path });
                }
                else if (w == "define" && n.Is("(") && i + 2 < t.Count && t[i + 2].Kind == PhpTok.String && t[i + 2].Length > 2)
                    r.Add(new Definition { Name = text.Substring(t[i + 2].Start + 1, t[i + 2].Length - 2), Kind = "const", Line = lineOf(t[i + 2].Start), Path = path });
            }
            return r;
        }

        /// <summary>The call around this place: its name and the number of the argument (from 0). Null when the place is not inside of one.</summary>
        public static (string name, bool method, int arg, int open)? CallAt(string text, int pos)
        {
            int from = Math.Max(0, pos - 4000);
            var part = text.Substring(from, pos - from);
            // the piece may begin in HTML or in the middle of a string: take it from a line that looks like code
            int nl = from > 0 ? part.IndexOf('\n') + 1 : 0;
            var t = PhpLexer.Cut("<?php " + part.Substring(nl).Replace("<?php", "     ").Replace("<?=", "   ").Replace("?>", "; "));
            int d = 0, arg = 0;
            for (int i = t.Count - 1; i >= 0; i--)
            {
                if (t[i].Kind != PhpTok.Op) continue;
                var x = t[i].Text;
                if (x == ")" || x == "]" || x == "}") d++;
                else if (x == "(" || x == "[" || x == "{")
                {
                    if (d > 0) { d--; continue; }
                    if (x == "{") return null;
                    if (x == "[") { arg = 0; continue; }
                    if (i == 0 || t[i - 1].Kind != PhpTok.Name) { arg = 0; continue; }
                    if (i > 1 && t[i - 2].Word("function")) return null;
                    return (t[i - 1].Text, i > 1 && (t[i - 2].Is("->") || t[i - 2].Is("?->") || t[i - 2].Is("::")), arg, from + nl + t[i].Start - 6);
                }
                else if (x == ";" && d == 0) return null;
                else if (x == "," && d == 0) arg++;
            }
            return null;
        }
    }
}
