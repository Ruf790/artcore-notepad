using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A row of the grid: what came from the database and what was changed here.</summary>
    sealed class DbRow : INotifyPropertyChanged
    {
        public object?[] Old;
        public readonly Dictionary<int, object?> New = new Dictionary<int, object?>();
        public bool Added, Deleted;
        public DbRow(object?[] v) { Old = v; }
        public object? this[int i] => New.TryGetValue(i, out var v) ? v : Old[i];
        public bool Changed => Added || Deleted || New.Count > 0;
        public event PropertyChangedEventHandler? PropertyChanged;
        public event Action? Redraw;
        public void Say() { Redraw?.Invoke(); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("")); }
    }

    sealed class DbCell : Border
    {
        public static readonly DependencyProperty ColProperty = DependencyProperty.Register("Col", typeof(int), typeof(DbCell));
        readonly TextBlock _t = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        DbRow? _row;

        public DbCell()
        {
            Child = _t;
            DataContextChanged += (s, e) => { if (_row != null) _row.Redraw -= Fill; _row = DataContext as DbRow; if (_row != null) _row.Redraw += Fill; Fill(); };
            Unloaded += (s, e) => { if (_row != null) _row.Redraw -= Fill; };
            Loaded += (s, e) => { if (_row != null) { _row.Redraw -= Fill; _row.Redraw += Fill; Fill(); } };
        }

        public static string Show(object? v) => v == null ? "NULL" : v is byte[] b ? (b.Length == 0 ? "" : "0x" + string.Concat(b.Take(24).Select(x => x.ToString("X2"))) + (b.Length > 24 ? "…  " + b.Length.ToString("N0", Loc.Culture) + " B" : "")) : (string)v;

        void Fill()
        {
            int c = (int)GetValue(ColProperty);
            if (_row == null || c >= _row.Old.Length) { _t.Text = ""; return; }
            var v = _row[c];
            var s = Show(v);
            _t.Text = (s.Length > 300 ? s.Substring(0, 300) + "…" : s).Replace("\r", "").Replace('\n', '↵');
            _t.Fg(v == null || v is byte[] ? "muted" : "text");
            _t.FontStyle = v == null ? FontStyles.Italic : FontStyles.Normal;
            _t.TextDecorations = _row.Deleted ? TextDecorations.Strikethrough : null;
            if (_row.Deleted || _row.Added || _row.New.ContainsKey(c)) { this.Bg("selected"); Opacity = _row.Deleted ? 0.6 : 1; } else { Background = System.Windows.Media.Brushes.Transparent; Opacity = 1; }
        }
    }

    /// <summary>One connection to a database; its work goes one after another, away from the window.</summary>
    sealed class DbLink : IDisposable
    {
        public readonly DbSite Site;
        readonly MainWindow _w;
        readonly SemaphoreSlim _one = new SemaphoreSlim(1);
        MySqlClient? _c;
        SshLink? _ssh;
        string? _password;
        string _host = "";
        int _port;
        public string Database = "";
        public bool NoBackslash => _c?.NoBackslash == true;
        public string Version => _c?.Version ?? "";
        public bool Busy => _one.CurrentCount == 0;

        public DbLink(MainWindow w, DbSite s) { _w = w; Site = s; Database = s.Database; }

        public async Task<T> Do<T>(Func<MySqlClient, T> f)
        {
            await _one.WaitAsync();
            try
            {
                if (_c == null || !_c.Connected || _ssh != null && !_ssh.Connected) await Connect();
                return await Task.Run(() => f(_c!));
            }
            finally { _one.Release(); }
        }

        /// <summary>Another connection with the same login, for long work: the first one stays free.</summary>
        public DbLink Twin(string database) => new DbLink(_w, Site) { Database = database, _password = _password };
        /// <summary>The next work begins with a new connection.</summary>
        public void Renew() => Close();

        public Task<List<DbResult>> Query(string sql, int max) => Do(c => c.Query(sql, max));

        async Task Connect()
        {
            Close();
            if (_password == null)
            {
                _password = ServerLink.Open(Site.Secret);
                // an empty password is usual on one's own computer: asked for only when the server does not let in
            }
            _host = Site.Host; _port = Site.Port;
            if (Site.Through.Length > 0)
            {
                _ssh = await _w.SshOf(Site.Through);
                var s = _ssh;
                _port = await Task.Run(() => s.Tunnel(Site.Host, Site.Port));
                _host = "127.0.0.1";
            }
            var c = new MySqlClient();
            for (int turn = 0; ; turn++)
                try { await Task.Run(() => c.Connect(_host, _port, Site.User, _password, Database, Site.Tls)); break; }
                catch (DbException ex) when (ex.Code == 1045 && turn < 3)
                {
                    var p = PasswordWindow.Ask(_w, Loc.T("server.password", Site.User + "@" + Site.Host));
                    if (p == null) { _password = null; throw; }
                    _password = p;
                }
                catch (DbException ex) when (ex.Code == 1049 && Database.Length > 0) { Database = ""; }
            _c = c;
        }

        /// <summary>Stops the query that runs now, over a second connection.</summary>
        public async Task Stop()
        {
            var c = _c;
            if (c == null || !Busy) return;
            int id = c.Thread;
            await Task.Run(() => { try { using (var k = new MySqlClient()) { k.Connect(_host, _port, Site.User, _password ?? "", "", Site.Tls); k.Query("KILL QUERY " + id, 0); } } catch (DbException) { } });
        }

        void Close() { _c?.Dispose(); _c = null; _ssh?.Dispose(); _ssh = null; }
        public void Dispose() => Close();
    }

    // The databases in the side panel, the rows of a table under the text, SQL run from the editor.
    sealed partial class MainWindow
    {
        List<DbSite>? _dbSites;
        List<DbSite> DbSites => _dbSites ??= DbSite.Load();
        readonly Dictionary<string, DbLink> _dbs = new Dictionary<string, DbLink>();
        TreeView _dbTree = null!;
        FrameworkElement _dbPanel = null!;
        DbLink? _db;
        readonly HashSet<string> _dbWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void SaveDbs() { try { DbSite.Save(DbSites); RefreshPages(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); } }

        DbLink DbOf(DbSite s)
        {
            if (!_dbs.TryGetValue(s.Id, out var l)) _dbs[s.Id] = l = new DbLink(this, s);
            // a connection without a database of its own goes on with the one that was used last
            if (l.Database.Length == 0 && S.NamesDb.StartsWith(s.Id + "/", StringComparison.Ordinal)) l.Database = S.NamesDb.Substring(s.Id.Length + 1);
            return l;
        }

        /// <summary>An SSH connection to one of the saved servers, with its own login.</summary>
        public async Task<SshLink> SshOf(string id)
        {
            var s = Sites.FirstOrDefault(x => x.Id == id && x.Protocol == "sftp") ?? throw new RemoteException(Loc.T("ssh.none"));
            var (p, k, trust) = Link(s).Login();
            try { return await Task.Run(() => new SshLink(s, p, k, trust)); }
            catch (RemoteException ex) when (ex.Code == 530) { Link(s).Forget(); throw; }
        }

        UIElement BuildDb()
        {
            _dbTree = new TreeView();
            _dbTree.PreviewMouseRightButtonDown += (s, e) => { var i = ItemAt(e.OriginalSource); if (i != null) i.IsSelected = true; };
            _dbTree.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var i = ItemAt(e.OriginalSource);
                if (i == null || e.OriginalSource is System.Windows.Shapes.Path) return;
                if (i.Tag is DbNode n && n.Table.Length > 0 && n.Column.Length == 0) { var _ = ShowTable(n.Link, n.Database, n.Table); }
                else if (i.HasItems) i.IsExpanded = !i.IsExpanded;
            };
            _dbTree.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && _dbTree.SelectedItem is TreeViewItem i && i.Tag is DbNode n && n.Table.Length > 0) { var _ = ShowTable(n.Link, n.Database, n.Table); e.Handled = true; } };
            _dbTree.MouseRightButtonUp += (s, e) => { if (_dbTree.SelectedItem is TreeViewItem i && i.Tag is DbNode n) { OpenMenu(DbMenu(i, n), i, PlacementMode.MousePoint); e.Handled = true; } };
            return _dbPanel = _dbTree;
        }

        sealed class DbNode { public DbLink Link = null!; public string Database = "", Table = "", Column = ""; }

        void ShowDbs()
        {
            if (_dbTree.Items.Count == DbSites.Count && DbSites.Count > 0) return;
            _dbTree.Items.Clear();
            if (DbSites.Count == 0)
            {
                var p = new StackPanel { Margin = new Thickness(6, 10, 10, 0) };
                var t = Ui.Label(Loc.T("db.none"), "muted");
                t.TextWrapping = TextWrapping.Wrap;
                t.MaxWidth = Math.Max(120, S.SideWidth - 50);
                p.Children.Add(t);
                var b = Ui.TextButton(Loc.T("db.add"), () => EditDb(null), true);
                b.Margin = new Thickness(0, 10, 0, 0);
                b.HorizontalAlignment = HorizontalAlignment.Left;
                p.Children.Add(b);
                _dbTree.Items.Add(new ListBoxItem { Content = p, Focusable = false });
                return;
            }
            foreach (var s in DbSites) _dbTree.Items.Add(Branch(new DbNode { Link = DbOf(s) }, s.Title, Fa.Server, 0, FillDatabases));
        }

        TreeViewItem Branch(DbNode n, string title, string icon, int level, Func<DbNode, TreeViewItem, int, Task>? fill, string note = "")
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var g = Ui.Icon(icon, level == 0 ? "accent" : "muted", 12);
            g.Width = 20;
            head.Children.Add(g);
            head.Children.Add(new TextBlock { Text = title, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            if (note.Length > 0) head.Children.Add(Ui.Label(note, "muted", 11.5));
            var i = new TreeViewItem { Header = head, Tag = n, Padding = new Thickness(4 + level * 14, 0, 0, 0) };
            if (fill == null) return i;
            i.Items.Add(null);
            i.Expanded += async (s, e) =>
            {
                if (e.OriginalSource != i || i.Items.Count != 1 || i.Items[0] != null) return;
                i.Items.Clear();
                i.Items.Add(new TreeViewItem { Header = Ui.Label(Loc.T("server.loading"), "muted"), Padding = new Thickness(18 + level * 14, 0, 0, 0) });
                try { await fill(n, i, level + 1); }
                catch (IOException ex)
                {
                    i.Items.Clear();
                    i.Items.Add(null);
                    i.IsExpanded = false;
                    Info(ex.Message, (Loc.T("server.again"), () => i.IsExpanded = true), (Loc.T("server.edit"), () => EditDb(n.Link.Site)));
                }
            };
            return i;
        }

        static string Cell(DbResult r, int row, int col) => DbCell.Show(r.Rows[row][col]);

        async Task FillDatabases(DbNode n, TreeViewItem i, int level)
        {
            var r = (await n.Link.Query("SHOW DATABASES", 5000))[0];
            _db ??= n.Link;
            var own = Enumerable.Range(0, r.Rows.Count).Select(k => Cell(r, k, 0)).Where(x => !SystemDbs.Contains(x)).ToList();
            // the only database that is not one of the server itself: that is the one
            if (_db == n.Link && n.Link.Database.Length == 0 && own.Count == 1) await UseDb(n.Link, own[0]);
            DbStatusText();
            i.Items.Clear();
            var sys = new[] { "information_schema", "performance_schema", "mysql", "sys" };
            foreach (var x in Enumerable.Range(0, r.Rows.Count).Select(k => Cell(r, k, 0)).OrderBy(x => sys.Contains(x)).ThenBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var b = Branch(new DbNode { Link = n.Link, Database = x }, x, Fa.Database, level, FillTables);
                i.Items.Add(b);
                if (x == n.Link.Database) b.IsExpanded = true;
            }
        }

        async Task FillTables(DbNode n, TreeViewItem i, int level)
        {
            NamesFrom(n.Link, n.Database);
            var r = (await n.Link.Query("SHOW FULL TABLES FROM " + SqlText.Name(n.Database), 20000))[0];
            await UseDb(n.Link, n.Database);
            i.Items.Clear();
            for (int k = 0; k < r.Rows.Count; k++)
            {
                var t = Cell(r, k, 0);
                _dbWords.Add(t);
                i.Items.Add(Branch(new DbNode { Link = n.Link, Database = n.Database, Table = t }, t, Cell(r, k, 1) == "VIEW" ? Fa.Eye : Fa.Table, level, FillColumns));
            }
            if (r.Rows.Count == 0) i.Items.Add(new TreeViewItem { Header = Ui.Label(Loc.T("db.noTables"), "muted"), Padding = new Thickness(18 + level * 14, 0, 0, 0) });
            else if (r.Rows.Count < 2000)
            {
                // the names of the columns for the word completion in SQL
                var c = (await n.Link.Query("SELECT DISTINCT COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = " + SqlText.Value(n.Database), 20000))[0];
                for (int k = 0; k < c.Rows.Count; k++) _dbWords.Add(Cell(c, k, 0));
            }
        }

        async Task FillColumns(DbNode n, TreeViewItem i, int level)
        {
            var r = (await n.Link.Query("SHOW FULL COLUMNS FROM " + SqlText.Name(n.Table) + " FROM " + SqlText.Name(n.Database), 5000))[0];
            i.Items.Clear();
            for (int k = 0; k < r.Rows.Count; k++)
            {
                var b = Branch(new DbNode { Link = n.Link, Database = n.Database, Table = n.Table, Column = Cell(r, k, 0) }, Cell(r, k, 0), Cell(r, k, 4) == "PRI" ? Fa.Key : Fa.Minus, level, null, Cell(r, k, 1));
                var note = Cell(r, k, 8);
                if (note.Length > 0) b.ToolTip = note;
                i.Items.Add(b);
            }
        }

        async Task UseDb(DbLink l, string database)
        {
            _db = l;
            NamesFrom(l, database);
            if (l.Database != database) { await l.Query("USE " + SqlText.Name(database), 0); l.Database = database; }
            DbStatusText();
        }

        ContextMenu DbMenu(TreeViewItem i, DbNode n)
        {
            var l = new List<object>();
            var full = SqlText.Name(n.Table);
            if (n.Table.Length > 0)
            {
                l.Add(Item(Loc.T("db.rows"), Fa.Table, () => { var _ = ShowTable(n.Link, n.Database, n.Table); }));
                l.Add(Item(Loc.T("db.structure"), Fa.Code, async () =>
                {
                    try { var r = (await n.Link.Query("SHOW CREATE TABLE " + SqlText.Name(n.Database) + "." + full, 1))[0]; NewDoc(Cell(r, 0, 1).Replace("\n", "\r\n") + ";\r\n", n.Table + ".sql", Languages.Get("sql")); }
                    catch (IOException ex) { Info(ex.Message); }
                }));
                if (n.Column.Length == 0) l.Add(Item(Loc.T("bak.table"), Fa.Download, () => new BackupWindow(this, n.Link, n.Database, n.Table).Show()));
                l.Add(new Separator());
            }
            else if (n.Database.Length > 0) { l.Add(Item(Loc.T("db.query"), Fa.Code, async () => { try { await UseDb(n.Link, n.Database); } catch (IOException ex) { Info(ex.Message); return; } NewDoc("-- " + n.Link.Site.Title + " / " + n.Database + ", Ctrl+Enter\r\nSELECT ", n.Database + ".sql", Languages.Get("sql")); Sci.Call(M.DocumentEnd); _view.FocusEditor(); })); l.Add(Item(Loc.T("cmd.dbBackup"), Fa.Download, () => new BackupWindow(this, n.Link, n.Database).Show())); l.Add(Item(Loc.T("cmd.dbLoad"), Fa.Upload, () => LoadSql(n.Link, n.Database))); l.Add(new Separator()); }
            if (n.Database.Length > 0) l.Add(Item(Loc.T("db.copyName"), Fa.Copy, () => Copy(n.Column.Length > 0 ? n.Column : n.Table.Length > 0 ? n.Table : n.Database)));
            else
            {
                l.Add(Item(Loc.T("server.edit"), Fa.Pen, () => EditDb(n.Link.Site)));
                l.Add(Item(Loc.T("server.remove"), Fa.TrashCan, () =>
                {
                    if (Msg.Ask(this, Loc.T("db.removeAsk", n.Link.Site.Title), Loc.T("server.remove"), Loc.T("cancel")) != 0) return;
                    n.Link.Dispose();
                    _dbs.Remove(n.Link.Site.Id);
                    if (_db == n.Link) _db = null;
                    DbSites.Remove(n.Link.Site);
                    SaveDbs();
                    DbStatusText();
                    _dbTree.Items.Clear();
                    ShowDbs();
                }));
            }
            if (n.Column.Length == 0) l.Add(Item(Loc.T("tree.refresh"), Fa.Rotate, () => { i.IsExpanded = false; i.Items.Clear(); i.Items.Add(null); i.IsExpanded = true; }));
            return MenuOf(l);
        }

        void EditDb(DbSite? s)
        {
            var w = new DbWindow(this, s, Sites.Where(x => x.Protocol == "sftp").ToList());
            w.ShowDialog();
            if (w.Result == null) return;
            if (s == null) DbSites.Add(w.Result);
            Dispatcher.BeginInvoke(new Action(() => { DbStatusText(); RefreshPages(); }));
            if (_dbs.TryGetValue(w.Result.Id, out var l)) { l.Dispose(); _dbs.Remove(w.Result.Id); if (_db == l) _db = null; }
            SaveDbs();
            _dbTree.Items.Clear();
            ShowSide();
            ShowDbs();
            if (_dbTree.Items.OfType<TreeViewItem>().FirstOrDefault(i => i.Tag is DbNode n && n.Link.Site == w.Result) is TreeViewItem t) t.IsExpanded = true;
        }

        // ------------------------------------------------------------------ the grid

        readonly DockPanel _dbHost = new DockPanel();
        DataGrid _grid = null!;
        TextBox _dbWhere = null!;
        TextBlock _dbNote = null!;
        StackPanel _dbTools = null!, _dbSets = null!;
        Button _dbApply = null!, _dbRevert = null!;
        bool _dbOpen;
        DbLink? _gridLink;
        string _gridDb = "", _gridTable = "", _gridSort = "";
        bool _gridDesc;
        int _gridPage;
        DbResult? _gridData;
        List<DbRow> _gridRows = new List<DbRow>();
        List<string> _gridKey = new List<string>();
        const int PageRows = 200, MaxRows = 5000;

        void BuildGrid()
        {
            _dbHost.Children.Clear();
            var bar = new DockPanel { Margin = new Thickness(8, 0, 8, 4), Height = 28 };
            _dbTools = new StackPanel { Orientation = Orientation.Horizontal };
            Button tool(string icon, string key, Action a) { var b = Ui.IconButton(icon, Loc.T(key), a, 12, 28, 26); _dbTools.Children.Add(b); return b; }
            tool(Fa.Rotate, "tree.refresh", () => { var _ = Reread(); });
            tool(Fa.AngleLeft, "db.prev", () => { if (_gridPage > 0) { _gridPage--; var _ = Reread(); } });
            tool(Fa.AngleRight, "db.next", () => { if (_gridData?.More == true) { _gridPage++; var _ = Reread(); } });
            tool(Fa.Plus, "db.addRow", AddRow);
            tool(Fa.Minus, "db.deleteRow", DeleteRows);
            var ex = tool(Fa.FileExport, "db.export", () => { });
            ex.Click += (s, e) => OpenMenu(MenuOf(new object[]
            {
                Item(Loc.T("db.csv"), Fa.FileExport, SaveCsv), Item(Loc.T("db.copyInsert"), Fa.Copy, () => { if (_gridData != null) Copy(SqlText.Insert(_gridData, _gridTable.Length > 0 ? _gridTable : "table", Picked().Select(r => Enumerable.Range(0, r.Old.Length).Select(c => r[c]).ToArray()), _gridLink?.NoBackslash == true)); }),
                Item(Loc.T("db.copyCells"), Fa.Copy, () => Copy(string.Join("\r\n", Picked().Select(r => string.Join("\t", Enumerable.Range(0, r.Old.Length).Select(c => DbCell.Show(r[c]))))))),
            }), ex);
            bar.Children.Add(_dbTools.DockTo(Dock.Left));
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            _dbRevert = Ui.TextButton(Loc.T("db.revert"), () => { foreach (var r in _gridRows.ToList()) { r.New.Clear(); r.Deleted = false; } _gridRows.RemoveAll(r => r.Added); _grid.Items.Refresh(); GridState(); });
            _dbApply = Ui.TextButton("", () => { var _ = ApplyRows(); }, true);
            _dbRevert.Height = _dbApply.Height = 26;
            right.Children.Add(_dbRevert);
            right.Children.Add(_dbApply);
            bar.Children.Add(right.DockTo(Dock.Right));
            _dbSets = new StackPanel { Orientation = Orientation.Horizontal };
            bar.Children.Add(_dbSets.DockTo(Dock.Left));
            _dbNote = Ui.Label("", "muted", 12);
            _dbNote.Margin = new Thickness(10, 0, 6, 0);
            bar.Children.Add(_dbNote.DockTo(Dock.Right));
            _dbWhere = new TextBox { Height = 26, Margin = new Thickness(8, 0, 0, 0), ToolTip = Loc.T("db.whereTip"), FontFamily = new System.Windows.Media.FontFamily("Consolas") };
            _dbWhere.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { _gridPage = 0; var _ = Reread(); e.Handled = true; } };
            bar.Children.Add(_dbWhere);
            _dbHost.Children.Add(bar.DockTo(Dock.Top));
            _grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.All,
                SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow, EnableRowVirtualization = true, EnableColumnVirtualization = true, RowHeight = 24, BorderThickness = new Thickness(0), FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5,
                ClipboardCopyMode = DataGridClipboardCopyMode.None,
            };
            _grid.Sorting += (s, e) =>
            {
                e.Handled = true;
                if (_gridTable.Length == 0) return;
                var n = (string)((TextBlock)e.Column.Header).Tag;
                if (_gridSort == n) { if (_gridDesc) { _gridSort = ""; _gridDesc = false; } else _gridDesc = true; } else { _gridSort = n; _gridDesc = false; }
                _gridPage = 0;
                var _ = Reread();
            };
            _grid.MouseDoubleClick += (s, e) => { if (Up<DataGridCell>(e.OriginalSource as DependencyObject) is DataGridCell c && c.DataContext is DbRow r) EditCell(r, c.Column.DisplayIndex); };
            _grid.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Delete) { DeleteRows(); e.Handled = true; }
                else if (e.Key == Key.F2 && _grid.CurrentCell.Item is DbRow r && _grid.CurrentCell.Column != null) { EditCell(r, _grid.CurrentCell.Column.DisplayIndex); e.Handled = true; }
                else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && _grid.CurrentCell.Item is DbRow q && _grid.CurrentCell.Column != null) { Copy(DbCell.Show(q[_grid.CurrentCell.Column.DisplayIndex])); e.Handled = true; }
            };
            _dbHost.Children.Add(_grid);
            if (_gridData != null) ShowGrid(); else GridState();
        }

        List<DbRow> Picked() { var l = _grid.SelectedItems.OfType<DbRow>().ToList(); return l.Count > 0 ? _gridRows.Where(l.Contains).ToList() : _gridRows; }

        public async Task ShowTable(DbLink l, string database, string table)
        {
            if (!KeepChanges()) return;
            _gridTable = table;
            _gridDb = database;
            _gridLink = l;
            _gridSort = "";
            _gridDesc = false;
            _gridPage = 0;
            _dbWhere.Text = "";
            await Reread();
        }

        /// <summary>False = the user wants to go on with the changes that are not written yet.</summary>
        bool KeepChanges() => !_gridRows.Any(r => r.Changed) || Msg.Ask(this, Loc.T("db.lose"), Loc.T("db.loseYes"), Loc.T("cancel")) == 0;

        async Task Reread()
        {
            var l = _gridLink;
            if (l == null || _gridTable.Length == 0 && _gridData == null || !KeepChanges()) return;
            if (_gridTable.Length == 0) { await RunSql(l, _gridData!.Sql); return; }
            var name = SqlText.Name(_gridDb) + "." + SqlText.Name(_gridTable);
            var sql = "SELECT * FROM " + name + (_dbWhere.Text.Trim().Length > 0 ? " WHERE " + _dbWhere.Text.Trim() : "") + (_gridSort.Length > 0 ? " ORDER BY " + SqlText.Name(_gridSort) + (_gridDesc ? " DESC" : "") : "") + " LIMIT " + (PageRows + 1) + " OFFSET " + _gridPage * PageRows;
            // a filter is an expression, never a second command
            if (SqlText.Split(sql).Count != 1) { Info(Loc.T("db.oneOnly")); return; }
            _dbNote.Text = Loc.T("server.loading");
            try
            {
                var key = (await l.Query("SHOW KEYS FROM " + name + " WHERE Key_name = 'PRIMARY'", 50))[0];
                var r = (await l.Query(sql, PageRows))[0];
                await UseDb(l, _gridDb);
                _gridKey = Enumerable.Range(0, key.Rows.Count).Select(k => Cell(key, k, 4)).ToList();
                _gridData = r;
                _dbOpen = true;
                _dbSets.Children.Clear();
                ShowGrid();
                ShowBottom("db");
            }
            catch (IOException ex) { GridState(); Info(ex.Message); }
        }

        void ShowGrid()
        {
            var r = _gridData!;
            _gridRows = r.Rows.Select(x => new DbRow(x)).ToList();
            _grid.ItemsSource = null;
            _grid.Columns.Clear();
            for (int i = 0; i < r.Columns.Count; i++)
            {
                var c = r.Columns[i];
                var head = new TextBlock { Tag = c.Field.Length > 0 ? c.Field : c.Name };
                if (_gridKey.Contains(c.Field) && _gridTable.Length > 0) { var k = new Run(Fa.Key + " ") { FontFamily = Ui.Icons, FontSize = 9 }; k.SetResourceReference(TextElement.ForegroundProperty, "c.accent"); head.Inlines.Add(k); }
                head.Inlines.Add(new Run(c.Name + (c.Field == _gridSort && _gridSort.Length > 0 ? _gridDesc ? " ↓" : " ↑" : "")));
                var f = new FrameworkElementFactory(typeof(DbCell));
                f.SetValue(DbCell.ColProperty, i);
                int widest = r.Rows.Take(60).Select(x => Math.Min(60, DbCell.Show(x[i]).Length)).Concat(new[] { c.Name.Length + 3 }).Max();
                _grid.Columns.Add(new DataGridTemplateColumn { Header = head, CellTemplate = new DataTemplate { VisualTree = f }, Width = Math.Max(56, Math.Min(380, widest * 7.2 + 22)), SortMemberPath = "x" + i });
            }
            _grid.ItemsSource = _gridRows;
            GridState();
        }

        bool Writable => _gridData != null && _gridTable.Length > 0 && _gridKey.Count > 0 && _gridData.EditTable(_gridKey).Length > 0;

        void GridState()
        {
            int n = _gridRows.Count(r => r.Changed);
            _dbApply.Content = Loc.T("db.apply", n);
            _dbApply.Visibility = _dbRevert.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            _dbWhere.Visibility = _gridTable.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            for (int i = 1; i <= 4; i++) _dbTools.Children[i].IsEnabled = i <= 2 ? _gridTable.Length > 0 : Writable;
            if (_gridData == null) { _dbNote.Text = ""; return; }
            int from = _gridPage * PageRows;
            _dbNote.Text = (_gridTable.Length > 0 ? _gridTable + "  ·  " + (_gridRows.Count > 0 ? (from + 1) + "–" + (from + _gridData.Rows.Count) + (_gridData.More ? "+" : "") : "0") : Loc.Plural("db.rowCount", _gridData.Rows.Count) + (_gridData.More ? "+" : "")) + "  ·  " + _gridData.Seconds.ToString("0.000") + " s" + (_gridTable.Length > 0 && !Writable ? "  ·  " + Loc.T("db.noKey") : "");
        }

        void EditCell(DbRow r, int col)
        {
            var c = _gridData!.Columns[col];
            var w = new CellWindow(this, c.Name, r[col], !Writable || r.Deleted || c.Binary);
            w.ShowDialog();
            if (w.Done) SetCell(r, col, w.Value);
        }

        internal void SetCell(DbRow r, int col, object? v)
        {
            if (!r.Added && Equals(r.Old[col], v)) r.New.Remove(col); else r.New[col] = v;
            r.Say();
            GridState();
        }

        void AddRow()
        {
            if (!Writable) return;
            var r = new DbRow(new object?[_gridData!.Columns.Count]) { Added = true };
            _gridRows.Add(r);
            _grid.Items.Refresh();
            _grid.SelectedItem = r;
            _grid.ScrollIntoView(r);
            GridState();
        }

        void DeleteRows()
        {
            if (!Writable) return;
            foreach (var r in _grid.SelectedItems.OfType<DbRow>().ToList())
                if (r.Added) _gridRows.Remove(r); else { r.Deleted = !r.Deleted; r.Say(); }
            _grid.Items.Refresh();
            GridState();
        }

        /// <summary>The commands for all that was changed in the grid.</summary>
        internal List<string> GridSql()
        {
            var cols = _gridData!.Columns;
            bool nb = _gridLink!.NoBackslash;
            var name = SqlText.Name(_gridDb) + "." + SqlText.Name(_gridTable);
            string val(object? v) => SqlText.Value(v, nb);
            var keys = _gridKey.Select(k => cols.FindIndex(c => string.Equals(c.Field, k, StringComparison.OrdinalIgnoreCase))).ToList();
            string where(DbRow r) => string.Join(" AND ", keys.Select(k => SqlText.Name(cols[k].Field) + " = " + val(r.Old[k])));
            var l = new List<string>();
            foreach (var r in _gridRows)
                if (r.Added && !r.Deleted) l.Add("INSERT INTO " + name + " (" + string.Join(", ", r.New.Keys.OrderBy(k => k).Select(k => SqlText.Name(cols[k].Field))) + ") VALUES (" + string.Join(", ", r.New.OrderBy(k => k.Key).Select(k => val(k.Value))) + ")");
                else if (r.Deleted) l.Add("DELETE FROM " + name + " WHERE " + where(r) + " LIMIT 1");
                else if (r.New.Count > 0) l.Add("UPDATE " + name + " SET " + string.Join(", ", r.New.OrderBy(k => k.Key).Select(k => SqlText.Name(cols[k.Key].Field) + " = " + val(k.Value))) + " WHERE " + where(r) + " LIMIT 1");
            return l;
        }

        internal async Task ApplyRows()
        {
            var sql = GridSql();
            if (sql.Count == 0) return;
            var show = string.Join("\n", sql.Take(12).Select(x => x.Length > 220 ? x.Substring(0, 220) + "…" : x)) + (sql.Count > 12 ? "\n…" : "");
            if (Msg.Ask(this, Loc.T("db.applyAsk", _gridLink!.Site.Title) + "\n\n" + show, Loc.T("db.applyYes"), Loc.T("cancel")) != 0) return;
            try
            {
                // all of it or nothing
                await _gridLink.Do(c =>
                {
                    c.Query("START TRANSACTION", 0);
                    try { foreach (var q in sql) c.Query(q, 0); c.Query("COMMIT", 0); }
                    catch (DbException) { if (c.Connected) c.Query("ROLLBACK", 0); throw; }
                    return 0;
                });
            }
            catch (IOException ex) { Info(Loc.T("db.notWritten", ex.Message)); return; }
            foreach (var r in _gridRows) { r.New.Clear(); r.Added = r.Deleted = false; }
            await Reread();
            Say(Loc.T("db.written", sql.Count));
        }

        void SaveCsv()
        {
            if (_gridData == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = Clean(_gridTable.Length > 0 ? _gridTable : "query") + ".csv", Filter = "CSV|*.csv" };
            if (dlg.ShowDialog(this) != true) return;
            // with a mark of UTF-8: Excel reads Cyrillic only so
            try { File.WriteAllText(dlg.FileName, SqlText.Csv(_gridData), new UTF8Encoding(true)); Say(Loc.T("save.done", Path.GetFileName(dlg.FileName))); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        // ------------------------------------------------------------------ SQL of the editor

        async Task SqlKey(bool all)
        {
            var d = Cur!;
            string sql;
            if (Sci.HasSelection) sql = Sci.Selected;
            else if (d.Lang.Id != "sql") { Say(Loc.T("db.select")); return; }
            else if (all) sql = TextOf(d);
            else
            {
                var t = TextOf(d);
                var x = SqlText.At(t, Utf8Map.ToChar(t, Sci.Caret));
                if (x == null) { Say(Loc.T("db.nothing")); return; }
                sql = t.Substring(x.Value.from, x.Value.to - x.Value.from);
                // the part that runs is shown for a moment
                var m = new Utf8Map(t);
                int a = m.ToByte(x.Value.from);
                Sci.Call(M.IndicatorClearRange, 0, 0);
                Sci.Call(M.SetIndicatorCurrent, EditorStyle.IndFind);
                Sci.Call(M.IndicatorFillRange, a, m.ToByte(x.Value.to) - a);
                var s = Sci;
                var off = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                off.Tick += (o, e) => { off.Stop(); if (!_closing && _view.Doc == d) { s.Call(M.SetIndicatorCurrent, EditorStyle.IndFind); s.Call(M.IndicatorClearRange, 0, s.Length); } };
                off.Start();
            }
            if (_db == null)
            {
                if (DbSites.Count != 1) { S.SidePanel = true; S.SideView = "db"; ShowSide(); Say(Loc.T(DbSites.Count == 0 ? "db.none" : "db.choose")); return; }
                _db = DbOf(DbSites[0]);
            }
            await RunSql(_db, sql);
        }

        async Task RunSql(DbLink l, string sql)
        {
            if (!KeepChanges()) return;
            var parts = SqlText.Split(sql).Select(x => sql.Substring(x.from, x.to - x.from)).ToList();
            if (parts.Count == 0) { Say(Loc.T("db.nothing")); return; }
            foreach (var p in parts)
            {
                var bad = SqlText.Danger(p);
                if (bad.Length > 0 && Msg.Ask(this, Loc.T("db.danger", l.Site.Title + (l.Database.Length > 0 ? " / " + l.Database : "")) + "\n\n" + bad, Loc.T("db.dangerYes"), Loc.T("cancel")) != 0) return;
            }
            Say(Loc.T("db.running"));
            var stopped = false;
            var bar = new Border?[1];
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            wait.Tick += (s, e) => { wait.Stop(); bar[0] = Info(Loc.T("db.long"), (Loc.T("ff.stop"), () => { stopped = true; var _ = l.Stop(); })); };
            wait.Start();
            var done = new List<DbResult>();
            try
            {
                foreach (var p in parts)
                {
                    foreach (var r in await l.Query(p, MaxRows)) { r.Sql = p; done.Add(r); }
                    var u = Regex.Match(SqlText.Bare(p).Trim(), @"^use\s+`?([^`\s]+)`?$", RegexOptions.IgnoreCase);
                    if (u.Success) l.Database = u.Groups[1].Value;
                    if (stopped) break;
                }
                _stMsg.Text = "";
            }
            catch (IOException ex) { _stMsg.Text = ""; Info((parts.Count > 1 ? Loc.T("db.part", done.Count + 1, parts.Count) + " " : "") + ex.Message); }
            finally { wait.Stop(); if (bar[0] != null) _infos.Children.Remove(bar[0]!); }
            if (done.Count == 0) return;
            StepDone("dbRun");
            _gridLink = l;
            _gridTable = _gridDb = "";
            _gridKey = new List<string>();
            var sets = done.Where(r => r.HasRows).ToList();
            long changed = done.Where(r => !r.HasRows).Sum(r => r.Affected);
            if (sets.Count == 0) { Say(Loc.T("db.ok", changed) + "  ·  " + done.Sum(r => r.Seconds).ToString("0.000") + " s"); return; }
            _dbOpen = true;
            _gridPage = 0;
            _dbSets.Children.Clear();
            if (sets.Count > 1)
                for (int i = 0; i < Math.Min(12, sets.Count); i++)
                {
                    var r = sets[i];
                    var b = new Button { Content = (i + 1).ToString(), Style = Ui.Find("Flat"), Width = 26, Height = 26, Focusable = false, ToolTip = r.Sql.Length > 300 ? r.Sql.Substring(0, 300) : r.Sql };
                    b.Click += (s, e) => { _gridData = r; ShowGrid(); foreach (Button x in _dbSets.Children) x.Background = System.Windows.Media.Brushes.Transparent; b.Bg("selected"); };
                    _dbSets.Children.Add(b);
                }
            _gridData = sets[0];
            if (sets.Count > 1) ((Button)_dbSets.Children[0]).Bg("selected");
            ShowGrid();
            ShowBottom("db");
            if (done.Count > sets.Count) Say(Loc.T("db.ok", changed));
        }

        void CloseDbs() { foreach (var l in _dbs.Values) l.Dispose(); _dbs.Clear(); _db = null; }
    }

    sealed class CellWindow : Dialog
    {
        public bool Done;
        public object? Value;

        public CellWindow(Window owner, string title, object? v, bool readOnly) : base(owner, title, 640)
        {
            var b = new TextBox
            {
                Text = v is byte[] x ? SqlText.Value(x) : v as string ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 260, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(8, 6, 8, 6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"), IsReadOnly = readOnly,
            };
            var n = new CheckBox { Content = "NULL", IsChecked = v == null, Margin = new Thickness(0, 8, 0, 0), IsEnabled = !readOnly };
            n.Click += (s, e) => b.IsEnabled = n.IsChecked != true;
            b.TextChanged += (s, e) => n.IsChecked = false;
            Body.Children.Add(b);
            Body.Children.Add(n);
            void ok()
            {
                Done = true;
                var t = b.Text;
                // the field works with \r\n; a text that had only \n keeps it
                if (v is string o && o.Contains("\n") && !o.Contains("\r\n")) t = t.Replace("\r\n", "\n");
                Value = n.IsChecked == true ? null : t;
                Close();
            }
            if (!readOnly) Buttons.Children.Add(Ui.TextButton("OK", ok, true));
            Buttons.Children.Add(Ui.TextButton(Loc.T(readOnly ? "close" : "cancel"), Close));
            Body.Children.Add(Buttons);
            PreviewKeyDown += (s, e) => { if (!readOnly && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { ok(); e.Handled = true; } };
            Loaded += (s, e) => { b.Focus(); b.SelectAll(); };
        }
    }

    sealed class DbWindow : Dialog
    {
        public DbSite? Result;

        public DbWindow(Window owner, DbSite? s, List<RemoteSite> servers) : base(owner, Loc.T(s == null ? "db.add" : "server.edit"), 520)
        {
            var x = s ?? new DbSite { Id = Guid.NewGuid().ToString("N").Substring(0, 12) };
            void row(string key, FrameworkElement f) { var r = new DockPanel { Margin = new Thickness(0, 7, 0, 0) }; var l = Ui.Label(Loc.T(key)); l.Width = 150; r.Children.Add(l.DockTo(Dock.Left)); r.Children.Add(f); Body.Children.Add(r); }
            var name = new TextBox { Text = x.Name }; var host = new TextBox { Text = x.Host }; var port = new TextBox { Text = x.Port.ToString() }; var user = new TextBox { Text = x.User }; var db = new TextBox { Text = x.Database, ToolTip = Loc.T("db.databaseTip") };
            var pass = new PasswordBox { Height = 28, Padding = new Thickness(6, 4, 6, 0) };
            PasswordWindow.Paint(pass);
            row("server.name", name);
            var way = new ComboBox { ToolTip = Loc.T("db.throughTip") };
            way.Items.Add(new ComboBoxItem { Content = Loc.T("db.direct"), Tag = "", IsSelected = x.Through.Length == 0 });
            foreach (var v in servers) way.Items.Add(new ComboBoxItem { Content = Loc.T("db.ssh", v.Title), Tag = v.Id, IsSelected = v.Id == x.Through });
            if (way.SelectedItem == null) way.SelectedIndex = 0;
            row("db.through", way);
            row("server.host", host);
            row("server.port", port);
            row("server.user", user);
            row("server.pass", pass);
            row("db.database", db);
            var keep = new CheckBox { Content = Loc.T("server.keepPass"), IsChecked = s == null || s.Secret.Length > 0, Margin = new Thickness(150, 10, 0, 0) };
            var tls = new CheckBox { Content = "TLS", IsChecked = x.Tls, Margin = new Thickness(150, 8, 0, 0) };
            Body.Children.Add(keep);
            Body.Children.Add(tls);
            var note = Ui.Label(s != null && s.Secret.Length > 0 ? Loc.T("server.passKept") : Loc.T("db.note"), "muted", 12);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 10, 0, 0);
            Body.Children.Add(note);
            var ok = Ui.TextButton(Loc.T("cmd.save"), () =>
            {
                if (host.Text.Trim().Length == 0 || user.Text.Trim().Length == 0) { note.Text = Loc.T("server.needHost"); note.Fg("error"); return; }
                x.Name = name.Text.Trim(); x.Host = host.Text.Trim(); x.User = user.Text.Trim(); x.Database = db.Text.Trim(); x.Tls = tls.IsChecked == true;
                x.Port = int.TryParse(port.Text.Trim(), out var n) && n > 0 && n < 65536 ? n : 3306;
                x.Through = (way.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                if (keep.IsChecked != true) x.Secret = ""; else if (pass.Password.Length > 0) x.Secret = ServerLink.Hide(pass.Password);
                Result = x;
                Close();
            }, true);
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Loaded += (o, e) => name.Focus();
        }
    }
}
