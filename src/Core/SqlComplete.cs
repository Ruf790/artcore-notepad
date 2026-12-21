using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>The tables of a database with their columns, for the hints while typing.</summary>
    public sealed class DbSchema
    {
        public string Database = "";
        public readonly Dictionary<string, List<string>> Tables = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>"mybb_" when most of the tables begin with it: the code writes TABLE_PREFIX."users".</summary>
        public string Prefix = "";
        public DateTime Read = DateTime.UtcNow;

        public static DbSchema Load(MySqlClient c, string database)
        {
            var s = new DbSchema { Database = database };
            var r = c.Query("SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = " + SqlText.Value(database, c.NoBackslash) + " ORDER BY TABLE_NAME, ORDINAL_POSITION", 200000)[0];
            foreach (var row in r.Rows)
            {
                string t = Str(row[0]), col = Str(row[1]);
                if (!s.Tables.TryGetValue(t, out var l)) s.Tables[t] = l = new List<string>();
                l.Add(col);
            }
            s.FindPrefix();
            return s;
        }

        static string Str(object? o) => o is byte[] b ? Encoding.UTF8.GetString(b) : o as string ?? "";

        public void FindPrefix()
        {
            var best = Tables.Keys.Select(t => Regex.Match(t, @"^[A-Za-z0-9]+_").Value).Where(p => p.Length > 0).GroupBy(p => p, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
            Prefix = best != null && best.Count() >= 3 && best.Count() * 10 >= Tables.Count * 6 ? best.Key : "";
        }

        /// <summary>The table of a name in the code: as it is, or with the prefix in front.</summary>
        public string? Table(string name)
        {
            name = name.Trim('`');
            if (Tables.ContainsKey(name)) return Tables.Keys.First(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            if (Prefix.Length > 0 && Tables.ContainsKey(Prefix + name)) return Tables.Keys.First(k => string.Equals(k, Prefix + name, StringComparison.OrdinalIgnoreCase));
            return null;
        }

        public IEnumerable<string> Names(bool withoutPrefix) => withoutPrefix && Prefix.Length > 0
            ? Tables.Keys.Where(t => t.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)).Select(t => t.Substring(Prefix.Length))
            : Tables.Keys;
    }

    /// <summary>What may stand at the cursor in a query.</summary>
    public sealed class SqlSpot
    {
        /// <summary>"table" or "column".</summary>
        public string Kind = "";
        /// <summary>The word being typed.</summary>
        public string Prefix = "";
        /// <summary>Table names without the prefix of the database (after TABLE_PREFIX, in $db->simple_select).</summary>
        public bool Short;
        /// <summary>Columns: of these tables (names or aliases as written); empty = of all the tables of the query.</summary>
        public string Of = "";
        /// <summary>The tables of the query: alias → name.</summary>
        public Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Names of tables and columns while a query is typed, in a .sql file or in a string of PHP.</summary>
    public static class SqlComplete
    {
        static readonly HashSet<string> NotAlias = new HashSet<string>("where on join left right inner outer cross natural straight_join set values value select order group limit having using as union for into partition use force ignore lock when".Split(' '), StringComparer.OrdinalIgnoreCase);
        static readonly Regex Ident = new Regex(@"(?:`(?:[^`]|``)*`?|[\p{L}\p{N}_$]+)$", RegexOptions.CultureInvariant);

        /// <summary>The text with the strings of SQL made into "''" and the remarks taken away; null = the end is inside a string.</summary>
        static string? Plain(string sql)
        {
            var b = new StringBuilder();
            for (int i = 0; i < sql.Length;)
            {
                char c = sql[i];
                if (c == '\'' || c == '"')
                {
                    int a = i;
                    i++;
                    while (i < sql.Length && sql[i] != c) i += sql[i] == '\\' ? 2 : 1;
                    if (i >= sql.Length) return null;
                    i++;
                    if (i < sql.Length && sql[i] == c) { i++; while (i < sql.Length && sql[i] != c) i += sql[i] == '\\' ? 2 : 1; if (i >= sql.Length) return null; i++; }
                    b.Append("''");
                    continue;
                }
                if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-' || c == '#') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { int e = sql.IndexOf("*/", i + 2, StringComparison.Ordinal); if (e < 0) return null; i = e + 2; continue; }
                b.Append(c);
                i++;
            }
            return b.ToString();
        }

        static List<string> Words(string s) => Regex.Matches(s, @"`(?:[^`]|``)*`|[\p{L}\p{N}_$]+|[^\s\w]").Cast<Match>().Select(m => m.Value).ToList();
        static bool Is(string w, params string[] any) => any.Any(a => string.Equals(w, a, StringComparison.OrdinalIgnoreCase));
        static string Bare(string w) => w.StartsWith("`") ? w.Trim('`').Replace("``", "`") : w;

        /// <summary>FROM a, b AS x JOIN c y: alias → table.</summary>
        public static Dictionary<string, string> Aliases(string sql)
        {
            var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var w = Words(Plain(sql) ?? sql);
            for (int i = 0; i < w.Count; i++)
            {
                if (!Is(w[i], "from", "join", "update", "into", "table", "straight_join")) continue;
                bool list = Is(w[i], "from", "update");
                for (int k = i + 1; k < w.Count;)
                {
                    if (w[k] == "(") break;
                    if (!Regex.IsMatch(w[k], @"^(`|[\p{L}_])") || NotAlias.Contains(w[k]) && !w[k].StartsWith("`")) break;
                    var t = Bare(w[k]);
                    k++;
                    if (k + 1 < w.Count && w[k] == "." ) { t = Bare(w[k + 1]); k += 2; }
                    var alias = t;
                    if (k < w.Count && Is(w[k], "as")) k++;
                    if (k < w.Count && Regex.IsMatch(w[k], @"^(`|[\p{L}_])") && !(NotAlias.Contains(w[k]) && !w[k].StartsWith("`"))) { alias = Bare(w[k]); k++; }
                    r[alias] = t;
                    if (!r.ContainsKey(t)) r[t] = t;
                    if (list && k < w.Count && w[k] == ",") { k++; continue; }
                    break;
                }
            }
            return r;
        }

        /// <summary>before = the query up to the cursor, after = its rest.</summary>
        public static SqlSpot? At(string before, string after)
        {
            var plain = Plain(before);
            if (plain == null) return null;                       // inside a value
            var m = Ident.Match(plain);
            var prefix = m.Value;
            var rest = plain.Substring(0, plain.Length - prefix.Length);
            var spot = new SqlSpot { Prefix = prefix.TrimStart('`'), Aliases = Aliases(before + " " + after) };
            if (prefix.StartsWith("$") || prefix.Length > 0 && char.IsDigit(prefix[0])) return null;
            var t = rest.TrimEnd();
            if (rest.EndsWith("."))
            {
                var q = Ident.Match(rest.Substring(0, rest.Length - 1));
                if (!q.Success || q.Length == 0) return null;
                spot.Kind = "column";
                spot.Of = Bare(q.Value);
                return spot;
            }
            var w = Words(t);
            if (w.Count == 0) return null;
            var last = w[w.Count - 1];
            if (Is(last, "from", "join", "into", "update", "table", "truncate", "describe", "straight_join")) { spot.Kind = "table"; return spot; }
            // the clause that the cursor stands in
            int k = w.FindLastIndex(x => Is(x, "select", "from", "where", "join", "on", "set", "by", "having", "values", "into", "update", "limit", "using", "and", "or", "not", "when", "then", "else", "in", "like", "between", "is", "distinct", "delete"));
            var clause = k < 0 ? "" : w[k].ToLowerInvariant();
            if (last == "," && clause == "from") { spot.Kind = "table"; return spot; }
            if (last == "(" && w.Count >= 3 && Is(w[w.Count - 3], "into")) { spot.Kind = "column"; spot.Of = Bare(w[w.Count - 2]); return spot; }
            if (last == "," && clause == "into") { int o = w.LastIndexOf("("); if (o >= 2 && Is(w[o - 2], "into")) { spot.Kind = "column"; spot.Of = Bare(w[o - 1]); return spot; } return null; }
            bool sign = Regex.IsMatch(last, @"^[=<>!(,+\-*/%]$");
            if (k == w.Count - 1 && clause != "limit" && clause != "values" && clause != "into" && clause != "from" || sign && clause.Length > 0 && clause != "limit" && clause != "values" && clause != "from")
            {
                spot.Kind = "column";
                return spot;
            }
            return null;
        }

        static readonly HashSet<string> MyBB = new HashSet<string>("simple_select delete_query update_query insert_query replace_query insert_query_multiple".Split(' '), StringComparer.OrdinalIgnoreCase);

        /// <summary>The tokens that are not inside a "string" (its variables), without the empty pieces.</summary>
        static List<PhpToken> Outer(string text)
        {
            var r = new List<PhpToken>();
            int end = -1;
            foreach (var t in PhpLexer.Cut(text))
            {
                if (t.Start < end || t.Kind == PhpTok.String && t.Length == 0) continue;
                r.Add(t);
                if (t.Kind == PhpTok.String) end = t.Start + t.Length;
            }
            return r;
        }

        /// <summary>A string of PHP at the cursor that is a query, or a part of $db->simple_select(…).</summary>
        public static SqlSpot? InPhp(string text, int pos)
        {
            var all = Outer(text);
            int si = all.FindIndex(x => x.Kind == PhpTok.String && pos > x.Start && pos <= x.Start + x.Length);
            if (si < 0) return null;
            var s = all[si];
            char q = text[s.Start];
            if (q != '\'' && q != '"') return null;
            bool closed = s.Length >= 2 && text[s.Start + s.Length - 1] == q;
            if (closed && pos == s.Start + s.Length) return null;            // behind the closing quote
            string piece(int from, int to) => SqlExplain.Literal(q + text.Substring(from, to - from) + q);
            int end = closed ? s.Start + s.Length - 1 : s.Start + s.Length;
            var raw = text.Substring(s.Start + 1, pos - s.Start - 1);
            var own = piece(s.Start + 1, pos);
            var before = new StringBuilder(own);
            var after = new StringBuilder(piece(pos, Math.Max(pos, end)));
            bool hole = false;
            // the pieces before, joined with "."
            for (int i = si - 1; i >= 1 && all[i].Is("."); )
            {
                int k = i - 1;
                if (all[k].Kind == PhpTok.String) { before.Insert(0, SqlExplain.Literal(text.Substring(all[k].Start, all[k].Length))); i = k - 1; continue; }
                // TABLE_PREFIX, $prefix, $db->prefix, f(…): not a part of the query
                if (i == si - 1) hole = true;
                int d = 0;
                for (; k >= 0; k--)
                {
                    if (all[k].Is(")") || all[k].Is("]")) d++;
                    else if (all[k].Is("(") || all[k].Is("[")) { if (--d < 0) break; }
                    else if (d == 0 && (all[k].Kind == PhpTok.Var || all[k].Kind == PhpTok.Name) && !(k > 0 && (all[k - 1].Is("->") || all[k - 1].Is("?->") || all[k - 1].Is("::")))) break;
                }
                i = k - 1;
            }
            for (int i = si + 1; i + 1 < all.Count && all[i].Is(".");)
            {
                int k = i + 1;
                if (all[k].Kind == PhpTok.String) { after.Append(SqlExplain.Literal(text.Substring(all[k].Start, all[k].Length))); i = k + 1; continue; }
                // TABLE_PREFIX, $x, f(…) up to the next "."
                for (int d = 0; k < all.Count; k++)
                {
                    if (all[k].Is("(") || all[k].Is("[")) d++;
                    else if (all[k].Is(")") || all[k].Is("]")) { if (--d < 0) break; }
                    else if (d == 0 && (all[k].Is(".") || all[k].Is(";") || all[k].Is(","))) break;
                }
                i = k;
            }
            var b = before.ToString();
            // $db->simple_select("users", "uid, username", "uid = '1'")
            var call = ProjectIndex.CallAt(text, pos);
            if (call != null && call.Value.method && MyBB.Contains(call.Value.name))
            {
                if (Plain(own) == null) return null;
                var word = Ident.Match(own).Value;
                if (call.Value.arg == 0) return new SqlSpot { Kind = "table", Short = true, Prefix = word };
                int t0 = all.FindIndex(x => x.Start > call.Value.open && x.Kind == PhpTok.String && x.Length > 1);
                if (t0 < 0 || t0 == si) return null;
                var table = SqlExplain.Literal(text.Substring(all[t0].Start, all[t0].Length)).Trim();
                var spot = new SqlSpot { Kind = "column", Prefix = word, Short = true };
                spot.Aliases[table] = table;
                return spot;
            }
            if (!Regex.IsMatch(b.TrimStart(' ', '\t', '\r', '\n', '('), @"^(select|update|delete|insert|replace|with|create|alter|drop|show|describe|truncate|explain)\b", RegexOptions.IgnoreCase)) return null;
            // "Select from the list": words, not a query
            if (Regex.IsMatch(b.TrimStart(), @"^select\s+from\b", RegexOptions.IgnoreCase)) return null;
            var r = At(b, after.ToString());
            if (r == null) return null;
            if (r.Kind == "table")
            {
                // "FROM ".TABLE_PREFIX."us", "FROM {$prefix}us": the prefix is not written here
                bool atStart = own.Length == r.Prefix.Length + (own.EndsWith("`" + r.Prefix) ? 1 : 0);
                r.Short = hole && atStart || Regex.IsMatch(raw, @"\{\$[^{}]*\}`?[\p{L}\p{N}_]*$");
            }
            return r;
        }

        /// <summary>A .sql file: the statement around the cursor.</summary>
        public static SqlSpot? InSql(string text, int pos)
        {
            int a = text.LastIndexOf(';', Math.Max(0, pos - 1));
            int e = text.IndexOf(';', pos);
            return At(text.Substring(a + 1, pos - a - 1), text.Substring(pos, (e < 0 ? text.Length : e) - pos));
        }

        /// <summary>The names to offer, sorted.</summary>
        public static List<string> Offer(SqlSpot s, DbSchema db)
        {
            IEnumerable<string> l;
            if (s.Kind == "table") l = db.Names(s.Short);
            else
            {
                IEnumerable<string> tables = s.Of.Length > 0
                    ? new[] { s.Aliases.TryGetValue(s.Of, out var t) ? t : s.Of }
                    : s.Aliases.Values.Distinct(StringComparer.OrdinalIgnoreCase);
                l = tables.Select(db.Table).Where(x => x != null).SelectMany(x => db.Tables[x!]);
                // with no table known yet the aliases themselves are names to type
                if (s.Of.Length == 0) l = l.Concat(s.Aliases.Keys.Where(k => !s.Aliases.Values.Contains(k, StringComparer.OrdinalIgnoreCase)));
            }
            return l.Where(n => n.Length > s.Prefix.Length && n.StartsWith(s.Prefix, StringComparison.OrdinalIgnoreCase) && n.IndexOf(' ') < 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Take(500).ToList();
        }
    }
}
