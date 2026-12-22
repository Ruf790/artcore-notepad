using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A file of a server that is open in a tab: the tab has a local copy of it.</summary>
    sealed class RemoteFile
    {
        public string Site = "", Path = "";
        /// <summary>As it was when it was read or written: another one on the server means that somebody else changed it.</summary>
        public long Size = -1, Time;
        public bool Waiting;

        public override string ToString() => Site + "\n" + Path + "\n" + Size + "\n" + Time + "\n" + (Waiting ? "1" : "");
        public static RemoteFile? Parse(string s)
        {
            var p = s.Split('\n');
            return p.Length < 5 ? null : new RemoteFile { Site = p[0], Path = p[1], Size = long.TryParse(p[2], out var z) ? z : -1, Time = long.TryParse(p[3], out var t) ? t : 0, Waiting = p[4] == "1" };
        }
        public void Set(RemoteItem i) { Size = i.Size; Time = i.Time.Ticks; }
        public bool Same(RemoteItem i) => i.Size == Size && (i.Time == DateTime.MinValue || Time == 0 || i.Time.Ticks == Time);
    }

    /// <summary>One connection; its work goes one after another, away from the window.</summary>
    sealed class ServerLink
    {
        public readonly RemoteSite Site;
        readonly MainWindow _w;
        IRemote? _r;
        readonly SemaphoreSlim _one = new SemaphoreSlim(1);
        string? _password, _keyPassword;

        public ServerLink(MainWindow w, RemoteSite s) { _w = w; Site = s; }
        public string Home => _r?.Home ?? "/";

        public static string Hide(string s) => s.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
        public static string Open(string s)
        {
            try { return s.Length == 0 ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
            catch (Exception ex) when (ex is CryptographicException || ex is FormatException) { return ""; }       // the file came from another computer
        }

        public async Task<T> Do<T>(Func<IRemote, T> f)
        {
            await _one.WaitAsync();
            try
            {
                if (_r == null || !_r.Connected) await Connect();
                try { return await Task.Run(() => f(_r!)); }
                catch (RemoteException) when (!_r!.Connected)
                {
                    // the server closed a connection that was idle: once more
                    await Connect();
                    return await Task.Run(() => f(_r!));
                }
            }
            finally { _one.Release(); }
        }

        public Task Do(Action<IRemote> f) => Do<object?>(r => { f(r); return null; });

        /// <summary>The login of the server for another kind of connection; asks for the password when it is not saved.</summary>
        public (string password, string keyPassword, Func<string, string, bool> trust) Login()
        {
            if (_password == null)
            {
                _password = Open(Site.Secret);
                if (_password.Length == 0 && Site.KeyFile.Length == 0)
                {
                    _password = PasswordWindow.Ask(_w, Loc.T("server.password", Site.User + "@" + Site.Host)) ?? "";
                    if (_password.Length == 0) { _password = null; throw new RemoteException(Loc.T("server.cancelled")); }
                }
            }
            if (_keyPassword == null) _keyPassword = Open(Site.KeySecret);
            return (_password, _keyPassword, Trust);
        }

        public void Forget() => _password = null;

        bool Trust(string print, string kind) => (bool)_w.Dispatcher.Invoke(new Func<bool>(() =>
            {
                var q = Site.Trusted.Length > 0 ? Loc.T("server.keyChanged", Site.Host, print) : Loc.T(Site.Protocol == "sftp" ? "server.keyNew" : "server.certificate", Site.Host, print, kind);
                if (Msg.Ask(_w, q, Loc.T("server.trust"), Loc.T("cancel")) != 0) return false;
                Site.Trusted = print;
                _w.SaveSites();
                return true;
            }));

        async Task Connect()
        {
            var (_password, _keyPassword, trust) = Login();
            _r?.Dispose();
            _r = Site.Protocol == "sftp" ? (IRemote)new SshRemote(Site, _password, _keyPassword, trust) : new FtpRemote(Site, _password, trust);
            var r = _r;
            try { await Task.Run(() => r.Connect()); }
            catch (RemoteException ex) when (ex.Code == 530 || ex.Code == 430) { Forget(); throw; }
        }

        public void Close() { try { _r?.Dispose(); } catch (IOException) { } _r = null; }
    }

    // The files of a server in the side panel: opened, changed and saved as if they were here.
    sealed partial class MainWindow
    {
        List<RemoteSite>? _sites;
        readonly Dictionary<string, ServerLink> _links = new Dictionary<string, ServerLink>();
        ComboBox _siteBox = null!;
        TreeView _serverTree = null!;
        FrameworkElement _serverPanel = null!;
        bool _siteFilling;

        List<RemoteSite> Sites => _sites ??= RemoteSite.Load();
        public void SaveSites() { try { RemoteSite.Save(Sites); RefreshPages(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); } }
        RemoteSite? Site => (_siteBox.SelectedItem as ComboBoxItem)?.Tag as RemoteSite;

        ServerLink Link(RemoteSite s)
        {
            if (!_links.TryGetValue(s.Id, out var l)) _links[s.Id] = l = new ServerLink(this, s);
            return l;
        }

        UIElement BuildServer()
        {
            var p = new DockPanel();
            _siteBox = new ComboBox { Margin = new Thickness(10, 2, 10, 6) };
            _siteBox.SelectionChanged += (s, e) => { if (_siteFilling) return; S.Server = Site?.Id ?? ""; LoadServer(); };
            p.Children.Add(_siteBox.DockTo(Dock.Top));
            _serverTree = new TreeView();
            _serverTree.PreviewMouseRightButtonDown += (s, e) => { var i = ItemAt(e.OriginalSource); if (i != null) i.IsSelected = true; };
            _serverTree.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var i = ItemAt(e.OriginalSource);
                if (i == null || !(i.Tag is RemoteItem r) || e.OriginalSource is System.Windows.Shapes.Path) return;
                if (r.Dir) i.IsExpanded = !i.IsExpanded; else { var _ = OpenRemote(Site!, r); }
            };
            _serverTree.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && _serverTree.SelectedItem is TreeViewItem i && i.Tag is RemoteItem r) { if (r.Dir) i.IsExpanded = !i.IsExpanded; else { var _ = OpenRemote(Site!, r); } e.Handled = true; } };
            _serverTree.MouseRightButtonUp += (s, e) => { if (_serverTree.SelectedItem is TreeViewItem i && i.Tag is RemoteItem) { OpenMenu(ServerMenu(i), i, PlacementMode.MousePoint); e.Handled = true; } };
            p.Children.Add(_serverTree);
            return p;
        }

        void ShowServer()
        {
            if (Sites.Count > 0 && _siteBox.Items.Count != Sites.Count) FillSites();
            if (_serverTree.Items.Count == 0 && Site != null) ServerHint(Loc.T("server.connectHint"), () => LoadServer());
            if (Sites.Count == 0) { _siteBox.Visibility = Visibility.Collapsed; ServerHint(Loc.T("server.none"), () => EditSite(null), Loc.T("server.add")); }
        }

        void ServerHint(string text, Action act, string? button = null)
        {
            _serverTree.Items.Clear();
            var p = new StackPanel { Margin = new Thickness(6, 10, 10, 0) };
            var t = Ui.Label(text, "muted");
            t.TextWrapping = TextWrapping.Wrap;
            t.MaxWidth = Math.Max(120, S.SideWidth - 50);
            p.Children.Add(t);
            var b = Ui.TextButton(button ?? Loc.T("server.connect"), act, true);
            b.Margin = new Thickness(0, 10, 0, 0);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(b);
            _serverTree.Items.Add(new ListBoxItem { Content = p, Focusable = false });
        }

        void FillSites()
        {
            _siteFilling = true;
            _siteBox.Visibility = Visibility.Visible;
            _siteBox.Items.Clear();
            foreach (var s in Sites)
            {
                var i = new ComboBoxItem { Content = s.Title, Tag = s };
                _siteBox.Items.Add(i);
                if (s.Id == S.Server) _siteBox.SelectedItem = i;
            }
            if (_siteBox.SelectedItem == null && _siteBox.Items.Count > 0) _siteBox.SelectedIndex = 0;
            _siteFilling = false;
        }

        void EditSite(RemoteSite? s)
        {
            var w = new SiteWindow(this, s);
            w.ShowDialog();
            if (w.Result == null) return;
            if (s == null) Sites.Add(w.Result);
            if (_links.TryGetValue(w.Result.Id, out var l)) { l.Close(); _links.Remove(w.Result.Id); }
            SaveSites();
            S.Server = w.Result.Id;
            _serverTree.Items.Clear();
            FillSites();
            ShowSide();
            LoadServer();
        }

        void RemoveSite()
        {
            var s = Site;
            if (s == null || Msg.Ask(this, Loc.T("server.removeAsk", s.Title), Loc.T("server.remove"), Loc.T("cancel")) != 0) return;
            if (_links.TryGetValue(s.Id, out var l)) { l.Close(); _links.Remove(s.Id); }
            Sites.Remove(s);
            SaveSites();
            _serverTree.Items.Clear();
            _siteBox.Items.Clear();
            ShowSide();
        }

        public async void LoadServer()
        {
            var s = Site;
            if (s == null) return;
            _serverTree.Items.Clear();
            var root = ServerNode(s, new RemoteItem { Name = s.Title, Path = s.Folder.Length > 0 ? s.Folder : "/", Dir = true }, 0);
            _serverTree.Items.Add(root);
            root.IsExpanded = true;
            await Task.CompletedTask;
        }

        TreeViewItem ServerNode(RemoteSite s, RemoteItem r, int level)
        {
            var icon = new TextBlock { FontSize = 13, Width = 20, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Ui.SetFileIcon(icon, r.Dir ? "dir" : Ui.IconKey(r.Name));
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(icon);
            head.Children.Add(new TextBlock { Text = r.Name + (r.Link ? " ↗" : ""), Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var i = new TreeViewItem { Header = head, Tag = r, Padding = new Thickness(4 + level * 14, 0, 0, 0) };
            if (!r.Dir) { i.ToolTip = r.Path + (r.Size >= 0 ? "\n" + r.Size.ToString("N0", Loc.Culture) + " B" : "") + (r.Time > DateTime.MinValue ? "\n" + r.Time.ToLocalTime().ToString("g", Loc.Culture) : ""); return i; }
            i.Items.Add(null);
            i.Expanded += (o, e) => { if (e.OriginalSource != i) return; Ui.SetFileIcon(icon, "odir"); if (i.Items.Count == 1 && i.Items[0] == null) { var _ = FillServer(s, i); } };
            i.Collapsed += (o, e) => { if (e.OriginalSource == i) Ui.SetFileIcon(icon, "dir"); };
            return i;
        }

        async Task FillServer(RemoteSite s, TreeViewItem item)
        {
            var dir = ((RemoteItem)item.Tag).Path;
            int level = (int)((item.Padding.Left - 4) / 14) + 1;
            item.Items.Clear();
            var wait = new TreeViewItem { Header = Ui.Label(Loc.T("server.loading"), "muted"), Padding = new Thickness(4 + level * 14, 0, 0, 0) };
            item.Items.Add(wait);
            try
            {
                var l = await Link(s).Do(r => r.List(dir));
                item.Items.Clear();
                foreach (var r in l.OrderBy(x => !x.Dir).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Take(5000)) item.Items.Add(ServerNode(s, r, level));
            }
            catch (RemoteException ex)
            {
                item.Items.Clear();
                item.Items.Add(null);
                item.IsExpanded = false;
                ServerError(ex, () => item.IsExpanded = true);
            }
        }

        void ServerError(Exception ex, Action again) => Info(ex.Message, (Loc.T("server.again"), again), (Loc.T("server.edit"), () => EditSite(Site)));

        ContextMenu ServerMenu(TreeViewItem i)
        {
            var r = (RemoteItem)i.Tag;
            var s = Site!;
            var dirItem = r.Dir ? i : i.Parent as TreeViewItem ?? i;
            var dir = r.Dir ? r.Path : RemoteSite.Parent(r.Path);
            bool root = _serverTree.Items.Contains(i);
            var l = new List<object>();
            if (!r.Dir)
            {
                l.Add(Item(Loc.T("tree.open"), Fa.FileLines, () => { var _ = OpenRemote(s, r); }));
                l.Add(Item(Loc.T("server.download"), Fa.Download, () => Download(s, r)));
                l.Add(new Separator());
            }
            l.Add(Item(Loc.T("server.upload"), Fa.Upload, () => Upload(s, dir, dirItem)));
            if (Cur != null && Cur.Remote == null) l.Add(Item(Loc.T("server.uploadTab", Cur.Name), "", () => UploadTab(s, dir, dirItem)));
            l.Add(Item(Loc.T("tree.newFile"), Fa.FileCirclePlus, () => Ask("tree.newFile", "", n => ServerDo(s, dirItem, c => { if (c.Stat(RemoteSite.Join(dir, n)) != null) throw new RemoteException(Loc.T("server.exists", n)); c.Write(RemoteSite.Join(dir, n), new byte[0]); }))));
            l.Add(Item(Loc.T("tree.newFolder"), Fa.FolderPlus, () => Ask("tree.newFolder", "", n => ServerDo(s, dirItem, c => c.MakeDir(RemoteSite.Join(dir, n))))));
            l.Add(new Separator());
            l.Add(Item(Loc.T("tab.copyPath"), Fa.Copy, () => Copy(r.Path)));
            if (s.Protocol == "sftp") l.Add(Item(Loc.T("ff.inHere"), Fa.MagnifyingGlass, () => FindOnServer(s, dir)));
            if (!root)
            {
                var parent = i.Parent as TreeViewItem ?? i;
                l.Add(Item(Loc.T("tab.rename"), Fa.Pen, () => Ask("tab.rename", r.Name, n => ServerDo(s, parent, c => c.Rename(r.Path, RemoteSite.Join(RemoteSite.Parent(r.Path), n)), () =>
                {
                    foreach (var d in _docs.Where(d => d.Remote?.Site == s.Id && d.Remote.Path == r.Path)) d.Remote!.Path = RemoteSite.Join(RemoteSite.Parent(r.Path), n);
                }))));
                l.Add(Item(Loc.T("server.delete"), Fa.TrashCan, () =>
                {
                    if (Msg.Ask(this, Loc.T("server.deleteAsk", r.Path), Loc.T("server.delete"), Loc.T("cancel")) == 0) ServerDo(s, parent, c => c.Delete(r.Path, r.Dir));
                }));
            }
            if (r.Dir) { l.Add(new Separator()); l.Add(Item(Loc.T("tree.refresh"), Fa.Rotate, () => { i.IsExpanded = true; var _ = FillServer(s, i); })); }
            return MenuOf(l);
        }

        void Ask(string key, string value, Action<string> done)
        {
            var n = InputWindow.Ask(this, Loc.T(key), value);
            if (n == null || n == value) return;
            if (n.IndexOf('/') >= 0 || n == "." || n == "..") { Info(Loc.T("tree.badName", n)); return; }
            done(n);
        }

        async void ServerDo(RemoteSite s, TreeViewItem refresh, Action<IRemote> f, Action? then = null)
        {
            try { await Link(s).Do(f); then?.Invoke(); await FillServer(s, refresh); }
            catch (RemoteException ex) { Info(ex.Message); }
        }

        async void Download(RemoteSite s, RemoteItem r)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = Clean(r.Name), Filter = Loc.T("files.all") + "|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            try { var data = await Link(s).Do(c => c.Read(r.Path)); File.WriteAllBytes(dlg.FileName, data); Say(Loc.T("server.downloaded", r.Name)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        async void Upload(RemoteSite s, string dir, TreeViewItem item)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = Loc.T("files.all") + "|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            foreach (var f in dlg.FileNames)
            {
                try { if (!await Put(s, RemoteSite.Join(dir, Path.GetFileName(f)), File.ReadAllBytes(f))) return; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("server.uploadFailed", Path.GetFileName(f), ex.Message)); return; }
            }
            Say(Loc.Plural("server.uploaded", dlg.FileNames.Length));
            await FillServer(s, item);
        }

        /// <summary>Asks before it writes over a file that is there.</summary>
        async Task<bool> Put(RemoteSite s, string path, byte[] data)
        {
            var old = await Link(s).Do(c => c.Stat(path));
            if (old != null && Msg.Ask(this, Loc.T("server.overwrite", path), Loc.T("server.overwriteYes"), Loc.T("cancel")) != 0) return false;
            await Link(s).Do(c => c.Write(path, data));
            return true;
        }

        async void UploadTab(RemoteSite s, string dir, TreeViewItem item)
        {
            var d = Cur!;
            try
            {
                var data = d.Encoding.Encode(TextOf(d));
                if (!await Put(s, RemoteSite.Join(dir, d.Name), data)) return;
                Say(Loc.T("server.saved", d.Name));
                await FillServer(s, item);
            }
            catch (RemoteException ex) { Info(Loc.T("server.uploadFailed", d.Name, ex.Message)); }
        }

        // ------------------------------------------------------------------ a file in a tab

        public async Task OpenRemote(RemoteSite s, RemoteItem r)
        {
            var open = _docs.FirstOrDefault(d => d.Remote?.Site == s.Id && d.Remote.Path == r.Path);
            if (open != null) { Show(open); _view.FocusEditor(); return; }
            if (r.Size > 50 << 20) { Info(Loc.T("server.big", r.Name)); return; }
            Say(Loc.T("server.opening", r.Name));
            try
            {
                var got = await Link(s).Do(c => (data: c.Read(r.Path), stat: c.Stat(r.Path)));
                var local = s.LocalCopy(r.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(local)!);
                File.WriteAllBytes(local, got.data);
                var d = Open(local);
                if (d == null) return;
                d.Remote = new RemoteFile { Site = s.Id, Path = r.Path };
                d.Remote.Set(got.stat ?? r);
                S.Recent.RemoveAll(x => Same(x, local));
                UpdateTab(d);
                UpdateCrumbs(true);
                _stMsg.Text = "";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { ServerError(ex, () => { var _ = OpenRemote(s, r); }); }
        }

        /// <summary>After the copy here is saved: to the server. When the file there is not the one that was opened, the user decides.</summary>
        public async Task SendRemote(Doc d, bool force = false)
        {
            var r = d.Remote!;
            var s = Sites.FirstOrDefault(x => x.Id == r.Site);
            if (s == null) { Info(Loc.T("server.gone", d.Name)); return; }
            r.Waiting = true;
            try
            {
                var data = File.ReadAllBytes(d.Path);
                if (!force)
                {
                    var now = await Link(s).Do(c => c.Stat(r.Path));
                    if (now != null && !r.Same(now))
                    {
                        Info(Loc.T("server.changed", d.Name), (Loc.T("server.overwriteYes"), () => { var _ = SendRemote(d, true); }), (Loc.T("cmp.compare"), () => CompareRemote(d)), (Loc.T("disk.reload"), () => { var _ = ReloadRemote(d); }));
                        return;
                    }
                }
                var stat = await Link(s).Do(c =>
                {
                    c.Write(r.Path, data);
                    var i = c.Stat(r.Path);
                    if (i != null && i.Size >= 0 && i.Size != data.Length) throw new RemoteException(Loc.T("server.notWhole", i.Size, data.Length));
                    return i;
                });
                if (stat != null) r.Set(stat); else { r.Size = data.Length; r.Time = 0; }
                r.Waiting = false;
                Say(Loc.T("server.saved", d.Name));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Info(Loc.T("server.uploadFailed", d.Name, ex.Message), (Loc.T("server.again"), () => { var _ = SendRemote(d); }));
            }
            finally { UpdateTab(d); _backupTimer.Start(); }
        }

        async Task<byte[]?> RemoteBytes(Doc d)
        {
            var s = Sites.FirstOrDefault(x => x.Id == d.Remote!.Site);
            if (s == null) { Info(Loc.T("server.gone", d.Name)); return null; }
            try { return await Link(s).Do(c => c.Read(d.Remote!.Path)); }
            catch (RemoteException ex) { Info(ex.Message); return null; }
        }

        async Task ReloadRemote(Doc d)
        {
            var data = await RemoteBytes(d);
            if (data == null) return;
            var s = Sites.First(x => x.Id == d.Remote!.Site);
            try
            {
                var stat = await Link(s).Do(c => c.Stat(d.Remote!.Path));
                FileHistory.Add(d.Path, d.Encoding.Encode(TextOf(d)));
                File.WriteAllBytes(d.Path, data);
                if (stat != null) d.Remote!.Set(stat);
                d.Remote!.Waiting = false;
                Reload(d, d.Encoding);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        async void CompareRemote(Doc d)
        {
            var data = await RemoteBytes(d);
            if (data != null) Compare(new CompareSide(Loc.T("cmp.server", d.Name), TextFile.FromBytes(data, d.Encoding).Text, d.Lang), SideOf(d));
        }
    }

    sealed class PasswordWindow : Dialog
    {
        readonly PasswordBox _box = new PasswordBox { Height = 28, Padding = new Thickness(6, 4, 6, 0), Margin = new Thickness(0, 6, 0, 0) };
        bool _ok;

        PasswordWindow(Window owner, string title) : base(owner, title, 420)
        {
            Paint(_box);
            Body.Children.Add(_box);
            var ok = Ui.TextButton("OK", () => { _ok = true; Close(); }, true);
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Loaded += (s, e) => _box.Focus();
        }

        public static void Paint(PasswordBox b)
        {
            b.SetResourceReference(Control.BackgroundProperty, "c.field");
            b.SetResourceReference(Control.ForegroundProperty, "c.text");
            b.SetResourceReference(Control.BorderBrushProperty, "c.border");
            b.SetResourceReference(PasswordBox.CaretBrushProperty, "c.text");
        }

        public static string? Ask(Window owner, string title)
        {
            var w = new PasswordWindow(owner, title);
            w.ShowDialog();
            return w._ok && w._box.Password.Length > 0 ? w._box.Password : null;
        }
    }

    sealed class SiteWindow : Dialog
    {
        public RemoteSite? Result;

        public SiteWindow(Window owner, RemoteSite? s) : base(owner, Loc.T(s == null ? "server.add" : "server.edit"), 520)
        {
            var x = s ?? new RemoteSite { Id = Guid.NewGuid().ToString("N").Substring(0, 12) };
            FrameworkElement row(string key, FrameworkElement field)
            {
                var r = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
                var l = Ui.Label(Loc.T(key));
                l.Width = 150;
                r.Children.Add(l.DockTo(Dock.Left));
                r.Children.Add(field);
                Body.Children.Add(r);
                return r;
            }
            TextBox text(string v) => new TextBox { Text = v };
            PasswordBox secret() { var p = new PasswordBox { Height = 28, Padding = new Thickness(6, 4, 6, 0) }; PasswordWindow.Paint(p); return p; }

            var proto = new ComboBox();
            foreach (var p in new[] { ("sftp", "SFTP (SSH)"), ("ftps", "FTP + TLS"), ("ftp", "FTP") })
            {
                var i = new ComboBoxItem { Content = p.Item2, Tag = p.Item1 };
                proto.Items.Add(i);
                if (p.Item1 == x.Protocol) proto.SelectedItem = i;
            }
            var name = text(x.Name); var host = text(x.Host); var port = text(x.Port > 0 ? x.Port.ToString() : ""); var user = text(x.User); var folder = text(x.Folder);
            var pass = secret(); var key = text(x.KeyFile); var keyPass = secret();
            port.ToolTip = Loc.T("server.portTip");
            row("server.name", name);
            row("server.protocol", proto);
            row("server.host", host);
            row("server.port", port);
            row("server.user", user);
            row("server.pass", pass);
            var keyRow = new DockPanel();
            var pick = Ui.TextButton("…", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("files.all") + "|*.*", InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh") }; if (d.ShowDialog(this) == true) key.Text = d.FileName; });
            pick.MinWidth = 34; pick.Height = 28; pick.Padding = new Thickness(6, 0, 6, 0);
            keyRow.Children.Add(pick.DockTo(Dock.Right));
            keyRow.Children.Add(key);
            var k1 = row("server.key", keyRow);
            var k2 = row("server.keyPass", keyPass);
            row("server.folder", folder);
            var keep = new CheckBox { Content = Loc.T("server.keepPass"), IsChecked = s == null || s.Secret.Length > 0 || s.KeySecret.Length > 0, Margin = new Thickness(150, 10, 0, 0) };
            Body.Children.Add(keep);
            var note = Ui.Label("", "muted", 12);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 10, 0, 0);
            Body.Children.Add(note);
            string sel() => (string)((ComboBoxItem)proto.SelectedItem).Tag;
            void change()
            {
                k1.Visibility = k2.Visibility = sel() == "sftp" ? Visibility.Visible : Visibility.Collapsed;
                note.Text = (s != null && (s.Secret.Length > 0 || s.KeySecret.Length > 0) ? Loc.T("server.passKept") + " " : "") + (sel() == "ftp" ? Loc.T("server.ftpWarn") : "");
            }
            proto.SelectionChanged += (o, e) => change();
            change();
            var ok = Ui.TextButton(Loc.T("cmd.save"), () =>
            {
                var h = host.Text.Trim();
                // ftp://host/… pasted from a browser
                var m = System.Text.RegularExpressions.Regex.Match(h, @"^(?:\w+://)?(?:[^@/]*@)?([^/:]+)(?::(\d+))?");
                if (!m.Success || user.Text.Trim().Length == 0) { note.Text = Loc.T("server.needHost"); note.Fg("error"); return; }
                int.TryParse(port.Text.Trim().Length > 0 ? port.Text : m.Groups[2].Value, out var n);
                if (x.Host != m.Groups[1].Value || x.Protocol != sel() || x.Port != n) x.Trusted = "";
                x.Name = name.Text.Trim(); x.Protocol = sel(); x.Host = m.Groups[1].Value; x.Port = n > 0 && n < 65536 ? n : 0; x.User = user.Text.Trim(); x.KeyFile = sel() == "sftp" ? key.Text.Trim().Trim('"') : "";
                x.Folder = "/" + folder.Text.Trim().Trim('/');
                if (keep.IsChecked != true) x.Secret = x.KeySecret = "";
                else
                {
                    if (pass.Password.Length > 0) x.Secret = ServerLink.Hide(pass.Password);
                    if (keyPass.Password.Length > 0) x.KeySecret = ServerLink.Hide(keyPass.Password);
                }
                Result = x;
                Close();
            }, true);
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Loaded += (o, e) => (s == null ? name : host).Focus();
        }
    }
}
