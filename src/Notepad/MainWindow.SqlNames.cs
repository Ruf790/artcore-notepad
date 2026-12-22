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
        (Doc d, int version, int pos, bool asked, char typed)? _sqlWish;

        /// <summary>The database of the hints: the one in use, the one chosen in the panel, the one opened last,
        /// the database of the only saved server; "" = the only database of that server, found when the names are read.</summary>
        (DbLink link, string database)? SchemaTarget()
        {
            if (_db != null && _db.Database.Length > 0) { NamesFrom(_db, _db.Database); return (_db, _db.Database); }
            if (_dbTree?.SelectedItem is System.Windows.Controls.TreeViewItem i && i.Tag is DbNode n && n.Database.Length > 0) { NamesFrom(n.Link, n.Database); return (n.Link, n.Database); }
            int cut = S.NamesDb.IndexOf('/');
            if (cut > 0)
            {
                var site = DbSites.FirstOrDefault(x => x.Id == S.NamesDb.Substring(0, cut));
                if (site != null) return (DbOf(site), S.NamesDb.Substring(cut + 1));
            }
            if (DbSites.Count == 1) return (DbOf(DbSites[0]), DbSites[0].Database);
            return null;
        }

        /// <summary>A database was opened in the panel: the hints take their names from it.</summary>
        void NamesFrom(DbLink l, string database)
        {
            if (database.Length > 0) S.NamesDb = l.Site.Id + "/" + database;
        }

        static readonly HashSet<string> SystemDbs = new HashSet<string>(new[] { "information_schema", "mysql", "performance_schema", "sys", "phpmyadmin" }, StringComparer.OrdinalIgnoreCase);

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
                // only inside a string: quickly, by the colour. What was just typed is not coloured yet
                s.Call(M.Colourise, s.LineStart(s.CaretLine), pos);
                int st = s.Int(M.GetStyleIndexAt, Math.Max(0, pos - 1));
                if (!d.Lang.Styles.TryGetValue(st, out var tok) || tok != Tok.String) return false;
            }
            var target = SchemaTarget();
            if (target == null) return false;
            var (link, database) = target.Value;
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
            var key = link.Site.Id + "/" + database;
            if (!_schemas.TryGetValue(key, out var db) || (DateTime.UtcNow - db.Read).TotalMinutes > 10)
            {
                // the latest wish while the names are read: shown when they come, if nothing was typed since
                _sqlWish = (d, d.Version, pos, asked, typed);
                if (_schemaLoading.Add(key))
                {
                    async Task load()
                    {
                        DbSchema? got = null;
                        try
                        {
                            got = await link.Do(c =>
                            {
                                var name = database;
                                if (name.Length == 0)
                                {
                                    // a server with no database named: its only own one
                                    var own = c.Query("SHOW DATABASES", 1000)[0].Rows.Select(r => r[0] is byte[] b ? Encoding.UTF8.GetString(b) : r[0] as string ?? "").Where(x => !SystemDbs.Contains(x)).ToList();
                                    if (own.Count != 1) return null;
                                    name = own[0];
                                }
                                return DbSchema.Load(c, name);
                            });
                        }
                        catch (Exception ex) when (ex is System.IO.IOException || ex is TimeoutException || ex is InvalidOperationException || ex is System.Net.Sockets.SocketException) { }
                        _schemaLoading.Remove(key);
                        if (got == null) return;
                        _schemas[key] = got;
                        var w = _sqlWish;
                        _sqlWish = null;
                        if (w != null && Cur == w.Value.d && w.Value.d.Version == w.Value.version && Sci.Caret == w.Value.pos) SqlNames(w.Value.asked, w.Value.typed);
                    }
                    _ = load();
                }
                // the old names meanwhile, when there are any
                if (db == null) return spot.Prefix.Length == 0;
            }
            var l = SqlComplete.Offer(spot, db);
            SqlOffered = l;
            if (l.Count > 0 && db != null) StepDone("dbNames");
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
