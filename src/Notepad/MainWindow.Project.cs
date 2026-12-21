using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>What differs from the server, with ticks; sends it and keeps the old files.</summary>
    sealed class DeployWindow : Dialog
    {
        readonly MainWindow _w;
        readonly ListBox _list = new ListBox { Height = 330, Margin = new Thickness(-6, 8, -6, 0) };
        readonly TextBlock _note = Ui.Label("", "muted", 12);
        readonly ComboBox _site = new ComboBox { Width = 250 };
        readonly TextBox _remote = new TextBox(), _skip = new TextBox { AcceptsReturn = true, Height = 110, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(6, 4, 6, 4), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        readonly Button _look, _go;
        readonly string _folder;
        Deploy? _d;
        CancellationTokenSource? _stop;
        public readonly List<(DeployItem x, CheckBox box)> Rows = new List<(DeployItem, CheckBox)>();

        public DeployWindow(MainWindow w, string folder, List<RemoteSite> sites, string current) : base(w, Loc.T("cmd.deploy"), 760)
        {
            _w = w;
            _folder = folder;
            FrameworkElement row(string key, FrameworkElement f) { var r = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; var l = Ui.Label(Loc.T(key)); l.Width = 150; r.Children.Add(l.DockTo(Dock.Left)); r.Children.Add(f); Body.Children.Add(r); return r; }
            row("dep.folder", Ui.Label(folder, "muted"));
            foreach (var s in sites) _site.Items.Add(new ComboBoxItem { Content = s.Title, Tag = s, IsSelected = s.Id == current });
            if (_site.SelectedItem == null && sites.Count > 0) _site.SelectedIndex = 0;
            _site.HorizontalAlignment = HorizontalAlignment.Left;
            row("dep.server", _site);
            row("server.folder", _remote);
            var more = Ui.TextButton(Loc.T("dep.skip"), () => _skip.Visibility = _skip.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
            more.HorizontalAlignment = HorizontalAlignment.Left;
            more.Margin = new Thickness(150, 8, 0, 0);
            Body.Children.Add(more);
            _skip.Margin = new Thickness(150, 6, 0, 0);
            Body.Children.Add(_skip);
            _site.SelectionChanged += (s, e) => Pick();
            _list.MouseDoubleClick += (s, e) => { if ((_list.SelectedItem as ListBoxItem)?.Tag is DeployItem x) _w.CompareDeploy(Site!, _d!, x); };
            Body.Children.Add(_list);
            _note.TextWrapping = TextWrapping.Wrap;
            _note.Margin = new Thickness(0, 8, 0, 0);
            Body.Children.Add(_note);
            _look = Ui.TextButton(Loc.T("dep.look"), () => { var _ = Look(); });
            _go = Ui.TextButton(Loc.T("dep.go", 0), () => { var _ = Go(); }, true);
            _go.IsEnabled = false;
            Buttons.Children.Add(_look);
            Buttons.Children.Add(_go);
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close));
            Body.Children.Add(Buttons);
            Closing += (s, e) => { _stop?.Cancel(); };
            Pick();
        }

        RemoteSite? Site => (_site.SelectedItem as ComboBoxItem)?.Tag as RemoteSite;

        void Pick()
        {
            var s = Site;
            if (s == null) return;
            _d = Deploy.Load(_folder, s.Id);
            _remote.Text = _d.Remote.Length > 0 ? _d.Remote : s.Folder;
            _skip.Text = _d.Skip.Replace("\r", "").Replace("\n", "\r\n");
            _list.Items.Clear();
            Rows.Clear();
            Count();
            _note.Text = Loc.T(_d.First ? "dep.first" : "dep.hint");
        }

        void Count()
        {
            int n = Rows.Count(r => r.box.IsChecked == true);
            _go.Content = Loc.T("dep.go", n);
            _go.IsEnabled = n > 0 && _stop == null;
        }

        public async Task Look()
        {
            if (_stop != null) { _stop.Cancel(); return; }
            var s = Site; var d = _d;
            if (s == null || d == null) return;
            d.Target("/" + _remote.Text.Trim().Trim('/'));
            d.Skip = _skip.Text.Replace("\r", "");
            var stop = _stop = new CancellationTokenSource();
            _look.Content = Loc.T("ff.stop");
            _list.Items.Clear();
            Rows.Clear();
            Count();
            try
            {
                var l = await _w.SiteDo(s, r => d.Compare(r, p => Dispatcher.BeginInvoke(new Action(() => _note.Text = Loc.T("dep.looking", p.Length > 0 ? p : "/"))), stop.Token));
                await Task.Run(() => d.Save());
                foreach (var x in l.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
                {
                    var t = new DockPanel();
                    t.Children.Add(Ui.Label(x.Foreign ? Loc.T("dep.foreign") : x.New ? Loc.T("dep.new") : "", x.Foreign ? "error" : "saved", 12).DockTo(Dock.Right));
                    t.Children.Add(Ui.Label(x.Path));
                    var c = new CheckBox { Content = t, IsChecked = !x.Foreign, Focusable = false };
                    c.Click += (o, e) => Count();
                    Rows.Add((x, c));
                    _list.Items.Add(new ListBoxItem { Content = c, Tag = x });
                }
                _note.Text = l.Count == 0 ? Loc.T("dep.same") : Loc.T("dep.found", l.Count) + (l.Any(x => x.Foreign) ? " " + Loc.T("dep.foreignNote") : "");
            }
            catch (OperationCanceledException) { _note.Text = Loc.T("ff.stopped"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _note.Text = ex.Message; }
            finally { _stop = null; _look.Content = Loc.T("dep.look"); Count(); }
        }

        public async Task Go()
        {
            var s = Site; var d = _d;
            if (s == null || d == null || _stop != null) return;
            var l = Rows.Where(r => r.box.IsChecked == true).ToList();
            if (Msg.Ask(this, Loc.T("dep.ask", l.Count, s.Title, d.Remote), Loc.T("dep.yes"), Loc.T("cancel")) != 0) return;
            var stop = _stop = new CancellationTokenSource();
            Count();
            var backup = Path.Combine(AppPaths.DataDir, "deploy", Regex.Replace(s.Title, @"[^\w.-]+", "_"), DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
            int done = 0;
            try
            {
                foreach (var (x, box) in l)
                {
                    if (stop.IsCancellationRequested) break;
                    _note.Text = Loc.T("dep.sending", done + 1, l.Count, x.Path);
                    await _w.SiteDo(s, r => { d.Send(r, x, backup); return 0; });
                    done++;
                    _list.Items.Remove(_list.Items.OfType<ListBoxItem>().First(i => i.Tag == x));
                    Rows.RemoveAll(r => r.x == x);
                }
                _note.Text = Loc.T("dep.done", done);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _note.Text = Loc.T("dep.failed", done, l.Count, ex.Message); }
            finally { _stop = null; Count(); try { d.Save(); } catch (IOException) { } }
            if (done > 0) _w.Info(Loc.T("dep.done", done), Directory.Exists(backup) ? new[] { (Loc.T("dep.backup"), (Action)(() => _w.OpenFolder(backup))) } : new (string, Action)[0]);
        }
    }

    // Projects, sending to the server, a shell of the server, the log of errors, language files, TODO.
    sealed partial class MainWindow
    {
        public Task<T> SiteDo<T>(RemoteSite s, Func<IRemote, T> f) => Link(s).Do(f);
        public void OpenFolder(string dir) => Shell(dir);

        void DeployDialog()
        {
            if (S.Folder.Length == 0) { Info(Loc.T("dep.noFolder"), (Loc.T("cmd.openFolder"), PickFolder)); return; }
            if (Sites.Count == 0) { Info(Loc.T("server.none"), (Loc.T("server.add"), () => EditSite(null))); return; }
            SaveAll();
            new DeployWindow(this, S.Folder, Sites, S.Server).Show();
        }

        public async void CompareDeploy(RemoteSite s, Deploy d, DeployItem x)
        {
            try
            {
                var there = x.New ? new byte[0] : await Link(s).Do(r => r.Read(RemoteSite.Join(d.Remote, x.Path)));
                var f = Path.Combine(d.Local, x.Path.Replace('/', '\\'));
                var here = TextFile.ReadShared(f);
                if (TextFile.LooksBinary(here) || TextFile.LooksBinary(there)) { Say(Loc.T("dep.binary")); return; }
                var t = TextFile.FromBytes(here);
                Compare(new CompareSide(Loc.T("cmp.server", x.Path), TextFile.FromBytes(there, t.Encoding).Text, Languages.Detect(f)), new CompareSide(f, t.Text, Languages.Detect(f)));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        // ------------------------------------------------------------------ the shell of a server

        async void SshTerminal(RemoteSite? s = null)
        {
            var ssh = Sites.Where(x => x.Protocol == "sftp").ToList();
            if (ssh.Count == 0) { Info(Loc.T("ssh.none"), (Loc.T("server.add"), () => EditSite(null))); return; }
            if (s == null && ssh.Count > 1 && !ssh.Any(x => x.Id == S.Server)) { var m = MenuOf(ssh.Select(x => (object)Item(x.Title, Fa.Server, () => SshTerminal(x)))); OpenMenu(m, _bar, System.Windows.Controls.Primitives.PlacementMode.Bottom); return; }
            s ??= ssh.FirstOrDefault(x => x.Id == S.Server) ?? ssh[0];
            Say(Loc.T("ssh.connecting", s.Title));
            try
            {
                var l = await SshOf(s.Id);
                _stMsg.Text = "";
                StartTerminal(s.Title, "ssh", (c, r, o, e) => new SshShell(l, c, r, o, e, s.Folder), true);
            }
            catch (IOException ex) { _stMsg.Text = ""; Info(ex.Message, (Loc.T("server.again"), () => SshTerminal(s))); }
        }

        // ------------------------------------------------------------------ projects

        static string ProjectFile(string folder)
        {
            using (var h = SHA1.Create()) return AppPaths.DataFile("project-" + string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(folder.TrimEnd('\\').ToLowerInvariant())).Take(8).Select(b => b.ToString("x2"))) + ".json");
        }

        IEnumerable<object> ProjectItems()
        {
            foreach (var p in S.Projects.ToList())
            {
                var i = Item(Path.GetFileName(p.TrimEnd('\\')) + "   " + Short(Path.GetDirectoryName(p) ?? ""), Fa.FolderTree, () => SwitchProject(p), null, true, Same(p, S.Folder));
                i.ToolTip = p;
                yield return i;
            }
            if (S.Projects.Count > 0) yield return new Separator();
            yield return Item(Loc.T("prj.add"), Fa.FolderPlus, () => { var f = Native.PickFolder(Hwnd, Loc.T("prj.add"), S.Folder); if (f != null) SwitchProject(f); });
            if (S.Folder.Length > 0 && !S.Projects.Any(p => Same(p, S.Folder))) yield return Item(Loc.T("prj.this", Path.GetFileName(S.Folder.TrimEnd('\\'))), Fa.Plus, () => { S.Projects.Add(S.Folder); Say(Loc.T("prj.added")); });
            if (S.Projects.Any(p => Same(p, S.Folder))) yield return Item(Loc.T("prj.remove", Path.GetFileName(S.Folder.TrimEnd('\\'))), Fa.Minus, () => { S.Projects.RemoveAll(p => Same(p, S.Folder)); try { File.Delete(ProjectFile(S.Folder)); } catch (IOException) { } });
        }

        /// <summary>Tabs, breakpoints, the address of the site, the server: each project has its own. Texts that are not saved wait in it.</summary>
        internal void SwitchProject(string folder)
        {
            if (Same(folder.TrimEnd('\\'), S.Folder.TrimEnd('\\'))) return;
            if (!Directory.Exists(folder)) { Info(Loc.T("open.gone", folder)); return; }
            if (!KeepChanges()) return;
            try
            {
                SaveSession(true);
                // the tabs that stood there before any project belong to the folder that was open with them
                var now = new SessionData { Active = _docs.IndexOf(Cur!), Tabs = _docs.Select(ToSession).ToList() };
                var o = Json.ParseObject(now.ToJson());
                o["folder"] = S.Folder; o["siteUrl"] = S.SiteUrl; o["server"] = S.Server; o["watches"] = S.Watches; o["log"] = S.LogPath; o["debug"] = S.DebugMode;
                if (S.Folder.Length > 0)
                {
                    AppPaths.WriteAtomic(ProjectFile(S.Folder), new UTF8Encoding(false).GetBytes(Json.Write(o)));
                    if (!S.Projects.Any(p => Same(p, S.Folder))) S.Projects.Add(S.Folder);
                }
                else if (_docs.Any(d => d.IsDirty)) { Info(Loc.T("prj.dirty")); return; }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("session.failed", ex.Message)); return; }
            StopDebugQuietly();
            if (_site != null) CloseTerminal(_site);
            StopLog();
            UnloadDocs();
            if (!S.Projects.Any(p => Same(p, folder))) S.Projects.Add(folder);
            S.Folder = folder;
            S.SiteUrl = ""; S.LogPath = ""; S.Watches.Clear();
            var data = new SessionData();
            try
            {
                var f = ProjectFile(folder);
                if (File.Exists(f))
                {
                    var t = File.ReadAllText(f, Encoding.UTF8);
                    data = SessionData.FromJson(t);
                    var o = Json.ParseObject(t);
                    S.SiteUrl = o.Str("siteUrl"); S.LogPath = o.Str("log"); S.Watches = o.Strings("watches"); S.DebugMode = o.Str("debug", "page");
                    if (o.Str("server").Length > 0) S.Server = o.Str("server");
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
            _activeAtStart = 0;
            Restore(data);
            if (_docs.Count == 0) NewDoc(); else Show(_docs[Math.Min(_docs.Count - 1, Math.Max(0, _activeAtStart))]);
            S.SidePanel = true;
            S.SideView = "folder";
            LoadTree();
            ShowSide();
            _siteBox.Items.Clear();
            SaveSession(false);
            _files.Clear();
            _view.FocusEditor();
            Say(Loc.T("prj.opened", Path.GetFileName(folder.TrimEnd('\\'))));
        }

        void StopDebugQuietly() { if (_dbg != null) StopDebug(); }

        /// <summary>All the tabs go from the window; their unsaved texts stay in the backup folder.</summary>
        void UnloadDocs()
        {
            _backupTimer.Stop(); _analyseTimer.Stop(); _wordTimer.Stop();
            if (_split) Split();
            DropGhost();
            ClearLineNote();
            foreach (var v in new[] { _ed1, _ed2, _map }) { v.Doc = null; v.Sci.Call(M.SetDocPointer, 0, 0); }
            _scratch.Call(M.SetDocPointer, 0, 0);
            _scratchDoc = null;
            foreach (var d in _docs) if (d.Loaded) { _scratch.Call(M.ReleaseDocument, 0, d.Ptr.ToInt64()); d.Ptr = IntPtr.Zero; }
            foreach (var d in _docs) _tabs.Children.Remove(d.Tab);
            _docs.Clear();
            _mru.Clear();
            _closed.Clear();
            _back.Clear();
            _infos.Children.Clear();
            _stickyKey = "?";
        }

        /// <summary>Backups that a project put away is waiting for.</summary>
        static IEnumerable<string> ProjectBackups()
        {
            foreach (var f in Directory.Exists(AppPaths.DataDir) ? Directory.GetFiles(AppPaths.DataDir, "project-*.json") : new string[0])
            {
                SessionData s;
                try { s = SessionData.FromJson(File.ReadAllText(f, Encoding.UTF8)); } catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { continue; }
                foreach (var t in s.Tabs) if (t.Backup.Length > 0) yield return t.Backup;
            }
        }

        // ------------------------------------------------------------------ the log of errors

        readonly DockPanel _logHost = new DockPanel();
        ListBox _logList = null!;
        TextBlock _logNote = null!;
        CheckBox _logBad = null!;
        bool _logOpen, _logBusy;
        long _logAt = -1;
        int _logNew;
        string _logTail = "";
        List<LogLine> _log = new List<LogLine>();
        readonly DispatcherTimer _logTimer = new DispatcherTimer();

        void BuildLog()
        {
            _logHost.Children.Clear();
            var bar = new DockPanel { Margin = new Thickness(8, 0, 8, 4), Height = 28 };
            var open = Ui.IconButton(Fa.FolderOpen, Loc.T("log.open"), PickLog, 12, 28, 26);
            bar.Children.Add(open.DockTo(Dock.Left));
            if (Sites.Count > 0) bar.Children.Add(Ui.IconButton(Fa.Server, Loc.T("log.server"), PickServerLog, 12, 28, 26).DockTo(Dock.Left));
            bar.Children.Add(Ui.IconButton(Fa.TrashCan, Loc.T("log.clear"), () => { _log.Clear(); ShowLog(); }, 12, 28, 26).DockTo(Dock.Left));
            _logBad = new CheckBox { Content = Loc.T("log.bad"), Margin = new Thickness(8, 0, 0, 0) };
            _logBad.Click += (s, e) => ShowLog();
            bar.Children.Add(_logBad.DockTo(Dock.Left));
            _logNote = Ui.Label("", "muted", 12);
            _logNote.Margin = new Thickness(14, 0, 0, 0);
            bar.Children.Add(_logNote);
            _logHost.Children.Add(bar.DockTo(Dock.Top));
            _logList = new ListBox { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5, ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(LogRow)) } };
            _logList.PreviewMouseLeftButtonUp += (s, e) => { if (ItemsControl.ContainerFromElement(_logList, (DependencyObject)e.OriginalSource) is ListBoxItem i && i.DataContext is LogLine l) { var _ = OpenLogLine(l); } };
            _logHost.Children.Add(_logList);
            ShowLog();
        }

        void LogPanel()
        {
            if (S.LogPath.Length == 0) { if (Sites.Count > 0) { OpenMenu(MenuOf(new object[] { Item(Loc.T("log.open"), Fa.FolderOpen, PickLog), Item(Loc.T("log.server"), Fa.Server, PickServerLog) }), _tabTools, System.Windows.Controls.Primitives.PlacementMode.Bottom); return; } PickLog(); return; }
            StartLog();
        }

        void PickLog()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("log.files") + "|*.log;*error*;*.txt|" + Loc.T("files.all") + "|*.*" };
            if (S.Folder.Length > 0) dlg.InitialDirectory = S.Folder;
            if (dlg.ShowDialog(this) != true) return;
            S.LogPath = dlg.FileName;
            StartLog();
        }

        void PickServerLog()
        {
            var s = Sites.FirstOrDefault(x => x.Id == S.Server) ?? Sites[0];
            var was = S.LogPath.StartsWith(s.Id + "|") ? S.LogPath.Substring(s.Id.Length + 1) : RemoteSite.Join(s.Folder, "error_log");
            var p = InputWindow.Ask(this, Loc.T("log.where", s.Title), was);
            if (p == null) return;
            S.LogPath = s.Id + "|" + p;
            StartLog();
        }

        RemoteSite? LogSite(out string path)
        {
            int i = S.LogPath.IndexOf('|');
            path = i < 0 ? S.LogPath : S.LogPath.Substring(i + 1);
            return i < 0 ? null : Sites.FirstOrDefault(x => x.Id == S.LogPath.Substring(0, i));
        }

        internal void StartLog()
        {
            _log.Clear();
            _logAt = -1;
            _logTail = "";
            _logNew = 0;
            _logOpen = true;
            ShowLog();
            ShowBottom("log");
            _logTimer.Interval = TimeSpan.FromSeconds(LogSite(out var where) == null ? 1 : 4);
            _logTimer.Start();
            var _ = ReadLog();
        }

        void StopLog()
        {
            _logTimer.Stop();
            _logOpen = false;
            _log.Clear();
            if (_results.Visibility == Visibility.Visible && _bottom == "log") AfterClose();
        }

        async Task ReadLog()
        {
            if (_logBusy || !_logOpen) return;
            _logBusy = true;
            var source = S.LogPath;
            try
            {
                var s = LogSite(out var path);
                long at = _logAt;
                const int First = 256 << 10;
                var (data, size) = s == null
                    ? await Task.Run(() =>
                    {
                        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            long from = at < 0 ? Math.Max(0, f.Length - First) : at > f.Length ? 0 : at;
                            f.Seek(from, SeekOrigin.Begin);
                            var b = new byte[Math.Min(f.Length - from, 4 << 20)];
                            int n = 0, k;
                            while (n < b.Length && (k = f.Read(b, n, b.Length - n)) > 0) n += k;
                            return (b.Take(n).ToArray(), from + n);
                        }
                    })
                    : await Link(s).Do(r =>
                    {
                        var i = r.Stat(path) ?? throw new RemoteException(Loc.T("open.gone", path));
                        long from = at < 0 ? Math.Max(0, i.Size - First) : at > i.Size ? 0 : at;
                        if (from == i.Size) return (new byte[0], from);
                        var b = r.ReadFrom(path, from);
                        return (b, from + b.Length);
                    });
                if (source != S.LogPath || !_logOpen) return;
                _logNote.Text = S.LogPath.Replace("|", ": ");
                _logNote.Fg("muted");
                _logAt = size;
                if (data.Length == 0) return;
                var text = _logTail + TextFile.Detect(data).Decode(data).Replace("\r", "");
                int nl = text.LastIndexOf('\n');
                _logTail = nl < 0 ? text : text.Substring(nl + 1);
                int bad = 0;
                var lines = (nl < 0 ? "" : text.Substring(0, nl)).Split('\n').ToList();
                if (at < 0 && size > First && lines.Count > 1) lines.RemoveAt(0);          // the first one is cut
                foreach (var x in lines) { if (x.Trim().Length == 0) continue; var l = LogLine.Parse(x); if (l.Level == "error" || l.Level == "warning") bad++; LogLine.Add(_log, l); }
                if (_log.Count > 5000) _log.RemoveRange(0, _log.Count - 5000);
                if (at >= 0 && bad > 0 && (_bottom != "log" || _results.Visibility != Visibility.Visible)) { _logNew += bad; if (_results.Visibility == Visibility.Visible) BottomTabs(); else Say(Loc.T("log.new", _logNew)); }
                ShowLog();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _logNote.Text = ex.Message;
                _logNote.Fg("error");
                // a server that does not let in is not asked every four seconds
                if (S.LogPath.Contains("|")) _logTimer.Stop();
            }
            finally { _logBusy = false; }
        }

        void ShowLog()
        {
            if (_logList == null) return;
            bool end = _logList.Items.Count == 0 || _logList.SelectedIndex < 0;
            _logList.ItemsSource = (_logBad.IsChecked == true ? _log.Where(l => l.Level == "error" || l.Level == "warning") : _log).ToList();
            if (end && _logList.Items.Count > 0) _logList.ScrollIntoView(_logList.Items[_logList.Items.Count - 1]);
        }

        internal async Task OpenLogLine(LogLine l)
        {
            if (l.File.Length == 0) return;
            var f = LogLine.Find(l.File, S.Folder);
            if (f.Length > 0) { if (Open(f) == null) return; }
            else
            {
                // not in the folder here: from the server that wrote the log
                var s = LogSite(out _);
                if (s == null) { Say(Loc.T("open.gone", l.File)); return; }
                await OpenRemote(s, new RemoteItem { Name = l.File.Substring(l.File.LastIndexOf('/') + 1), Path = l.File });
                if (Cur?.Remote?.Path != l.File) return;
            }
            Sci.GoToLine(l.Line - 1);
            _view.FocusEditor();
        }

        // ------------------------------------------------------------------ language files

        async void LangCheck()
        {
            var w = new LangWindow(this, S.Folder);
            w.ShowDialog();
            if (w.Base.Length > 0) await CheckLanguages(w.Base, w.Other);
        }

        internal async Task CheckLanguages(string a, string b)
        {
            Say(Loc.T("goto.looking"));
            var hits = new List<FileHit>();
            var errors = new List<string>();
            var missing = new List<(string from, string to, string key)>();
            var sums = new Dictionary<string, int>();
            await Task.Run(() =>
            {
                foreach (var f in new FolderSearch { Root = a, Masks = "*.php;*.json;*.inc" }.EnumerateFiles(CancellationToken.None))
                {
                    var rel = f.Substring(a.TrimEnd('\\').Length + 1);
                    var g = Path.Combine(b, rel);
                    bool json = f.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
                    try
                    {
                        var x = LangFiles.Read(TextFile.Load(f, null, Eol.CrLf).Text, json);
                        if (x.Count == 0) continue;
                        if (!File.Exists(g)) { hits.Add(new FileHit { Path = f, Line = 1, Text = "✕ " + Loc.T("lng.noFile", x.Count) }); sums["missing"] = sums.TryGetValue("missing", out var m0) ? m0 + x.Count : x.Count; continue; }
                        var t = TextFile.Load(g, null, Eol.CrLf).Text;
                        foreach (var p in LangFiles.Compare(rel, x, LangFiles.Read(t, json)))
                        {
                            sums[p.Kind] = sums.TryGetValue(p.Kind, out var n) ? n + 1 : 1;
                            if (p.Kind == "missing") missing.Add((f, g, p.Key));
                            int at = LineStart(t, p.Line);
                            var v = p.Text.Replace("\r", "").Replace("\n", "↵");
                            hits.Add(new FileHit { Path = g, Line = p.Line, Index = at, Text = (p.Kind == "missing" || p.Kind == "empty" ? "✕ " : "") + p.Key + "  ·  " + Loc.T("lng." + p.Kind) + (v.Length > 0 ? ": " + (v.Length > 120 ? v.Substring(0, 120) + "…" : v) : "") });
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) { errors.Add(rel + ": " + ex.Message); }
                }
            });
            _stMsg.Text = "";
            int c(string k) => sums.TryGetValue(k, out var n) ? n : 0;
            ShowResults(Loc.T("lng.done", Path.GetFileName(b.TrimEnd('\\')), c("missing"), c("empty"), c("holes"), c("same"), c("extra")) + (errors.Count > 0 ? "  ·  " + Loc.T("ff.errors", errors.Count) : ""), hits.OrderBy(h => !h.Text.StartsWith("✕")).ThenBy(h => h.Path).ThenBy(h => h.Line).ToList(), errors);
            if (missing.Count > 0) Info(Loc.T("lng.add", missing.Count), (Loc.T("lng.addYes"), () => AddMissing(missing)));
        }

        static int LineStart(string t, int line) { int i = 0; while (--line > 0) { int n = t.IndexOf('\n', i); if (n < 0) break; i = n + 1; } return i; }

        /// <summary>Puts the lines of the first language into the other one, to be translated there.</summary>
        internal void AddMissing(List<(string from, string to, string key)> l)
        {
            int n = 0;
            var rest = 0;
            foreach (var g in l.GroupBy(x => x.to).Take(20))
            {
                string src;
                try { src = TextFile.Load(g.First().from, null, Eol.CrLf).Text.Replace("\r\n", "\n"); } catch (IOException) { continue; }
                var add = new StringBuilder();
                foreach (var x in g)
                {
                    var m = Regex.Match(src, @"^[ \t]*\$\w+" + string.Concat(x.key.Split('.').Select(k => @"\[\s*['""]?" + Regex.Escape(k) + @"['""]?\s*\]")) + @"\s*=\s*(?:'(?:[^'\\]|\\[\s\S])*'|""(?:[^""\\]|\\[\s\S])*"")\s*;[^\n]*", RegexOptions.Multiline);
                    if (m.Success) { add.Append(m.Value.Trim()).Append('\n'); n++; } else rest++;
                }
                if (add.Length == 0) continue;
                var d = Open(g.Key);
                if (d == null || !Editable()) continue;
                var t = Sci.Text;
                int at = t.LastIndexOf("?>", StringComparison.Ordinal);
                if (at < 0 || t.Substring(at + 2).Trim().Length > 0) at = t.Length;
                var eol = TextFile.EolString(d.Eol);
                int b = new Utf8Map(t).ToByte(at);
                Sci.Replace(b, b, (at > 0 && t[at - 1] != '\n' ? eol : "") + add.ToString().Replace("\n", eol));
                Sci.Call(M.GotoPos, b);
            }
            Info(Loc.T("lng.added", n) + (rest > 0 ? " " + Loc.T("lng.rest", rest) : ""));
        }

        // ------------------------------------------------------------------ TODO

        ListBox _todo = null!;
        bool _todoBusy;

        async void ShowTodo()
        {
            if (_todoBusy) return;
            _todoBusy = true;
            try
            {
                if (_todo.Items.Count == 0) _todo.Items.Add(new ListBoxItem { Content = Ui.Label(Loc.T("server.loading"), "muted"), IsHitTestVisible = false });
                var root = S.Folder;
                var open = _docs.Where(d => d.Path.Length > 0 && d.Loaded).ToDictionary(d => d.Path, TextOf, StringComparer.OrdinalIgnoreCase);
                var l = await Task.Run(() =>
                {
                    var r = new List<FileHit>();
                    if (root.Length == 0 || !Directory.Exists(root)) { foreach (var x in open) r.AddRange(Todo.Find(x.Value, x.Key)); return r; }
                    foreach (var f in new FolderSearch { Root = root, Masks = "*.php;*.inc;*.phtml;*.js;*.ts;*.css;*.scss;*.html;*.htm;*.tpl;*.sql;*.py;*.cs;*.java;*.cpp;*.h;*.sh;*.bat;*.ps1;*.yml;*.yaml;*.ini" }.EnumerateFiles(CancellationToken.None))
                    {
                        if (f.IndexOf(".min.", StringComparison.Ordinal) > 0 || f.IndexOf("\\vendor\\", StringComparison.OrdinalIgnoreCase) > 0) continue;
                        try
                        {
                            if (!open.TryGetValue(f, out var t)) { if (new FileInfo(f).Length > 2 << 20) continue; var data = TextFile.ReadShared(f); t = TextFile.Detect(data).Decode(data); }
                            r.AddRange(Todo.Find(t, f));
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                        if (r.Count > 3000) break;
                    }
                    return r;
                });
                _todo.Items.Clear();
                foreach (var g in l.GroupBy(h => h.Path))
                {
                    var head = Ui.Label(Where(g.Key) + (Where(g.Key).Length > 0 ? "\\" : "") + Path.GetFileName(g.Key), "accent", 12);
                    head.FontWeight = FontWeights.SemiBold;
                    _todo.Items.Add(new ListBoxItem { Content = head, IsHitTestVisible = false, Focusable = false });
                    foreach (var h in g) { var t = Ui.Label(h.Text, h.Text.StartsWith("FIXME") || h.Text.StartsWith("BUG") ? "error" : "text"); _todo.Items.Add(new ListBoxItem { Content = t, Tag = h, ToolTip = h.Text + "\n" + Loc.T("pal.line", h.Line) }); }
                }
                if (l.Count == 0) { var t = Ui.Label(Loc.T("todo.none"), "muted"); t.TextWrapping = TextWrapping.Wrap; _todo.Items.Add(new ListBoxItem { Content = t, IsHitTestVisible = false }); }
            }
            finally { _todoBusy = false; }
        }
    }

    /// <summary>One line of the log: time, how often, the text in the colour of its kind.</summary>
    sealed class LogRow : DockPanel
    {
        readonly TextBlock _time = Ui.Label("", "muted", 12), _times = Ui.Label("", "accent", 12), _text = Ui.Label("", "text", 12.5);

        public LogRow()
        {
            _time.Width = 92;
            _times.Width = 44;
            Children.Add(_time.DockTo(Dock.Left));
            Children.Add(_times.DockTo(Dock.Left));
            Children.Add(_text);
            DataContextChanged += (s, e) =>
            {
                if (!(DataContext is LogLine l)) return;
                _time.Text = l.Time == null ? "" : l.Time.Value.Date == DateTime.Today ? l.Time.Value.ToString("HH:mm:ss") : l.Time.Value.ToString("dd.MM HH:mm");
                _times.Text = l.Times > 1 ? "×" + l.Times : "";
                _text.Text = l.Text;
                _text.Fg(l.Level == "error" ? "error" : l.Level == "warning" ? "changed" : l.Level == "notice" ? "muted" : "text");
                ToolTip = l.Text;
                Cursor = l.File.Length > 0 ? Cursors.Hand : null;
            };
        }
    }

    sealed class LangWindow : Dialog
    {
        public string Base = "", Other = "";

        public LangWindow(MainWindow w, string folder) : base(w, Loc.T("cmd.langCheck"), 620)
        {
            var found = folder.Length > 0 ? LangFiles.Guess(folder) : new List<string>();
            var t = Ui.Label(Loc.T("lng.hint"), "muted", 12);
            t.TextWrapping = TextWrapping.Wrap;
            Body.Children.Add(t);
            TextBox row(string key, string v)
            {
                var r = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var l = Ui.Label(Loc.T(key));
                l.Width = 130;
                r.Children.Add(l.DockTo(Dock.Left));
                var b = new TextBox { Text = v };
                var pick = Ui.TextButton("…", () => { var f = Native.PickFolder(new System.Windows.Interop.WindowInteropHelper(this).Handle, Loc.T(key), b.Text.Length > 0 ? b.Text : folder); if (f != null) b.Text = f; });
                pick.MinWidth = 34; pick.Height = 28; pick.Padding = new Thickness(6, 0, 6, 0);
                r.Children.Add(pick.DockTo(Dock.Right));
                r.Children.Add(b);
                Body.Children.Add(r);
                return b;
            }
            var a = row("lng.base", found.Count > 0 ? found[0] : "");
            var o = row("lng.other", found.Count > 1 ? found[1] : "");
            var ok = Ui.TextButton(Loc.T("lng.go"), () => { if (!Directory.Exists(a.Text.Trim()) || !Directory.Exists(o.Text.Trim())) { t.Text = Loc.T("lng.choose"); t.Fg("error"); return; } Base = a.Text.Trim(); Other = o.Text.Trim(); Close(); }, true);
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
        }
    }
}
