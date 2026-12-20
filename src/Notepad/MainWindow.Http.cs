using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// <summary>Sends a request to a site and shows the answer as it came.</summary>
    sealed class HttpWindow : Dialog
    {
        static string FilePath => AppPaths.DataFile("requests.json");
        readonly MainWindow _w;
        readonly ComboBox _method = new ComboBox { Width = 88 };
        readonly ComboBox _kind = new ComboBox { Width = 200 };
        readonly TextBox _url, _params, _headers, _cookies, _out;
        readonly TextBlock _paramsTitle, _state = Ui.Label("", "muted", 12.5);
        readonly CheckBox _follow, _keep, _debug;
        readonly Button _go;
        readonly StackPanel _tabs = new StackPanel { Orientation = Orientation.Horizontal };
        CancellationTokenSource? _stop;
        HttpAnswer? _answer;
        bool _showHead;
        string _form = "", _body = "";
        static List<HttpCall>? _old;

        public HttpAnswer? Answer => _answer;
        public string Shown => _out.Text;
        public string State => _state.Text;

        static readonly System.Windows.Media.FontFamily Mono = new System.Windows.Media.FontFamily("Consolas");

        static TextBox Box(double h) => new TextBox { Height = h, AcceptsReturn = h > 40, FontFamily = Mono, VerticalContentAlignment = h > 40 ? VerticalAlignment.Top : VerticalAlignment.Center, Padding = h > 40 ? new Thickness(8, 6, 8, 6) : new Thickness(8, 0, 8, 0), VerticalScrollBarVisibility = h > 40 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };

        public HttpWindow(MainWindow w, HttpCall first) : base(w, Loc.T("cmd.http"), 900)
        {
            _w = w;
            _old ??= Load();
            var top = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var m in new[] { "GET", "POST", "HEAD", "PUT", "DELETE" }) _method.Items.Add(new ComboBoxItem { Content = m, Tag = m });
            _method.SelectionChanged += (s, e) => Method();
            top.Children.Add(_method.DockTo(Dock.Left));
            _go = Ui.TextButton(Loc.T("http.send"), () => { if (_stop != null) _stop.Cancel(); else { var _ = Send(); } }, true);
            top.Children.Add(_go.DockTo(Dock.Right));
            var more = Ui.IconButton(Fa.Bars, Loc.T("http.more"), () => { }, 13, 32, 30);
            more.Click += (s, e) => { var m = Menu(); m.PlacementTarget = more; m.Placement = PlacementMode.Bottom; m.IsOpen = true; };
            more.Margin = new Thickness(6, 0, 0, 0);
            top.Children.Add(more.DockTo(Dock.Right));
            _url = Box(30);
            _url.Margin = new Thickness(8, 0, 0, 0);
            _url.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { var _ = Send(); e.Handled = true; } };
            top.Children.Add(_url);
            Body.Children.Add(top);

            var g = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new DockPanel();
            var lh = new DockPanel { Height = 28, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var k in new[] { "form", "json", "raw" }) _kind.Items.Add(new ComboBoxItem { Content = Loc.T("http.kind." + k), Tag = k });
            _kind.SelectionChanged += (s, e) => Kind();
            lh.Children.Add(_kind.DockTo(Dock.Right));
            _paramsTitle = Ui.Label(Loc.T("http.params"), "muted", 11.5);
            _paramsTitle.ToolTip = Loc.T("http.paramsTip");
            lh.Children.Add(_paramsTitle);
            left.Children.Add(lh.DockTo(Dock.Top));
            _params = Box(176);
            _params.ToolTip = Loc.T("http.paramsTip");
            left.Children.Add(_params);
            g.Children.Add(left);
            var right = new StackPanel();
            TextBox field(string key, double h) { var l = Ui.Label(Loc.T(key), "muted", 11.5); l.Height = 28; l.Margin = new Thickness(0, 0, 0, 4); l.Padding = new Thickness(0, 7, 0, 0); right.Children.Add(l); var b = Box(h); right.Children.Add(b); return b; }
            _headers = field("http.headers", 72);
            _cookies = field("http.cookies", 72);
            g.Children.Add(right.At(0, 2));
            Body.Children.Add(g);
            var opt = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            CheckBox check(string key, bool on) { var c = new CheckBox { Content = Loc.T(key), IsChecked = on, Margin = new Thickness(0, 0, 22, 0) }; opt.Children.Add(c); return c; }
            _follow = check("http.follow", false);
            _keep = check("http.keep", true);
            _debug = check("http.debug", false);
            _debug.ToolTip = Loc.T("http.debugTip");
            Body.Children.Add(opt);

            var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 6), Height = 28 };
            bar.Children.Add(_tabs.DockTo(Dock.Right));
            bar.Children.Add(_state);
            Body.Children.Add(bar);
            _out = Box(240);
            _out.IsReadOnly = true;
            _out.TextWrapping = TextWrapping.Wrap;
            Body.Children.Add(_out);
            Buttons.Children.Add(Ui.TextButton(Loc.T("http.toTab"), ToTab));
            Buttons.Children.Add(Ui.TextButton(Loc.T("http.browser"), () => { try { var a = Read().Address; if (a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) _w.OpenFolder(a); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception) { _state.Text = ex.Message; } }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close));
            Body.Children.Add(Buttons);
            Show(first);
            Tabs();
            Closed += (s, e) => _stop?.Cancel();
            Loaded += (s, e) => { _url.Focus(); _url.CaretIndex = _url.Text.Length; };
        }

        static string Chosen(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        static void Pick(ComboBox c, string tag) { foreach (ComboBoxItem i in c.Items) if ((string)i.Tag == tag) { c.SelectedItem = i; return; } c.SelectedIndex = 0; }

        public void Show(HttpCall c)
        {
            _form = c.Params; _body = c.Body;
            _params.Text = "";
            _shownKind = "";
            Pick(_kind, c.Kind);
            Pick(_method, c.Method);
            Kind();
            _url.Text = c.Url;
            _headers.Text = c.Headers;
            _cookies.Text = c.Cookies;
            _follow.IsChecked = c.Follow;
        }

        string _shownKind = "";

        void Method()
        {
            bool body = Chosen(_method) != "GET" && Chosen(_method) != "HEAD";
            _kind.Visibility = body ? Visibility.Visible : Visibility.Collapsed;
            Kind();
        }

        /// <summary>One field for the parameters and for the body as it is; each keeps its text.</summary>
        void Kind()
        {
            var k = _kind.Visibility == Visibility.Visible && Chosen(_kind) != "form" ? "body" : "form";
            if (_shownKind == "form") _form = _params.Text; else if (_shownKind == "body") _body = _params.Text;
            if (_shownKind != k) _params.Text = k == "form" ? _form : _body;
            _shownKind = k;
            _paramsTitle.Text = Loc.T(k == "form" ? "http.params" : "http.body");
        }

        HttpCall Read()
        {
            if (_shownKind == "form") _form = _params.Text; else _body = _params.Text;
            return new HttpCall { Method = Chosen(_method), Url = _url.Text.Trim(), Kind = Chosen(_kind), Params = _form, Body = _body, Headers = _headers.Text, Cookies = _cookies.Text, Follow = _follow.IsChecked == true };
        }

        public async Task Send()
        {
            if (_stop != null) return;
            var c = Read();
            var stop = _stop = new CancellationTokenSource();
            _go.Content = Loc.T("ff.stop");
            _state.Text = Loc.T("http.waiting");
            _state.Fg("muted");
            var sent = HttpCall.FromJson(c.ToJson());
            if (_debug.IsChecked == true) sent.Cookies += "\nXDEBUG_SESSION=notepad\nXDEBUG_TRIGGER=notepad";
            try
            {
                var a = _answer = await Task.Run(() => sent.Send(stop.Token, _debugging ? 3600000 : 100000));
                if (_keep.IsChecked == true) { var k = a.Cookies(c.Cookies); if (k != string.Join("\r\n", c.Cookies.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))) { c.Cookies = k; _cookies.Text = k; } }
                Keep(c);
                var to = a.Header("Location");
                _state.Text = a.Status + " " + a.Reason + "   ·   " + a.Total.ToString("N0", Loc.Culture) + " ms   ·   " + MainWindow.Bytes(a.Body.Length) + (a.Cut ? "+" : "") + (a.Type.Length > 0 ? "   ·   " + a.Type : "") + (to.Length > 0 ? "   →   " + to : "");
                _state.ToolTip = a.Url;
                _state.Fg(a.Status >= 400 ? "error" : a.Status >= 300 ? "accent" : "saved");
            }
            catch (OperationCanceledException) { _answer = null; _state.Text = Loc.T("ff.stopped"); }
            catch (IOException ex) { _answer = null; _state.Text = Loc.T("http.failed", ex.Message); _state.Fg("error"); }
            finally { _stop = null; _go.Content = Loc.T("http.send"); }
            Fill();
        }

        bool _debugging => _w.Debugging;

        void Tabs()
        {
            _tabs.Children.Clear();
            void tab(string key, bool head, string note)
            {
                var b = new Button { Content = Loc.T(key) + note, Style = Ui.Find("Flat"), Height = 26, Padding = new Thickness(12, 0, 12, 0), Focusable = false, Margin = new Thickness(2, 0, 0, 0) };
                if (_showHead == head) b.Bg("selected");
                b.Click += (s, e) => { _showHead = head; Fill(); };
                _tabs.Children.Add(b);
            }
            tab("http.answer", false, "");
            tab("http.heads", true, _answer != null ? " (" + _answer.Headers.Count + ")" : "");
        }

        void Fill()
        {
            Tabs();
            var a = _answer;
            if (a == null) { _out.Text = ""; return; }
            var t = _showHead ? a.Version + " " + a.Status + " " + a.Reason + "\n" + string.Join("\n", a.Headers.Select(h => h.name + ": " + h.value)) : a.Text(out _);
            // a text field of Windows is slow with megabytes: the whole answer goes into a tab
            _out.Text = (t.Length > 300000 ? t.Substring(0, 300000) + "\n…\n" + Loc.T("http.long") : t).Replace("\r\n", "\n").Replace("\n", "\r\n");
            _out.ScrollToHome();
        }

        void ToTab()
        {
            if (_answer == null) return;
            var t = _answer.Text(out var lang);
            _w.AnswerTab(t.Replace("\r\n", "\n").Replace("\n", "\r\n"), lang);
        }

        // ------------------------------------------------------------------ ready-made requests and those that were sent

        ContextMenu Menu()
        {
            var m = new ContextMenu();
            void add(string title, string icon, Action a, string tip = "") { var i = new MenuItem { Header = new TextBlock { Text = title }, ToolTip = tip.Length > 0 ? tip : null }; if (icon.Length > 0) i.Icon = Ui.Icon(icon, "muted", 13); i.Click += (s, e) => a(); m.Items.Add(i); }
            string root = _url.Text.Contains("://") && Uri.TryCreate(_url.Text, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : "http://localhost";
            add(Loc.T("http.cut"), Fa.Scissors, () => { var (a, q) = HttpCall.Cut(_url.Text.Trim()); if (q.Length == 0) return; _url.Text = a; if (_shownKind != "form") Pick(_kind, "form"); _params.Text = q + (_params.Text.Length > 0 ? "\r\n" + _params.Text : ""); });
            m.Items.Add(new Separator());
            add("AJAX (POST)", Fa.Code, () => Show(new HttpCall { Method = "POST", Url = _url.Text, Params = _form, Headers = "X-Requested-With: XMLHttpRequest", Cookies = _cookies.Text }));
            add("announce", Fa.Globe, () => Show(Announce(root)), Loc.T("http.announceTip"));
            add("scrape", Fa.Globe, () => Show(new HttpCall { Url = root + "/scrape.php", Params = "passkey=\r\ninfo_hash=" + Hash(), Headers = "User-Agent: uTorrent/3.5.5" }));
            if (_old!.Count > 0)
            {
                m.Items.Add(new Separator());
                foreach (var c in _old.Take(12)) add(c.Method + "  " + (c.Address.Length > 70 ? c.Address.Substring(0, 70) + "…" : c.Address), Fa.ClockRotateLeft, () => Show(c), c.Address);
                m.Items.Add(new Separator());
                add(Loc.T("http.forget"), Fa.TrashCan, () => { _old.Clear(); try { File.Delete(FilePath); } catch (IOException) { } });
            }
            return m;
        }

        static string Hash() => string.Concat(Enumerable.Range(0, 20).Select(i => "%" + (i * 13 + 1).ToString("X2")));

        /// <summary>"stopped": the request itself leaves no peer behind in the list of the tracker.</summary>
        static HttpCall Announce(string root) => new HttpCall
        {
            Url = root + "/announce.php", Headers = "User-Agent: uTorrent/3.5.5",
            Params = "passkey=\r\ninfo_hash=" + Hash() + "\r\npeer_id=-UT3550-123456789012\r\nport=51413\r\nuploaded=0\r\ndownloaded=0\r\nleft=0\r\ncompact=1\r\nnumwant=50\r\nevent=stopped",
        };

        static void Keep(HttpCall c)
        {
            _old!.RemoveAll(x => x.Method == c.Method && x.Address == c.Address && x.Kind == c.Kind && x.Params == c.Params && x.Body == c.Body);
            _old.Insert(0, HttpCall.FromJson(c.ToJson()));
            if (_old.Count > 20) _old.RemoveRange(20, _old.Count - 20);
            // passkeys, cookies and passwords are in it: Windows encrypts it like the passwords of the servers
            try { AppPaths.WriteAtomic(FilePath, Encoding.ASCII.GetBytes(ServerLink.Hide(Json.Write(new JObj { ["requests"] = _old.Select(x => (object?)x.ToJson()).ToList() }, false)))); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        static List<HttpCall> Load()
        {
            try { return File.Exists(FilePath) && ServerLink.Open(File.ReadAllText(FilePath)) is string t && t.Length > 0 ? Json.ParseObject(t).Arr("requests").OfType<JObj>().Select(HttpCall.FromJson).ToList() : new List<HttpCall>(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) { return new List<HttpCall>(); }
        }
    }

    sealed partial class MainWindow
    {
        public bool Debugging => _dbg != null;
        public void AnswerTab(string text, string lang) { NewDoc(text, "answer", Languages.Get(lang)); Activate(); _view.FocusEditor(); }

        void HttpDialog()
        {
            var root = S.SiteUrl.Length > 0 ? S.SiteUrl.TrimEnd('/') : "http://localhost";
            var url = root + "/";
            // the page that is open here
            var p = Cur!.Path;
            if (S.Folder.Length > 0 && Cur.Lang.Id == "php" && p.StartsWith(S.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) url = root + p.Substring(S.Folder.TrimEnd('\\').Length).Replace('\\', '/');
            new HttpWindow(this, new HttpCall { Url = url }).Show();
        }
    }
}
