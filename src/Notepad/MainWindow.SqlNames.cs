using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>Names of the tables and columns of the database while a query is typed.</summary>
    sealed partial class MainWindow
    {
        readonly Dictionary<string, DbSchema> _schemas = new Dictionary<string, DbSchema>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _schemaLoading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>What was offered last (for the self-test).</summary>
        public List<string> SqlOffered = new List<string>();

        /// <summary>The database of the hints: the one in use, or the only saved one.</summary>
        DbLink? SchemaLink()
        {
            if (_db != null && _db.Database.Length > 0) return _db;
            if (DbSites.Count == 1 && DbSites[0].Database.Length > 0) return DbOf(DbSites[0]);
            return null;
        }

        static string SchemaKey(DbLink l) => l.Site.Id + "/" + l.Database;

        /// <summary>The database changed: its names are read again on the next hint.</summary>
        void ForgetSchema(string database)
        {
            foreach (var k in _schemas.Keys.Where(k => k.EndsWith("/" + database, StringComparison.OrdinalIgnoreCase) || database.Length == 0).ToList()) _schemas.Remove(k);
        }

        /// <summary>False = the cursor is not in a query, or there is no database: the usual words are offered.</summary>
        bool SqlNames(bool asked, char typed = '\0')
        {
            var d = Cur;
            var s = Sci;
            if (d == null || d.Lang.Id != "php" && d.Lang.Id != "sql") return false;
            int pos = s.Caret;
            if (d.Lang.Id == "php")
            {
                // only inside a string: quickly, by the colour
                int st = s.Int(M.GetStyleIndexAt, Math.Max(0, pos - 1));
                if (!d.Lang.Styles.TryGetValue(st, out var tok) || tok != Tok.String) return false;
            }
            var link = SchemaLink();
            if (link == null) return false;
            // the lines around the cursor are enough
            int line = s.CaretLine, a = s.LineStart(Math.Max(0, line - 300)), b = s.LineStart(Math.Min(s.Int(M.GetLineCount) - 1, line + 60) + 1);
            if (b <= a || b > s.Length) b = s.Length;
            var head = s.Range(a, pos);
            var text = head + s.Range(pos, b);
            int at = head.Length;
            if (d.Lang.Id == "php" && a > 0) { text = "<?php\n" + text; at += 6; }
            SqlSpot? spot;
            try { spot = d.Lang.Id == "php" ? SqlComplete.InPhp(text, at) : SqlComplete.InSql(text, at); }
            catch (ArgumentException) { return false; }
            if (spot == null) return false;
            // a space or "." alone opens the list only where a name must come
            if (typed == ' ' && !(spot.Kind == "table" && spot.Prefix.Length == 0)) return false;
            var key = SchemaKey(link);
            if (!_schemas.TryGetValue(key, out var db) || (DateTime.UtcNow - db.Read).TotalMinutes > 10)
            {
                if (_schemaLoading.Add(key))
                {
                    int version = d.Version;
                    var database = link.Database;
                    async Task load()
                    {
                        DbSchema? got = null;
                        try { got = await link.Do(c => DbSchema.Load(c, database)); }
                        catch (Exception ex) when (ex is System.IO.IOException || ex is TimeoutException || ex is InvalidOperationException || ex is System.Net.Sockets.SocketException) { }
                        _schemaLoading.Remove(key);
                        if (got == null) return;
                        _schemas[key] = got;
                        if (Cur == d && d.Version == version && Sci.Caret == pos) SqlNames(asked, typed);
                    }
                    _ = load();
                }
                // the old names meanwhile, when there are any
                if (db == null) return spot.Prefix.Length == 0;
            }
            var l = SqlComplete.Offer(spot, db);
            SqlOffered = l;
            if (l.Count == 0)
            {
                if (s.Int(M.AutoCActive) != 0) s.Call(M.AutoCCancel);
                return spot.Prefix.Length == 0;
            }
            s.Str(M.AutoCShow, Encoding.UTF8.GetByteCount(spot.Prefix), string.Join(" ", l));
            return true;
        }
    }
}
