using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public sealed class PhpMember
    {
        /// <summary>m = method, p = property, c = constant.</summary>
        public char Kind;
        public string Name = "", Type = "", Signature = "", Class = "", Path = "";
        public bool Static, Hidden;                 // Hidden = private or protected
        public int Line;
    }

    public sealed class PhpClass
    {
        public string Name = "", Path = "";
        /// <summary>The parent, the interfaces, the traits.</summary>
        public List<string> Above = new List<string>();
        public List<PhpMember> Members = new List<PhpMember>();
        public int Line, From, To;
    }

    /// <summary>What a file declares that matters for "->": its classes, the results of its functions, its global objects.</summary>
    public sealed class PhpFileTypes
    {
        public List<PhpClass> Classes = new List<PhpClass>();
        public Dictionary<string, string> Functions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>$db → mysqli: variables outside of functions that get "new …".</summary>
        public Dictionary<string, string> Globals = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>What functions call a parameter of this name: (Database $db) lets one guess the global $db too.</summary>
        public Dictionary<string, string> Hints = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>Finds out what class an expression has, as far as the text tells it.</summary>
    public sealed class PhpTypes
    {
        /// <summary>The classes of the project with this name; the functions' results; the global variables.</summary>
        public Func<string, List<PhpClass>> Classes = _ => new List<PhpClass>();
        public Func<string, string> FunctionType = _ => "";
        public Func<string, string> GlobalType = _ => "";
        /// <summary>Signatures "mysqli::query(string $query): mysqli_result|bool" of a class of PHP.</summary>
        public Func<string, List<string>> Builtin = _ => new List<string>();

        static readonly Dictionary<string, string> Props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["mysqli"] = "affected_rows:int client_info:string connect_errno:int connect_error:string errno:int error:string error_list:array field_count:int host_info:string info:string insert_id:int server_info:string server_version:int sqlstate:string thread_id:int warning_count:int",
            ["mysqli_result"] = "current_field:int field_count:int lengths:array num_rows:int type:int",
            ["mysqli_stmt"] = "affected_rows:int insert_id:int num_rows:int param_count:int field_count:int errno:int error:string error_list:array sqlstate:string id:int",
            ["PDOStatement"] = "queryString:string",
            ["DateInterval"] = "y:int m:int d:int h:int i:int s:int f:float invert:int days:int",
            ["DOMDocument"] = "documentElement:DOMElement encoding:string formatOutput:bool preserveWhiteSpace:bool",
            ["DOMElement"] = "tagName:string childNodes:DOMNodeList firstChild:DOMNode lastChild:DOMNode nextSibling:DOMNode parentNode:DOMNode nodeName:string nodeValue:string textContent:string attributes:DOMNamedNodeMap ownerDocument:DOMDocument",
            ["DOMNode"] = "childNodes:DOMNodeList firstChild:DOMNode lastChild:DOMNode nextSibling:DOMNode parentNode:DOMNode nodeName:string nodeValue:string textContent:string ownerDocument:DOMDocument",
            ["ZipArchive"] = "status:int numFiles:int filename:string comment:string lastId:int",
        };

        static bool Op(List<PhpToken> t, int i, string s) => i >= 0 && i < t.Count && t[i].Kind == PhpTok.Op && t[i].Text == s;
        static bool Arrow(List<PhpToken> t, int i) => Op(t, i, "->") || Op(t, i, "?->") || Op(t, i, "::");

        static int Match(List<PhpToken> t, int i, int step = 1)
        {
            int d = 0;
            for (int k = i; k >= 0 && k < t.Count; k += step)
            {
                if (t[k].Kind != PhpTok.Op) continue;
                var x = t[k].Text;
                bool open = x == "(" || x == "[" || x == "{", close = x == ")" || x == "]" || x == "}";
                if (step > 0 ? open : close) d++;
                else if ((step > 0 ? close : open) && --d == 0) return k;
            }
            return step > 0 ? t.Count : -1;
        }

        static string Short(string name) => name.Split('\\').Last();

        /// <summary>?Foo, Foo|null, static … → the class that counts; "" for int, array and the like.</summary>
        static string Clean(string type, string cls)
        {
            foreach (var p in type.Split('|', '&'))
            {
                var x = p.Trim().TrimStart('?', '(').TrimEnd(')');
                if (x.Length == 0 || Regex.IsMatch(x, @"^(?:int|integer|string|bool|boolean|float|double|array|null|false|true|void|mixed|never|callable|iterable|object|resource|\$this|.*\[\])$", RegexOptions.IgnoreCase) && x != "$this") continue;
                if (x == "$this" || x.Equals("self", StringComparison.OrdinalIgnoreCase) || x.Equals("static", StringComparison.OrdinalIgnoreCase)) return cls;
                return Short(x);
            }
            return "";
        }

        // ------------------------------------------------------------------ reading a file

        static string TypeBefore(List<PhpToken> t, int i, int min)
        {
            // public ?Foo $x — the words straight before the variable
            var r = "";
            for (int k = i - 1; k > min; k--)
            {
                if (t[k].Kind == PhpTok.Name && !Regex.IsMatch(t[k].Text, "^(?:public|private|protected|static|readonly|var|final|const|abstract)$", RegexOptions.IgnoreCase)) r = t[k].Text + r;
                else if (Op(t, k, "|") || Op(t, k, "?") || Op(t, k, "&") && k > 0 && t[k - 1].Kind == PhpTok.Name && r.Length > 0) r = t[k].Text + r;
                else if (Op(t, k, "&") || Op(t, k, "...")) continue;
                else break;
            }
            return r;
        }

        static string ReturnType(List<PhpToken> t, int close)
        {
            var r = "";
            if (Op(t, close + 1, ":")) for (int k = close + 2; k < t.Count && !Op(t, k, "{") && !Op(t, k, ";") && !Op(t, k, "=>"); k++) r += t[k].Text;
            return r;
        }

        static readonly Regex DocTag = new Regex(@"@(return|var|param|property(?:-read|-write)?|method)\s+(?:static\s+)?([^\s*]+)(?:\s+(&?\$?\w+)[^\r\n]*)?", RegexOptions.CultureInvariant);

        /// <summary>The comment /** … */ that ends right before this place.</summary>
        static string Doc(string text, int pos)
        {
            int e = pos;
            // words like "public static" may stand between
            while (e > 0 && text[e - 1] != '/' && text[e - 1] != ';' && text[e - 1] != '}' && text[e - 1] != '{' && pos - e < 200) e--;
            if (e < 4 || text[e - 1] != '/' || text[e - 2] != '*') return "";
            int s = text.LastIndexOf("/**", e - 1, StringComparison.Ordinal);
            return s < 0 || e - s > 6000 ? "" : text.Substring(s, e - s);
        }

        static string DocType(string doc, string tag, string name = "") => DocTag.Matches(doc).Cast<Match>().Where(m => m.Groups[1].Value == tag && (name.Length == 0 || m.Groups[3].Value.TrimStart('&') == name)).Select(m => m.Groups[2].Value).FirstOrDefault() ?? "";

        public static PhpFileTypes Scan(string text, string path)
        {
            var r = new PhpFileTypes();
            var t = PhpLexer.Cut(text);
            int line = 1, at = 0;
            int lineOf(int p) { for (; at < p; at++) if (text[at] == '\n') line++; return line; }
            foreach (Match m in Regex.Matches(text, @"@global\s+(\w+)\s+(\$\w+)")) if (Clean(m.Groups[1].Value, "").Length > 0) r.Globals[m.Groups[2].Value] = m.Groups[1].Value;
            for (int i = 2; i < t.Count; i++)
                if (t[i].Kind == PhpTok.Var && t[i - 1].Kind == PhpTok.Name && i + 1 < t.Count && (Op(t, i + 1, ",") || Op(t, i + 1, ")") || Op(t, i + 1, "=")) && (Op(t, i - 2, "(") || Op(t, i - 2, ",") || Op(t, i - 2, "?")) && !t[i].Text.Equals("$this") && Clean(t[i - 1].Text, "").Length > 0) r.Hints[t[i].Text] = Short(t[i - 1].Text);
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == PhpTok.Op) continue;
                if (t[i].Kind == PhpTok.Var)
                {
                    if (Op(t, i + 1, "=") && i + 2 < t.Count)
                    {
                        if (t[i + 2].Word("new") && i + 3 < t.Count && t[i + 3].Kind == PhpTok.Name) r.Globals[t[i].Text] = Short(t[i + 3].Text);
                    }
                    continue;
                }
                if (t[i].Kind != PhpTok.Name || Arrow(t, i - 1)) continue;
                var w = t[i].Text.ToLowerInvariant();
                if ((w == "class" || w == "interface" || w == "trait" || w == "enum") && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Name && !t[i + 1].Word("extends") && !t[i + 1].Word("implements"))
                {
                    int b = i + 2;
                    var c = new PhpClass { Name = t[i + 1].Text, Path = path, Line = lineOf(t[i].Start) };
                    for (; b < t.Count && !Op(t, b, "{") && !Op(t, b, ";"); b++) if (t[b].Kind == PhpTok.Name && !t[b].Word("extends") && !t[b].Word("implements")) c.Above.Add(Short(t[b].Text));
                    if (!Op(t, b, "{")) continue;
                    int e = Match(t, b);
                    c.From = t[b].Start;
                    c.To = e < t.Count ? t[e].Start : text.Length;
                    foreach (Match m in DocTag.Matches(Doc(text, t[i].Start)))
                        if (m.Groups[1].Value.StartsWith("property")) c.Members.Add(new PhpMember { Kind = 'p', Name = m.Groups[3].Value.TrimStart('$'), Type = m.Groups[2].Value, Class = c.Name, Path = path, Line = c.Line });
                        else if (m.Groups[1].Value == "method") c.Members.Add(new PhpMember { Kind = 'm', Name = m.Groups[3].Value, Type = m.Groups[2].Value, Class = c.Name, Path = path, Line = c.Line, Signature = m.Groups[3].Value + "()" });
                    r.Classes.Add(c);
                    Body(text, t, b, e, c, path, lineOf);
                    i = e;
                    continue;
                }
                if (w == "function")
                {
                    int k = i + 1;
                    if (Op(t, k, "&")) k++;
                    bool named = k + 1 < t.Count && t[k].Kind == PhpTok.Name && Op(t, k + 1, "(");
                    if (named)
                    {
                        int e = Match(t, k + 1);
                        var type = ReturnType(t, e);
                        if (Clean(type, "").Length == 0) type = DocType(Doc(text, t[i].Start), "return");
                        if (Clean(type, "").Length > 0) r.Functions[t[k].Text] = Clean(type, "");
                    }
                    // the body has variables of its own
                    int q = i;
                    while (q < t.Count && !Op(t, q, "{") && !Op(t, q, ";")) q++;
                    if (!named || !Op(t, q, "{")) continue;
                    int end = Match(t, q);
                    // function connect() { global $db; $db = new Database; }
                    var glob = new HashSet<string>(StringComparer.Ordinal);
                    for (; q < end; q++)
                        if (t[q].Word("global")) for (q++; q < end && !Op(t, q, ";"); q++) glob.Add(t[q].Text);
                        else if (t[q].Kind == PhpTok.Var && glob.Contains(t[q].Text) && Op(t, q + 1, "=") && q + 3 < end && t[q + 2].Word("new") && t[q + 3].Kind == PhpTok.Name) r.Globals[t[q].Text] = Short(t[q + 3].Text);
                    i = end;
                }
            }
            return r;
        }

        static void Body(string text, List<PhpToken> t, int b, int e, PhpClass c, string path, Func<int, int> lineOf)
        {
            for (int i = b + 1; i < e; i++)
            {
                // from one ";" or "}" to the next
                int s = i;
                bool st = false, hidden = false;
                while (i < e && t[i].Kind == PhpTok.Name && Regex.IsMatch(t[i].Text, "^(?:public|private|protected|static|final|abstract|readonly|var)$", RegexOptions.IgnoreCase))
                {
                    if (t[i].Word("static")) st = true;
                    else if (t[i].Word("private") || t[i].Word("protected")) hidden = true;
                    i++;
                }
                if (i >= e) break;
                if (t[i].Word("use")) { for (i++; i < e && !Op(t, i, ";") && !Op(t, i, "{"); i++) if (t[i].Kind == PhpTok.Name) c.Above.Add(Short(t[i].Text)); if (Op(t, i, "{")) i = Match(t, i); continue; }
                if (t[i].Word("const") || t[i].Word("case"))
                {
                    int k = i + 1;
                    while (k < e && !Op(t, k, "=") && !Op(t, k, ";")) k++;
                    if (t[k - 1].Kind == PhpTok.Name) c.Members.Add(new PhpMember { Kind = 'c', Name = t[k - 1].Text, Static = true, Hidden = hidden, Class = c.Name, Path = path, Line = lineOf(t[k - 1].Start) });
                    while (k < e && !Op(t, k, ";")) k++;
                    i = k;
                    continue;
                }
                if (t[i].Word("function"))
                {
                    int k = i + 1;
                    if (Op(t, k, "&")) k++;
                    if (!Op(t, k + 1, "(")) { i = k; continue; }
                    int p = Match(t, k + 1);
                    var type = ReturnType(t, p);
                    var doc = Doc(text, t[s].Start);
                    if (Clean(type, "x").Length == 0) { var dt = DocType(doc, "return"); if (dt.Length > 0) type = dt; }
                    int z = p;
                    while (z + 1 < e && !Op(t, z + 1, "{") && !Op(t, z + 1, ";")) z++;
                    var sig = Regex.Replace(text.Substring(t[k].Start, t[z].Start + t[z].Length - t[k].Start), @"\s+", " ");
                    c.Members.Add(new PhpMember { Kind = 'm', Name = t[k].Text, Static = st, Hidden = hidden, Type = type, Signature = sig.Length > 300 ? sig.Substring(0, 300) + "…" : sig, Class = c.Name, Path = path, Line = lineOf(t[k].Start) });
                    // __construct(private Foo $foo): a property too
                    for (int q = k + 2; q < p; q++)
                        if (t[q].Kind == PhpTok.Var)
                        {
                            int f = q;
                            bool promoted = false, priv = false;
                            while (f > k + 1 && !Op(t, f, ",") && !Op(t, f, "(")) { if (t[f].Word("private") || t[f].Word("protected")) promoted = priv = true; else if (t[f].Word("public") || t[f].Word("readonly")) promoted = true; f--; }
                            if (promoted) c.Members.Add(new PhpMember { Kind = 'p', Name = t[q].Text.TrimStart('$'), Type = TypeBefore(t, q, k + 1), Hidden = priv, Class = c.Name, Path = path, Line = lineOf(t[q].Start) });
                        }
                    i = Op(t, z + 1, "{") ? Match(t, z + 1) : z + 1;
                    // $this->db = new Foo / = $db (a typed parameter)
                    for (int q = z; q < Math.Min(i, e) - 4; q++)
                        if (t[q].Kind == PhpTok.Var && t[q].Text == "$this" && Op(t, q + 1, "->") && Op(t, q + 3, "="))
                        {
                            var m = c.Members.FirstOrDefault(x => x.Kind == 'p' && x.Name == t[q + 2].Text);
                            if (m != null && m.Type.Length > 0) continue;
                            var ty = t[q + 4].Word("new") && q + 5 < t.Count && t[q + 5].Kind == PhpTok.Name ? t[q + 5].Text : "";
                            if (ty.Length == 0 && t[q + 4].Kind == PhpTok.Var) for (int a = k + 2; a < p; a++) if (t[a].Kind == PhpTok.Var && t[a].Text == t[q + 4].Text) ty = TypeBefore(t, a, k + 1);
                            if (m == null) c.Members.Add(new PhpMember { Kind = 'p', Name = t[q + 2].Text, Type = ty, Class = c.Name, Path = path, Line = lineOf(t[q + 2].Start) });
                            else m.Type = ty;
                        }
                    continue;
                }
                // a property, with or without a type
                int v = i;
                while (v < e && t[v].Kind != PhpTok.Var && !Op(t, v, ";") && !Op(t, v, "{")) v++;
                if (v < e && t[v].Kind == PhpTok.Var)
                {
                    var ty = TypeBefore(t, v, s - 1);
                    if (ty.Length == 0) ty = DocType(Doc(text, t[s].Start), "var");
                    int known = c.Members.FindIndex(x => x.Kind == 'p' && x.Name == t[v].Text.TrimStart('$'));
                    if (known >= 0 && ty.Length == 0) ty = c.Members[known].Type;
                    if (known >= 0) c.Members.RemoveAt(known);
                    c.Members.Add(new PhpMember { Kind = 'p', Name = t[v].Text.TrimStart('$'), Type = ty, Static = st, Hidden = hidden, Class = c.Name, Path = path, Line = lineOf(t[v].Start) });
                }
                while (v < e && !Op(t, v, ";")) { if (Op(t, v, "{") || Op(t, v, "(") || Op(t, v, "[")) v = Match(t, v); v++; if (v < e && Op(t, v - 1, "}")) break; }
                i = v;
            }
        }

        // ------------------------------------------------------------------ the members of a class with all above it

        public List<PhpMember> Members(string cls)
        {
            var r = new List<PhpMember>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.Ordinal);
            void add(PhpMember m) { if (names.Add(m.Kind + (m.Kind == 'm' ? m.Name.ToLowerInvariant() : m.Name))) r.Add(m); }
            void go(string n, int depth)
            {
                if (n.Length == 0 || depth > 12 || !seen.Add(n)) return;
                foreach (var c in Classes(n)) { foreach (var m in c.Members) add(m); foreach (var a in c.Above) go(a, depth + 1); }
                foreach (var s in Builtin(n))
                {
                    int p = s.IndexOf("::", StringComparison.Ordinal), q = s.IndexOf('(');
                    int ret = s.LastIndexOf("): ", StringComparison.Ordinal);
                    add(new PhpMember { Kind = 'm', Name = s.Substring(p + 2, q - p - 2), Signature = s.Substring(p + 2), Type = ret < 0 ? "" : s.Substring(ret + 3), Class = s.Substring(0, p) });
                }
                if (Props.TryGetValue(n, out var ps)) foreach (var x in ps.Split(' ')) add(new PhpMember { Kind = 'p', Name = x.Split(':')[0], Type = x.Split(':')[1], Class = n });
            }
            go(cls, 0);
            return r;
        }

        // ------------------------------------------------------------------ the type of an expression

        sealed class Place { public string Text = ""; public List<PhpToken> T = new List<PhpToken>(); public string Class = "", Parent = ""; public int FnOpen = -1, FnBody = -1; }

        /// <summary>The text up to the cursor ends with "$a->b()->", "Foo::" or "$this->x" (a word begun). The class before the arrow and what can follow.</summary>
        public (string cls, bool isStatic, bool own, string word, int wordStart)? At(string text, int pos)
        {
            int w = pos;
            while (w > 0 && (char.IsLetterOrDigit(text[w - 1]) || text[w - 1] == '_' || text[w - 1] == '$')) w--;
            if (w < 2) return null;
            bool st = text[w - 1] == ':' && text[w - 2] == ':', ar = text[w - 1] == '>' && text[w - 2] == '-';
            if (!st && !ar) return null;
            var p = Around(text.Substring(0, w));
            if (p.T.Count < 2 || !Arrow(p.T, p.T.Count - 1)) return null;
            int s = Begin(p.T, p.T.Count - 2);
            if (s < 0) return null;
            var cls = Eval(p, s, p.T.Count - 1, 0);
            if (cls.Length == 0) return null;
            var first = p.T[s];
            bool own = cls.Equals(p.Class, StringComparison.OrdinalIgnoreCase);
            bool parent = first.Word("parent") && s == p.T.Count - 2;
            return (cls, st && !parent, own || parent, text.Substring(w, pos - w), w);
        }

        Place Around(string text)
        {
            var p = new Place { Text = text, T = PhpLexer.Cut(text) };
            var t = p.T;
            // open braces from the beginning to here: which belong to a class, which to a function
            var open = new Stack<(char kind, int at)>();
            int fnAt = -1;
            char next = ' ';
            string cls = "", parent = "";
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Kind == PhpTok.Name && !Arrow(t, i - 1))
                {
                    if ((t[i].Word("class") || t[i].Word("trait") || t[i].Word("interface") || t[i].Word("enum")) && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Name)
                    {
                        next = 'c';
                        cls = t[i + 1].Text;
                        parent = "";
                        for (int k = i + 2; k + 1 < t.Count && !Op(t, k, "{"); k++) if (t[k].Word("extends")) { parent = Short(t[k + 1].Text); break; }
                        i++;
                    }
                    else if (t[i].Word("function")) { fnAt = i; next = 'f'; }
                }
                else if (Op(t, i, ";") && next == 'f') next = ' ';
                else if (Op(t, i, "{")) { open.Push((next, next == 'f' ? fnAt : i)); if (next == 'c') { p.Class = cls; p.Parent = parent; } if (next == 'f') { p.FnOpen = fnAt; p.FnBody = i; } next = ' '; }
                else if (Op(t, i, "}") && open.Count > 0)
                {
                    var o = open.Pop();
                    if (o.kind == 'c') { p.Class = p.Parent = ""; }
                    if (o.kind == 'f') { p.FnOpen = p.FnBody = -1; var f = open.FirstOrDefault(x => x.kind == 'f'); if (f.kind == 'f') { p.FnOpen = f.at; p.FnBody = f.at; } }
                }
            }
            return p;
        }

        /// <summary>The first token of the chain that ends at e.</summary>
        static int Begin(List<PhpToken> t, int e)
        {
            int i = e;
            while (i >= 0)
            {
                if (Op(t, i, ")") || Op(t, i, "]"))
                {
                    i = Match(t, i, -1);
                    if (i < 0) return -1;
                    if (i > 0 && (t[i - 1].Kind == PhpTok.Name && !Regex.IsMatch(t[i - 1].Text, "^(?:if|while|return|echo|and|or|print|switch|elseif|foreach|for|match)$", RegexOptions.IgnoreCase) || t[i - 1].Kind == PhpTok.Var || Op(t, i - 1, ")") || Op(t, i - 1, "]"))) { i--; continue; }
                    return i;                             // (new Foo)->
                }
                if (t[i].Kind != PhpTok.Var && t[i].Kind != PhpTok.Name) return -1;
                if (Arrow(t, i - 1)) { i -= 2; continue; }
                return i > 0 && t[i - 1].Word("new") ? i - 1 : i;
            }
            return -1;
        }

        string Member(string cls, string name, char kind, Place p)
        {
            var m = Members(cls).FirstOrDefault(x => x.Kind == kind && string.Equals(x.Name, name, kind == 'm' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            return m == null ? "" : Clean(m.Type, cls);
        }

        /// <summary>From token a to b (not included): $x->y()->z.</summary>
        string Eval(Place p, int a, int b, int depth)
        {
            var t = p.T;
            if (depth > 8 || a >= b) return "";
            string cls;
            int i = a;
            if (Op(t, i, "(")) { int e = Match(t, i); cls = Eval(p, i + 1, Math.Min(e, b), depth + 1); i = e + 1; }
            else if (t[i].Word("new")) { if (i + 1 >= b || t[i + 1].Kind != PhpTok.Name) return ""; cls = Named(p, t[i + 1].Text); i += 2; if (Op(t, i, "(")) i = Match(t, i) + 1; }
            else if (t[i].Word("clone")) return Eval(p, i + 1, b, depth + 1);
            else if (t[i].Kind == PhpTok.Var) { cls = Variable(p, t[i].Text, i, depth + 1); i++; }
            else if (t[i].Kind == PhpTok.Name)
            {
                if (Op(t, i + 1, "(")) { cls = FunctionType(Short(t[i].Text)); i = Match(t, i + 1) + 1; }
                else { cls = Named(p, t[i].Text); i++; }
            }
            else return "";
            while (i < b)
            {
                if (cls.Length == 0) return "";
                if (Op(t, i, "[")) return "";                       // an element of an array: nobody says what it is
                if (!Arrow(t, i)) return Op(t, i, "??") || Op(t, i, "?") ? cls : "";
                if (i + 1 >= b) return cls;
                var n = t[i + 1];
                if (Op(t, i + 2, "(")) { cls = Member(cls, n.Text, 'm', p); i = Match(t, i + 2) + 1; }
                else { cls = Member(cls, n.Text.TrimStart('$'), 'p', p); i += 2; }
            }
            return cls;
        }

        static string Named(Place p, string n) => n.Equals("self", StringComparison.OrdinalIgnoreCase) || n.Equals("static", StringComparison.OrdinalIgnoreCase) ? p.Class : n.Equals("parent", StringComparison.OrdinalIgnoreCase) ? p.Parent : Short(n);

        string Variable(Place p, string name, int before, int depth)
        {
            if (name == "$this") return p.Class;
            if (depth > 8) return "";
            var t = p.T;
            int min = p.FnOpen >= 0 ? p.FnOpen : 0;
            // /** @var Foo $x */ anywhere in the function is a promise
            int from = t.Count > 0 ? t[min].Start : 0, to = before < t.Count ? t[before].Start : p.Text.Length;
            foreach (Match m in Regex.Matches(p.Text.Substring(from, to - from), @"@var\s+(?:(\S+)\s+" + Regex.Escape(name) + @"\b|" + Regex.Escape(name) + @"\s+([\w\\|?]+))"))
            { var x = Clean(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, p.Class); if (x.Length > 0) return x; }
            bool global = false;
            for (int i = before - 1; i >= min; i--)
            {
                if (t[i].Kind != PhpTok.Var || t[i].Text != name) continue;
                if (Op(t, i + 1, "=") && !Arrow(t, i - 1))
                {
                    int e = i + 2, d = 0;
                    while (e < before && !(d == 0 && (Op(t, e, ";") || Op(t, e, ",") || Op(t, e, ")")))) { if (Op(t, e, "(") || Op(t, e, "[") || Op(t, e, "{")) d++; else if (Op(t, e, ")") || Op(t, e, "]") || Op(t, e, "}")) d--; e++; }
                    if (e > i + 2 && e <= before) { var x = Eval(p, i + 2, e, depth + 1); if (x.Length > 0) return x; if (i + 2 < t.Count && !Op(t, i + 2, "null") && !t[i + 2].Word("null")) return ""; }
                    continue;
                }
                // a parameter, catch (Foo $e)
                var type = TypeBefore(t, i, min);
                if (type.Length > 0 && (Op(t, i - 1, "&") || t[i - 1].Kind == PhpTok.Name) && !t[i - 1].Word("as") && !t[i - 1].Word("global") && !t[i - 1].Word("return") && !t[i - 1].Word("echo") && !t[i - 1].Word("new") && !t[i - 1].Word("instanceof")) { var x = Clean(type, p.Class); if (x.Length > 0) return x; }
                for (int k = i - 1; k >= min && (Op(t, k, ",") || t[k].Kind == PhpTok.Var || t[k].Word("global")); k--) if (t[k].Word("global")) { global = true; break; }
                if (global) break;
            }
            if (p.FnOpen >= 0 && !global)
            {
                var x = Clean(DocType(Doc(p.Text, t[p.FnOpen].Start), "param", name), p.Class);
                return x;
            }
            return Clean(GlobalType(name), p.Class);
        }
    }
}
