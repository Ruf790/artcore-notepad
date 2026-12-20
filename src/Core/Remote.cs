using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public sealed class RemoteItem
    {
        public string Name = "", Path = "";
        public bool Dir, Link;
        public long Size = -1;
        /// <summary>UTC; MinValue = the server does not say.</summary>
        public DateTime Time = DateTime.MinValue;
    }

    /// <summary>Something went wrong on the server's side or on the way to it; the message is for the user.</summary>
    public sealed class RemoteException : IOException
    {
        public readonly int Code;
        public RemoteException(string m, int code = 0, Exception? inner = null) : base(m, inner) { Code = code; }
    }

    /// <summary>A connection to a server: the same for FTP and SFTP. Paths begin with "/" and are divided by "/". Not for two threads at once.</summary>
    public interface IRemote : IDisposable
    {
        void Connect();
        bool Connected { get; }
        string Home { get; }
        List<RemoteItem> List(string dir);
        /// <summary>Null = there is no such file.</summary>
        RemoteItem? Stat(string path);
        byte[] Read(string path);
        /// <summary>From this byte to the end: what was added to a log.</summary>
        byte[] ReadFrom(string path, long offset);
        void Write(string path, byte[] data);
        void Rename(string from, string to);
        void Delete(string path, bool dir);
        void MakeDir(string path);
    }

    public sealed class RemoteSite
    {
        public string Id = "", Name = "", Protocol = "sftp", Host = "", User = "", Folder = "/", KeyFile = "";
        public int Port;
        /// <summary>Encrypted by Windows for this user account (base64); "" = asked at every connection.</summary>
        public string Secret = "", KeySecret = "";
        /// <summary>The key or the certificate of the server that the user agreed to.</summary>
        public string Trusted = "";
        public int RealPort => Port > 0 ? Port : Protocol == "sftp" ? 22 : 21;
        public string Title => Name.Length > 0 ? Name : User + "@" + Host;

        public static string FilePath => AppPaths.DataFile("servers.json");

        public static List<RemoteSite> Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<RemoteSite>();
                return Json.ParseObject(File.ReadAllText(FilePath, Encoding.UTF8)).Arr("servers").OfType<JObj>().Select(o => new RemoteSite
                {
                    Id = o.Str("id"), Name = o.Str("name"), Protocol = o.Str("protocol", "sftp"), Host = o.Str("host"), User = o.Str("user"), Folder = o.Str("folder", "/"), KeyFile = o.Str("keyFile"),
                    Port = o.Int("port"), Secret = o.Str("secret"), KeySecret = o.Str("keySecret"), Trusted = o.Str("trusted"),
                }).ToList();
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { return new List<RemoteSite>(); }
        }

        public static void Save(List<RemoteSite> all)
        {
            var a = all.Select(s => (object?)new JObj
            {
                ["id"] = s.Id, ["name"] = s.Name, ["protocol"] = s.Protocol, ["host"] = s.Host, ["port"] = s.Port, ["user"] = s.User, ["folder"] = s.Folder, ["keyFile"] = s.KeyFile,
                ["secret"] = s.Secret, ["keySecret"] = s.KeySecret, ["trusted"] = s.Trusted,
            }).ToList();
            AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(Json.Write(new JObj { ["servers"] = a })));
        }

        public static string Join(string dir, string name) => dir.TrimEnd('/') + "/" + name;
        public static string Parent(string path) { int i = path.TrimEnd('/').LastIndexOf('/'); return i <= 0 ? "/" : path.Substring(0, i); }

        /// <summary>Where the downloaded copy lives. A name from the server never leads out of this folder.</summary>
        public string LocalCopy(string remote)
        {
            var parts = remote.Split('/').Where(p => p.Length > 0).Select(p =>
            {
                var x = string.Concat(p.Select(c => c < ' ' || "<>:\"|?*\\".IndexOf(c) >= 0 ? '_' : c)).TrimEnd('.', ' ');
                return x.Length == 0 || Regex.IsMatch(x, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase) ? "_" + x : x;
            });
            return Path.Combine(new[] { AppPaths.DataDir, "servers", Regex.Replace(Id, @"[^\w-]", "") }.Concat(parts).ToArray());
        }
    }

    /// <summary>FTP, with or without TLS (explicit, as FileZilla's "require explicit FTP over TLS").</summary>
    public sealed class FtpRemote : IRemote
    {
        readonly RemoteSite _site;
        readonly string _password;
        /// <summary>A certificate that Windows does not trust: its fingerprint and the reason. True = go on.</summary>
        readonly Func<string, string, bool> _trust;
        TcpClient? _tcp;
        Stream? _ctl;
        readonly List<byte> _buf = new List<byte>();
        bool _tls, _mlsd;
        Encoding _enc = new UTF8Encoding(false);
        const int Timeout = 20000;
        string _agreed = "";

        public FtpRemote(RemoteSite site, string password, Func<string, string, bool> trust) { _site = site; _password = password; _trust = trust; }

        public string Home { get; private set; } = "/";
        public bool Connected => _tcp != null && _tcp.Connected;

        public void Connect()
        {
            Dispose();
            try
            {
                _tcp = Open(_site.Host, _site.RealPort);
                _ctl = _tcp.GetStream();
                Expect(Reply(), 2);
                if (_site.Protocol == "ftps")
                {
                    Expect(Send("AUTH TLS"), 2);
                    _ctl = Tls(_ctl);
                    _tls = true;
                }
                int c = Send("USER " + _site.User).code;
                if (c == 331) c = Send("PASS " + _password, true).code;
                if (c / 100 != 2) throw new RemoteException(Loc.T("remote.login"), c);
                if (_tls) { Expect(Send("PBSZ 0"), 2); Expect(Send("PROT P"), 2); }
                var feat = Send("FEAT").text.ToUpperInvariant();
                _mlsd = feat.Contains("MLST") || feat.Contains("MLSD");
                if (feat.Contains("UTF8")) Send("OPTS UTF8 ON");
                Expect(Send("TYPE I"), 2);
                var pwd = Send("PWD");
                var m = Regex.Match(pwd.text, "\"((?:[^\"]|\"\")*)\"");
                Home = m.Success ? m.Groups[1].Value.Replace("\"\"", "\"") : "/";
            }
            catch (Exception ex) when (ex is SocketException || ex is AuthenticationException || ex is IOException && !(ex is RemoteException)) { Dispose(); throw new RemoteException(Loc.T("remote.connect", _site.Host, ex.Message), 0, ex); }
            catch (RemoteException) { Dispose(); throw; }
        }

        static TcpClient Open(string host, int port)
        {
            var t = new TcpClient();
            try
            {
                if (!t.ConnectAsync(host, port).Wait(Timeout)) throw new IOException(Loc.T("remote.timeout"));
            }
            catch (AggregateException ex) { t.Close(); throw ex.InnerException!; }
            catch (IOException) { t.Close(); throw; }
            t.ReceiveTimeout = t.SendTimeout = Timeout;
            return t;
        }

        Stream Tls(Stream s)
        {
            var x = new SslStream(s, false, (o, cert, chain, errors) =>
            {
                if (errors == SslPolicyErrors.None) return true;
                if (cert == null) return false;
                string print;
                using (var h = SHA256.Create()) print = string.Join(":", h.ComputeHash(cert.GetRawCertData()).Select(b => b.ToString("X2")));
                if (print == _site.Trusted || print == _agreed) return true;
                if (!_trust(print, errors.ToString())) return false;
                _agreed = print;
                return true;
            });
            x.AuthenticateAsClient(_site.Host, null, SslProtocols.Tls12, false);
            return x;
        }

        (int code, string text) Send(string cmd, bool secret = false)
        {
            if (_ctl == null) throw new RemoteException(Loc.T("remote.closed"));
            if (cmd.IndexOf('\r') >= 0 || cmd.IndexOf('\n') >= 0) throw new RemoteException(Loc.T("remote.badName"));
            var b = _enc.GetBytes(cmd + "\r\n");
            _ctl.Write(b, 0, b.Length);
            _ctl.Flush();
            return Reply();
        }

        string Line()
        {
            var chunk = new byte[4096];
            while (true)
            {
                int i = _buf.IndexOf((byte)'\n');
                if (i >= 0) { var s = _enc.GetString(_buf.GetRange(0, i).ToArray()).TrimEnd('\r'); _buf.RemoveRange(0, i + 1); return s; }
                if (_buf.Count > 1 << 20) throw new RemoteException(Loc.T("remote.closed"));
                int n = _ctl!.Read(chunk, 0, chunk.Length);
                if (n <= 0) throw new IOException(Loc.T("remote.closed"));
                for (int k = 0; k < n; k++) _buf.Add(chunk[k]);
            }
        }

        (int code, string text) Reply()
        {
            var l = Line();
            if (l.Length < 3 || !int.TryParse(l.Substring(0, 3), out var code)) throw new RemoteException(l);
            var all = new StringBuilder(l.Length > 4 ? l.Substring(4) : "");
            if (l.Length > 3 && l[3] == '-')
                while (true) { l = Line(); all.Append('\n').Append(l); if (l.StartsWith(code + " ")) break; }
            return (code, all.ToString());
        }

        static (int code, string text) Expect((int code, string text) r, int kind)
        {
            if (r.code / 100 != kind) throw new RemoteException(r.text.Trim() + " (" + r.code + ")", r.code);
            return r;
        }

        /// <summary>Passive mode: the address from the server's answer is not used, only the port (it is often a wrong inner one).</summary>
        TcpClient Data()
        {
            var r = Send("EPSV");
            var m = Regex.Match(r.text, @"\(\|\|\|(\d+)\|\)");
            if (r.code == 229 && m.Success) return Open(_site.Host, int.Parse(m.Groups[1].Value));
            r = Expect(Send("PASV"), 2);
            m = Regex.Match(r.text, @"(\d+),(\d+),(\d+),(\d+),(\d+),(\d+)");
            if (!m.Success) throw new RemoteException(r.text);
            return Open(_site.Host, int.Parse(m.Groups[5].Value) * 256 + int.Parse(m.Groups[6].Value));
        }

        void Transfer(string cmd, Action<Stream> work, string before = "")
        {
            Guard(() =>
            {
                using (var t = Data())
                {
                    if (before.Length > 0) Expect(Send(before), 3);
                    Expect(Send(cmd), 1);
                    Stream s = t.GetStream();
                    if (_tls) s = Tls(s);
                    using (s)
                    {
                        work(s);
                        // .NET Framework closes without saying goodbye: for the server the file would be cut off
                        if (s is SslStream ssl) try { ssl.ShutdownAsync().Wait(5000); } catch (AggregateException) { }
                    }
                }
                Expect(Reply(), 2);
                return 0;
            });
        }

        T Guard<T>(Func<T> f)
        {
            try { return f(); }
            catch (Exception ex) when (ex is SocketException || ex is AuthenticationException || ex is ObjectDisposedException || ex is IOException && !(ex is RemoteException)) { Dispose(); throw new RemoteException(ex.Message, 0, ex); }
        }

        public List<RemoteItem> List(string dir)
        {
            Expect(Guard(() => Send("CWD " + dir)), 2);
            var m = new MemoryStream();
            Transfer(_mlsd ? "MLSD" : "LIST -a", s => s.CopyTo(m));
            var r = new List<RemoteItem>();
            foreach (var l in _enc.GetString(m.ToArray()).Split('\n'))
            {
                var i = _mlsd ? ParseMlsd(l.TrimEnd('\r')) : ParseList(l.TrimEnd('\r'), DateTime.UtcNow);
                if (i == null || i.Name == "." || i.Name == ".." || i.Name.IndexOf('/') >= 0) continue;
                i.Path = RemoteSite.Join(dir, i.Name);
                r.Add(i);
            }
            return r;
        }

        public static RemoteItem? ParseMlsd(string l)
        {
            int sp = l.IndexOf(' ');
            if (sp < 0 || sp + 1 >= l.Length) return null;
            var f = l.Substring(0, sp).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).GroupBy(x => x[0].ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1]);
            var type = f.TryGetValue("type", out var t) ? t.ToLowerInvariant() : "file";
            if (type == "cdir" || type == "pdir") return null;
            return new RemoteItem { Name = l.Substring(sp + 1), Dir = type == "dir", Link = type.StartsWith("os.unix"), Size = f.TryGetValue("size", out var z) && long.TryParse(z, out var n) ? n : -1, Time = f.TryGetValue("modify", out var y) ? Stamp(y) : DateTime.MinValue };
        }

        static DateTime Stamp(string s) =>
            s.Length >= 14 && DateTime.TryParseExact(s.Substring(0, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : DateTime.MinValue;

        static readonly Regex Unix = new Regex(@"^([-dlbcps])[-rwxsStTl]{9}[.+@]?\s+\d+\s+(?:\S+\s+){1,2}(\d+)\s+(\w{3})\s+(\d{1,2})\s+(\d{4}|\d{1,2}:\d{2})\s(.+)$");
        static readonly Regex Dos = new Regex(@"^(\d{2})-(\d{2})-(\d{2,4})\s+(\d{1,2}):(\d{2})([AP]M)?\s+(<DIR>|\d+)\s+(.+)$");

        /// <summary>"drwxr-xr-x 2 user group 4096 Dec 18 21:45 name" and the Windows kind of it.</summary>
        public static RemoteItem? ParseList(string l, DateTime now)
        {
            var m = Unix.Match(l);
            if (m.Success)
            {
                var i = new RemoteItem { Name = m.Groups[6].Value, Dir = l[0] == 'd', Link = l[0] == 'l', Size = long.Parse(m.Groups[2].Value) };
                if (i.Link) { int a = i.Name.IndexOf(" -> ", StringComparison.Ordinal); if (a > 0) i.Name = i.Name.Substring(0, a); }
                var y = m.Groups[5].Value;
                if (DateTime.TryParseExact(m.Groups[3].Value + " " + m.Groups[4].Value + " " + (y.Contains(":") ? now.Year + " " + y : y + " 0:00"), "MMM d yyyy H:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d))
                    i.Time = y.Contains(":") && d > now.AddDays(1) ? d.AddYears(-1) : d;
                return i;
            }
            m = Dos.Match(l);
            if (!m.Success) return null;
            return new RemoteItem { Name = m.Groups[8].Value, Dir = m.Groups[7].Value == "<DIR>", Size = long.TryParse(m.Groups[7].Value, out var n) ? n : -1 };
        }

        public RemoteItem? Stat(string path)
        {
            var s = Guard(() => Send("SIZE " + path));
            if (s.code != 213)
            {
                // not a file, or a server without SIZE: look into the folder
                try { return List(RemoteSite.Parent(path)).FirstOrDefault(x => x.Path == path); }
                catch (RemoteException ex) when (ex.Code == 550) { return null; }
            }
            var t = Guard(() => Send("MDTM " + path));
            return new RemoteItem { Name = path.Substring(path.LastIndexOf('/') + 1), Path = path, Size = long.TryParse(s.text.Trim(), out var n) ? n : -1, Time = t.code == 213 ? Stamp(t.text.Trim()) : DateTime.MinValue };
        }

        public byte[] Read(string path)
        {
            var m = new MemoryStream();
            Transfer("RETR " + path, s => s.CopyTo(m));
            return m.ToArray();
        }

        public byte[] ReadFrom(string path, long offset)
        {
            var m = new MemoryStream();
            Transfer("RETR " + path, s => s.CopyTo(m), offset > 0 ? "REST " + offset : "");
            return m.ToArray();
        }

        public void Write(string path, byte[] data) => Transfer("STOR " + path, s => { s.Write(data, 0, data.Length); s.Flush(); });
        public void Rename(string from, string to) { Expect(Guard(() => Send("RNFR " + from)), 3); Expect(Guard(() => Send("RNTO " + to)), 2); }
        public void Delete(string path, bool dir) => Expect(Guard(() => Send((dir ? "RMD " : "DELE ") + path)), 2);
        public void MakeDir(string path) => Expect(Guard(() => Send("MKD " + path)), 2);

        public void Dispose()
        {
            try { _ctl?.Dispose(); } catch (IOException) { }
            _tcp?.Close();
            _ctl = null;
            _tcp = null;
            _tls = false;
            _buf.Clear();
        }
    }
}
