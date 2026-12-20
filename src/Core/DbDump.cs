using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    public sealed class DumpTable
    {
        public string Name = "";
        /// <summary>false = only how the table is made: for what is of no worth tomorrow (sessions, peers).</summary>
        public bool Data = true;
        public long Rows, Size;
        public bool View;
    }

    /// <summary>A database as a .sql file: tables, rows, views, triggers, procedures, events. Any MySQL reads it back, not only this program.</summary>
    public sealed class DbDump
    {
        public long RowsDone;
        public int TablesDone;
        public volatile string Now = "";
        /// <summary>What the rights of the user do not let read: the copy lacks it, and the user must know.</summary>
        public readonly List<string> Left = new List<string>();
        const int Batch = 512 << 10;

        static string Cell(DbResult r, int row, int col) => r.Rows[row][col] is byte[] b ? Encoding.UTF8.GetString(b) : r.Rows[row][col] as string ?? "";
        static int Col(DbResult r, string name) => r.Columns.FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

        public static List<DumpTable> Tables(MySqlClient c, string database)
        {
            var r = c.Query("SELECT TABLE_NAME, TABLE_TYPE, TABLE_ROWS, DATA_LENGTH + INDEX_LENGTH FROM information_schema.TABLES WHERE TABLE_SCHEMA = " + SqlText.Value(database, c.NoBackslash) + " ORDER BY TABLE_NAME", 100000)[0];
            return Enumerable.Range(0, r.Rows.Count).Where(i => !Cell(r, i, 1).Contains("SEQUENCE"))
                             .Select(i => new DumpTable { Name = Cell(r, i, 0), View = Cell(r, i, 1).Contains("VIEW"), Rows = long.TryParse(Cell(r, i, 2), out var n) ? n : 0, Size = long.TryParse(Cell(r, i, 3), out var z) ? z : 0 }).ToList();
        }

        /// <summary>Writes a file that is either whole or not there: until the end it has another name.</summary>
        public void ToFile(MySqlClient c, string database, List<DumpTable> tables, bool programs, string path, CancellationToken ct)
        {
            var part = path + ".part";
            try
            {
                using (var f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16))
                using (var z = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(f, CompressionLevel.Optimal) : (Stream)f)
                using (var w = new StreamWriter(z, new UTF8Encoding(false), 1 << 16) { NewLine = "\n" })
                    Write(c, database, tables, programs, w, ct);
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
            }
            catch { try { File.Delete(part); } catch (IOException) { } throw; }
        }

        /// <summary>The connection is for this alone: its settings change.</summary>
        public void Write(MySqlClient c, string database, List<DumpTable> tables, bool programs, TextWriter w, CancellationToken ct)
        {
            c.Query("USE " + SqlText.Name(database), 0);
            // names in quotes of MySQL, whatever the server is set to; times do not depend on the zone of the server
            c.Query("SET SESSION sql_mode = '', time_zone = '+00:00', SESSION sql_quote_show_create = 1", 0);
            c.Query("SET SESSION TRANSACTION ISOLATION LEVEL REPEATABLE READ", 0);
            try { c.Query("SET SESSION net_write_timeout = 3600", 0); } catch (DbException) { }
            // one moment for all the InnoDB tables, and the site goes on working
            c.Query("START TRANSACTION /*!40100 WITH CONSISTENT SNAPSHOT */", 0);
            w.WriteLine("-- ArtCore Notepad " + AppInfo.Version + ", " + database.Replace("\n", " ") + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ", MySQL " + c.Version);
            w.WriteLine();
            w.WriteLine("/*!40101 SET NAMES utf8mb4 */;");
            w.WriteLine("/*!40103 SET @OLD_TIME_ZONE=@@TIME_ZONE, TIME_ZONE='+00:00' */;");
            w.WriteLine("/*!40014 SET @OLD_UNIQUE_CHECKS=@@UNIQUE_CHECKS, UNIQUE_CHECKS=0 */;");
            w.WriteLine("/*!40014 SET @OLD_FOREIGN_KEY_CHECKS=@@FOREIGN_KEY_CHECKS, FOREIGN_KEY_CHECKS=0 */;");
            w.WriteLine("/*!40101 SET @OLD_SQL_MODE=@@SQL_MODE, SQL_MODE='NO_AUTO_VALUE_ON_ZERO' */;");
            var views = tables.Where(t => t.View).ToList();
            foreach (var t in tables.Where(t => !t.View)) { ct.ThrowIfCancellationRequested(); Table(c, t, w, ct); }
            foreach (var t in tables.Where(t => !t.View && programs)) Triggers(c, database, t, w);
            // a view may look at another view or a function: first stand-ins with the same columns
            foreach (var v in views)
            {
                try
                {
                    var r = c.Query("SHOW COLUMNS FROM " + SqlText.Name(v.Name), 5000)[0];
                    w.WriteLine();
                    w.WriteLine("DROP TABLE IF EXISTS " + SqlText.Name(v.Name) + ";");
                    w.WriteLine("DROP VIEW IF EXISTS " + SqlText.Name(v.Name) + ";");
                    w.WriteLine("CREATE VIEW " + SqlText.Name(v.Name) + " AS SELECT " + string.Join(", ", r.Rows.Select(x => "1 AS " + SqlText.Name((string)x[0]!))) + ";");
                }
                catch (DbException ex) when (c.Connected) { Left.Add(v.Name + ": " + ex.Message); v.Data = false; }
            }
            if (programs) Programs(c, database, w);
            foreach (var v in views.Where(v => v.Data))
            {
                Now = v.Name;
                var r = c.Query("SHOW CREATE VIEW " + SqlText.Name(v.Name), 1)[0];
                w.WriteLine();
                w.WriteLine(Regex.Replace(Owner(Cell(r, 0, 1)), @"^CREATE ", "CREATE OR REPLACE ") + ";");
                TablesDone++;
            }
            w.WriteLine();
            w.WriteLine("/*!40103 SET TIME_ZONE=@OLD_TIME_ZONE */;");
            w.WriteLine("/*!40101 SET SQL_MODE=@OLD_SQL_MODE */;");
            w.WriteLine("/*!40014 SET FOREIGN_KEY_CHECKS=@OLD_FOREIGN_KEY_CHECKS */;");
            w.WriteLine("/*!40014 SET UNIQUE_CHECKS=@OLD_UNIQUE_CHECKS */;");
            w.WriteLine();
            w.WriteLine("-- " + TablesDone + " tables, " + RowsDone + " rows. End of the copy.");
            w.Flush();
            c.Query("COMMIT", 0);
        }

        /// <summary>Who made it is left out: the user of another server has another name, and MySQL would refuse.</summary>
        static string Owner(string sql) => Regex.Replace(sql, @"\sDEFINER\s*=\s*(?:`(?:[^`]|``)*`|'[^']*'|\S+?)@(?:`(?:[^`]|``)*`|'[^']*'|\S+)", "", RegexOptions.IgnoreCase);

        void Table(MySqlClient c, DumpTable t, TextWriter w, CancellationToken ct)
        {
            Now = t.Name;
            var name = SqlText.Name(t.Name);
            var make = Cell(c.Query("SHOW CREATE TABLE " + name, 1)[0], 0, 1);
            w.WriteLine();
            w.WriteLine("DROP TABLE IF EXISTS " + name + ";");
            w.WriteLine(make + ";");
            TablesDone++;
            if (!t.Data) return;
            var cols = c.Query("SHOW COLUMNS FROM " + name, 5000)[0];
            // computed columns are not written: the server computes them again
            var list = Enumerable.Range(0, cols.Rows.Count).Where(i => !Regex.IsMatch(Cell(cols, i, 5), @"\b(VIRTUAL|STORED|PERSISTENT)\b", RegexOptions.IgnoreCase)).ToList();
            if (list.Count == 0) return;
            // floats as the server keeps them, not rounded to six digits
            var what = string.Join(", ", list.Select(i => SqlText.Name(Cell(cols, i, 0))));
            var bits = new HashSet<int>(Enumerable.Range(0, list.Count).Where(k => Cell(cols, list[k], 1).StartsWith("bit", StringComparison.OrdinalIgnoreCase)));
            var head = "INSERT INTO " + name + " (" + what + ") VALUES\n";
            var b = new StringBuilder();
            void flush() { if (b.Length == 0) return; w.Write(b.Append(";\n").ToString()); b.Clear(); }
            c.Run(Encoding.UTF8.GetBytes("SELECT " + string.Join(", ", list.Select(i => Regex.IsMatch(Cell(cols, i, 1), @"^float\b", RegexOptions.IgnoreCase) ? SqlText.Name(Cell(cols, i, 0)) + " + 0e0 AS " + SqlText.Name(Cell(cols, i, 0)) : SqlText.Name(Cell(cols, i, 0)))) + " FROM " + name), 0, (r, row) =>
            {
                b.Append(b.Length == 0 ? head : ",\n").Append('(');
                for (int i = 0; i < row.Length; i++)
                {
                    if (i > 0) b.Append(',');
                    if (row[i] is string s && r.Columns[i].Number && s.Length > 0 && s.All(x => x >= '0' && x <= '9' || x == '-' || x == '.' || x == 'e' || x == '+')) b.Append(s);
                    else if (bits.Contains(i) && row[i] is byte[] z) b.Append("b'").Append(string.Concat(z.Select(x => Convert.ToString(x, 2).PadLeft(8, '0')))).Append('\'');
                    else b.Append(SqlText.Value(row[i]));
                }
                b.Append(')');
                RowsDone++;
                if (b.Length > Batch) flush();
                if ((RowsDone & 1023) == 0) ct.ThrowIfCancellationRequested();
            });
            flush();
        }

        static void Program(TextWriter w, string drop, string sql, string mode)
        {
            w.WriteLine();
            w.WriteLine(drop + ";");
            w.WriteLine("SET SQL_MODE='" + mode.Replace("'", "") + "';");
            w.WriteLine("DELIMITER ;;");
            w.WriteLine(Owner(sql).TrimEnd() + " ;;");
            w.WriteLine("DELIMITER ;");
            w.WriteLine("SET SQL_MODE='NO_AUTO_VALUE_ON_ZERO';");
        }

        void Triggers(MySqlClient c, string database, DumpTable t, TextWriter w)
        {
            DbResult r;
            try { r = c.Query("SELECT TRIGGER_NAME FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = " + SqlText.Value(database) + " AND EVENT_OBJECT_TABLE = " + SqlText.Value(t.Name) + " ORDER BY ACTION_ORDER", 10000)[0]; }
            catch (DbException ex) when (c.Connected) { Left.Add(t.Name + ": " + ex.Message); return; }
            for (int i = 0; i < r.Rows.Count; i++) One(c, w, "TRIGGER", Cell(r, i, 0), "SQL Original Statement");
        }

        void One(MySqlClient c, TextWriter w, string kind, string name, string column)
        {
            try
            {
                var m = c.Query("SHOW CREATE " + kind + " " + SqlText.Name(name), 1)[0];
                var sql = m.Rows.Count > 0 ? Cell(m, 0, Col(m, column)) : "";
                if (sql.Length == 0) { Left.Add(kind + " " + name); return; }        // NULL: the text is shown to its owner only
                Program(w, "DROP " + kind + " IF EXISTS " + SqlText.Name(name), sql, Cell(m, 0, Col(m, "sql_mode")));
            }
            catch (DbException ex) when (c.Connected) { Left.Add(kind + " " + name + ": " + ex.Message); }
        }

        void Programs(MySqlClient c, string database, TextWriter w)
        {
            var v = SqlText.Value(database);
            foreach (var (kind, sql, column) in new[]
            {
                ("FUNCTION", "SELECT ROUTINE_NAME FROM information_schema.ROUTINES WHERE ROUTINE_TYPE = 'FUNCTION' AND ROUTINE_SCHEMA = " + v, "Create Function"),
                ("PROCEDURE", "SELECT ROUTINE_NAME FROM information_schema.ROUTINES WHERE ROUTINE_TYPE = 'PROCEDURE' AND ROUTINE_SCHEMA = " + v, "Create Procedure"),
                ("EVENT", "SELECT EVENT_NAME FROM information_schema.EVENTS WHERE EVENT_SCHEMA = " + v, "Create Event"),
            })
            {
                DbResult r;
                try { r = c.Query(sql, 100000)[0]; }
                catch (DbException ex) when (c.Connected) { Left.Add(kind + ": " + ex.Message); continue; }
                for (int i = 0; i < r.Rows.Count; i++) One(c, w, kind, Cell(r, i, 0), column);
            }
        }
    }

    // ------------------------------------------------------------------ back into a database

    /// <summary>Cuts a file of any size into commands without reading it whole. Bytes, not letters: a copy of mysqldump may have raw binary data between the quotes.</summary>
    public sealed class SqlStream
    {
        readonly Stream _s;
        readonly byte[] _buf = new byte[1 << 16];
        int _n, _at;
        byte[] _out = new byte[1 << 16];
        int _len;
        byte[] _del = { (byte)';' };
        public long Read { get; private set; }
        /// <summary>The line on which the command begins.</summary>
        public int Line { get; private set; } = 1;
        int _line = 1;

        public SqlStream(Stream s) { _s = s; }

        int Peek(int k = 0)
        {
            if (_at + k >= _n)
            {
                if (_at > 0) { Buffer.BlockCopy(_buf, _at, _buf, 0, _n - _at); _n -= _at; _at = 0; }
                while (_at + k >= _n) { int r = _s.Read(_buf, _n, _buf.Length - _n); if (r <= 0) return -1; _n += r; }
            }
            return _buf[_at + k];
        }

        void Take(bool keep = true)
        {
            byte b = _buf[_at++];
            Read++;
            if (b == '\n') _line++;
            if (!keep) return;
            if (_len == _out.Length) Array.Resize(ref _out, _len * 2);
            _out[_len++] = b;
        }

        static bool Space(int c) => c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';

        /// <summary>The next command without its ";"; null = the end.</summary>
        public byte[]? Next()
        {
            _len = 0;
            bool start = true;              // at the beginning of a line
            while (true)
            {
                int c = Peek();
                if (_len == 0)
                {
                    if (Space(c)) { start = c == '\n' || start && c != '\r'; Take(false); continue; }
                    Line = _line;
                    if (c == 0xEF && Peek(1) == 0xBB && Peek(2) == 0xBF) { Take(false); Take(false); Take(false); continue; }
                    // lines of remarks between the commands
                    if (c == '#' || c == '-' && Peek(1) == '-' && (Peek(2) < 0 || Space(Peek(2)))) { while ((c = Peek()) >= 0 && c != '\n') Take(false); continue; }
                    if (start && (c == 'd' || c == 'D') && Delimiter()) continue;
                }
                if (c < 0) return Done();
                if (Is(_del)) { for (int i = 0; i < _del.Length; i++) Take(false); var r = Done(); if (r != null) return r; start = false; continue; }
                if (c == '\'' || c == '"' || c == '`')
                {
                    Take();
                    int d;
                    while ((d = Peek()) >= 0 && d != c) { if (d == '\\' && c != '`' && Peek(1) >= 0) Take(); Take(); }
                    if (d >= 0) Take();
                    continue;
                }
                if (c == '#' || c == '-' && Peek(1) == '-' && (Peek(2) < 0 || Space(Peek(2)))) { while ((c = Peek()) >= 0 && c != '\n') Take(); continue; }
                if (c == '/' && Peek(1) == '*') { Take(); Take(); while (Peek() >= 0 && !(Peek() == '*' && Peek(1) == '/')) Take(); if (Peek() >= 0) { Take(); Take(); } continue; }
                Take();
            }
        }

        bool Is(byte[] x) { for (int i = 0; i < x.Length; i++) if (Peek(i) != x[i]) return false; return true; }

        bool Delimiter()
        {
            const string W = "delimiter";
            for (int i = 0; i < W.Length; i++) if ((Peek(i) | 0x20) != W[i]) return false;
            if (Peek(W.Length) != ' ' && Peek(W.Length) != '\t') return false;
            for (int i = 0; i < W.Length; i++) Take(false);
            while (Peek() == ' ' || Peek() == '\t') Take(false);
            var d = new List<byte>();
            while (Peek() >= 0 && !Space(Peek())) { d.Add((byte)Peek()); Take(false); }
            while (Peek() >= 0 && Peek() != '\n') Take(false);
            if (d.Count > 0) _del = d.ToArray();
            return true;
        }

        byte[]? Done()
        {
            while (_len > 0 && Space(_out[_len - 1])) _len--;
            if (_len == 0) return null;
            var r = new byte[_len];
            Buffer.BlockCopy(_out, 0, r, 0, _len);
            if (_out.Length > 4 << 20) _out = new byte[1 << 16];
            _len = 0;
            return r;
        }
    }

    /// <summary>A .sql file, also .gz, and what it would do.</summary>
    public sealed class DbLoad
    {
        public readonly string Path;
        public long Size;
        public int Commands;
        /// <summary>Tables that the file makes anew or deletes; databases that it chooses by itself.</summary>
        public readonly List<string> Tables = new List<string>(), Databases = new List<string>();
        public bool Names;
        public string Charset = "";
        public long Biggest;

        public long Done;
        public int Ran;
        public readonly List<string> Errors = new List<string>();

        public DbLoad(string path) { Path = path; }

        Stream Open(out FileStream f)
        {
            f = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            int a = f.ReadByte(), b = f.ReadByte();
            f.Position = 0;
            if (a == 0x1F && b == 0x8B) return new GZipStream(f, CompressionMode.Decompress);
            // "mysqldump > file.sql" in PowerShell writes UTF-16
            if (a == 0xFF && b == 0xFE || a == 0xFE && b == 0xFF) return new Utf8Of(new StreamReader(f, a == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode, true, 1 << 16));
            return f;
        }

        sealed class Utf8Of : Stream
        {
            readonly StreamReader _r;
            readonly char[] _c = new char[4096];
            byte[] _b = new byte[0];
            int _at;
            readonly Encoder _e = new UTF8Encoding(false).GetEncoder();
            public Utf8Of(StreamReader r) { _r = r; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                while (_at >= _b.Length)
                {
                    int n = _r.Read(_c, 0, _c.Length);
                    if (n <= 0) return 0;
                    var b = new byte[n * 4 + 4];
                    Array.Resize(ref b, _e.GetBytes(_c, 0, n, b, 0, false));
                    _b = b; _at = 0;
                }
                int k = Math.Min(count, _b.Length - _at);
                Buffer.BlockCopy(_b, _at, buffer, offset, k);
                _at += k;
                return k;
            }
            protected override void Dispose(bool d) { if (d) _r.Dispose(); base.Dispose(d); }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }

        static readonly Regex Head = new Regex(@"^(?:/\*!\d*\s*)?(?:(?<t>(?:create|drop)(?:\s+temporary)?\s+table(?:\s+if\s+(?:not\s+)?exists)?)|(?<d>(?:create|drop)\s+(?:database|schema)(?:\s*/\*!\d*)?(?:\s+if\s+(?:not\s+)?exists)?(?:\s*\*/)?|use)|(?<n>set\s+names))\s*(?<x>`(?:[^`]|``)+`(?:\.`(?:[^`]|``)+`)?|[^\s(;,]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static Match Look(byte[] c) => Head.Match(Encoding.UTF8.GetString(c, 0, Math.Min(c.Length, 400)));
        static string Plain(string x) => x.Trim('`').Replace("``", "`").Replace("`.`", ".");

        /// <summary>Reads the file once without running anything.</summary>
        public void Scan(CancellationToken ct)
        {
            Size = new FileInfo(Path).Length;
            var first = new List<byte>();
            using (var s = Open(out var f))
            {
                var q = new SqlStream(s);
                for (byte[]? c; (c = q.Next()) != null;)
                {
                    ct.ThrowIfCancellationRequested();
                    Commands++;
                    Done = f.Position;
                    Biggest = Math.Max(Biggest, c.Length);
                    if (first.Count < 1 << 20) first.AddRange(c.Take(1 << 18));
                    var m = Look(c);
                    if (!m.Success) continue;
                    var x = Plain(m.Groups["x"].Value);
                    if (m.Groups["n"].Success) Names = true;
                    else if (m.Groups["d"].Success) { if (!Databases.Contains(x)) Databases.Add(x); }
                    else if (!Tables.Contains(x)) Tables.Add(x);
                }
            }
            Done = 0;
            // an old file without SET NAMES: its letters are known only by looking at them
            if (!Names)
            {
                var e = TextFile.Detect(first.ToArray());
                Charset = e.Id.IndexOf("1251", StringComparison.Ordinal) >= 0 ? "cp1251" : e.Id.IndexOf("koi8-r", StringComparison.OrdinalIgnoreCase) >= 0 ? "koi8r" : e.Id.IndexOf("1252", StringComparison.Ordinal) >= 0 ? "latin1" : "";
            }
        }

        /// <summary>Runs the file. "only" = into the chosen database, whatever the file says. Stops at the first error unless it is told to go on.</summary>
        public void Run(MySqlClient c, string database, bool only, bool goOn, CancellationToken ct)
        {
            if (database.Length > 0) c.Query("USE " + SqlText.Name(database), 0);
            long most = long.TryParse(c.Query("SELECT @@max_allowed_packet", 1)[0].Rows[0][0] as string, out var p) ? p : long.MaxValue;
            if (Charset.Length > 0) c.Query("SET NAMES " + Charset, 0);
            using (var s = Open(out var f))
            {
                var q = new SqlStream(s);
                for (byte[]? x; (x = q.Next()) != null;)
                {
                    ct.ThrowIfCancellationRequested();
                    Done = f.Position;
                    if (only && Look(x).Groups["d"].Success) continue;
                    try
                    {
                        if (x.Length + 1 >= most) throw new DbException(Loc.T("load.packet", most >> 20, (x.Length >> 20) + 1), 1153);
                        c.Run(x, 0, null);
                        Ran++;
                    }
                    catch (DbException ex)
                    {
                        ct.ThrowIfCancellationRequested();
                        var t = Regex.Replace(Encoding.UTF8.GetString(x, 0, Math.Min(x.Length, 200)), @"\s+", " ");
                        var say = Loc.T("load.error", q.Line, ex.Message) + "\n" + (t.Length > 120 ? t.Substring(0, 120) + "…" : t);
                        Errors.Add(say);
                        if (!goOn || !c.Connected || Errors.Count >= 200) throw new DbException(say, ex.Code, ex);
                    }
                }
            }
            Done = Size;
        }
    }
}
