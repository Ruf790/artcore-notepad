using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>One step of the plan of a query, in words. Level: 0 = fine, 1 = could be better, 2 = this is what takes the time.</summary>
    public sealed class ExplainStep
    {
        public string Table = "", Text = "";
        public int Level;
        public List<string> Notes = new List<string>();
        public long Rows;
    }

    /// <summary>An index that is missing: the command that makes it and why.</summary>
    public sealed class IndexTip
    {
        public string Table = "", Sql = "", Why = "";
        public List<string> Columns = new List<string>();
    }

    public sealed class ExplainResult
    {
        public List<ExplainStep> Steps = new List<ExplainStep>();
        public List<IndexTip> Tips = new List<IndexTip>();
        /// <summary>What in the text of the query keeps the server from using an index.</summary>
        public List<string> Remarks = new List<string>();
        public int Level => Steps.Count == 0 ? 0 : Steps.Max(s => s.Level);
        /// <summary>About how many rows are looked at in all.</summary>
        public double Work;
        public string Sql = "";
    }

    /// <summary>Why a query is slow: EXPLAIN of the server, read aloud, and what an index would change.</summary>
    public static class SqlExplain
    {
        public sealed class TableInfo
        {
            public string Name = "";
            public long Rows;
            public Dictionary<string, string> Columns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, List<string>> Keys = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>One column in one condition: "=" , "&lt;" (a range), "in".</summary>
        public sealed class Cond { public string Table = "", Column = "", Kind = ""; public bool Join; }

        /// <summary>One SELECT (UPDATE, DELETE) without those inside it.</summary>
        public sealed class Scope
        {
            /// <summary>Alias → table.</summary>
            public Dictionary<string, string> Tables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<Cond> Conds = new List<Cond>();
            public List<(string table, string column, bool desc)> Order = new List<(string, string, bool)>();
            public bool OrderWhole = true, Grouped, Or;
            public List<(string kind, string table, string column, string text)> Bad = new List<(string, string, string, string)>();
        }

        public static bool Can(string sql) => Regex.IsMatch(SqlText.Bare(sql).TrimStart(' ', '\r', '\n', '\t', '('), @"^(select|update|delete|insert|replace|with)\b", RegexOptions.IgnoreCase);

        // ------------------------------------------------------------------ the query out of PHP

        /// <summary>The query in the PHP string at this place, with something in place of the variables; "" = none there.</summary>
        public static string FromPhp(string text, int pos)
        {
            var all = PhpLexer.Cut(text);
            var strings = all.Where(t => t.Kind == PhpTok.String && t.Length > 0).ToList();
            int at = strings.FindIndex(t => pos >= t.Start && pos <= t.Start + t.Length);
            if (at < 0) return "";
            // all the pieces joined by "." to one text
            int Index(PhpToken t) => all.FindIndex(x => x.Start == t.Start && x.Length == t.Length && x.Kind == PhpTok.String);
            int i = Index(strings[at]), a = i, b = i;
            bool end(PhpToken t) => t.Is(";") || t.Is("=") || t.Is(".=") || t.Is(",") || t.Is("=>") || t.Is("{") || t.Is("}") || t.Word("return") || t.Word("echo") || t.Kind == PhpTok.Html;
            int depth = 0;
            while (a > 0)
            {
                var t = all[a - 1];
                if (t.Is(")") || t.Is("]")) depth++;
                else if (t.Is("(") || t.Is("[")) { if (depth == 0) break; depth--; }
                else if (depth == 0 && end(t)) break;
                a--;
            }
            depth = 0;
            while (b + 1 < all.Count)
            {
                var t = all[b + 1];
                if (t.Is("(") || t.Is("[")) depth++;
                else if (t.Is(")") || t.Is("]")) { if (depth == 0) break; depth--; }
                else if (depth == 0 && end(t)) break;
                b++;
            }
            var r = new StringBuilder();
            bool hole = false;
            depth = 0;
            for (int k = a; k <= b; k++)
            {
                var t = all[k];
                if (t.Is("(") || t.Is("[")) { depth++; hole = true; continue; }
                if (t.Is(")") || t.Is("]")) { depth--; continue; }
                if (depth > 0 || t.Is(".")) continue;
                if (t.Kind == PhpTok.String && t.Length == 0) continue;
                if (t.Kind != PhpTok.String) { hole = true; continue; }
                var s = Literal(text.Substring(t.Start, t.Length));
                if (hole) { Hole(r, s); hole = false; }
                r.Append(s);
                while (k + 1 <= b && all[k + 1].Start < t.Start + t.Length) k++;
            }
            if (hole) Hole(r, "");
            var q = Fill(r.ToString());
            return Can(q) ? q : "";
        }

        /// <summary>A variable between two pieces: a prefix of a table disappears, a value becomes 1.</summary>
        static void Hole(StringBuilder r, string next)
        {
            if (next.Length > 0 && (char.IsLetter(next[0]) || next[0] == '_')) return;
            r.Append('1');
        }

        internal static string Literal(string s)
        {
            if (s.StartsWith("<<<", StringComparison.Ordinal)) { int a = s.IndexOf('\n') + 1, b = s.LastIndexOf('\n'); return Vars(b > a ? s.Substring(a, b - a) : ""); }
            if (s.Length < 2) return "";
            var t = s.Substring(1, s.Length - 2);
            if (s[0] == '\'') return t.Replace("\\'", "'").Replace("\\\\", "\\");
            return Regex.Replace(Vars(t), @"\\([nrt""$])", m => m.Groups[1].Value == "n" || m.Groups[1].Value == "r" || m.Groups[1].Value == "t" ? " " : m.Groups[1].Value);
        }

        internal static string Vars(string t) => Regex.Replace(t, @"(?<!\\)(?:\{\$(?:[^{}]|\{[^{}]*\})*\}|\$\{\w+\}|\$[A-Za-z_]\w*(?:->\w+|\[[^\]]*\])?)(?<n>[A-Za-z_])?", m => m.Groups["n"].Success ? m.Groups["n"].Value : "1");

        /// <summary>? and :name of a prepared query become a value: EXPLAIN needs one.</summary>
        public static string Fill(string sql)
        {
            var b = new StringBuilder();
            for (int i = 0; i < sql.Length;)
            {
                int a = i;
                if (SqlText.Skip(sql, ref i)) { b.Append(sql, a, i - a); continue; }
                if (sql[i] == '?') { b.Append('1'); i++; continue; }
                if (sql[i] == ':' && i + 1 < sql.Length && (char.IsLetter(sql[i + 1]) || sql[i + 1] == '_') && (i == 0 || sql[i - 1] != ':')) { b.Append('1'); i++; while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_')) i++; continue; }
                b.Append(sql[i++]);
            }
            return b.ToString();
        }

        // ------------------------------------------------------------------ the text of the query

        sealed class Tok { public string T = ""; public char K; /* n = name, s = string, d = number, o = sign, q = a query in brackets */ public bool Is(string w) => K != 's' && string.Equals(T, w, StringComparison.OrdinalIgnoreCase); public bool Word(params string[] w) => K == 'n' && w.Contains(T.ToLowerInvariant()); public bool Quoted; }

        static List<Tok> Cut(string s)
        {
            var r = new List<Tok>();
            for (int i = 0; i < s.Length;)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                int a = i;
                if (c == '\'' || c == '"' || c == '`') { SqlText.Skip(s, ref i); r.Add(new Tok { K = c == '`' ? 'n' : 's', Quoted = c == '`', T = i - a >= 2 ? s.Substring(a + 1, i - a - 2) : "" }); continue; }
                if (SqlText.Skip(s, ref i)) continue;
                if (char.IsDigit(c)) { while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.')) i++; r.Add(new Tok { K = 'd', T = s.Substring(a, i - a) }); continue; }
                if (char.IsLetter(c) || c == '_' || c == '@') { while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '@' || s[i] == '$')) i++; r.Add(new Tok { K = 'n', T = s.Substring(a, i - a) }); continue; }
                foreach (var op in new[] { "<=>", "<=", ">=", "<>", "!=", "||", "&&" }) if (string.CompareOrdinal(s, i, op, 0, op.Length) == 0) { i += op.Length; r.Add(new Tok { K = 'o', T = op }); goto next; }
                r.Add(new Tok { K = 'o', T = c.ToString() });
                i++;
                next:;
            }
            return r;
        }

        static readonly string[] Parts = { "select", "from", "where", "group", "having", "order", "limit", "set", "values", "union", "for", "window", "procedure", "into", "on" };

        public static List<Scope> Parse(string sql)
        {
            var r = new List<Scope>();
            Queries(Cut(sql), r);
            return r;
        }

        static int Close(List<Tok> t, int i) { int d = 0; for (; i < t.Count; i++) { if (t[i].T == "(" && t[i].K == 'o') d++; else if (t[i].T == ")" && t[i].K == 'o' && --d == 0) return i; } return t.Count - 1; }

        static void Queries(List<Tok> t, List<Scope> all)
        {
            // inner queries on their own; in the outer one a single sign stays
            var l = new List<Tok>();
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].K == 'o' && t[i].T == "(" && i + 1 < t.Count && t[i + 1].Word("select", "with"))
                {
                    int e = Close(t, i);
                    Queries(t.GetRange(i + 1, Math.Max(0, e - i - 1)), all);
                    l.Add(new Tok { K = 'q', T = "()" });
                    i = e;
                }
                else l.Add(t[i]);
            }
            int from = 0, depth = 0;
            for (int i = 0; i <= l.Count; i++)
            {
                if (i < l.Count) { if (l[i].T == "(" && l[i].K == 'o') depth++; else if (l[i].T == ")" && l[i].K == 'o') depth--; }
                if (i == l.Count || depth == 0 && l[i].Word("union", "intersect", "except")) { var s = One(l.GetRange(from, i - from)); if (s.Tables.Count > 0) all.Add(s); from = i + 1; }
            }
        }

        static Scope One(List<Tok> t)
        {
            var s = new Scope();
            // the parts of the query: where each begins, on the outer level
            var at = new List<(string word, int i)>();
            int depth = 0;
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].K == 'o' && t[i].T == "(") depth++;
                else if (t[i].K == 'o' && t[i].T == ")") depth--;
                else if (depth == 0 && t[i].K == 'n' && !t[i].Quoted && Parts.Contains(t[i].T.ToLowerInvariant()) && t[i].T.ToLowerInvariant() != "on" && !(i > 0 && t[i - 1].T == ".")) at.Add((t[i].T.ToLowerInvariant(), i));
                else if (i == 0 && t[i].Word("update")) at.Add(("from", 0));
            }
            List<Tok> part(string w) { int k = at.FindIndex(x => x.word == w); if (k < 0) return new List<Tok>(); int a = at[k].i + 1, b = k + 1 < at.Count ? at[k + 1].i : t.Count; return t.GetRange(a, Math.Max(0, b - a)); }

            // tables, with the conditions of JOIN … ON
            var f = part("from");
            var ons = new List<List<Tok>>();
            bool first = true;
            for (int i = 0; i < f.Count; i++)
            {
                if (f[i].Word("on"))
                {
                    int a = i + 1, d = 0, b = a;
                    for (; b < f.Count; b++)
                    {
                        if (f[b].T == "(" && f[b].K == 'o') d++;
                        else if (f[b].T == ")" && f[b].K == 'o') { if (d == 0) break; d--; }
                        else if (d == 0 && (f[b].Word("join", "left", "right", "inner", "cross", "straight_join", "natural") && !(b + 1 < f.Count && f[b + 1].T == "(") || f[b].K == 'o' && f[b].T == ",")) break;
                    }
                    ons.Add(f.GetRange(a, b - a));
                    i = b - 1;
                    continue;
                }
                if (f[i].Word("join", "straight_join") || f[i].K == 'o' && (f[i].T == "," || f[i].T == "(")) { first = true; continue; }
                if (f[i].Word("left", "right", "inner", "outer", "cross", "natural", "low_priority", "ignore", "lateral")) continue;
                if (f[i].Word("use", "force", "ignore", "using")) { while (i + 1 < f.Count && f[i].T != ")") i++; continue; }
                if (!first) continue;
                string table = "", alias;
                if (f[i].K == 'n') { table = f[i].T; while (i + 2 < f.Count && f[i + 1].T == "." && f[i + 2].K == 'n') { i += 2; table = f[i].T; } }
                else if (f[i].K != 'q') continue;
                alias = table;
                if (i + 1 < f.Count && f[i + 1].Word("as")) i++;
                if (i + 1 < f.Count && f[i + 1].K == 'n' && !f[i + 1].Word("on", "join", "left", "right", "inner", "outer", "cross", "natural", "straight_join", "use", "force", "ignore", "using", "partition", "set")) alias = f[++i].T;
                if (alias.Length > 0 && !s.Tables.ContainsKey(alias)) s.Tables[alias] = table;
                first = false;
            }

            foreach (var o in ons) And(s, o, true);
            And(s, part("where"), false);
            var g = part("group");
            s.Grouped = g.Count > 0;
            var ord = part("order");
            if (ord.Count == 0 && g.Count > 0) ord = g;
            if (ord.Count > 0 && ord[0].Word("by")) ord.RemoveAt(0);
            foreach (var x in Split(ord, ","))
            {
                var y = x;
                bool desc = y.Count > 0 && y[y.Count - 1].Word("desc");
                if (y.Count > 0 && y[y.Count - 1].Word("asc", "desc")) y = y.GetRange(0, y.Count - 1);
                var c = Column(y);
                if (c == null) { s.OrderWhole = false; if (y.Count >= 3 && y[0].Word("rand") || y.Count > 0 && y[0].Word("rand")) s.Bad.Add(("rand", "", "", "")); }
                else s.Order.Add((c.Value.table, c.Value.column, desc));
            }
            return s;
        }

        static List<List<Tok>> Split(List<Tok> t, params string[] by)
        {
            var r = new List<List<Tok>>();
            var now = new List<Tok>();
            int d = 0; bool between = false;
            foreach (var x in t)
            {
                if (x.K == 'o' && x.T == "(") d++;
                else if (x.K == 'o' && x.T == ")") d--;
                if (d == 0 && x.Word("between")) between = true;
                if (d == 0 && x.K != 's' && !x.Quoted && by.Contains(x.T.ToLowerInvariant())) { if (between && x.Word("and")) { between = false; now.Add(x); continue; } r.Add(now); now = new List<Tok>(); continue; }
                now.Add(x);
            }
            if (now.Count > 0 || r.Count > 0) r.Add(now);
            return r;
        }

        static (string table, string column)? Column(List<Tok> t) =>
            t.Count == 1 && t[0].K == 'n' && !(t[0].Word("null", "true", "false", "current_timestamp") && !t[0].Quoted) && t[0].T[0] != '@' ? ("", t[0].T) :
            t.Count == 3 && t[0].K == 'n' && t[1].T == "." && t[2].K == 'n' ? (t[0].T, t[2].T) :
            t.Count == 5 && t[1].T == "." && t[3].T == "." && t[4].K == 'n' ? (t[2].T, t[4].T) : ((string, string)?)null;

        static void And(Scope s, List<Tok> t, bool join)
        {
            if (t.Count == 0) return;
            while (t.Count > 2 && t[0].T == "(" && t[0].K == 'o' && Close(t, 0) == t.Count - 1) t = t.GetRange(1, t.Count - 2);
            var parts = Split(t, "and", "&&");
            if (parts.Count > 1) { foreach (var p in parts) And(s, p, join); return; }
            if (Split(t, "or", "||").Count > 1) { s.Or = true; return; }
            if (t[0].Word("not")) return;
            int op = -1, d = 0;
            for (int i = 0; i < t.Count && op < 0; i++)
            {
                if (t[i].K == 'o' && t[i].T == "(") d++;
                else if (t[i].K == 'o' && t[i].T == ")") d--;
                else if (d == 0 && (t[i].K == 'o' && Regex.IsMatch(t[i].T, "^(=|<=>|<|>|<=|>=|<>|!=)$") || t[i].Word("in", "like", "between", "is", "not", "regexp", "rlike"))) op = i;
            }
            if (op <= 0) return;
            List<Tok> l = t.GetRange(0, op), r = t.GetRange(op + 1, t.Count - op - 1);
            var w = t[op].T.ToLowerInvariant();
            if (w == "not" || w == "<>" || w == "!=") return;
            var a = Column(l); var b = Column(r);
            string text() => string.Join(" ", t.Select(x => x.K == 's' ? "'" + x.T + "'" : x.T)).Replace(" . ", ".").Replace(" ( ", "(").Replace(" )", ")");
            if (w == "regexp" || w == "rlike") { if (a != null) s.Bad.Add(("regexp", a.Value.table, a.Value.column, text())); return; }
            if (w == "like")
            {
                if (a == null) return;
                if (r.Count > 0 && r[0].K == 's' && (r[0].T.StartsWith("%") || r[0].T.StartsWith("_"))) s.Bad.Add(("like", a.Value.table, a.Value.column, text()));
                else s.Conds.Add(new Cond { Table = a.Value.table, Column = a.Value.column, Kind = "<" });
                return;
            }
            if (w == "is") { if (a != null && r.Count == 1) s.Conds.Add(new Cond { Table = a.Value.table, Column = a.Value.column, Kind = "=" }); return; }
            var kind = w == "=" || w == "<=>" ? "=" : w == "in" ? "in" : "<";
            if (a == null && b == null || a == null && w != "=" )
            {
                // a column inside a function or a sum on the left side
                if (b != null && w != "=") { s.Conds.Add(new Cond { Table = b.Value.table, Column = b.Value.column, Kind = kind }); return; }
                var c = Enumerable.Range(0, l.Count).Where(i => l[i].K == 'n' && !(i + 1 < l.Count && l[i + 1].T == "(") && !(i + 1 < l.Count && l[i + 1].T == ".") && !l[i].Word("interval", "day", "hour", "minute", "month", "year", "as", "null", "from")).Select(i => (i > 1 && l[i - 1].T == "." ? l[i - 2].T : "", l[i].T)).ToList();
                if (l.Count > 1 && c.Count > 0) s.Bad.Add(("function", c[0].Item1, c[0].Item2, text()));
                return;
            }
            if (a != null && b != null) { s.Conds.Add(new Cond { Table = a.Value.table, Column = a.Value.column, Kind = kind, Join = true }); s.Conds.Add(new Cond { Table = b.Value.table, Column = b.Value.column, Kind = kind, Join = true }); return; }
            var one = (a ?? b)!.Value;
            s.Conds.Add(new Cond { Table = one.table, Column = one.column, Kind = kind });
            var other = a != null ? r : l;
            if (other.Count == 1 && other[0].K == 'd') s.Bad.Add(("number", one.table, one.column, text()));
        }

        // ------------------------------------------------------------------ with the server

        static string Cell(DbResult r, int row, string col) { int i = r.Columns.FindIndex(c => string.Equals(c.Name, col, StringComparison.OrdinalIgnoreCase)); return i < 0 ? "" : r.Rows[row][i] is byte[] b ? Encoding.UTF8.GetString(b) : r.Rows[row][i] as string ?? ""; }

        public static TableInfo Info(MySqlClient c, string table)
        {
            var t = new TableInfo { Name = table };
            var r = c.Query("SHOW TABLE STATUS WHERE Name = " + SqlText.Value(table), 5)[0];
            if (r.Rows.Count == 0) return t;
            long.TryParse(Cell(r, 0, "Rows"), out t.Rows);
            r = c.Query("SHOW COLUMNS FROM " + SqlText.Name(table), 5000)[0];
            for (int i = 0; i < r.Rows.Count; i++) t.Columns[Cell(r, i, "Field")] = Cell(r, i, "Type").ToLowerInvariant();
            r = c.Query("SHOW KEYS FROM " + SqlText.Name(table), 5000)[0];
            for (int i = 0; i < r.Rows.Count; i++)
            {
                if (!Cell(r, i, "Index_type").Contains("TREE")) continue;
                var k = Cell(r, i, "Key_name");
                if (!t.Keys.TryGetValue(k, out var l)) t.Keys[k] = l = new List<string>();
                l.Add(Cell(r, i, "Column_name"));
            }
            return t;
        }

        public static ExplainResult Run(MySqlClient c, string sql)
        {
            sql = Fill(sql.Trim().TrimEnd(';'));
            var plan = c.Query("EXPLAIN " + sql, 1000)[0];
            var scopes = Parse(sql);
            var info = new Dictionary<string, TableInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in scopes.SelectMany(s => s.Tables.Values).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                try { info[n] = Info(c, n); } catch (DbException) when (c.Connected) { }
            return Read(plan, scopes, info, sql);
        }

        public static ExplainResult Read(DbResult plan, List<Scope> scopes, Dictionary<string, TableInfo> info, string sql)
        {
            var res = new ExplainResult { Sql = sql };
            string n(long x) => x.ToString("N0", Loc.Culture);
            var work = new Dictionary<string, double>();
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                string type = Cell(plan, i, "type").ToLowerInvariant(), extra = Cell(plan, i, "Extra"), key = Cell(plan, i, "key"), alias = Cell(plan, i, "table"), id = Cell(plan, i, "id"), sel = Cell(plan, i, "select_type");
                long.TryParse(Cell(plan, i, "rows"), out long rows);
                var name = scopes.Select(s => s.Tables.TryGetValue(alias, out var x) ? x : "").FirstOrDefault(x => x.Length > 0) ?? alias;
                info.TryGetValue(name, out var t);
                var step = new ExplainStep { Table = name.Length > 0 && name != alias && alias.Length > 0 && alias[0] != '<' ? name + " (" + alias + ")" : alias.StartsWith("<", StringComparison.Ordinal) ? Loc.T("ex.temp") : name, Rows = rows };
                long most = t != null && t.Rows > rows ? t.Rows : rows;
                if (type.Length == 0)
                {
                    step.Text = extra.IndexOf("Impossible", StringComparison.OrdinalIgnoreCase) >= 0 ? Loc.T("ex.never") : extra.IndexOf("no matching row", StringComparison.OrdinalIgnoreCase) >= 0 ? Loc.T("ex.noRow") : extra.IndexOf("optimized away", StringComparison.OrdinalIgnoreCase) >= 0 ? Loc.T("ex.away") : extra.IndexOf("No tables", StringComparison.OrdinalIgnoreCase) >= 0 ? Loc.T("ex.noTables") : sel.IndexOf("UNION RESULT", StringComparison.OrdinalIgnoreCase) >= 0 ? Loc.T("ex.union") : extra.Length > 0 ? extra : sel;
                    res.Steps.Add(step);
                    continue;
                }
                if (sel.IndexOf("UNION RESULT", StringComparison.OrdinalIgnoreCase) >= 0) { step.Text = Loc.T("ex.union"); res.Steps.Add(step); continue; }
                work.TryGetValue(id, out var before);
                bool joined = before > 0;
                work[id] = (before > 0 ? before : 1) * Math.Max(1, rows);
                bool temp = alias.StartsWith("<", StringComparison.Ordinal);
                switch (type)
                {
                    case "system": case "const": step.Text = Loc.T("ex.const"); break;
                    case "eq_ref": step.Text = Loc.T("ex.eqRef", key); break;
                    case "ref": case "ref_or_null": case "unique_subquery": case "index_subquery": step.Text = Loc.T(joined ? "ex.refJoin" : "ex.ref", key, n(rows)); step.Level = rows > 20000 ? 1 : 0; break;
                    case "fulltext": step.Text = Loc.T("ex.fulltext", key); break;
                    case "index_merge": step.Text = Loc.T("ex.merge", key, n(rows)); step.Level = 1; break;
                    case "range": step.Text = Loc.T("ex.range", key, n(rows)); step.Level = rows > 50000 ? 1 : 0; break;
                    case "index": step.Text = Loc.T(rows > 2000 || extra.Contains("filesort") ? "ex.index" : "ex.indexFirst", key, n(rows)); step.Level = most > 5000 && rows > 2000 ? joined || key == "PRIMARY" ? 2 : 1 : 0; break;
                    case "all": step.Text = Loc.T(temp ? "ex.allTemp" : rows <= 1000 ? "ex.small" : "ex.all", n(rows)); step.Level = temp ? (rows > 10000 ? 1 : 0) : rows > 1000 ? 2 : 0; break;
                    default: step.Text = type + " " + key; break;
                }
                if (extra.IndexOf("join buffer", StringComparison.OrdinalIgnoreCase) >= 0 && type != "eq_ref" && type != "ref") { step.Notes.Add(Loc.T("ex.joinAll")); if (rows > 200) step.Level = 2; }
                if (extra.IndexOf("Using filesort", StringComparison.OrdinalIgnoreCase) >= 0) { step.Notes.Add(Loc.T("ex.sort")); if (rows > 1000) step.Level = Math.Max(step.Level, 1); }
                if (extra.IndexOf("Using temporary", StringComparison.OrdinalIgnoreCase) >= 0) { step.Notes.Add(Loc.T("ex.temporary")); if (rows > 1000) step.Level = Math.Max(step.Level, 1); }
                if (Regex.IsMatch(extra, @"Using index(;|$)", RegexOptions.IgnoreCase)) step.Notes.Add(Loc.T("ex.covering"));
                if (sel.IndexOf("DEPENDENT", StringComparison.OrdinalIgnoreCase) >= 0) { step.Notes.Add(Loc.T("ex.dependent")); step.Level = Math.Max(step.Level, rows > 100 ? 2 : 1); }
                res.Steps.Add(step);
            }
            res.Work = work.Values.Sum();
            foreach (var s in scopes) Advise(s, info, res, plan);
            return res;
        }

        static string Owner(Scope s, Dictionary<string, TableInfo> info, string alias, string column)
        {
            if (alias.Length > 0) return s.Tables.ContainsKey(alias) ? alias : "";
            var l = s.Tables.Where(t => info.TryGetValue(t.Value, out var i) && i.Columns.ContainsKey(column)).Select(t => t.Key).ToList();
            return l.Count == 1 ? l[0] : "";
        }

        static void Advise(Scope s, Dictionary<string, TableInfo> info, ExplainResult res, DbResult plan)
        {
            var numbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in s.Bad)
            {
                if (b.kind == "rand") { res.Remarks.Add(Loc.T("ex.rand")); continue; }
                var a = Owner(s, info, b.table, b.column);
                if (a.Length == 0 || !info.TryGetValue(s.Tables[a], out var t) || !t.Columns.TryGetValue(b.column, out var type)) continue;
                if (b.kind == "number")
                {
                    // WHERE username = 5: every value of the column is turned into a number first
                    if (Regex.IsMatch(type, "char|text|enum|set") && numbers.Add(b.column)) res.Remarks.Add(Loc.T("ex.number", b.text, b.column));
                    continue;
                }
                if (t.Rows < 1000) continue;
                res.Remarks.Add(Loc.T(b.kind == "like" ? "ex.like" : b.kind == "regexp" ? "ex.regexp" : "ex.function", b.text, b.column));
            }
            if (s.Or && res.Level > 0) res.Remarks.Add(Loc.T("ex.or"));
            foreach (var x in s.Tables)
            {
                if (!info.TryGetValue(x.Value, out var t) || t.Rows < 1000) continue;
                int row = -1;
                for (int i = 0; i < plan.Rows.Count; i++) if (string.Equals(Cell(plan, i, "table"), x.Key, StringComparison.OrdinalIgnoreCase)) { row = i; break; }
                if (row < 0) continue;
                string type = Cell(plan, row, "type").ToLowerInvariant(), extra = Cell(plan, row, "Extra");
                long.TryParse(Cell(plan, row, "rows"), out var rows);
                bool sort = extra.IndexOf("filesort", StringComparison.OrdinalIgnoreCase) >= 0 || extra.IndexOf("temporary", StringComparison.OrdinalIgnoreCase) >= 0;
                if (type == "const" || type == "system" || type == "eq_ref" || type == "fulltext" || rows < 500 && type != "index" || type != "all" && type != "index" && type != "index_merge" && rows < 5000 && !sort) continue;
                bool mine(string a, string c) => Owner(s, info, a, c) == x.Key && t.Columns.ContainsKey(c);
                // a table that is read first is not reached through the condition of the JOIN
                bool firstTable = row == 0;
                var conds = s.Conds.Where(c => mine(c.Table, c.Column) && !(c.Join && firstTable && s.Tables.Count > 1)).ToList();
                List<string> dis(IEnumerable<Cond> c) => c.Select(y => y.Column).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                // what is equal to a value stands before what is equal to a column of another table
                var cols = dis(conds.Where(c => c.Kind == "=").OrderBy(c => c.Join));
                var ins = dis(conds.Where(c => c.Kind == "in")).Where(c => !cols.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
                var range = dis(conds.Where(c => c.Kind == "<")).Where(c => !cols.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
                var order = s.Order.Where(o => mine(o.table, o.column)).Select(o => o.column).Distinct(StringComparer.OrdinalIgnoreCase).Where(c => !cols.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
                bool sorts = s.OrderWhole && s.Order.Count > 0 && s.Order.All(o => mine(o.table, o.column)) && (firstTable || s.Tables.Count == 1) && (s.Order.All(o => o.desc) || s.Order.All(o => !o.desc));
                if (s.Or && cols.Count == 0) continue;
                bool bySort = false;
                if (sorts && ins.Count == 0 && range.All(c => order.Count > 0 && string.Equals(c, order[0], StringComparison.OrdinalIgnoreCase))) { bySort = order.Count > 0 && sort; cols.AddRange(order); }
                else if (ins.Count > 0) cols.Add(ins[0]);
                else if (range.Count > 0) cols.Add(range[0]);
                cols = cols.Take(4).ToList();
                // read first only because the others cannot reach it: with an index on the column of the JOIN the server may begin with the filtered table
                if (cols.Count == 0 && firstTable && s.Conds.Any(c => !c.Join && !mine(c.Table, c.Column))) cols = dis(s.Conds.Where(c => c.Join && c.Kind == "=" && mine(c.Table, c.Column))).Take(1).ToList();
                if (cols.Count == 0) continue;
                // the key of InnoDB stands at the end of every index by itself
                if (t.Keys.TryGetValue("PRIMARY", out var pk) && cols.Count > 1 && pk.Count == 1 && string.Equals(pk[0], cols[cols.Count - 1], StringComparison.OrdinalIgnoreCase)) cols.RemoveAt(cols.Count - 1);
                if (t.Keys.Values.Any(k => k.Count >= cols.Count && cols.Select((c, i) => string.Equals(c, k[i], StringComparison.OrdinalIgnoreCase)).All(y => y))) { if (type == "all" && !numbers.Contains(cols[0])) res.Remarks.Add(Loc.T("ex.unused", x.Value, string.Join(", ", cols))); continue; }
                if (res.Tips.Any(y => y.Table == x.Value && y.Columns.SequenceEqual(cols, StringComparer.OrdinalIgnoreCase))) continue;
                // long texts cannot be in an index whole
                string part(string c) => Regex.IsMatch(t.Columns[c], "text|blob") ? SqlText.Name(c) + "(100)" : SqlText.Name(c);
                var name = Regex.Replace(string.Join("_", cols), @"[^\p{L}\p{N}_]", "");
                if (name.Length > 50) name = name.Substring(0, 50);
                while (t.Keys.ContainsKey(name)) name += "_2";
                res.Tips.Add(new IndexTip { Table = x.Value, Columns = cols, Sql = "ALTER TABLE " + SqlText.Name(x.Value) + " ADD INDEX " + SqlText.Name(name) + " (" + string.Join(", ", cols.Select(part)) + ")", Why = Loc.T(bySort ? "ex.tipSort" : "ex.tip", string.Join(", ", cols), n_(rows)) });
            }
        }

        static string n_(long x) => x.ToString("N0", Loc.Culture);
    }
}
