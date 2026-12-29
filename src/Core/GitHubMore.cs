using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    public sealed class HubUser { public string Login = "", Name = ""; public long Id; }

    public sealed class HubRepo
    {
        public string FullName = "", Name = "", About = "", CloneUrl = "", Url = "", Main = "";
        public bool Private, Fork;
        public DateTime Updated;

        public static HubRepo Parse(JObj o) => new HubRepo
        {
            FullName = o.Str("full_name"), Name = o.Str("name"), About = o.Str("description"), CloneUrl = o.Str("clone_url"), Url = o.Str("html_url"), Main = o.Str("default_branch"),
            Private = o.Bool("private"), Fork = o.Bool("fork"), Updated = GitHubApi.Time(o.Str("pushed_at")),
        };
    }

    public sealed class Issue
    {
        public int Number, Notes;
        public string Title = "", Author = "", Body = "", State = "", Url = "";
        public List<string> Labels = new List<string>();
        public DateTime Updated;

        public static Issue Parse(JObj o) => new Issue
        {
            Number = o.Int("number"), Notes = o.Int("comments"), Title = o.Str("title"), Author = o.Obj("user").Str("login"), Body = o.Str("body"), State = o.Str("state"), Url = o.Str("html_url"),
            Labels = o.Arr("labels").OfType<JObj>().Select(l => l.Str("name")).ToList(), Updated = GitHubApi.Time(o.Str("updated_at")),
        };
    }

    /// <summary>Something that was said. Kind: "" = a comment, "ok" / "bad" / "note" = a review, "line" = beside a line of a file (Place).</summary>
    public sealed class HubNote { public string Author = "", Text = "", Kind = "", Place = "", Url = ""; public DateTime When; }

    public sealed class HubFile { public string Name = "", Url = ""; public long Size; public int Downloads; }

    public sealed class Release
    {
        public long Id;
        public string Tag = "", Title = "", Text = "", Target = "", Url = "", UploadUrl = "", Author = "";
        public bool Draft, Early;
        public DateTime When;
        public List<HubFile> Files = new List<HubFile>();

        public static Release Parse(JObj o) => new Release
        {
            Id = o.Long("id"), Tag = o.Str("tag_name"), Title = o.Str("name"), Text = o.Str("body"), Target = o.Str("target_commitish"), Url = o.Str("html_url"), UploadUrl = o.Str("upload_url"), Author = o.Obj("author").Str("login"),
            Draft = o.Bool("draft"), Early = o.Bool("prerelease"), When = GitHubApi.Time(o.Str("published_at").Length > 0 ? o.Str("published_at") : o.Str("created_at")),
            Files = o.Arr("assets").OfType<JObj>().Select(a => new HubFile { Name = a.Str("name"), Url = a.Str("browser_download_url"), Size = a.Long("size"), Downloads = a.Int("download_count") }).ToList(),
        };
    }

    // The account, its projects, issues, comments and releases.
    public sealed partial class GitHubApi
    {
        internal static DateTime Time(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : default;

        /// <summary>"Validation Failed" alone says nothing: what exactly is wrong stands beside it.</summary>
        static string MessageOf(JObj o)
        {
            var more = o.Arr("errors").Select(e => e is string s ? s : e is JObj x ? x.Str("message").Length > 0 ? x.Str("message") : (x.Str("field") + " " + x.Str("code")).Trim() : "").Where(x => x.Length > 0).Distinct().ToList();
            return more.Count > 0 ? string.Join(". ", more) : o.Str("message");
        }

        /// <summary>GitHub does not take the key: it was withdrawn or has run out.</summary>
        public static bool Refused(IOException ex) => ex.InnerException is WebException w && w.Response is HttpWebResponse h && h.StatusCode == HttpStatusCode.Unauthorized;

        JObj One(string method, string path, JObj? body = null) => Read(Send(method, path, body)) as JObj ?? new JObj();

        // ------------------------------------------------------------------ the account and its projects

        public HubUser Me()
        {
            var o = One("GET", "/user");
            return new HubUser { Login = o.Str("login"), Name = o.Str("name"), Id = o.Long("id") };
        }

        /// <summary>All the projects the user can work on, the one of the last push first.</summary>
        public List<HubRepo> Repos()
        {
            var r = new List<HubRepo>();
            for (int page = 1; page <= 10; page++)
            {
                var l = List(Read(Send("GET", "/user/repos?per_page=100&sort=pushed&page=" + page, null))).Select(HubRepo.Parse).ToList();
                r.AddRange(l);
                if (l.Count < 100) break;
            }
            return r;
        }

        public HubRepo About() => HubRepo.Parse(One("GET", At));

        public HubRepo CreateRepo(string name, string about, bool closed) => HubRepo.Parse(One("POST", "/user/repos", new JObj { ["name"] = name, ["description"] = about, ["private"] = closed }));

        /// <summary>GitHub makes "-" of everything else by itself; here it is seen before.</summary>
        public static string RepoName(string s) => Regex.Replace(Regex.Replace(s.Trim(), @"[^A-Za-z0-9._-]+", "-"), @"^[-.]+|[-.]+$", "") is var n && n.Length > 100 ? n.Substring(0, 100) : n;

        /// <summary>What was typed to clone: a full address, or owner/name on GitHub. "" = neither. Only ways that git uses to fetch, no "ext::" that runs programs.</summary>
        public static string CloneAddress(string s)
        {
            s = s.Trim();
            if (Regex.IsMatch(s, @"^[A-Za-z0-9][\w-]*/[\w.-]+$")) return "https://github.com/" + s + (s.EndsWith(".git") ? "" : ".git");
            var page = Regex.Match(s, @"^https?://(?:www\.)?github\.com/([\w-]+/[\w.-]+?)(?:\.git)?(?:[/?#].*)?$", RegexOptions.IgnoreCase);
            if (page.Success) return "https://github.com/" + page.Groups[1].Value + ".git";
            return Regex.IsMatch(s, @"^(https?|ssh)://[^\s-][^\s]*$|^[\w.]+@[\w.-]+:[^\s-][^\s]*$", RegexOptions.IgnoreCase) ? s : "";
        }

        /// <summary>The folder that git makes for an address.</summary>
        public static string FolderOf(string address) => Regex.Match(address.TrimEnd('/'), @"([^/:\\]+?)(?:\.git)?$").Groups[1].Value is var n && n.Trim('.').Length > 0 ? Regex.Replace(n, "[<>:\"|?*]", "_") : "";

        // ------------------------------------------------------------------ requests and issues

        public PullRequest CreatePull(string title, string head, string to, string body, bool draft) =>
            PullRequest.Parse(One("POST", At + "/pulls", new JObj { ["title"] = title, ["head"] = head, ["base"] = to, ["body"] = body, ["draft"] = draft }));

        /// <summary>GitHub counts pull requests as issues too: they are left out.</summary>
        public List<Issue> Issues(bool closed)
        {
            var r = new List<Issue>();
            for (int page = 1; page <= 5 && r.Count < (closed ? 30 : 100); page++)
            {
                var l = List(Read(Send("GET", At + "/issues?state=" + (closed ? "closed" : "open") + "&sort=updated&direction=desc&per_page=100&page=" + page, null))).ToList();
                r.AddRange(l.Where(o => !o.ContainsKey("pull_request")).Select(Issue.Parse));
                if (l.Count < 100) break;
            }
            return r;
        }

        public Issue CreateIssue(string title, string body) => Issue.Parse(One("POST", At + "/issues", new JObj { ["title"] = title, ["body"] = body }));

        /// <summary>An issue or a pull request is closed or opened again.</summary>
        public void SetOpen(int number, bool open) => One("PATCH", At + "/issues/" + number, new JObj { ["state"] = open ? "open" : "closed" });

        public void Say(int number, string text) => One("POST", At + "/issues/" + number + "/comments", new JObj { ["body"] = text });

        /// <summary>Everything that was said, in the order of time.</summary>
        public List<HubNote> Talk(int number, bool pull)
        {
            IEnumerable<JObj> all(string path)
            {
                for (int page = 1; page <= 5; page++)
                {
                    var l = List(Read(Send("GET", At + path + "?per_page=100&page=" + page, null))).ToList();
                    foreach (var o in l) yield return o;
                    if (l.Count < 100) yield break;
                }
            }
            HubNote note(JObj o, string kind, string time = "created_at") => new HubNote { Author = o.Obj("user").Str("login"), Text = o.Str("body"), Kind = kind, Url = o.Str("html_url"), When = Time(o.Str(time)) };
            var r = all("/issues/" + number + "/comments").Select(o => note(o, "")).ToList();
            if (pull)
            {
                foreach (var o in all("/pulls/" + number + "/reviews"))
                {
                    var state = o.Str("state");
                    // "COMMENTED" without a text only holds the comments beside lines
                    if (state == "PENDING" || state == "COMMENTED" && o.Str("body").Length == 0) continue;
                    r.Add(note(o, state == "APPROVED" ? "ok" : state == "CHANGES_REQUESTED" ? "bad" : "note", "submitted_at"));
                }
                foreach (var o in all("/pulls/" + number + "/comments"))
                {
                    var n = note(o, "line");
                    int line = o.Int("line") > 0 ? o.Int("line") : o.Int("original_line");
                    n.Place = o.Str("path") + (line > 0 ? ":" + line : "");
                    r.Add(n);
                }
            }
            return r.OrderBy(n => n.When).ToList();
        }

        // ------------------------------------------------------------------ releases

        public List<Release> Releases() => List(Read(Send("GET", At + "/releases?per_page=30", null))).Select(Release.Parse).ToList();

        public Release ReleaseOf(long id) => Release.Parse(One("GET", At + "/releases/" + id));

        public Release CreateRelease(string tag, string target, string title, string text, bool draft, bool early) =>
            Release.Parse(One("POST", At + "/releases", new JObj { ["tag_name"] = tag, ["target_commitish"] = target, ["name"] = title, ["body"] = text, ["draft"] = draft, ["prerelease"] = early }));

        public Release PublishDraft(long id) => Release.Parse(One("PATCH", At + "/releases/" + id, new JObj { ["draft"] = false }));

        public bool HasTag(string tag)
        {
            try { One("GET", At + "/git/ref/tags/" + string.Join("/", tag.Split('/').Select(Uri.EscapeDataString))); return true; }
            catch (IOException ex) when (ex.InnerException is WebException w && w.Response is HttpWebResponse h && h.StatusCode == HttpStatusCode.NotFound) { return false; }
        }

        /// <summary>The list of merged requests since the release before, as GitHub writes it.</summary>
        public string NotesFor(string tag, string target, string before)
        {
            var o = new JObj { ["tag_name"] = tag, ["target_commitish"] = target };
            if (before.Length > 0) o["previous_tag_name"] = before;
            return One("POST", At + "/releases/generate-notes", o).Str("body");
        }

        /// <summary>"heads/main", "tags/1.0" → the commit.</summary>
        public string HeadOf(string what) => One("GET", At + "/commits/" + string.Join("/", what.Split('/').Select(Uri.EscapeDataString))).Str("sha");

        /// <summary>"v1.4.9" → "v1.4.10": the last number grows by one.</summary>
        public static string NextTag(string tag)
        {
            var m = Regex.Match(tag, @"^(.*?)(\d{1,9})(\D*)$");
            return !m.Success ? "1.0.0" : m.Groups[1].Value + (int.Parse(m.Groups[2].Value) + 1).ToString(CultureInfo.InvariantCulture).PadLeft(m.Groups[2].Value.StartsWith("0") ? m.Groups[2].Length : 0, '0');
        }

        /// <summary>What git allows as the name of a tag or a branch.</summary>
        public static bool GoodRef(string s) => s.Length > 0 && s.Length < 200 && !Regex.IsMatch(s, @"[\x00-\x20~^:?*\[\\\x7f]|\.\.|@\{|//|^[-/.]|[/.]$|/\.|\.lock(/|$)");

        /// <summary>A file for a release. part = how much is sent, 0 to 1.</summary>
        public void Upload(Release r, string path, Action<double>? part, CancellationToken ct)
        {
            var at = Regex.Replace(r.UploadUrl, @"\{.*$", "");
            // the key goes to GitHub only, whatever the answer says
            if (!at.StartsWith("https://uploads.github.com/", StringComparison.Ordinal) && !at.StartsWith(Server + "/", StringComparison.Ordinal)) throw new IOException(Loc.T("gh.notFound"));
            using (var f = File.OpenRead(path))
            {
#pragma warning disable SYSLIB0014
                var q = (HttpWebRequest)WebRequest.Create(at + "?name=" + Uri.EscapeDataString(Path.GetFileName(path)));
#pragma warning restore SYSLIB0014
                q.Method = "POST";
                q.Timeout = q.ReadWriteTimeout = 600000;
                q.UserAgent = "ArtCore-Notepad/" + AppInfo.Version;
                q.Accept = "application/vnd.github+json";
                q.AllowAutoRedirect = false;
                q.AllowWriteStreamBuffering = false;
                q.ContentType = "application/octet-stream";
                q.ContentLength = f.Length;
                q.Headers[HttpRequestHeader.Authorization] = "Bearer " + Token;
                try
                {
                    using (ct.Register(q.Abort))
                    {
                        using (var s = q.GetRequestStream())
                        {
                            var b = new byte[81920];
                            long done = 0;
                            for (int n; (n = f.Read(b, 0, b.Length)) > 0;) { s.Write(b, 0, n); done += n; part?.Invoke(f.Length > 0 ? (double)done / f.Length : 1); }
                        }
                        using (q.GetResponse()) { }
                    }
                }
                catch (WebException ex)
                {
                    ct.ThrowIfCancellationRequested();
                    string m = "";
                    if (ex.Response is HttpWebResponse h) try { using (var s = new StreamReader(h.GetResponseStream()!)) m = MessageOf(Json.ParseObject(s.ReadToEnd())); } catch (Exception x) when (x is FormatException || x is IOException) { }
                    throw new IOException(Path.GetFileName(path) + ": " + (m.Length > 0 ? m : ex.Message), ex);
                }
            }
        }
    }
}
