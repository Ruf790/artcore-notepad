using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>A database into a .sql file.</summary>
    sealed class BackupWindow : Dialog
    {
        readonly MainWindow _w;
        readonly DbLink _link;
        readonly string _db;
        readonly ListBox _list = new ListBox { Height = 300, Margin = new Thickness(-6, 8, -6, 0) };
        readonly CheckBox _programs, _zip, _all;
        readonly TextBlock _note = Ui.Label("", "muted", 12);
        readonly Button _go;
        CancellationTokenSource? _stop;
        bool _closed;
        public readonly List<(DumpTable t, CheckBox take, CheckBox rows)> Rows = new List<(DumpTable, CheckBox, CheckBox)>();
        public bool Done;

        /// <summary>table = only this one is ticked.</summary>
        public BackupWindow(MainWindow w, DbLink link, string database, string table = "") : base(w, Loc.T("bak.title", database), 640)
        {
            _w = w;
            _link = link.Twin(database);
            _db = database;
            var head = new DockPanel();
            _all = new CheckBox { Content = Loc.T("bak.all"), IsChecked = table.Length == 0 };
            _all.Click += (s, e) => { foreach (var r in Rows) r.take.IsChecked = _all.IsChecked == true; Count(); };
            head.Children.Add(Ui.Label(Loc.T("bak.rows"), "muted", 12).DockTo(Dock.Right));
            head.Children.Add(_all);
            head.Margin = new Thickness(6, 4, 14, 0);
            Body.Children.Add(head);
            Body.Children.Add(_list);
            _programs = new CheckBox { Content = Loc.T("bak.programs"), IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
            _zip = new CheckBox { Content = Loc.T("bak.zip"), Margin = new Thickness(0, 6, 0, 0) };
            Body.Children.Add(_programs);
            Body.Children.Add(_zip);
            _note.TextWrapping = TextWrapping.Wrap;
            _note.Margin = new Thickness(0, 10, 0, 0);
            Body.Children.Add(_note);
            _go = Ui.TextButton(Loc.T("bak.go"), () => { if (_stop != null) _stop.Cancel(); else Choose(); }, true);
            _go.IsEnabled = false;
            Buttons.Children.Add(_go);
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close));
            Body.Children.Add(Buttons);
            Closed += (s, e) => { _closed = true; _stop?.Cancel(); if (_stop == null) _link.Dispose(); };
            var _ = Fill(table);
        }

        public async Task Fill(string table)
        {
            _note.Text = Loc.T("server.loading");
            try
            {
                var l = await _link.Do(c => DbDump.Tables(c, _db));
                foreach (var t in l)
                {
                    var take = new CheckBox { IsChecked = table.Length == 0 || t.Name == table, Focusable = false };
                    var rows = new CheckBox { IsChecked = true, Focusable = false, Margin = new Thickness(10, 0, 0, 0), ToolTip = Loc.T("bak.rowsTip"), Visibility = t.View ? Visibility.Hidden : Visibility.Visible };
                    var name = new DockPanel();
                    name.Children.Add(Ui.Label(t.View ? Loc.T("bak.view") : Loc.T("bak.size", t.Rows.ToString("N0", Loc.Culture), MainWindow.Bytes(t.Size)), "muted", 12).DockTo(Dock.Right));
                    name.Children.Add(Ui.Label(t.Name));
                    take.Content = name;
                    take.Click += (s, e) => Count();
                    var d = new DockPanel();
                    d.Children.Add(rows.DockTo(Dock.Right));
                    d.Children.Add(take);
                    Rows.Add((t, take, rows));
                    _list.Items.Add(new ListBoxItem { Content = d });
                }
                _note.Text = Loc.T("bak.hint");
            }
            catch (IOException ex) { _note.Text = ex.Message; _note.Fg("error"); }
            Count();
        }

        void Count() => _go.IsEnabled = _stop != null || Rows.Any(r => r.take.IsChecked == true);

        void Choose()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = MainWindow.Clean(_db) + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm") + (_zip.IsChecked == true ? ".sql.gz" : ".sql"), Filter = _zip.IsChecked == true ? "SQL (*.gz)|*.gz" : "SQL|*.sql" };
            if (dlg.ShowDialog(this) == true) { var _ = Go(dlg.FileName); }
        }

        public async Task Go(string path)
        {
            if (_stop != null) return;
            var stop = _stop = new CancellationTokenSource();
            var tables = Rows.Where(r => r.take.IsChecked == true).Select(r => { r.t.Data = r.t.View || r.rows.IsChecked == true; return r.t; }).ToList();
            bool programs = _programs.IsChecked == true;
            var d = new DbDump();
            _go.Content = Loc.T("ff.stop");
            _note.Fg("muted");
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            t.Tick += (s, e) => _note.Text = Loc.T("bak.running", d.Now, d.RowsDone.ToString("N0", Loc.Culture));
            t.Start();
            try
            {
                await _link.Do(c => { d.ToFile(c, _db, tables, programs, path, stop.Token); return 0; });
                var text = Loc.T("bak.done", _db, d.TablesDone, d.RowsDone.ToString("N0", Loc.Culture), MainWindow.Bytes(new FileInfo(path).Length));
                _note.Text = text + (d.Left.Count > 0 ? "\n" + Loc.T("bak.left", d.Left.Count) + "\n" + string.Join("\n", d.Left.Take(8)) : "");
                if (d.Left.Count > 0) _note.Fg("error");
                Done = true;
                _w.StepDone("dbBackup");
                _w.Info(text, (Loc.T("bak.show"), () => _w.ShowFile(path)));
            }
            catch (OperationCanceledException) { _note.Text = Loc.T("ff.stopped"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _note.Text = Loc.T("bak.failed", ex.Message); _note.Fg("error"); }
            finally
            {
                t.Stop();
                _stop = null;
                _go.Content = Loc.T("bak.go");
                Count();
                if (_closed) _link.Dispose();
            }
        }
    }

    /// <summary>A .sql file into a database: first shows what it will do.</summary>
    sealed class LoadWindow : Dialog
    {
        readonly MainWindow _w;
        readonly DbLink _link;
        readonly string _db;
        readonly DbLoad _f;
        readonly TextBlock _what = Ui.Label(""), _note = Ui.Label("", "muted", 12);
        readonly CheckBox _only, _safe, _goOn;
        readonly Button _go;
        readonly ProgressBar _bar = new ProgressBar { Height = 6, Margin = new Thickness(0, 12, 0, 0), Maximum = 1, BorderThickness = new Thickness(0) };
        CancellationTokenSource? _stop;
        bool _closed;
        List<DumpTable> _now = new List<DumpTable>();
        public bool Ready, Done;
        /// <summary>The copy that was made before: the way back.</summary>
        public string Safety = "";
        public string Note => _what.Text + "\n" + _note.Text;

        public LoadWindow(MainWindow w, DbLink link, string database, string file) : base(w, Loc.T("load.title", database), 600)
        {
            _w = w;
            _link = link.Twin(database);
            _db = database;
            _f = new DbLoad(file);
            var name = Ui.Label(Path.GetFileName(file), "text", 13.5);
            name.FontWeight = FontWeights.SemiBold;
            name.ToolTip = file;
            name.Margin = new Thickness(0, 4, 0, 6);
            Body.Children.Add(name);
            _what.TextWrapping = _note.TextWrapping = TextWrapping.Wrap;
            _what.LineHeight = 19;
            Body.Children.Add(_what);
            CheckBox check(string key, bool on) { var c = new CheckBox { IsChecked = on, Margin = new Thickness(0, 10, 0, 0), Content = new TextBlock { Text = Loc.T(key, database), TextWrapping = TextWrapping.Wrap } }; Body.Children.Add(c); return c; }
            _safe = check("load.safe", true);
            _only = check("load.only", true);
            _goOn = check("load.goOn", false);
            _only.Visibility = Visibility.Collapsed;
            _bar.Visibility = Visibility.Collapsed;
            _bar.Bg("border");
            _bar.SetResourceReference(ForegroundProperty, "c.accent");
            Body.Children.Add(_bar);
            _note.Margin = new Thickness(0, 10, 0, 0);
            Body.Children.Add(_note);
            _go = Ui.TextButton(Loc.T("load.go"), () => { if (_stop != null) { _stop.Cancel(); var _ = _link.Stop(); } else { var _ = Go(); } }, true);
            _go.IsEnabled = false;
            Buttons.Children.Add(_go);
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close));
            Body.Children.Add(Buttons);
            // closing in the middle would leave half a database: the question is asked
            Closing += (s, e) => { if (_stop != null && Ready) { if (Msg.Ask(this, Loc.T("load.closeAsk"), Loc.T("load.closeYes"), Loc.T("cancel")) != 0) { e.Cancel = true; return; } var _ = _link.Stop(); } _stop?.Cancel(); };
            Closed += (s, e) => { _closed = true; if (_stop == null) _link.Dispose(); };
            var t = Look();
        }

        public async Task Look()
        {
            var stop = _stop = new CancellationTokenSource();
            _what.Text = Loc.T("load.reading");
            try
            {
                await Task.Run(() => _f.Scan(stop.Token));
                _now = await _link.Do(c => DbDump.Tables(c, _db));
                var replaced = _f.Tables.Where(t => _now.Any(n => string.Equals(n.Name, t.Substring(t.LastIndexOf('.') + 1), StringComparison.OrdinalIgnoreCase))).ToList();
                string names(List<string> l) => string.Join(", ", l.Take(12)) + (l.Count > 12 ? " … (" + l.Count + ")" : "");
                var text = Loc.T("load.what", _f.Commands.ToString("N0", Loc.Culture), MainWindow.Bytes(_f.Size), _f.Tables.Count);
                if (_f.Commands == 0) text = Loc.T("load.empty");
                if (replaced.Count > 0) text += "\n" + Loc.T("load.replaced", names(replaced));
                if (_f.Databases.Count > 0) text += "\n" + Loc.T("load.other", names(_f.Databases));
                if (_f.Charset.Length > 0) text += "\n" + Loc.T("load.charset", _f.Charset);
                _what.Text = text;
                // a file with several databases goes where it wants to: mixed into one they would spoil each other
                _only.Visibility = _f.Databases.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (_f.Databases.Count > 1) { _only.IsChecked = false; _only.IsEnabled = false; _note.Text = Loc.T("load.several"); _note.Fg("error"); }
                _safe.Visibility = _now.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                _go.IsEnabled = _f.Commands > 0;
                Ready = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException) { _what.Text = ex.Message; _what.Fg("error"); }
            finally { _stop = null; if (_closed) _link.Dispose(); }
        }

        public async Task Go()
        {
            if (_stop != null || !Ready) return;
            if (Msg.Ask(this, Loc.T("load.ask", Path.GetFileName(_f.Path), _link.Site.Title + " / " + _db), Loc.T("load.go"), Loc.T("cancel")) != 0) return;
            var stop = _stop = new CancellationTokenSource();
            bool safe = _safe.IsChecked == true && _now.Count > 0, only = _only.IsChecked == true, goOn = _goOn.IsChecked == true;
            _go.Content = Loc.T("ff.stop");
            _note.Fg("muted");
            _safe.IsEnabled = _goOn.IsEnabled = false;
            var run = new DbLoad(_f.Path) { Charset = _f.Charset, Size = _f.Size };
            var d = new DbDump();
            bool loading = false;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            t.Tick += (s, e) =>
            {
                _note.Text = loading ? Loc.T("load.running", run.Ran.ToString("N0", Loc.Culture), _f.Commands.ToString("N0", Loc.Culture)) : Loc.T("load.copying", d.Now, d.RowsDone.ToString("N0", Loc.Culture));
                _bar.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
                _bar.Value = run.Size > 0 ? (double)run.Done / run.Size : 0;
            };
            t.Start();
            string back() => Safety.Length > 0 ? "\n" + Loc.T("load.back", Path.GetFileName(Safety)) : "";
            try
            {
                if (safe)
                {
                    var dir = Path.Combine(AppPaths.DataDir, "backup-db");
                    Directory.CreateDirectory(dir);
                    var f = Path.Combine(dir, MainWindow.Clean(_db) + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".sql.gz");
                    foreach (var x in _now) x.Data = true;
                    await _link.Do(c => { d.ToFile(c, _db, _now, true, f, stop.Token); return 0; });
                    Safety = f;
                    _link.Renew();          // its settings were those of the copy
                }
                loading = true;
                await _link.Do(c => { run.Run(c, _db, only, goOn, stop.Token); return 0; });
                var text = Loc.T("load.done", _db, run.Ran.ToString("N0", Loc.Culture));
                _note.Text = text + (run.Errors.Count > 0 ? "\n" + Loc.T("load.errors", run.Errors.Count) + "\n" + string.Join("\n", run.Errors.Take(5)) : "") + back();
                Done = true;
                _w.Info(text + (run.Errors.Count > 0 ? " " + Loc.T("load.errors", run.Errors.Count) : ""), Safety.Length > 0 ? new[] { (Loc.T("load.old"), (Action)(() => _w.ShowFile(Safety))) } : new (string, Action)[0]);
            }
            catch (OperationCanceledException) { _note.Text = Loc.T(loading ? "load.stopped" : "ff.stopped") + back(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _note.Text = stop.IsCancellationRequested ? Loc.T("load.stopped") + back() : Loc.T("load.failed", run.Ran) + "\n" + ex.Message + (loading ? back() : "");
                _note.Fg("error");
            }
            finally
            {
                t.Stop();
                _bar.Visibility = Visibility.Collapsed;
                _stop = null;
                _go.Content = Loc.T("load.go");
                _safe.IsEnabled = _goOn.IsEnabled = true;
                _link.Renew();
                if (_closed) _link.Dispose();
                _w.DbChanged(_db);
            }
        }
    }

    sealed partial class MainWindow
    {
        public static string Bytes(long n) => n < 1024 ? n + " B" : n < 1 << 20 ? (n / 1024.0).ToString("0.#", Loc.Culture) + " KB" : n < 1L << 30 ? (n / 1048576.0).ToString("0.#", Loc.Culture) + " MB" : (n / 1073741824.0).ToString("0.##", Loc.Culture) + " GB";

        public void ShowFile(string path) => System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");

        /// <summary>The database that was used last, for the commands of the menu.</summary>
        bool SomeDb(out DbLink link, out string database)
        {
            link = _db!;
            database = _db?.Database ?? "";
            if (_dbTree.SelectedItem is TreeViewItem i && i.Tag is DbNode n && n.Database.Length > 0) { link = n.Link; database = n.Database; }
            if (link != null && database.Length > 0) return true;
            S.SidePanel = true;
            S.SideView = "db";
            ShowSide();
            Say(Loc.T(DbSites.Count == 0 ? "db.none" : "bak.choose"));
            return false;
        }

        void Backup() { if (SomeDb(out var l, out var d)) new BackupWindow(this, l, d).Show(); }
        void LoadSql() { if (SomeDb(out var l, out var d)) LoadSql(l, d); }

        void LoadSql(DbLink l, string database)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "SQL|*.sql;*.gz;*.dump|" + Loc.T("files.all") + "|*.*" };
            var own = Path.Combine(AppPaths.DataDir, "backup-db");
            if (Directory.Exists(own)) dlg.CustomPlaces.Add(new Microsoft.Win32.FileDialogCustomPlace(own));
            if (dlg.ShowDialog(this) == true) new LoadWindow(this, l, database, dlg.FileName).Show();
        }

        /// <summary>Another list of tables now: the tree reads it again.</summary>
        public void DbChanged(string database)
        {
            ForgetSchema(database);
            foreach (var s in _dbTree.Items.OfType<TreeViewItem>())
                foreach (var i in s.Items.OfType<TreeViewItem>())
                    if (i.Tag is DbNode n && n.Database == database && n.Table.Length == 0 && i.IsExpanded) { i.IsExpanded = false; i.Items.Clear(); i.Items.Add(null); i.IsExpanded = true; }
        }
    }
}
