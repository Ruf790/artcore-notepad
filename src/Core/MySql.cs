using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public sealed class DbException : IOException
    {
        public int Code { get; }
        public DbException(string text, int code = 0, Exception? inner = null) : base(text, inner) { Code = code; }
    }

    public sealed class DbColumn
    {
        public string Name = "", Field = "", Table = "", Database = "";
        public int Type, Flags, Charset;
        public bool Key => (Flags & 2) != 0;
        public bool NotNull => (Flags & 1) != 0;
        /// <summary>Bytes, not letters: BLOB, BINARY.</summary>
        public bool Binary => Charset == 63 && (Type >= 249 && Type <= 254 || Type == 15 || Type == 255 || Type == 16);
        public bool Number => Type <= 5 && Type != 0 || Type == 0 || Type == 8 || Type == 9 || Type == 13 || Type == 246;
    }

    public sealed class DbResult
    {
        public List<DbColumn> Columns = new List<DbColumn>();
        /// <summary>null = NULL, string, or byte[] for binary columns.</summary>
        public List<object?[]> Rows = new List<object?[]>();
        public bool HasRows => Columns.Count > 0;
        public long Affected, LastId;
        public bool More;
        public string Info = "", Sql = "";
        public double Seconds;

        /// <summary>The table whose rows can be changed here: one table with its whole primary key among the columns; "" = none.</summary>
        public string EditTable(ICollection<string> key)
        {
            if (Columns.Count == 0 || key.Count == 0) return "";
            var t = Columns[0].Table;
            if (t.Length == 0 || Columns.Any(c => c.Table != t || c.Database != Columns[0].Database || c.Field.Length == 0)) return "";
            if (Columns.GroupBy(c => c.Field, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) return "";
            return key.All(k => Columns.Any(c => string.Equals(c.Field, k, StringComparison.OrdinalIgnoreCase))) ? t : "";
        }
    }

    /// <summary>A client for MySQL and MariaDB: text protocol, passwords of the old and the new kind, TLS. Nothing to install.</summary>
    public sealed class MySqlClient : IDisposable
    {
        TcpClient? _tcp;
        Stream? _s;
        byte _seq;
        public string Version { get; private set; } = "";
        public int Thread { get; private set; }
        public bool NoBackslash { get; private set; }
        public bool Connected => _s != null;
        public bool Secure { get; private set; }

        const int LongPassword = 1, LongFlag = 4, WithDb = 8, Protocol41 = 0x200, Ssl = 0x800, Transactions = 0x2000, SecureConnection = 0x8000, MultiStatements = 0x10000, MultiResults = 0x20000, PluginAuth = 0x80000, LenencAuth = 0x200000;

        public void Connect(string host, int port, string user, string password, string database, bool tls, int timeout = 10000)
        {
            Dispose();
            try
            {
                var t = new TcpClient { NoDelay = true };
                _tcp = t;
                try { if (!t.ConnectAsync(host, port).Wait(timeout)) throw new DbException(Loc.T("remote.timeout")); }
                catch (AggregateException ex) { throw ex.InnerException!; }
                t.ReceiveTimeout = t.SendTimeout = timeout;
                _s = t.GetStream();
                var h = Read();
                if (h.Length > 0 && h[0] == 0xFF) throw Error(h);
                int p = 1;
                Version = Zero(h, ref p).Replace("5.5.5-", "");
                Thread = BitConverter.ToInt32(h, p);
                p += 4;
                var salt = h.Skip(p).Take(8).ToList();
                p += 9;
                uint caps = BitConverter.ToUInt16(h, p);
                p += 2;
                string plugin = "mysql_native_password";
                if (h.Length > p + 5)
                {
                    p += 3;
                    caps |= (uint)BitConverter.ToUInt16(h, p) << 16;
                    p += 2;
                    int len = Math.Max(13, h[p] - 8);
                    p += 11;
                    salt.AddRange(h.Skip(p).Take(Math.Min(12, len)));
                    p += len;
                    if ((caps & PluginAuth) != 0 && p < h.Length) plugin = Zero(h, ref p);
                }
                var nonce = salt.ToArray();
                if (tls && (caps & Ssl) == 0) throw new DbException(Loc.T("db.noTls"));
                int flags = LongPassword | LongFlag | Protocol41 | Transactions | SecureConnection | MultiStatements | MultiResults | PluginAuth | LenencAuth | (database.Length > 0 ? WithDb : 0) | (tls ? Ssl : 0);
                flags &= (int)caps | LongPassword;
                var b = new MemoryStream();
                b.Write(BitConverter.GetBytes(flags), 0, 4);
                b.Write(BitConverter.GetBytes(1 << 24), 0, 4);
                b.WriteByte(45);                      // utf8mb4
                b.Write(new byte[23], 0, 23);
                if (tls)
                {
                    Write(b.ToArray());
                    // the same trust as for a plain connection, but nobody reads along
                    var x = new SslStream(_s, false, (o, c, ch, e) => true);
                    x.AuthenticateAsClient(host, null, SslProtocols.Tls12, false);
                    _s = x;
                    Secure = true;
                }
                if (plugin != "mysql_native_password" && plugin != "caching_sha2_password") plugin = "mysql_native_password";
                Text(b, user);
                var a = Scramble(plugin, password, nonce);
                b.WriteByte((byte)a.Length);
                b.Write(a, 0, a.Length);
                if (database.Length > 0) Text(b, database);
                Text(b, plugin);
                Write(b.ToArray());
                Login(plugin, password, nonce);
                t.ReceiveTimeout = t.SendTimeout = 0;
                Query("SET NAMES utf8mb4", 0);
                NoBackslash = (Query("SELECT @@sql_mode", 1)[0].Rows[0][0] as string ?? "").IndexOf("NO_BACKSLASH_ESCAPES", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception ex) when (ex is SocketException || ex is AuthenticationException || ex is IOException && !(ex is DbException)) { Dispose(); throw new DbException(Loc.T("remote.connect", host, ex.Message), 0, ex); }
            catch (DbException) { Dispose(); throw; }
        }

        static byte[] Sha(HashAlgorithm h, params byte[][] parts) { using (h) return h.ComputeHash(parts.SelectMany(x => x).ToArray()); }

        static byte[] Scramble(string plugin, string password, byte[] nonce)
        {
            if (password.Length == 0) return new byte[0];
            var p = Encoding.UTF8.GetBytes(password);
            if (plugin == "caching_sha2_password")
            {
                var h1 = Sha(SHA256.Create(), p);
                var h2 = Sha(SHA256.Create(), Sha(SHA256.Create(), h1), nonce);
                return h1.Select((x, i) => (byte)(x ^ h2[i])).ToArray();
            }
            var a = Sha(SHA1.Create(), p);
            var b = Sha(SHA1.Create(), nonce, Sha(SHA1.Create(), a));
            return a.Select((x, i) => (byte)(x ^ b[i])).ToArray();
        }

        void Login(string plugin, string password, byte[] nonce)
        {
            while (true)
            {
                var r = Read();
                if (r[0] == 0) return;
                if (r[0] == 0xFF) throw Error(r);
                if (r[0] == 0xFE)
                {
                    int p = 1;
                    plugin = r.Length > 1 ? Zero(r, ref p) : "mysql_old_password";
                    if (plugin == "mysql_clear_password" && Secure) { Write(Encoding.UTF8.GetBytes(password + "\0")); continue; }
                    if (plugin != "mysql_native_password" && plugin != "caching_sha2_password") throw new DbException(Loc.T("db.plugin", plugin));
                    nonce = r.Skip(p).Take(20).ToArray();
                    Write(Scramble(plugin, password, nonce));
                    continue;
                }
                if (r[0] != 1 || r.Length < 2) throw new DbException(Loc.T("db.broken"));
                if (r[1] == 3) continue;                   // known already, OK follows
                var clear = Encoding.UTF8.GetBytes(password + "\0");
                if (Secure) { Write(clear); continue; }
                Write(new byte[] { 2 });                   // the key of the server: the password goes encrypted with it
                var k = Read();
                if (k[0] == 0xFF) throw Error(k);
                var x = clear.Select((c, i) => (byte)(c ^ nonce[i % nonce.Length])).ToArray();
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.ImportParameters(PublicKey(Encoding.ASCII.GetString(k, 1, k.Length - 1)));
                    Write(rsa.Encrypt(x, true));
                }
            }
        }

        /// <summary>Modulus and exponent out of "-----BEGIN PUBLIC KEY-----".</summary>
        static RSAParameters PublicKey(string pem)
        {
            var d = Convert.FromBase64String(Regex.Replace(pem, @"-----[^-]+-----|\s|\0", ""));
            int p = 0;
            int length()
            {
                int l = d[p++];
                if (l < 0x80) return l;
                int n = l & 0x7F;
                l = 0;
                while (n-- > 0) l = l << 8 | d[p++];
                return l;
            }
            void tag(byte t) { if (d[p++] != t) throw new DbException(Loc.T("db.broken")); }
            tag(0x30); length();
            tag(0x30); int skip = length(); p += skip;
            tag(0x03); length(); p++;
            tag(0x30); length();
            byte[] number() { tag(0x02); int l = length(); var v = d.Skip(p).Take(l).SkipWhile(x => x == 0).ToArray(); p += l; return v; }
            return new RSAParameters { Modulus = number(), Exponent = number() };
        }

        // ------------------------------------------------------------------ packets

        byte[] Read()
        {
            var all = new MemoryStream();
            while (true)
            {
                var h = Exactly(4);
                int len = h[0] | h[1] << 8 | h[2] << 16;
                _seq = (byte)(h[3] + 1);
                var b = Exactly(len);
                if (all.Length == 0 && len < 0xFFFFFF) { if (len == 0) throw new DbException(Loc.T("db.broken")); return b; }
                all.Write(b, 0, len);
                if (len < 0xFFFFFF) return all.ToArray();
            }
        }

        byte[] Exactly(int n)
        {
            var b = new byte[n];
            for (int i = 0; i < n;) { int k = _s!.Read(b, i, n - i); if (k <= 0) throw new IOException(Loc.T("remote.closed")); i += k; }
            return b;
        }

        void Write(byte[] b)
        {
            for (int at = 0; ; at += 0xFFFFFF)
            {
                int n = Math.Min(0xFFFFFF, b.Length - at);
                var p = new byte[n + 4];
                p[0] = (byte)n; p[1] = (byte)(n >> 8); p[2] = (byte)(n >> 16); p[3] = _seq++;
                Buffer.BlockCopy(b, at, p, 4, n);
                _s!.Write(p, 0, p.Length);
                if (n < 0xFFFFFF) break;
            }
            _s!.Flush();
        }

        static void Text(Stream b, string s) { var x = Encoding.UTF8.GetBytes(s + "\0"); b.Write(x, 0, x.Length); }
        static string Zero(byte[] b, ref int p) { int e = Array.IndexOf(b, (byte)0, p); if (e < 0) e = b.Length; var s = Encoding.UTF8.GetString(b, p, e - p); p = Math.Min(b.Length, e + 1); return s; }

        static DbException Error(byte[] b)
        {
            int code = BitConverter.ToUInt16(b, 1), p = b.Length > 3 && b[3] == '#' ? 9 : 3;
            return new DbException(Encoding.UTF8.GetString(b, p, b.Length - p) + " (" + code + ")", code);
        }

        static long Number(byte[] b, ref int p)
        {
            int c = b[p++];
            if (c < 251) return c;
            int n = c == 252 ? 2 : c == 253 ? 3 : c == 254 ? 8 : 0;
            if (n == 0) return -1;                // NULL
            long v = 0;
            for (int i = 0; i < n; i++) v |= (long)b[p++] << 8 * i;
            return v;
        }

        static string Str(byte[] b, ref int p) { int n = (int)Number(b, ref p); var s = Encoding.UTF8.GetString(b, p, n); p += n; return s; }

        /// <summary>Runs one or several statements. Rows past "max" of each are read and thrown away.</summary>
        public List<DbResult> Query(string sql, int max) => Run(Encoding.UTF8.GetBytes(sql), max, null, sql);

        /// <summary>A command as bytes: what stands in a file goes to the server as it is. With "each" the rows go there one after another and are not kept.</summary>
        public List<DbResult> Run(byte[] command, int max, Action<DbResult, object?[]>? each, string sql = "")
        {
            if (_s == null) throw new DbException(Loc.T("remote.closed"));
            var all = new List<DbResult>();
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                _seq = 0;
                var packet = new byte[command.Length + 1];
                packet[0] = 3;
                Buffer.BlockCopy(command, 0, packet, 1, command.Length);
                Write(packet);
                while (true)
                {
                    var r = new DbResult { Sql = sql };
                    var b = Read();
                    if (b[0] == 0xFF) throw Error(b);
                    int status, p = 0;
                    if (b[0] == 0xFB) { Write(new byte[0]); throw Error(Read()); }           // LOAD DATA LOCAL: a server never gets a file from here
                    if (b[0] == 0)
                    {
                        p = 1;
                        r.Affected = Number(b, ref p);
                        r.LastId = Number(b, ref p);
                        status = BitConverter.ToUInt16(b, p);
                        p += 4;
                        if (p < b.Length) r.Info = Encoding.UTF8.GetString(b, p, b.Length - p);
                    }
                    else
                    {
                        int n = (int)Number(b, ref p);
                        for (int i = 0; i < n; i++)
                        {
                            b = Read();
                            p = 0;
                            Str(b, ref p);
                            var c = new DbColumn { Database = Str(b, ref p) };
                            Str(b, ref p);
                            c.Table = Str(b, ref p);
                            c.Name = Str(b, ref p);
                            c.Field = Str(b, ref p);
                            p++;
                            c.Charset = BitConverter.ToUInt16(b, p);
                            c.Type = b[p + 6];
                            c.Flags = BitConverter.ToUInt16(b, p + 7);
                            r.Columns.Add(c);
                        }
                        Read();
                        while (true)
                        {
                            b = Read();
                            if (b[0] == 0xFF) throw Error(b);
                            if (b[0] == 0xFE && b.Length < 9) { status = BitConverter.ToUInt16(b, 3); break; }
                            if (each == null && r.Rows.Count >= max) { r.More = true; continue; }
                            var row = new object?[n];
                            p = 0;
                            for (int i = 0; i < n; i++)
                            {
                                long l = Number(b, ref p);
                                if (l < 0) continue;
                                if (r.Columns[i].Binary) { var x = new byte[l]; Buffer.BlockCopy(b, p, x, 0, (int)l); row[i] = x; }
                                else row[i] = Encoding.UTF8.GetString(b, p, (int)l);
                                p += (int)l;
                            }
                            if (each != null) each(r, row); else r.Rows.Add(row);
                        }
                    }
                    r.Seconds = w.Elapsed.TotalSeconds;
                    all.Add(r);
                    if ((status & 8) == 0) return all;
                }
            }
            catch (OperationCanceledException) { Dispose(); throw; }         // the rest of the rows is still on its way: this connection is of no use any more
            catch (Exception ex) when (ex is IOException && !(ex is DbException) || ex is SocketException || ex is ObjectDisposedException || ex is IndexOutOfRangeException || ex is ArgumentException) { Dispose(); throw new DbException(Loc.T("db.lost", ex.Message), 2013, ex); }
        }

        public void Dispose()
        {
            var s = _s; var t = _tcp;
            _s = null; _tcp = null;
            try { s?.Dispose(); t?.Close(); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------ the text of SQL

    public static class SqlText
    {
        public static string Name(string s) => "`" + s.Replace("`", "``") + "`";

        public static string Value(object? v, bool noBackslash = false)
        {
            if (v == null) return "NULL";
            if (v is byte[] b) return b.Length == 0 ? "''" : "0x" + string.Concat(b.Select(x => x.ToString("X2")));
            var s = (string)v;
            if (noBackslash) return "'" + s.Replace("'", "''") + "'";
            var r = new StringBuilder("'");
            foreach (var c in s)
                switch (c)
                {
                    case '\\': r.Append("\\\\"); break;
                    case '\'': r.Append("\\'"); break;
                    case '\n': r.Append("\\n"); break;
                    case '\r': r.Append("\\r"); break;
                    case '\0': r.Append("\\0"); break;
                    case '\x1A': r.Append("\\Z"); break;
                    default: r.Append(c); break;
                }
            return r.Append('\'').ToString();
        }

        /// <summary>The statements of a text: (from, to) without the ";". Quotes, comments and DELIMITER are understood.</summary>
        public static List<(int from, int to)> Split(string s)
        {
            var r = new List<(int, int)>();
            string del = ";";
            int from = 0, i = 0;
            void end(int to) { int a = from; while (a < to && char.IsWhiteSpace(s[a])) a++; int b = to; while (b > a && char.IsWhiteSpace(s[b - 1])) b--; if (b > a && Bare(s.Substring(a, b - a)).Trim().Length > 0) r.Add((a, b)); }
            while (i < s.Length)
            {
                char c = s[i];
                if (Skip(s, ref i)) continue;
                if ((c == 'd' || c == 'D') && (i == 0 || s[i - 1] == '\n'))
                {
                    var m = Regex.Match(s.Substring(i, Math.Min(200, s.Length - i)), @"^delimiter[ \t]+(\S+)[^\n]*(?:\n|$)", RegexOptions.IgnoreCase);
                    if (m.Success) { end(i); del = m.Groups[1].Value; i += m.Length; from = i; continue; }
                }
                if (string.CompareOrdinal(s, i, del, 0, del.Length) == 0) { end(i); i += del.Length; from = i; continue; }
                i++;
            }
            end(s.Length);
            return r;
        }

        /// <summary>Past a string or a comment.</summary>
        internal static bool Skip(string s, ref int i)
        {
            char c = s[i], n = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '\'' || c == '"' || c == '`') { i++; while (i < s.Length && s[i] != c) i += s[i] == '\\' && c != '`' ? 2 : 1; i = Math.Min(s.Length, i + 1); return true; }
            if (c == '#' || c == '-' && n == '-' && (i + 2 >= s.Length || char.IsWhiteSpace(s[i + 2]))) { while (i < s.Length && s[i] != '\n') i++; return true; }
            if (c == '/' && n == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; return true; }
            return false;
        }

        /// <summary>Without strings and comments (/*! … */ is a command of MySQL and stays).</summary>
        public static string Bare(string s)
        {
            var b = new StringBuilder();
            for (int i = 0; i < s.Length;)
            {
                int a = i;
                if (Skip(s, ref i)) { b.Append(s[a] == '/' && a + 2 < s.Length && s[a + 2] == '!' ? s.Substring(a, i - a) : s[a] == '`' ? s.Substring(a, i - a) : s[a] == '\'' || s[a] == '"' ? "''" : " "); continue; }
                b.Append(s[i++]);
            }
            return b.ToString();
        }

        /// <summary>The statement the cursor stands in (or right behind).</summary>
        public static (int from, int to)? At(string s, int pos)
        {
            var all = Split(s);
            foreach (var x in all) if (pos <= x.to + 1) return x;
            return all.Count > 0 ? all[all.Count - 1] : ((int, int)?)null;
        }

        /// <summary>What would hit a whole table: asked about before it runs. "" = nothing of the kind.</summary>
        public static string Danger(string sql)
        {
            var t = Regex.Replace(Bare(sql), @"\s+", " ").Trim();
            if (Regex.IsMatch(t, @"^(drop|truncate)\b", RegexOptions.IgnoreCase)) return t.Length > 120 ? t.Substring(0, 120) + "…" : t;
            if (Regex.IsMatch(t, @"^(delete|update)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(t, @"\b(where|limit)\b", RegexOptions.IgnoreCase)) return t.Length > 120 ? t.Substring(0, 120) + "…" : t;
            return "";
        }

        public static string Csv(DbResult r, char sep = ';')
        {
            string q(string s) => s.IndexOfAny(new[] { sep, '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var b = new StringBuilder(string.Join(sep.ToString(), r.Columns.Select(c => q(c.Name)))).Append("\r\n");
            foreach (var x in r.Rows) b.Append(string.Join(sep.ToString(), x.Select(v => v == null ? "" : q(v is byte[] z ? Value(z) : (string)v)))).Append("\r\n");
            return b.ToString();
        }

        public static string Insert(DbResult r, string table, IEnumerable<object?[]> rows, bool noBackslash) =>
            string.Concat(rows.Select(x => "INSERT INTO " + Name(table) + " (" + string.Join(", ", r.Columns.Select(c => Name(c.Field.Length > 0 ? c.Field : c.Name))) + ") VALUES (" + string.Join(", ", x.Select(v => Value(v, noBackslash))) + ");\r\n"));
    }

    /// <summary>A saved connection.</summary>
    public sealed class DbSite
    {
        public string Id = "", Name = "", Host = "127.0.0.1", User = "root", Database = "", Secret = "";
        public int Port = 3306;
        public bool Tls;
        /// <summary>The server (its id) that the connection goes through, over SSH; "" = directly.</summary>
        public string Through = "";
        public string Title => Name.Length > 0 ? Name : User + "@" + Host;

        public static string FilePath => AppPaths.DataFile("databases.json");

        public static List<DbSite> Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<DbSite>();
                return Json.ParseObject(File.ReadAllText(FilePath, Encoding.UTF8)).Arr("databases").OfType<JObj>().Select(o => new DbSite
                {
                    Id = o.Str("id"), Name = o.Str("name"), Host = o.Str("host"), User = o.Str("user"), Database = o.Str("database"), Secret = o.Str("secret"), Port = o.Int("port"), Tls = o.Bool("tls"), Through = o.Str("through"),
                }).ToList();
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { return new List<DbSite>(); }
        }

        public static void Save(List<DbSite> all) => AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(Json.Write(new JObj
        {
            ["databases"] = all.Select(s => (object?)new JObj { ["id"] = s.Id, ["name"] = s.Name, ["host"] = s.Host, ["port"] = s.Port, ["user"] = s.User, ["database"] = s.Database, ["secret"] = s.Secret, ["tls"] = s.Tls, ["through"] = s.Through }).ToList(),
        })));
    }
}
