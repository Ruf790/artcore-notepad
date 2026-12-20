using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using ArtCore.Notepad.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace ArtCore.Notepad
{
    /// <summary>SFTP through SSH.NET. The library is loaded only when a server is opened.</summary>
    sealed class SshRemote : IRemote
    {
        readonly RemoteSite _site;
        readonly string _password, _keyPassword;
        /// <summary>(fingerprint, kind of the key) → go on?</summary>
        readonly Func<string, string, bool> _trust;
        SftpClient? _c;

        public SshRemote(RemoteSite site, string password, string keyPassword, Func<string, string, bool> trust) { _site = site; _password = password; _keyPassword = keyPassword; _trust = trust; }

        public bool Connected => _c != null && _c.IsConnected;
        public string Home { get; private set; } = "/";

        public void Connect()
        {
            Dispose();
            bool refused = false;
            try
            {
                _c = new SftpClient(Login(_site, _password, _keyPassword)) { OperationTimeout = TimeSpan.FromSeconds(60), KeepAliveInterval = TimeSpan.FromSeconds(30) };
                _c.HostKeyReceived += (s, e) => refused = !Trusted(_site, e, _trust);
                _c.Connect();
                Home = _c.WorkingDirectory;
            }
            catch (Exception ex) when (Fails(ex)) { Dispose(); throw Say(_site, ex, refused); }
        }

        public static bool Fails(Exception ex) => ex is SshException || ex is SocketException || ex is IOException && !(ex is RemoteException) || ex is InvalidOperationException || ex is UnauthorizedAccessException;

        public static RemoteException Say(RemoteSite site, Exception ex, bool refused) =>
            new RemoteException(refused ? Loc.T("remote.refused") : ex is SshAuthenticationException ? Loc.T("remote.login") : Loc.T("remote.connect", site.Host, ex.Message), ex is SshAuthenticationException ? 530 : 0, ex);

        public static bool Trusted(RemoteSite site, HostKeyEventArgs e, Func<string, string, bool> trust) => e.CanTrust = e.FingerPrintSHA256 == site.Trusted || trust(e.FingerPrintSHA256, e.HostKeyName);

        public static ConnectionInfo Login(RemoteSite _site, string _password, string _keyPassword)
        {
            var ways = new List<AuthenticationMethod>();
            if (_site.KeyFile.Length > 0) ways.Add(new PrivateKeyAuthenticationMethod(_site.User, _keyPassword.Length > 0 ? new PrivateKeyFile(_site.KeyFile, _keyPassword) : new PrivateKeyFile(_site.KeyFile)));
            if (_password.Length > 0)
            {
                ways.Add(new PasswordAuthenticationMethod(_site.User, _password));
                // many servers ask for the password this way
                var k = new KeyboardInteractiveAuthenticationMethod(_site.User);
                k.AuthenticationPrompt += (s, e) => { foreach (var p in e.Prompts) if (p.Request.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0) p.Response = _password; };
                ways.Add(k);
            }
            if (ways.Count == 0) throw new RemoteException(Loc.T("remote.login"), 530);
            return new ConnectionInfo(_site.Host, _site.RealPort, _site.User, ways.ToArray()) { Timeout = TimeSpan.FromSeconds(20) };
        }

        T Do<T>(Func<SftpClient, T> f)
        {
            if (_c == null) throw new RemoteException(Loc.T("remote.closed"));
            try { return f(_c); }
            catch (SftpPathNotFoundException ex) { throw new RemoteException(ex.Message, 550, ex); }
            catch (Exception ex) when (ex is SshConnectionException || ex is SshOperationTimeoutException || ex is SocketException || ex is ObjectDisposedException) { Dispose(); throw new RemoteException(ex.Message, 0, ex); }
            catch (SshException ex) { throw new RemoteException(ex.Message, 553, ex); }
        }

        static RemoteItem Item(Renci.SshNet.Sftp.ISftpFile f) => new RemoteItem { Name = f.Name, Path = f.FullName, Dir = f.IsDirectory, Link = f.IsSymbolicLink, Size = f.Length, Time = f.LastWriteTimeUtc };

        public List<RemoteItem> List(string dir) => Do(c => c.ListDirectory(dir).Where(f => f.Name != "." && f.Name != "..").Select(f => { var i = Item(f); i.Path = RemoteSite.Join(dir, f.Name); return i; }).ToList());

        public RemoteItem? Stat(string path)
        {
            try { return Do(c => Item(c.Get(path))); }
            catch (RemoteException ex) when (ex.Code == 550) { return null; }
        }

        public byte[] Read(string path) => Do(c => c.ReadAllBytes(path));
        public byte[] ReadFrom(string path, long offset) => Do(c =>
        {
            using (var f = c.OpenRead(path))
            {
                if (offset > f.Length) return new byte[0];
                f.Seek(offset, SeekOrigin.Begin);
                var m = new MemoryStream();
                f.CopyTo(m);
                return m.ToArray();
            }
        });

        public void Write(string path, byte[] data) => Do(c => { using (var m = new MemoryStream(data)) c.UploadFile(m, path, true); return 0; });
        public void Rename(string from, string to) => Do(c => { c.RenameFile(from, to); return 0; });
        public void Delete(string path, bool dir) => Do(c => { if (dir) c.DeleteDirectory(path); else c.DeleteFile(path); return 0; });
        public void MakeDir(string path) => Do(c => { c.CreateDirectory(path); return 0; });

        public void Dispose()
        {
            var c = _c;
            _c = null;
            try { c?.Dispose(); } catch (Exception ex) when (ex is SshException || ex is SocketException || ex is ObjectDisposedException) { }
        }
    }

    /// <summary>SSH of a saved server: a shell for the terminal, a way to a port that is only open there.</summary>
    sealed class SshLink : IDisposable
    {
        readonly SshClient _c;
        ForwardedPortLocal? _port;
        public SshClient Client => _c;

        public SshLink(RemoteSite site, string password, string keyPassword, Func<string, string, bool> trust)
        {
            bool refused = false;
            _c = new SshClient(SshRemote.Login(site, password, keyPassword)) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
            _c.HostKeyReceived += (s, e) => refused = !SshRemote.Trusted(site, e, trust);
            try { _c.Connect(); }
            catch (Exception ex) when (SshRemote.Fails(ex)) { _c.Dispose(); throw SshRemote.Say(site, ex, refused); }
        }

        /// <summary>The port here that leads to host:port as the server sees it.</summary>
        public int Tunnel(string host, int port)
        {
            _port = new ForwardedPortLocal("127.0.0.1", host, (uint)port);
            _c.AddForwardedPort(_port);
            _port.Start();
            return (int)_port.BoundPort;
        }

        /// <summary>Runs a command and gives back all it wrote.</summary>
        public (byte[] data, string error, int code) Run(string command, System.Threading.CancellationToken ct)
        {
            try
            {
                using (var c = _c.CreateCommand(command))
                // on another thread: it waits for the server a little, and the window must not
                using (ct.Register(() => System.Threading.Tasks.Task.Run(() => { try { c.CancelAsync(); } catch (Exception ex) when (SshRemote.Fails(ex) || ex is ObjectDisposedException) { } })))
                {
                    var a = c.BeginExecute();
                    var m = new MemoryStream();
                    c.OutputStream.CopyTo(m);
                    c.EndExecute(a);
                    return (m.ToArray(), c.Error, c.ExitStatus ?? -1);
                }
            }
            catch (Exception ex) when (SshRemote.Fails(ex) || ex is ObjectDisposedException || ex is OperationCanceledException) { ct.ThrowIfCancellationRequested(); throw new RemoteException(ex.Message, 0, ex); }
        }

        public bool Connected => _c.IsConnected;

        public void Dispose() { try { _port?.Dispose(); _c.Dispose(); } catch (Exception ex) when (SshRemote.Fails(ex) || ex is ObjectDisposedException) { } }
    }
}
