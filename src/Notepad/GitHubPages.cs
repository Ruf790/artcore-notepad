using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Issues, releases, and what the three pages have in common.
    sealed partial class GitHubWindow
    {
        /// <summary>"pulls", "issues" or "releases", as in the addresses of GitHub.</summary>
        string _page = "pulls";
        readonly Border _tabs = new Border(), _what = new Border();
        readonly Button _new;
        readonly ToggleButton _kind;
        readonly ScrollViewer _headScroll;
        readonly HubTalk _talk;
        /// <summary>Under a request: its files or what was said about it. _said = -1: not known yet.</summary>
        bool _talking;
        int _said = -1;
        public List<Issue> AllIssues = new List<Issue>();
        public List<Release> AllReleases = new List<Release>();
        public Issue? NowIssue;
        public Release? NowRelease;
        public HubTalk Talk => _talk;

        void Tabs()
        {
            _tabs.Child = Ui.Segments(new[] { "pulls", "issues", "releases" }.Select(p => (Loc.T("hub.page." + p), p == _page, new Action(() => { var _ = Page(p); }))).ToArray());
            _new.Content = Loc.T("hub.new." + _page);
            _kind.Visibility = _page == "releases" ? Visibility.Collapsed : Visibility.Visible;
            What();
        }

        public async Task Page(string p)
        {
            if (p == _page) return;
            _page = p;
            _run++;
            List.Items.Clear();
            Clear();
            Tabs();
            await Load();
        }

        /// <summary>The page with something that was just made.</summary>
        public async Task Go(string page, object made)
        {
            _page = page;
            if (_closed) { _closed = false; _kind.IsChecked = false; }
            Tabs();
            await Load();
            int n = page == "pulls" ? All.FindIndex(p => p.Number == ((PullRequest)made).Number) : page == "issues" ? AllIssues.FindIndex(i => i.Number == ((Issue)made).Number) : AllReleases.FindIndex(r => r.Id == ((Release)made).Id);
            if (n >= 0) List.SelectedIndex = n;
        }

        async Task New()
        {
            object? made = _page == "pulls" ? await _w.NewPull(this) : _page == "issues" ? await _w.NewIssue(this) : (object?)await _w.NewRelease(this);
            if (made != null) await Go(_page, made);
        }

        void Chosen(object? tag)
        {
            if (tag is PullRequest p) { var _ = Pick(p); }
            else if (tag is Issue i) { var _ = Pick(i); }
            else if (tag is Release r) { var _ = Pick(r); }
        }

        /// <summary>What stands under the head: files, talk, or nothing.</summary>
        void What()
        {
            bool pull = _page == "pulls" && Now != null, issue = _page == "issues" && NowIssue != null;
            _what.Visibility = pull ? Visibility.Visible : Visibility.Collapsed;
            if (pull)
                _what.Child = Ui.Segments((Loc.T("hub.files2") + (Files.Count > 0 ? "  " + Files.Count : ""), !_talking, () => { _talking = false; What(); }), (Loc.T("hub.talk") + (_said >= 0 ? "  " + _said : ""), _talking, () => { _talking = true; What(); }));
            FileList.Visibility = pull && !_talking ? Visibility.Visible : Visibility.Collapsed;
            _talk.Visibility = issue || pull && _talking ? Visibility.Visible : Visibility.Collapsed;
            _headScroll.MaxHeight = _page == "releases" ? double.PositiveInfinity : issue ? 300 : _talking ? 260 : 420;
        }

        public void ShowTalk() { _talking = true; What(); }

        /// <summary>Asks for a list and keeps what was chosen. False = it did not come, or another page is open meanwhile.</summary>
        async Task<bool> Fetch<T>(Func<List<T>> ask, Action<List<T>> take)
        {
            int run = ++_run;
            _again.Stop();
            _state.Text = Loc.T("gh.loading");
            try
            {
                var l = await Task.Run(ask);
                if (run != _run) return false;
                take(l);
                List.Items.Clear();
                return true;
            }
            catch (IOException ex) { if (run == _run) { _state.Text = ex.Message; List.Items.Clear(); Clear(); } return false; }
        }

        static ListBoxItem Line(object tag, FrameworkElement icon, string title, string under)
        {
            var d = new DockPanel();
            icon.Margin = new Thickness(4, 0, 10, 0);
            d.Children.Add(icon.DockTo(Dock.Left));
            var s = new StackPanel();
            s.Children.Add(Ui.Label(title, "text", 13));
            var b = Ui.Label(under, "muted", 11.5);
            b.Margin = new Thickness(0, 2, 0, 0);
            s.Children.Add(b);
            d.Children.Add(s);
            return new ListBoxItem { Content = d, Tag = tag, Padding = new Thickness(8, 7, 8, 7), ToolTip = title };
        }

        void Head(string title, string under)
        {
            var t = HubDialog.Wrap(title, "text", 16);
            t.FontWeight = FontWeights.SemiBold;
            _head.Children.Add(t);
            var by = HubDialog.Wrap(under, "muted", 12);
            by.Margin = new Thickness(0, 5, 0, 0);
            _head.Children.Add(by);
        }

        WrapPanel Row(params Button[] all)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var b in all) { b.Margin = new Thickness(0, 0, 8, 6); row.Children.Add(b); }
            _head.Children.Add(row);
            return row;
        }

        // ------------------------------------------------------------------ issues

        async Task LoadIssues()
        {
            var was = NowIssue?.Number;
            if (!await Fetch(() => _api.Issues(_closed), l => AllIssues = l)) return;
            foreach (var i in AllIssues) List.Items.Add(Line(i, Ui.Icon(i.State == "open" ? Fa.CircleExclamation : Fa.CircleCheck, i.State == "open" ? "saved" : "accent", 13), i.Title, "#" + i.Number + "  ·  " + i.Author + "  ·  " + When(i.Updated) + (i.Notes > 0 ? "  ·  " + Loc.Plural("hub.notes", i.Notes) : "") + (i.Labels.Count > 0 ? "  ·  " + string.Join(", ", i.Labels) : "")));
            _state.Text = AllIssues.Count == 0 ? Loc.T(_closed ? "hub.noIssuesClosed" : "hub.noIssues") : Loc.Plural("hub.issues", AllIssues.Count) + (_api.Token.Length == 0 ? "   ·   " + Loc.T("gh.noKey") : "");
            if (AllIssues.Count == 0) { Clear(); return; }
            List.SelectedIndex = Math.Max(0, AllIssues.FindIndex(i => i.Number == was));
        }

        async Task Pick(Issue i)
        {
            ++_run;
            Clear();
            NowIssue = i;
            Head(i.Title, "#" + i.Number + "  ·  " + i.Author + (i.Labels.Count > 0 ? "  ·  " + string.Join(", ", i.Labels) : "") + (i.State == "open" ? "" : "  ·  " + Loc.T("hub.isClosed")));
            Row(Ui.TextButton(Loc.T("gh.open"), () => _w.Shell(i.Url)));
            if (i.Body.Trim().Length > 0) _head.Children.Add(HubTalk.Text(i.Body));
            What();
            await _talk.Load(i.Number, false, i.State);
        }

        // ------------------------------------------------------------------ releases

        async Task LoadReleases()
        {
            var was = NowRelease?.Id;
            if (!await Fetch(_api.Releases, l => AllReleases = l)) return;
            var last = AllReleases.FirstOrDefault(r => !r.Draft && !r.Early);
            foreach (var r in AllReleases)
                List.Items.Add(Line(r, Ui.Icon(r.Draft ? Fa.Pen : Fa.Rocket, r == last ? "saved" : "muted", 13), r.Title.Length > 0 ? r.Title : r.Tag, r.Tag + "  ·  " + When(r.When) + (r.Draft ? "  ·  " + Loc.T("gh.draft") : r.Early ? "  ·  " + Loc.T("hub.isEarly") : r == last ? "  ·  " + Loc.T("hub.latest") : "")));
            _state.Text = AllReleases.Count == 0 ? Loc.T("hub.noReleases") : Loc.Plural("hub.releases", AllReleases.Count);
            if (AllReleases.Count == 0) { Clear(); return; }
            List.SelectedIndex = Math.Max(0, AllReleases.FindIndex(r => r.Id == was));
        }

        readonly StackPanel _assets = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        async Task Pick(Release r)
        {
            int run = ++_run;
            _again.Stop();
            Clear();
            NowRelease = r;
            Head(r.Title.Length > 0 ? r.Title : r.Tag, r.Tag + "  ·  " + r.Author + "  ·  " + When(r.When) + (r.Draft ? "  ·  " + Loc.T("gh.draft") : ""));
            var l = new List<Button>();
            if (r.Draft && _api.Token.Length > 0) { Button b = null!; b = Ui.TextButton(Loc.T("hub.release"), () => { var _ = Publish(r, b); }, true); l.Add(b); }
            l.Add(Ui.TextButton(Loc.T("gh.open"), () => _w.Shell(r.Url)));
            Row(l.ToArray());
            _checks.Children.Clear();
            _head.Children.Add(_checks);
            var h = Ui.Head(Loc.T("hub.releaseFiles"));
            h.Margin = new Thickness(0, 14, 0, 0);
            _head.Children.Add(h);
            _head.Children.Add(_assets);
            Assets(r);
            if (r.Text.Trim().Length > 0)
            {
                var n = Ui.Head(Loc.T("hub.news"));
                n.Margin = new Thickness(0, 14, 0, 0);
                _head.Children.Add(n);
                _head.Children.Add(HubTalk.Text(r.Text));
            }
            What();
            if (!r.Draft) await LookAt(r, run);
        }

        void Assets(Release r)
        {
            _assets.Children.Clear();
            foreach (var f in r.Files)
            {
                var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Loc.T("hub.download") };
                var i = Ui.Icon(Fa.Download, "accent", 12);
                i.Width = 22;
                d.Children.Add(i.DockTo(Dock.Left));
                d.Children.Add(Ui.Label(PublishWindow.Size(f.Size) + "  ·  " + Loc.Plural("hub.downloads", f.Downloads), "muted", 11.5).DockTo(Dock.Right));
                d.Children.Add(Ui.Label(f.Name, "text", 12.5));
                if (f.Url.StartsWith("https://github.com/")) d.MouseLeftButtonUp += (s, e) => _w.Shell(f.Url);
                _assets.Children.Add(d);
            }
            if (r.Files.Count == 0) _assets.Children.Add(Ui.Label(Loc.T("hub.noFiles"), "muted", 12.5));
        }

        /// <summary>A build that begins with the release adds its files to it: this waits for them.</summary>
        async Task LookAt(Release r, int run)
        {
            try
            {
                var (now, checks) = await Task.Run(() => (_api.ReleaseOf(r.Id), _api.Checks(_api.HeadOf("tags/" + r.Tag))));
                if (run != _run) return;
                bool more = now.Files.Count > r.Files.Count;
                r.Files = now.Files;
                Assets(r);
                Checks = checks;
                _checks.Children.Clear();
                bool fresh = DateTime.UtcNow - r.When < TimeSpan.FromHours(2);
                // an old release: its build is history
                foreach (var c in fresh ? checks.Take(8) : Enumerable.Empty<PullCheck>())
                {
                    var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = System.Windows.Media.Brushes.Transparent };
                    var m = Mark(c.State);
                    m.Width = 22;
                    d.Children.Add(m.DockTo(Dock.Left));
                    d.Children.Add(Ui.Label(c.Name + "   " + Loc.T("gh.check." + c.State), "text", 12.5));
                    if (c.Url.StartsWith("https://")) { d.Cursor = Cursors.Hand; d.ToolTip = Loc.T("gh.log"); d.MouseLeftButtonUp += (s, e) => _w.Shell(c.Url); }
                    _checks.Children.Add(d);
                }
                var state = GitHubApi.Together(checks);
                if (more) _state.Text = Loc.T("hub.filesCame", r.Tag, now.Files.Count);
                else if (fresh && state == "run") _state.Text = Loc.T("hub.building");
                else if (fresh && state == "bad") _state.Text = Loc.T("gh.bad");
                // the build of a release appears a moment after it
                if (state == "run" || DateTime.UtcNow - r.When < TimeSpan.FromMinutes(3)) { _again.Interval = TimeSpan.FromSeconds(15); _again.Start(); }
            }
            catch (IOException ex) { if (run == _run) _state.Text = ex.Message; }
        }

        async Task Publish(Release r, Button b)
        {
            if (Msg.Ask(this, Loc.T("hub.askDraft", r.Tag), Loc.T("hub.release"), Loc.T("cancel")) != 0) return;
            b.IsEnabled = false;
            try { await Task.Run(() => _api.PublishDraft(r.Id)); }
            catch (IOException ex) { _state.Text = ex.Message; b.IsEnabled = true; return; }
            await Load();
        }
    }
}
