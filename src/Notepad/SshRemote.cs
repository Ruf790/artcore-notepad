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
                _c = new SftpClient(new ConnectionInfo(_site.Host, _site.RealPort, _site.User, ways.ToArray()) { Timeout = TimeSpan.FromSeconds(20) }) { OperationTimeout = TimeSpan.FromSeconds(60), KeepAliveInterval = TimeSpan.FromSeconds(30) };
                _c.HostKeyReceived += (s, e) =>
                {
                    e.CanTrust = e.FingerPrintSHA256 == _site.Trusted || _trust(e.FingerPrintSHA256, e.HostKeyName);
                    refused = !e.CanTrust;
                };
                _c.Connect();
                Home = _c.WorkingDirectory;
            }
            catch (Exception ex) when (ex is SshException || ex is SocketException || ex is IOException && !(ex is RemoteException) || ex is InvalidOperationException || ex is UnauthorizedAccessException)
            {
                Dispose();
                throw new RemoteException(refused ? Loc.T("remote.refused") : ex is SshAuthenticationException ? Loc.T("remote.login") : Loc.T("remote.connect", _site.Host, ex.Message), ex is SshAuthenticationException ? 530 : 0, ex);
            }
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
}
