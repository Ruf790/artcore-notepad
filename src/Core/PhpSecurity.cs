using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>A place where data of a visitor gets somewhere without protection. Kind: sql, quote, html, include, path, cmd, code, object, redirect.</summary>
    public sealed class SecurityHit
    {
        public int Start, Length;
        public string Kind = "", From = "", What = "";
        public int FromPos;
        public string Message => Loc.T("sec." + Kind, From, What);
    }

    /// <summary>What the functions of the project do with their parameters: found in a first pass over all the files.</summary>
    public sealed class SecuritySummary
    {
        /// <summary>Parts = "return [$where, $params];" by place. Tests = parameters that the function only says yes or no about. Guards = parameters it stops for.</summary>
        internal sealed class Fn { public ulong Returns, Tests, Guards; public ulong[]? Parts; public readonly Dictionary<string, ulong> Sinks = new Dictionary<string, ulong>(); public int Seen; }
        internal readonly Dictionary<string, Fn> All = new Dictionary<string, Fn>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The same name in several classes: only what they all do counts.</summary>
        internal void Add(string name, ulong returns, Dictionary<string, ulong> sinks, ulong[]? parts, ulong tests, ulong guards)
        {
            lock (All)
            {
                if (!All.TryGetValue(name, out var f)) { All[name] = f = new Fn { Returns = returns, Parts = parts, Tests = tests, Guards = guards }; foreach (var s in sinks) f.Sinks[s.Key] = s.Value; }
                else
                {
                    f.Returns &= returns; f.Tests &= tests; f.Guards &= guards;
                    f.Parts = f.Parts == null || parts == null || f.Parts.Length != parts.Length ? null : f.Parts.Zip(parts, (x, y) => x & y).ToArray();
                    foreach (var k in f.Sinks.Keys.ToList()) f.Sinks[k] &= sinks.TryGetValue(k, out var v) ? v : 0;
                }
                f.Seen++;
            }
        }
        /// <summary>Names of the request that the program itself makes numbers of, as MyBB does in $clean_variables.</summary>
        internal readonly HashSet<string> Clean = new HashSet<string>(StringComparer.Ordinal);
        internal static readonly HashSet<string> CleanOfMyBB = new HashSet<string>("tid pid uid eid pmid fid aid rid sid vid cid bid hid gid mid wid lid iid did qid id page perpage sortby order".Split(' '), StringComparer.Ordinal);
        internal bool IsClean(string name) => (Clean.Count > 0 ? Clean : CleanOfMyBB).Contains(name);
        internal void LearnClean(string text)
        {
            int i = text.IndexOf("$clean_variables", StringComparison.Ordinal);
            if (i < 0) return;
            var m = new Regex(@"\G\$clean_variables\s*=\s*(?:array\s*\(|\[)(.*?)\s*(?:\)|\])\s*;", RegexOptions.Singleline).Match(text, i);
            if (m.Success) lock (Clean) foreach (Match n in Regex.Matches(m.Groups[1].Value, @"['""]([\w-]+)['""](?!\s*=>)")) Clean.Add(n.Groups[1].Value);
        }
        internal Fn? Get(string name) => All.TryGetValue(name, out var f) ? f : null;
    }

    /// <summary>
    /// Follows what comes from $_GET, $_POST, $_COOKIE … through the variables of a function to queries, to the page, to files and commands.
    /// It reads the text only: what it finds is worth a look, and silence is no proof.
    /// </summary>
    public sealed class PhpSecurity
    {
        // For every value: what it may spoil. Six bits for the visitor's data, then six bits for each of the first nine parameters of the function.
        const ulong Sql = 1, Esc = 2, Html = 4, Path = 8, Cmd = 16, Any = 32, Raw = Sql | Html | Path | Cmd | Any;
        const int Bits = 6, Slots = 10;
        static readonly ulong Each = Enumerable.Range(0, Slots).Aggregate(0UL, (a, i) => a | 1UL << i * Bits);
        static ulong All(ulong m) => m * Each;

        struct Val
        {
            public ulong T;
            public string? From;
            public int Pos;
            /// <summary>An array whose keys are written in the program: array_keys() of it is no danger.</summary>
            public bool Keys;
            public Val(ulong t, string? from, int pos) { T = t; From = from; Pos = pos; Keys = false; }
            public Val Fixed(bool keys) { var v = this; v.Keys = keys; return v; }
            public Val Only(ulong mask) => new Val(T & All(mask), From, Pos).Fixed(Keys);
            public Val Escaped() => new Val(T & ~All(Sql) | (T & All(Sql)) << 1, From, Pos).Fixed(Keys);
            public static Val operator +(Val a, Val b) => a.T == 0 ? b : b.T == 0 ? a : new Val(a.T | b.T, (a.T & 63) != 0 || (b.T & 63) == 0 ? a.From : b.From, (a.T & 63) != 0 || (b.T & 63) == 0 ? a.Pos : b.Pos).Fixed(a.Keys && b.Keys);
        }

        static HashSet<string> Set(string s) => new HashSet<string>(s.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

        /// <summary>The result is made of the text that went in.</summary>
        static readonly HashSet<string> Through = Set(@"trim ltrim rtrim chop substr mb_substr strtolower strtoupper mb_strtolower mb_strtoupper ucfirst ucwords lcfirst str_replace str_ireplace substr_replace preg_replace preg_replace_callback strtr
            implode join explode preg_split str_split urldecode rawurldecode stripslashes stripcslashes sprintf vsprintf nl2br wordwrap str_pad str_repeat strrev base64_decode json_decode html_entity_decode htmlspecialchars_decode
            iconv mb_convert_encoding utf8_encode utf8_decode array_merge array_values array_keys array_unique array_filter array_map array_slice array_reverse array_pop array_shift current reset end next key
            strstr strrchr stristr strval compact array_combine array_flip array_column array_diff array_intersect unserialize gzuncompress gzinflate hex2bin max min chunk_split preg_quote pack serialize json_encode parse_url pathinfo strtok normalizer_normalize
            my_strtolower my_strtoupper my_substr unhtmlentities trim_blank_chrs utf8_handle_4byte_string");
        static readonly HashSet<string> Escape = Set("mysql_real_escape_string mysqli_real_escape_string real_escape_string mysql_escape_string mysqli_escape_string escape_string escape_string_like pg_escape_string sqlite_escape_string addslashes esc_sql _real_escape addcslashes");
        static readonly HashSet<string> HtmlSafe = Set("htmlspecialchars htmlentities htmlspecialchars_uni strip_tags esc_html esc_attr esc_url urlencode rawurlencode http_build_query json_encode filter_var highlight_string safehtml clean_html encode_url");
        static readonly HashSet<string> Queries = Set("mysql_query mysqli_query mysqli_multi_query mysqli_real_query mysqli_prepare mysql_unbuffered_query pg_query sqlite_query sql_query query exec multi_query real_query write_query query_first unbuffered_query prepare simple_select delete_query update_query insert_query replace_query insert_query_multi get_var get_row get_results get_col");
        static readonly HashSet<string> Files = Set("file_get_contents fopen readfile file unlink rmdir mkdir opendir scandir copy rename touch chmod file_put_contents simplexml_load_file parse_ini_file show_source highlight_file imagecreatefromjpeg imagecreatefrompng imagecreatefromgif move_uploaded_file glob symlink");
        static readonly HashSet<string> Commands = Set("exec system shell_exec passthru popen proc_open pcntl_exec");
        static readonly HashSet<string> Tests = Set("is_numeric is_int ctype_digit ctype_alnum ctype_alpha ctype_xdigit in_array array_key_exists validate_email_format checkdate file_exists is_file is_dir verify_post_check is_member my_validate_url validate_utf8_string table_exists field_exists");
        static readonly HashSet<string> KeepKeys = Set("array_merge array_filter array_slice array_reverse array_unique array_replace array_map");
        static readonly HashSet<string> Casts = Set("int integer float double real bool boolean");
        static readonly HashSet<string> NotCalls = Set("if while for foreach switch return echo print and or xor not function fn isset empty unset list array include include_once require require_once match catch declare exit die new clone use static global elseif else do try finally throw case default const class interface trait enum abstract final public protected private var extends implements instanceof goto namespace yield from as insteadof");
        static readonly HashSet<string> Sources = Set("$_GET $_POST $_REQUEST $_COOKIE $HTTP_GET_VARS $HTTP_POST_VARS $HTTP_COOKIE_VARS");

        readonly string _s;
        readonly List<PhpToken> _t;
        readonly SecuritySummary _known;
        readonly List<SecurityHit> _hits = new List<SecurityHit>();
        readonly int[] _pair;
        readonly List<(string name, int from, int to, int bodyFrom, int bodyTo)> _functions = new List<(string, int, int, int, int)>();
        Dictionary<string, Val> _v = new Dictionary<string, Val>();
        Val _returns;
        Val[]? _parts;                  // of the "return" statements so far
        bool _noParts;
        Val[]? _gave;                   // what the function that was called last gives back, by place
        ulong _tests, _guards;
        readonly Dictionary<string, int> _params = new Dictionary<string, int>();
        /// <summary>$ok = preg_match('/^\w+$/', $page): a question about $ok is one about $page.</summary>
        readonly Dictionary<string, List<string>> _flags = new Dictionary<string, List<string>>();
        Dictionary<string, ulong>? _reach;
        int _deep;
        bool _quiet;
        /// <summary>foreach ($a as $k => $v) $a[$k] = intval($v): all the elements get a new value.</summary>
        string _each = "";
        Val? _eachSet;

        PhpSecurity(string s, SecuritySummary? known)
        {
            _s = s;
            _known = known ?? new SecuritySummary();
            // variables inside strings are looked at together with their string
            _t = new List<PhpToken>();
            int end = 0;
            foreach (var t in PhpLexer.Cut(s)) { if (t.Start < end || t.Kind == PhpTok.String && t.Length == 0) continue; _t.Add(t); if (t.Kind == PhpTok.String) end = t.Start + t.Length; }
            _pair = new int[_t.Count];
            var open = new Stack<int>();
            for (int i = 0; i < _t.Count; i++)
            {
                _pair[i] = _t.Count;
                if (_t[i].Is("(") || _t[i].Is("[") || _t[i].Is("{")) open.Push(i);
                else if ((_t[i].Is(")") || _t[i].Is("]") || _t[i].Is("}")) && open.Count > 0) { int o = open.Pop(); _pair[o] = i; _pair[i] = o; }
            }
        }

        // ------------------------------------------------------------------ the work

        /// <summary>First pass: what the functions of this file let through.</summary>
        public static void Learn(string text, SecuritySummary sum, SecuritySummary? before = null)
        {
            var p = new PhpSecurity(text, before) { _quiet = true };
            sum.LearnClean(text);
            p.Block(0, p._t.Count);
            for (int i = 0; i < p._functions.Count; i++)
            {
                var f = p._functions[i];
                if (f.name.Length == 0) continue;
                p._reach = new Dictionary<string, ulong>();
                p.Function(f);
                sum.Add(f.name, p._returns.T & ~63UL, p._reach, p._noParts ? null : p._parts?.Select(x => x.T & ~63UL).ToArray(), p._tests, p._guards);
            }
        }

        public static List<SecurityHit> Check(string text, SecuritySummary? known)
        {
            if (text.IndexOf("<?", StringComparison.Ordinal) < 0) return new List<SecurityHit>();
            var p = new PhpSecurity(text, known);
            p.Block(0, p._t.Count);
            for (int i = 0; i < p._functions.Count; i++) p.Function(p._functions[i]);
            // "acn-safe" in the line: looked at and fine
            return p._hits.Where(h => p.LineOf(h.Start).IndexOf("acn-safe", StringComparison.Ordinal) < 0).GroupBy(h => (h.Start, h.Kind)).Select(g => g.First()).OrderBy(h => h.Start).ToList();
        }

        string LineOf(int pos) { int a = pos > 0 ? _s.LastIndexOf('\n', Math.Min(pos, _s.Length) - 1) + 1 : 0, b = _s.IndexOf('\n', pos); return _s.Substring(a, (b < 0 ? _s.Length : b) - a); }

        void Function((string name, int from, int to, int bodyFrom, int bodyTo) f)
        {
            _v = new Dictionary<string, Val>();
            _returns = default;
            _parts = null; _noParts = false; _tests = _guards = 0; _params.Clear(); _flags.Clear();
            int n = 1;
            for (int i = f.from; i < f.to; i++)
            {
                if (_t[i].Is("(") || _t[i].Is("[")) { i = _pair[i]; continue; }
                if (_t[i].Kind != PhpTok.Var) continue;
                // a parameter that is declared as a number or an object is one
                bool number = false;
                for (int k = i - 1; k >= f.from && !_t[k].Is(","); k--) if (_t[k].Kind == PhpTok.Name && !_t[k].Word("string") && !_t[k].Word("mixed") && !_t[k].Word("array") && !_t[k].Word("null")) number = true;
                if (!number && n < Slots) _v[_t[i].Text] = new Val(Raw << n * Bits, _t[i].Text, _t[i].Start);
                if (n < Slots) _params[_t[i].Text] = n;
                n++;
            }
            Block(f.bodyFrom, f.bodyTo);
        }

        // ------------------------------------------------------------------ statements

        /// <summary>True = nothing goes on behind it: return, die, continue.</summary>
        bool Block(int a, int b)
        {
            bool stop = false;
            while (a < b) { a = Statement(a, b, out var x); stop |= x; }
            return stop;
        }

        int To(int a, int b, params string[] ends)
        {
            for (int i = a; i < b; i++)
            {
                if (ends.Any(e => _t[i].Is(e))) return i;
                if (_t[i].Is("(") || _t[i].Is("[") || _t[i].Is("{")) { if (_pair[i] >= b) return b; i = _pair[i]; }
                else if (_t[i].Is("}")) return i;
                else if (_t[i].Kind == PhpTok.Html && i > a) return i;
            }
            return b;
        }

        static Dictionary<string, Val> Join(Dictionary<string, Val> a, Dictionary<string, Val> b)
        {
            var r = new Dictionary<string, Val>(a);
            foreach (var x in b) r[x.Key] = r.TryGetValue(x.Key, out var y) ? x.Value + y : x.Value + Start(x.Key);
            foreach (var x in a) if (!b.ContainsKey(x.Key)) r[x.Key] = x.Value + Start(x.Key);
            return r;
        }

        /// <summary>What a value is before anybody gave it one: $_GET['id'] that was only made safe in one branch is dangerous in the other.</summary>
        static Val Start(string key) { int p = key.IndexOf('['); var n = p < 0 ? key : key.Substring(0, p); return Sources.Contains(n) ? new Val(Raw, key, 0) : default; }

        int Statement(int i, int b, out bool stop)
        {
            stop = false;
            var t = _t[i];
            if (t.Kind == PhpTok.Html)
            {
                // "<?= x ?>"
                int e = t.Start + t.Length;
                if (e + 3 > _s.Length || string.CompareOrdinal(_s, e, "<?=", 0, 3) != 0 || i + 1 >= b) return i + 1;
                int to = To(i + 1, b, ";");
                foreach (var (x, y) in Args(i + 1, to)) Sink("html", Eval(x, y), x, y, Html, "echo");
                return Math.Min(b, to + 1);
            }
            if (t.Is(";") || t.Is("}") || t.Is(":") || t.Is(")") || t.Is("]")) return i + 1;
            if (t.Is("{")) { int e = Math.Min(b, _pair[i]); stop = Block(i + 1, e); return e + 1; }
            if (t.Is("#") && i + 1 < b && _t[i + 1].Is("[")) return Math.Min(b, _pair[i + 1] + 1);       // #[Attribute]
            if (t.Kind == PhpTok.Name && !(i > 0 && (_t[i - 1].Is("->") || _t[i - 1].Is("::") || _t[i - 1].Is("?->"))))
                switch (t.Text.ToLowerInvariant())
                {
                    case "if": case "elseif": case "while": return If(i, b, out stop);
                    case "for":
                    {
                        if (i + 1 >= b || !_t[i + 1].Is("(")) break;
                        int e = Math.Min(b, _pair[i + 1]);
                        for (int k = i + 2; k < e;) { int z = To(k, e, ";"); Eval(k, z); k = z + 1; }
                        return Branch(e + 1, b);
                    }
                    case "foreach":
                    {
                        if (i + 1 >= b || !_t[i + 1].Is("(")) break;
                        int e = Math.Min(b, _pair[i + 1]), a = i + 2;
                        while (a < e && !_t[a].Word("as")) a++;
                        var v = Eval(i + 2, a);
                        for (int k = a + 1; k < e; k++) if (_t[k].Kind == PhpTok.Var) Let(_t[k].Text, v, false);
                        var (each, set) = (_each, _eachSet);
                        _each = Key(i + 2, a); _eachSet = null;
                        int z = Branch(e + 1, b);
                        if (_eachSet != null && _each.Length > 0) Let(_each, _eachSet.Value, false);
                        (_each, _eachSet) = (each, set);
                        return z;
                    }
                    case "switch": case "catch": case "declare":
                    {
                        if (i + 1 >= b || !_t[i + 1].Is("(")) break;
                        int e = Math.Min(b, _pair[i + 1]);
                        Eval(i + 2, e);
                        if (!t.Word("switch") || e + 1 >= b || !_t[e + 1].Is("{")) return e + 1;
                        var on = Key(i + 2, e);
                        int z = Branch(e + 1, b), d = FindOut(e + 2, Math.Min(b, _pair[e + 1]), x => x.Word("default"));
                        // a list of allowed values: "default:" puts one of them in
                        if (on.Length > 0 && d >= 0) for (int k = d; k < _pair[e + 1] && k + 1 < b; k++) if (_t[k].Is("=") && k > d && on.StartsWith(_t[Back(k, d)].Text, StringComparison.Ordinal) && Key(Back(k, d), k) == on) _v[on] = default;
                        return z;
                    }
                    case "else": case "do": case "try": case "finally": case "default": return i + 1;
                    case "case": { int e = To(i + 1, b, ":", ";"); Eval(i + 1, e); return e + 1; }
                    case "echo": case "print":
                    {
                        int e = To(i + 1, b, ";");
                        foreach (var (x, y) in Args(i + 1, e)) Sink("html", Eval(x, y), x, y, Html, t.Text);
                        return e + 1;
                    }
                    case "return": case "throw":
                    {
                        int e = To(i + 1, b, ";");
                        var v = Eval(i + 1, e);
                        if (t.Word("return"))
                        {
                            _returns += v;
                            var parts = i + 1 < e && _t[i + 1].Is("[") && _pair[i + 1] == e - 1 && FindOut(i + 2, e - 1, x => x.Is("=>")) < 0 ? Args(i + 2, e - 1).Select(x => Eval(x.a, x.b)).ToArray() : null;
                            if (parts == null || _parts != null && _parts.Length != parts.Length) _noParts = true;
                            else _parts = _parts == null ? parts : _parts.Zip(parts, (x, y) => x + y).ToArray();
                            if (FindOut(i + 1, e, x => x.Is("?")) < 0) foreach (var k in Questions(i + 1, e)) if (_params.TryGetValue(k, out var slot)) _tests |= 1UL << slot;
                        }
                        stop = true;
                        return e + 1;
                    }
                    case "break": case "continue": case "goto": stop = true; return To(i, b, ";") + 1;
                    case "exit": case "die": { int e = To(i, b, ";"); Eval(i, e); stop = true; return e + 1; }
                    case "unset": case "global": case "namespace": case "use": case "const": return To(i, b, ";", "{") + 1;
                    case "function":
                        if (i + 2 < b && (_t[i + 1].Kind == PhpTok.Name || _t[i + 1].Is("&") && _t[i + 2].Kind == PhpTok.Name)) return Declare(i, b);
                        break;
                    case "abstract": case "final": case "public": case "protected": case "private": case "static": case "var": case "readonly":
                        if (t.Word("static") && i + 1 < b && _t[i + 1].Is("::")) break;
                        return i + 1;
                    case "class": case "interface": case "trait": case "enum":
                    {
                        int e = i + 1;
                        while (e < b && !_t[e].Is("{") && !_t[e].Is(";")) e++;
                        if (e < b && _t[e].Is("{")) { var keep = _v; _v = new Dictionary<string, Val>(); Block(e + 1, Math.Min(b, _pair[e])); _v = keep; return Math.Min(b, _pair[e]) + 1; }
                        return e + 1;
                    }
                }
            int end = To(i, b, ";");
            if (end == i) return i + 1;
            Eval(i, end);
            return end < b && _t[end].Is(";") ? end + 1 : end;
        }

        int Declare(int i, int b)
        {
            int n = _t[i + 1].Is("&") ? i + 2 : i + 1, p = n + 1;
            if (p >= b || !_t[p].Is("(")) return i + 1;
            int e = Math.Min(b, _pair[p]), o = e + 1;
            while (o < b && !_t[o].Is("{") && !_t[o].Is(";")) o++;
            if (o < b && _t[o].Is("{")) { int c = Math.Min(b, _pair[o]); _functions.Add((_t[n].Text, p + 1, e, o + 1, c)); return c + 1; }
            return o + 1;
        }

        /// <summary>A body that may not run: what was before stays possible.</summary>
        int Branch(int i, int b)
        {
            if (i >= b) return b;
            var before = new Dictionary<string, Val>(_v);
            int e = Body(i, b, out var stop, out _);
            _v = stop ? before : Join(before, _v);
            return e;
        }

        /// <summary>One statement, { … } or ": … endif;". colon = the second kind, ends at else / elseif / end….</summary>
        int Body(int i, int b, out bool stop, out bool colon)
        {
            colon = false;
            stop = false;
            if (i >= b) return b;
            if (!_t[i].Is(":")) return Statement(i, b, out stop);
            colon = true;
            i++;
            while (i < b && !(_t[i].Kind == PhpTok.Name && Regex.IsMatch(_t[i].Text, "^(end(if|while|for|foreach|switch)|else|elseif)$", RegexOptions.IgnoreCase))) { i = Statement(i, b, out var x); stop |= x; }
            return i;
        }

        int If(int i, int b, out bool stop)
        {
            stop = false;
            if (i + 1 >= b || !_t[i + 1].Is("(")) return i + 1;
            int e = Math.Min(b, _pair[i + 1]);
            Eval(i + 2, e);
            bool loop = _t[i].Word("while");
            // is_numeric($id), in_array(…): looked at by the author, in the one branch or the other
            var asked = Questions(i + 2, e);
            Checked(i + 2, e);
            if (e + 1 < b && _t[e + 1].Is(";")) return e + 2;
            var before = new Dictionary<string, Val>(_v);
            foreach (var k in Compared(i + 2, e, true).Concat(Listed(i + 2, e, true))) _v[k] = default;
            int n = Body(e + 1, b, out var thenStops, out var colon);
            var then = _v;
            foreach (var k in Compared(i + 2, e, false).Concat(Listed(i + 2, e, false))) before[k] = default;
            if (thenStops && FindOut(e + 1, n, x => x.Word("throw") || x.Word("exit") || x.Word("die")) >= 0 || thenStops && _t[e + 1].Is("{") && FindOut(e + 2, Math.Min(b, _pair[e + 1]), x => x.Word("throw") || x.Word("exit") || x.Word("die")) >= 0)
                foreach (var k in asked) if (_params.TryGetValue(k, out var slot)) _guards |= 1UL << slot;
            if (loop) { _v = thenStops ? before : Join(before, then); return n; }
            _v = new Dictionary<string, Val>(before);
            if (n < b && (_t[n].Word("else") || _t[n].Word("elseif")))
            {
                bool elseStops;
                if (_t[n].Word("elseif") || n + 1 < b && _t[n + 1].Word("if")) n = If(_t[n].Word("elseif") ? n : n + 1, b, out elseStops);
                else n = Body(n + 1, b, out elseStops, out _);
                _v = thenStops ? _v : elseStops ? then : Join(then, _v);
                stop = thenStops && elseStops;
                return n;
            }
            _v = thenStops ? before : Join(before, then);
            return n;
        }

        int Back(int k, int from) { int i = k - 1; while (i > from && _t[i].Kind != PhpTok.Var) i = _t[i].Is("]") ? _pair[i] - 1 : i - 1; return Math.Max(from, i); }

        /// <summary>$x == 'asc' → in the branch it is 'asc'; $x != 'asc' → behind the branch it is.</summary>
        List<string> Compared(int a, int b, bool equal)
        {
            var r = new List<string>();
            for (int i = a + 1; i + 1 < b; i++)
            {
                if (!(_t[i].Kind == PhpTok.Op && (equal ? _t[i].Text == "==" || _t[i].Text == "===" : _t[i].Text == "!=" || _t[i].Text == "!==" || _t[i].Text == "<>"))) continue;
                if (_t[i + 1].Kind != PhpTok.String && _t[i + 1].Kind != PhpTok.Number || _t[i + 1].Length == 2 && !equal) continue;
                var k = Key(Back(i, a), i);
                if (k.Length > 0) r.Add(k);
            }
            return r;
        }

        void Checked(int a, int b)
        {
            foreach (var k in Questions(a, b)) _v[k] = default;
            foreach (var k in Addresses(a, b)) _v[k] = Get(k, 0).Only(63 & ~(Any | Path));
        }

        /// <summary>The places for values that a condition looks at closely: in_array($x, …), preg_match('/^\w+$/', $x), a function of the project that does it.</summary>
        List<string> Questions(int a, int b)
        {
            var r = new List<string>();
            for (int i = a; i < b; i++)
            {
                if (_t[i].Kind == PhpTok.Var && _flags.TryGetValue(_t[i].Text, out var same) && !(i + 1 < b && (_t[i + 1].Is("[") || _t[i + 1].Is("->") || _t[i + 1].Is("=")))) r.AddRange(same);
                if (i + 1 >= b || _t[i].Kind != PhpTok.Name || !_t[i + 1].Is("(")) continue;
                var args = Args(i + 2, Math.Min(b, _pair[i + 1]));
                bool match = _t[i].Word("preg_match");
                if (!match && !Tests.Contains(_t[i].Text))
                {
                    var f = _known.Get(_t[i].Text);
                    if (f != null) for (int n = 0; n < args.Count && n < Slots - 1; n++) if ((f.Tests >> (n + 1) & 1) != 0) add(args[n]);
                    continue;
                }
                if (match)
                {
                    // only a pattern for the whole text says what the text is
                    if (args.Count < 2 || !Whole(args[0].a)) continue;
                    args.RemoveAt(0);
                }
                if (args.Count > 0) add(args[0]);
            }
            return r;
            void add((int a, int b) x) { var k = Asked(x.a, x.b); if (k.Length > 0) r.Add(k); }
        }

        bool Whole(int at) => _t[at].Kind == PhpTok.String && Regex.IsMatch(_s.Substring(_t[at].Start, _t[at].Length).Trim('\'', '"'), @"^.\^.*(\$|\\z|\\Z).\w*$", RegexOptions.Singleline);

        /// <summary>What a question is about: (string)($_GET['x'] ?? '') and $mybb->get_input('x') are about the same as $_GET['x'], $mybb->input['x'].</summary>
        string Asked(int a, int b)
        {
            for (int guard = 0; guard < 6 && a < b; guard++)
            {
                if (_t[a].Is("(") && _pair[a] == a + 2 && _t[a + 1].Kind == PhpTok.Name && a + 3 < b) { a += 3; continue; }
                int or = FindOut(a, b, t => t.Is("??"));
                if (or > a) { b = or; continue; }
                if (_t[a].Is("(") && _pair[a] == b - 1) { a++; b--; continue; }
                int open = _t[b - 1].Is(")") ? _pair[b - 1] : -1;
                if (open > a && _t[open - 1].Kind == PhpTok.Name)
                {
                    var name = _t[open - 1].Text;
                    if (name.Equals("get_input", StringComparison.OrdinalIgnoreCase) && _t[a].Text.StartsWith("$mybb", StringComparison.Ordinal) && open + 1 < b && _t[open + 1].Kind == PhpTok.String) return InputKey(open + 1);
                    if ((open - 1 == a || Escape.Contains(name)) && Args(open + 1, b - 1).Count == 1 && (Escape.Contains(name) || Set("trim strtolower strtoupper strval").Contains(name))) { a = open + 1; b--; continue; }
                }
                break;
            }
            return Key(a, b);
        }

        string InputKey(int at) => "$mybb->input['" + _s.Substring(_t[at].Start, _t[at].Length).Trim('\'', '"') + "']";

        /// <summary>isset(TYPES[$x]): in the branch where it is so, $x is one of the names of that list. yes = the condition is true.</summary>
        List<string> Listed(int a, int b, bool yes)
        {
            var r = new List<string>();
            for (int i = a; i + 1 < b; i++)
            {
                if (!_t[i].Word("isset") || !_t[i + 1].Is("(") || (i > a && _t[i - 1].Is("!")) == yes) continue;
                int e = Math.Min(b, _pair[i + 1]), o = e > 0 && _t[e - 1].Is("]") ? _pair[e - 1] : -1;
                if (o <= i + 2) continue;
                // the list itself must not come from outside
                if (_t[i + 2].Kind == PhpTok.Var && !_t[i + 3].Is("::")) { var list = Key(i + 2, o); if (list.Length == 0 || Sources.Contains(_t[i + 2].Text) || list.StartsWith("$mybb->input", StringComparison.Ordinal) || Get(list, 0).T != 0) continue; }
                var k = Asked(o + 1, e - 1);
                if (k.Length > 0) r.Add(k);
            }
            return r;
        }

        /// <summary>An address whose beginning is looked at (str_starts_with($url, '//'), $url[0] !== '/'), or that a function with "safe" in its name agrees to.</summary>
        List<string> Addresses(int a, int b)
        {
            var r = new List<string>();
            for (int i = a; i < b; i++)
            {
                if (_t[i].Kind == PhpTok.Var && i + 5 < b && _t[i + 1].Is("[") && _t[i + 2].Kind == PhpTok.Number && _t[i + 2].Text == "0" && _t[i + 5].Kind == PhpTok.String && _s.Substring(_t[i + 5].Start + 1, 1) == "/") r.Add(_t[i].Text);
                if (i + 1 >= b || _t[i].Kind != PhpTok.Name || !_t[i + 1].Is("(")) continue;
                var args = Args(i + 2, Math.Min(b, _pair[i + 1]));
                var name = _t[i].Text;
                int at = -1;
                string str(int k) => _t[args[k].a].Kind == PhpTok.String ? _s.Substring(_t[args[k].a].Start + 1, Math.Max(0, _t[args[k].a].Length - 2)) : "";
                if (name.Equals("str_starts_with", StringComparison.OrdinalIgnoreCase) && args.Count == 2) { if (!str(1).StartsWith("http", StringComparison.OrdinalIgnoreCase)) at = 0; }
                else if (name.Equals("preg_match", StringComparison.OrdinalIgnoreCase) && args.Count > 1) { if (Regex.IsMatch(str(0), @"^.\^.*/", RegexOptions.Singleline) && Regex.IsMatch(str(0), @"//|\^/|\\/\\/|\^\\/")) at = 1; }
                else if (Regex.IsMatch(name, "safe|allowed|local_?ur[il]", RegexOptions.IgnoreCase)) at = 0;
                if (at < 0 || at >= args.Count) continue;
                var k = Asked(args[at].a, args[at].b);
                if (k.Length > 0) r.Add(k);
            }
            return r;
        }

        // ------------------------------------------------------------------ values

        List<(int a, int b)> Args(int a, int b)
        {
            var r = new List<(int, int)>();
            int from = a;
            for (int i = a; i < b; i++)
            {
                if (_t[i].Is("(") || _t[i].Is("[") || _t[i].Is("{")) { i = _pair[i]; continue; }
                if (_t[i].Is(",")) { r.Add((from, i)); from = i + 1; }
            }
            if (from < b) r.Add((from, b));
            return r;
        }

        /// <summary>The name of a place for a value: $a, $a['b'], $this->x; "" = not one.</summary>
        string Key(int a, int b)
        {
            if (a >= b || _t[a].Kind != PhpTok.Var) return "";
            var r = new StringBuilder(_t[a].Text);
            for (int i = a + 1; i < b; i++)
            {
                if (_t[i].Is("["))
                {
                    int e = _pair[i];
                    if (e >= b) return "";
                    if (e == i + 2 && (_t[i + 1].Kind == PhpTok.String || _t[i + 1].Kind == PhpTok.Number || _t[i + 1].Kind == PhpTok.Name)) r.Append("['").Append(_s.Substring(_t[i + 1].Start, _t[i + 1].Length).Trim('\'', '"')).Append("']");
                    else return r.Append("[]").ToString();
                    i = e;
                }
                else if (_t[i].Is("->") && i + 1 < b && _t[i + 1].Kind == PhpTok.Name && !(i + 2 < b && _t[i + 2].Is("("))) { r.Append("->").Append(_t[i + 1].Text); i++; }
                else return "";
            }
            return r.ToString();
        }

        Val Get(string key, int pos)
        {
            // "*$a" = what single elements of $a have; it counts when the whole is used or an element that is not known by name
            bool whole = key.IndexOf('[') < 0;
            var some = whole && _v.TryGetValue("*" + key, out var z) ? z : default;
            if (_v.TryGetValue(key, out var v)) return v + some;
            if (some.T != 0) return some;
            int p = key.IndexOf('[');
            var name = p < 0 ? key : key.Substring(0, p);
            // the server itself writes these of an uploaded file
            if (!Sources.Contains(name) && Regex.IsMatch(key, @"\['(tmp_name|error|size)'\]$")) return default;
            if (Sources.Contains(name)) return new Val(Raw, key.Replace("[]", "[…]"), pos);
            if (name == "$_SERVER") return Regex.IsMatch(key, @"\['(HTTP_(?!HOST)\w+|REQUEST_URI|PHP_SELF|QUERY_STRING|PATH_INFO|PATH_TRANSLATED|ORIG_PATH_INFO)'\]") ? new Val(Raw, key, pos) : default;
            if (name == "$_FILES") return Regex.IsMatch(key, @"\['(name|type|full_path)'\]") ? new Val(Raw, key, pos) : default;
            // what MyBB keeps of the request
            if (name.EndsWith("->input", StringComparison.Ordinal) && name.StartsWith("$mybb", StringComparison.Ordinal)) return p >= 0 && !_known.IsClean(key.Substring(p).Trim('[', ']', '\'')) ? new Val(Raw, key.Replace("[]", "[…]"), pos) : default;
            if (p >= 0)
            {
                // an element of a whole that came from outside
                int q = key.LastIndexOf('[');
                var up = key.Substring(0, q);
                if (key.EndsWith("[]", StringComparison.Ordinal)) return Get(up, pos);
                return _v.TryGetValue(up, out var u) ? u : up.IndexOf('[') >= 0 ? Get(up, pos) : default;
            }
            return default;
        }

        void Let(string key, Val v, bool add)
        {
            if (key.Length == 0) return;
            if (key.EndsWith("[]", StringComparison.Ordinal)) { key = key.Substring(0, key.IndexOf('[')); if (key == _each) _eachSet = v; add = true; }
            if (add) v = (_v.TryGetValue(key, out var old) ? old : Sources.Contains(key) ? default : Get(key, 0)) + v;
            else { _v.Remove("*" + key); foreach (var k in _v.Keys.Where(k => k.Length > key.Length && k.StartsWith(key, StringComparison.Ordinal) && (k[key.Length] == '[' || k[key.Length] == '-')).ToList()) _v.Remove(k); }
            _v[key] = v;
            // the whole has what its elements have
            int p = key.IndexOf('[');
            if (p > 0 && v.T != 0 && !Sources.Contains(key.Substring(0, p))) { var w = "*" + key.Substring(0, p); _v[w] = (_v.TryGetValue(w, out var o) ? o : default) + v.Fixed(true); }
        }

        int FindOut(int a, int b, Func<PhpToken, bool> f)
        {
            for (int i = a; i < b; i++) { if (f(_t[i])) return i; if (_t[i].Is("(") || _t[i].Is("[") || _t[i].Is("{")) i = Math.Min(b, _pair[i]); }
            return -1;
        }

        static readonly HashSet<string> Logic = new HashSet<string> { "&&", "||", "==", "!=", "===", "!==", "<", ">", "<=", ">=", "<=>", "<>" };
        static readonly HashSet<string> Sums = new HashSet<string> { "+", "-", "*", "/", "%", "**", "<<", ">>", "&", "|", "^" };

        Val Eval(int a, int b)
        {
            if (a >= b) return default;
            if (++_deep > 120) { _deep--; return default; }
            try { return Eval_(a, b); } finally { _deep--; }
        }

        Val Eval_(int a, int b)
        {
            int i = FindOut(a, b, t => t.Kind == PhpTok.Op && (t.Text == "=" || t.Text == ".=" || t.Text == "??=" || t.Text == "+=" || t.Text == "-=" || t.Text == "*=" || t.Text == "/=" || t.Text == "|=" || t.Text == "&="));
            if (i > a)
            {
                // "if (!$x = y)", "a && $b = c": the left side is the last variable before the sign
                int l = i - 1;
                while (l > a && !(_t[l].Kind == PhpTok.Var && !(l > a && (_t[l - 1].Is("->") || _t[l - 1].Is("::"))))) l = _t[l].Is("]") || _t[l].Is("}") || _t[l].Is(")") ? Math.Max(a, _pair[l] < l ? _pair[l] - 1 : l - 1) : l - 1;
                if (_t[a].Is("[") || _t[a].Word("list")) l = a;
                if (l > a) Eval(a, l);
                int from = i + 1;
                if (from < b && _t[from].Is("&")) from++;
                _gave = null;
                var v = Eval(from, b);
                var gave = _t[b - 1].Is(")") ? _gave : null;
                var op = _t[i].Text;
                if (op == "=" && l == i - 1 && _t[l].Kind == PhpTok.Var) { var about = Questions(from, b); if (about.Count > 0 && FindOut(from, b, x => x.Is("?") || x.Is("??")) < 0) _flags[_t[l].Text] = about; else _flags.Remove(_t[l].Text); }
                int open = _t[l].Is("[") ? l : _t[l].Word("list") ? l + 1 : -1;
                if (open >= 0 && gave != null)
                {
                    var names = Args(open + 1, Math.Min(i, _pair[open]));
                    for (int k = 0; k < names.Count; k++) Let(Key(names[k].a, names[k].b), k < gave.Length ? gave[k] : v, false);
                    return v;
                }
                if (_t[l].Is("[") || _t[l].Word("list")) { for (int k = l; k < i; k++) if (_t[k].Kind == PhpTok.Var) Let(_t[k].Text, v, false); }
                else if (op == "=" || op == ".=" || op == "??=")
                {
                    var key = Key(l, i);
                    int last = key.EndsWith("[]", StringComparison.Ordinal) && _t[i - 1].Is("]") ? _pair[i - 1] : -1;
                    Let(key, last < 0 ? v : v.Fixed(last + 1 == i - 1 || Eval(last + 1, i - 1).T == 0), op != "=");
                }
                else Let(Key(l, i), default, false);
                return v;
            }
            i = FindOut(a, b, t => t.Kind == PhpTok.Name && (t.Word("and") || t.Word("or") || t.Word("xor")));
            if (i >= a) { Eval(a, i); Eval(i + 1, b); return default; }
            // these take all that stands behind them
            if (_t[a].Word("include") || _t[a].Word("include_once") || _t[a].Word("require") || _t[a].Word("require_once") || _t[a].Word("print")) return Primary(a, b);
            i = FindOut(a, b, t => t.Kind == PhpTok.Op && t.Text == "?");
            if (i > a)
            {
                int depth = 0, c = -1;
                for (int k = i + 1; k < b; k++)
                {
                    if (_t[k].Is("(") || _t[k].Is("[") || _t[k].Is("{")) { k = Math.Min(b, _pair[k]); continue; }
                    if (_t[k].Kind == PhpTok.Op && _t[k].Text == "?") depth++;
                    else if (_t[k].Is(":") && depth-- == 0) { c = k; break; }
                }
                if (c < 0) { Eval(a, i); return Eval(i + 1, b); }
                var cond = Eval(a, i);
                var keep = new Dictionary<string, Val>(_v);
                Checked(a, i);
                foreach (var k in Compared(a, i, true).Concat(Listed(a, i, true))) _v[k] = default;
                var x = c == i + 1 ? cond : Eval(i + 1, c);
                foreach (var k in Listed(a, i, true)) if (keep.TryGetValue(k, out var old)) _v[k] = old; else _v.Remove(k);
                foreach (var k in Listed(a, i, false)) _v[k] = default;
                var y = Eval(c + 1, b);
                _v = keep;
                return x + y;
            }
            i = FindOut(a, b, t => t.Is("??"));
            if (i > a) return Eval(a, i) + Eval(i + 1, b);
            i = FindOut(a, b, t => t.Kind == PhpTok.Op && Logic.Contains(t.Text) || t.Word("instanceof"));
            if (i >= a) { Eval(a, i); Eval(i + 1, b); return default; }
            if (_t[a].Is("!")) { Eval(a + 1, b); return default; }
            if (_t[a].Is("@") || _t[a].Is("&") || _t[a].Is("...")) return Eval(a + 1, b);
            if (FindOut(a, b, t => t.Kind == PhpTok.Op && t.Text == ".") > a) return Concat(a, b);
            // "a" => b in an array or a named argument
            i = FindOut(a, b, t => t.Is("=>"));
            if (i >= a) { Eval(a, i); return Eval(i + 1, b); }
            i = FindOut(a + 1, b, t => t.Kind == PhpTok.Op && Sums.Contains(t.Text));
            if (i > a) { Eval(a, i); Eval(i + 1, b); return default; }
            return Primary(a, b);
        }

        /// <summary>'… ' . $a . '…': is each piece inside quotes of SQL?</summary>
        Val Concat(int a, int b)
        {
            var r = default(Val);
            bool q = false;
            int from = a;
            for (int i = a; i <= b; i++)
            {
                if (i < b && (_t[i].Is("(") || _t[i].Is("[") || _t[i].Is("{"))) { i = Math.Min(b, _pair[i]); if (i < b) continue; }
                if (i < b && !(_t[i].Kind == PhpTok.Op && _t[i].Text == ".")) continue;
                if (i > from)
                {
                    if (i == from + 1 && _t[from].Kind == PhpTok.String) r += Text(_t[from], ref q);
                    else { var v = Eval(from, i); r += q ? v.Only(63 & ~Esc) : v; }
                }
                from = i + 1;
            }
            return r;
        }

        static readonly Regex InText = new Regex(@"\\.|\{\$(?<e>(?:[^{}]|\{[^{}]*\})*)\}|\$\{(?<n>\w+)\}|\$(?<v>[A-Za-z_]\w*)(?:->(?<p>\w+)|\[(?<k>[^\]]*)\])?|(?<q>')", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        /// <summary>A string with the variables in it. q = are we between ' … ' of the SQL that is built here.</summary>
        Val Text(PhpToken t, ref bool q)
        {
            var s = _s.Substring(t.Start, t.Length);
            if (s.StartsWith("`", StringComparison.Ordinal)) { var z = true; var c = Inner(s, 1, t.Start, ref z); Report("cmd", c, t.Start, t.Length, Cmd, "`…`"); return default; }
            if (s[0] == '\'' || s.StartsWith("<<<", StringComparison.Ordinal) && s.IndexOf('\'') is int k && k > 0 && k < s.IndexOf('\n'))
            {
                // '… name=\'' . $x: the quotes are written with a backslash here
                foreach (Match m in Regex.Matches(s[0] == '\'' ? s.Substring(1, Math.Max(0, s.Length - 2)) : s, @"\\\\|\\?'")) if (m.Value != "\\\\") q = !q;
                return default;
            }
            return Inner(s, s[0] == '"' ? 1 : Math.Max(0, s.IndexOf('\n')), t.Start, ref q);
        }

        Val Inner(string s, int from, int at, ref bool q)
        {
            var r = default(Val);
            for (var m = InText.Match(s, from); m.Success; m = m.NextMatch())
            {
                if (m.Groups["q"].Success) { q = !q; continue; }
                if (m.Value[0] == '\\') { if (m.Value == "\\'") q = !q; continue; }
                Val v;
                if (m.Groups["e"].Success)
                {
                    var p = new PhpSecurity("<?php $" + m.Groups["e"].Value + ";", _known) { _v = _v, _quiet = true, _deep = _deep + 1 };
                    v = p._deep > 100 ? default : p.Eval(1, p._t.Count - 1);
                    if (v.T != 0) v.Pos = v.From == p.Key(1, p._t.Count - 1) ? at + m.Index : v.Pos;
                }
                else
                {
                    var key = "$" + (m.Groups["n"].Success ? m.Groups["n"].Value : m.Groups["v"].Value);
                    if (m.Groups["p"].Success) key += "->" + m.Groups["p"].Value;
                    if (m.Groups["k"].Success) key += m.Groups["k"].Value.StartsWith("$", StringComparison.Ordinal) ? "[]" : "['" + m.Groups["k"].Value.Trim('\'') + "']";
                    v = Get(key, at + m.Index);
                }
                r += q ? v.Only(63 & ~Esc) : v;
            }
            return r;
        }

        Val Primary(int a, int b)
        {
            var t = _t[a];
            if (t.Kind == PhpTok.Number) return default;
            if (t.Is("-") || t.Is("+") || t.Is("~") || t.Is("++") || t.Is("--")) { Eval(a + 1, b); return default; }
            if (t.Kind == PhpTok.String) { bool q = false; var v = Text(t, ref q); return v; }
            if (t.Is("("))
            {
                int e = Math.Min(b, _pair[a]);
                // (int)$x
                if (e == a + 2 && _t[a + 1].Kind == PhpTok.Name && e + 1 < b) { var v = Eval(e + 1, b); return Casts.Contains(_t[a + 1].Text) ? default : v; }
                var r = Eval(a + 1, e);
                return e + 1 < b ? Chain(r, "", e + 1, b) : r;
            }
            if (t.Is("[")) { int e = Math.Min(b, _pair[a]); var r = default(Val); bool keys = true; foreach (var (x, y) in Args(a + 1, e)) { var w0 = Eval(x, y); int g = FindOut(x, y, z => z.Is("=>")); if (g >= 0) { var name = Eval(x, g); if (name.T != 0) { keys = false; r += name; } } else if (_t[x].Is("...") && !w0.Keys) keys = false; r += w0; } r = r.Fixed(keys); return e + 1 < b ? Chain(r, "", e + 1, b) : r; }
            if (t.Kind == PhpTok.Var)
            {
                int i = a + 1;
                while (i < b && (_t[i].Is("[") || _t[i].Is("->") && i + 1 < b && _t[i + 1].Kind == PhpTok.Name && !(i + 2 < b && _t[i + 2].Is("(")))) { if (_t[i].Is("[")) { if (_pair[i] > i + 2) Eval(i + 1, Math.Min(b, _pair[i])); i = _pair[i] + 1; } else i += 2; }
                i = Math.Min(i, b);
                var key = Key(a, i);
                var v = key.Length > 0 ? Get(key, t.Start) : default;
                return i < b ? Chain(v, key.Length > 0 ? key : t.Text, i, b) : v;
            }
            if (t.Kind != PhpTok.Name) return default;
            var w = t.Text.ToLowerInvariant();
            switch (w)
            {
                case "include": case "include_once": case "require": case "require_once": { var v = Eval(a + 1, b); Sink("include", v, a + 1, b, Path, w); return default; }
                case "isset": case "empty": return default;
                case "print": Sink("html", Eval(a + 1, b), a + 1, b, Html, w); return default;
                case "exit": case "die": if (a + 1 < b && _t[a + 1].Is("(")) foreach (var (x, y) in Args(a + 2, Math.Min(b, _pair[a + 1]))) Sink("html", Eval(x, y), x, y, Html, w); return default;
                case "clone": case "yield": return Eval(a + 1, b);
                case "static": if (a + 1 < b && (_t[a + 1].Word("function") || _t[a + 1].Word("fn"))) return Primary(a + 1, b); break;
                case "function": case "fn":
                {
                    // a function without a name sees the variables around it, more or less
                    int p = a + 1;
                    while (p < b && !_t[p].Is("(")) p++;
                    if (p >= b) return default;
                    int o = _pair[p] + 1;
                    while (o < b && !_t[o].Is("{") && !_t[o].Is("=>")) o++;
                    if (o >= b) return default;
                    var keep = new Dictionary<string, Val>(_v); var ret = _returns;
                    if (_t[o].Is("=>")) Eval(o + 1, b); else Block(o + 1, Math.Min(b, _pair[o]));
                    _v = keep; _returns = ret;
                    return default;
                }
                case "match":
                    if (a + 1 < b && _t[a + 1].Is("("))
                    {
                        int e = Math.Min(b, _pair[a + 1]);
                        Eval(a + 2, e);
                        var r = default(Val);
                        if (e + 1 < b && _t[e + 1].Is("{")) foreach (var (x, y) in Args(e + 2, Math.Min(b, _pair[e + 1]))) { int g = FindOut(x, y, z => z.Is("=>")); if (g >= 0) r += Eval(g + 1, y); }
                        return r;
                    }
                    break;
                case "new":
                {
                    int p = a + 1;
                    while (p < b && !_t[p].Is("(")) p++;
                    if (p < b) foreach (var (x, y) in Args(p + 1, Math.Min(b, _pair[p]))) Eval(x, y);
                    return default;
                }
            }
            if (a + 1 < b && _t[a + 1].Is("("))
            {
                int e = Math.Min(b, _pair[a + 1]);
                var v = Call(t.Text.TrimStart('\\'), "", a, a + 2, e);
                return e + 1 < b ? Chain(v, "", e + 1, b) : v;
            }
            return a + 1 < b ? Chain(default, t.Text, a + 1, b) : default;
        }

        /// <summary>->x, ::y(), [z] behind a value.</summary>
        Val Chain(Val v, string on, int i, int b)
        {
            while (i < b)
            {
                if (_t[i].Is("[") || _t[i].Is("{")) { Eval(i + 1, Math.Min(b, _pair[i])); i = _pair[i] + 1; continue; }
                if ((_t[i].Is("->") || _t[i].Is("?->") || _t[i].Is("::")) && i + 1 < b)
                {
                    if (i + 2 < b && _t[i + 1].Kind == PhpTok.Name && _t[i + 2].Is("("))
                    {
                        int e = Math.Min(b, _pair[i + 2]);
                        var r = Call(_t[i + 1].Text, on.Length > 0 ? on : "?", i + 1, i + 3, e);
                        v = r;
                        on = "?";
                        i = e + 1;
                        continue;
                    }
                    i += 2;
                    if (_t[i - 1].Is("{")) i = _pair[i - 1] + 1;
                    v = default;
                    continue;
                }
                if (_t[i].Is("(")) { foreach (var (x, y) in Args(i + 1, Math.Min(b, _pair[i]))) Eval(x, y); i = _pair[i] + 1; v = default; continue; }
                i++;
            }
            return v;
        }

        // ------------------------------------------------------------------ functions

        Val Call(string name, string on, int at, int a, int b)
        {
            var args = Args(a, b);
            var v = args.Select(x => Eval(x.a, x.b)).ToList();
            Val all() => v.Aggregate(default(Val), (x, y) => x + y);
            bool method = on.Length > 0;
            _gave = null;
            void sink(string kind, int i, ulong mask) { if (i < args.Count) Sink(kind, v[i], args[i].a, args[i].b, mask, name + "()"); }

            // --- where it ends up
            if (Commands.Contains(name) && !method) sink("cmd", 0, Cmd);
            if (Queries.Contains(name) && (method || name.Contains("_")) && !on.EndsWith("xpath", StringComparison.OrdinalIgnoreCase))
            {
                int first = !method && name.StartsWith("mysqli_", StringComparison.OrdinalIgnoreCase) || !method && name == "pg_query" && args.Count > 1 ? 1 : 0;
                if (name.Equals("simple_select", StringComparison.OrdinalIgnoreCase) || name.Equals("delete_query", StringComparison.OrdinalIgnoreCase) || name.Equals("update_query", StringComparison.OrdinalIgnoreCase) || name.Equals("insert_query", StringComparison.OrdinalIgnoreCase) || name.Equals("replace_query", StringComparison.OrdinalIgnoreCase))
                    for (int i = 0; i < args.Count; i++)
                    {
                        // MyBB puts the values of an array between quotes itself: escaped is enough there
                        bool values = i == 1 && !name.StartsWith("simple", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("delete", StringComparison.OrdinalIgnoreCase);
                        sink("sql", i, Sql);
                        if (!values) sink("quote", i, Esc);
                    }
                else { sink("sql", first, Sql); if ((v.Count > first ? v[first].T & All(Sql) : 0) == 0) sink("quote", first, Esc); }
            }
            if (!method)
            {
                if (Files.Contains(name)) { sink("path", 0, Path); if (name.Equals("move_uploaded_file", StringComparison.OrdinalIgnoreCase) || name.Equals("copy", StringComparison.OrdinalIgnoreCase) || name.Equals("rename", StringComparison.OrdinalIgnoreCase)) sink("path", 1, Path); }
                switch (name.ToLowerInvariant())
                {
                    case "eval": case "assert": case "create_function": case "call_user_func": case "call_user_func_array": sink("code", name.StartsWith("create") ? 1 : 0, Any); break;
                    case "unserialize": if (args.Count == 1) sink("object", 0, Any); break;
                    case "printf": case "vprintf": case "print_r": case "var_dump": for (int i = 0; i < args.Count; i++) if (name != "print_r" || args.Count == 1) sink("html", i, Html); break;
                    case "header":
                        if (args.Count > 0 && _t[args[0].a].Kind == PhpTok.String)
                        {
                            // only when the whole address comes from outside: header("Location: " . $_GET['url'])
                            var h = _t[args[0].a];
                            var s = _s.Substring(h.Start, h.Length);
                            var m = Regex.Match(s, @"^['""]\s*location:\s*(?:(['""])$|\{?\$)", RegexOptions.IgnoreCase);
                            int dot = args[0].a + 1;
                            // … and only its beginning matters: "Location: " . page() . $x stays on this site
                            if (m.Success && m.Groups[1].Success && dot < args[0].b) { int to = FindOut(dot + 1, args[0].b, x => x.Kind == PhpTok.Op && x.Text == "."); Sink("redirect", Eval(dot + 1, to < 0 ? args[0].b : to), args[0].a, args[0].b, Any, "header()"); }
                            else if (m.Success) sink("redirect", 0, Any);
                        }
                        break;
                }
            }

            // --- what comes out
            if (method && (name.Equals("get_input", StringComparison.OrdinalIgnoreCase)) && on.StartsWith("$mybb", StringComparison.Ordinal))
            {
                bool number = args.Count > 1 && Regex.IsMatch(_s.Substring(_t[args[1].a].Start, _t[args[1].b - 1].Start + _t[args[1].b - 1].Length - _t[args[1].a].Start), @"INPUT_(INT|FLOAT|BOOL)|^[134]$");
                var arg = args.Count > 0 && _t[args[0].a].Kind == PhpTok.String ? _s.Substring(_t[args[0].a].Start, _t[args[0].a].Length) : "…";
                if (args.Count > 0 && _t[args[0].a].Kind == PhpTok.String && _v.TryGetValue(InputKey(args[0].a), out var known) && known.T == 0) return default;
                return number || _known.IsClean(arg.Trim('\'', '"')) ? default : new Val(Raw, "$mybb->get_input(" + arg + ")", _t[at].Start);
            }
            if (!method && name.Equals("filter_input", StringComparison.OrdinalIgnoreCase)) return args.Count < 3 ? new Val(Raw, "filter_input()", _t[at].Start) : default;
            if (method && name.Equals("prepare", StringComparison.OrdinalIgnoreCase)) return default;          // the values go apart from the query
            // the parser of MyBB makes the text safe itself, unless it is told to let HTML through
            if (method && name.Equals("parse_message", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(_s, @"allow_html['""]\s*(=>|\]\s*=)\s*(?!\s|0|false|'0'|""0"")", RegexOptions.IgnoreCase)) return all().Only(63 & ~Html);
            if (Escape.Contains(name)) return all().Escaped();
            if (name.Equals("quote", StringComparison.OrdinalIgnoreCase)) return all().Only(63 & ~(Sql | Esc));
            if (!method)
            {
                if (HtmlSafe.Contains(name)) { var x = all(); if (name.EndsWith("urlencode", StringComparison.OrdinalIgnoreCase) || name.Equals("http_build_query", StringComparison.OrdinalIgnoreCase)) return default; return name.IndexOf("url", StringComparison.OrdinalIgnoreCase) >= 0 ? x.Only(Any) : x.Only(63 & ~Html); }
                if (name.Equals("basename", StringComparison.OrdinalIgnoreCase)) return all().Only(63 & ~Path);
                if (name.StartsWith("escapeshell", StringComparison.OrdinalIgnoreCase)) return all().Only(63 & ~Cmd);
                if (name.Equals("file_get_contents", StringComparison.OrdinalIgnoreCase) && args.Count > 0 && _t[args[0].a].Kind == PhpTok.String && _s.Substring(_t[args[0].a].Start, _t[args[0].a].Length).Contains("php://input")) return new Val(Raw, "php://input", _t[at].Start);
                if (name.Equals("array_map", StringComparison.OrdinalIgnoreCase) && args.Count > 1)
                {
                    var f = _s.Substring(_t[args[0].a].Start, _t[args[0].b - 1].Start + _t[args[0].b - 1].Length - _t[args[0].a].Start).Trim('\'', '"');
                    var x = v[1];
                    var word = Regex.Match(f, @"\w+(?=\W*$)").Value;
                    if (f == "intval" || f == "floatval" || f == "abs") return default;
                    return Escape.Contains(word) ? x.Escaped() : HtmlSafe.Contains(f) ? x.Only(63 & ~Html) : Through.Contains(f) ? x : default;
                }
                if (name.Equals("sprintf", StringComparison.OrdinalIgnoreCase) || name.Equals("vsprintf", StringComparison.OrdinalIgnoreCase)) return Format(args, v);
                if (name.Equals("preg_replace", StringComparison.OrdinalIgnoreCase) && args.Count > 2)
                {
                    // [^a-z0-9] thrown away: only letters and numbers are left
                    var p = _t[args[0].a].Kind == PhpTok.String ? _s.Substring(_t[args[0].a].Start, _t[args[0].a].Length) : "";
                    return Regex.IsMatch(p, @"^['""].\[\^[\\\w\s.,_|-]+\][+*]?.\w*['""]$") ? v[1] : v[1] + v[2];
                }
                if (name.Equals("preg_match", StringComparison.OrdinalIgnoreCase) || name.Equals("preg_match_all", StringComparison.OrdinalIgnoreCase) || name.Equals("parse_str", StringComparison.OrdinalIgnoreCase))
                {
                    int o = name.StartsWith("preg") ? 2 : 1, from = name.StartsWith("preg") ? 1 : 0;
                    if (args.Count > o) { var digits = o == 2 && _t[args[0].a].Kind == PhpTok.String && !Regex.IsMatch(_s.Substring(_t[args[0].a].Start, _t[args[0].a].Length), @"\(\.|\(\[\^|\\S|\\D|\\W"); Let(Key(args[o].a, args[o].b), digits ? default : v[from], false); }
                    return default;
                }
                if (name.Equals("array_keys", StringComparison.OrdinalIgnoreCase) && v.Count > 0 && v[0].Keys) return default;
                if (Through.Contains(name)) { var x = all(); return x.Fixed(x.Keys && KeepKeys.Contains(name)); }
            }
            // a function of the project: as the first pass saw it
            var fn = _known.Get(name);
            if (fn == null) return default;
            foreach (var s in fn.Sinks)
                for (int i = 0; i < args.Count && i < Slots - 1; i++)
                {
                    ulong m = s.Value >> (i + 1) * Bits & 63;
                    if (m == 0) continue;
                    Sink(s.Key, v[i], args[i].a, args[i].b, m, name + "()");
                }
            for (int i = 0; i < args.Count && i < Slots - 1; i++) if ((fn.Guards >> (i + 1) & 1) != 0) { var k = Asked(args[i].a, args[i].b); if (k.Length > 0) _v[k] = default; }
            Val give(ulong returns)
            {
                var r = default(Val);
                for (int i = 0; i < args.Count && i < Slots - 1; i++)
                {
                    ulong m = returns >> (i + 1) * Bits & 63;
                    if (m == 0) continue;
                    // what was raw may come out escaped: then the function passes "escaped" for "raw"
                    var x = v[i].Only(m & ~Esc);
                    if ((m & Esc) != 0 && (m & Sql) == 0) x += v[i].Only(Sql).Escaped();
                    r += x.Fixed(false);
                }
                return r;
            }
            _gave = fn.Parts?.Select(give).ToArray();
            return give(fn.Returns);
        }

        /// <summary>sprintf: what goes into %d is a number; '%s' stands between quotes.</summary>
        Val Format(List<(int a, int b)> args, List<Val> v)
        {
            if (args.Count == 0) return default;
            var r = v[0];
            if (args[0].b != args[0].a + 1 || _t[args[0].a].Kind != PhpTok.String) return v.Aggregate(default(Val), (x, y) => x + y);
            bool q = false; int n = 1;
            foreach (Match m in Regex.Matches(_s.Substring(_t[args[0].a].Start + 1, Math.Max(0, _t[args[0].a].Length - 2)), @"%%|%(?:(\d+)\$)?[-+ 0]*(?:'.)?\d*(?:\.\d+)?([a-zA-Z])|'"))
            {
                if (m.Value == "'") { q = !q; continue; }
                if (m.Value == "%%") continue;
                int i = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : n++;
                if (i >= v.Count || m.Groups[2].Value != "s") continue;
                r += q ? v[i].Only(63 & ~Esc) : v[i];
            }
            return r;
        }

        // ------------------------------------------------------------------ what was found

        void Sink(string kind, Val v, int a, int b, ulong mask, string what)
        {
            if (a >= b || a >= _t.Count) return;
            var last = _t[Math.Min(b, _t.Count) - 1];
            Report(kind, v, _t[a].Start, last.Start + last.Length - _t[a].Start, mask, what);
        }

        void Report(string kind, Val v, int start, int length, ulong mask, string what)
        {
            var t = v.T & All(mask);
            if (t == 0) return;
            // the beginning of the address is written here: it stays on this site
            if (kind == "redirect" && Regex.IsMatch(_s.Substring(start, Math.Min(60, _s.Length - start)), @"^['""](?!\s*location:\s*(['""]|\{?\$))[^'""$ {]", RegexOptions.IgnoreCase)) return;
            if (_reach != null) { _reach.TryGetValue(kind, out var old); _reach[kind] = old | t & ~63UL; }
            if (_quiet || (t & 63) == 0) return;
            _hits.Add(new SecurityHit { Start = start, Length = length, Kind = kind, From = v.From ?? "", FromPos = v.Pos, What = what });
        }
    }
}
