using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    public sealed class PullRequest
    {
        public int Number;
        public string Title = "", Author = "", Head = "", Base = "", HeadSha = "", BaseSha = "", Body = "", State = "", Url = "", HeadRepo = "";
        public bool Draft, Merged;
        /// <summary>null = GitHub is still finding out.</summary>
        public bool? Mergeable;
        public string MergeState = "";
        public DateTime Updated;
        /// <summary>"", "run", "ok", "bad": all the checks of its last commit together.</summary>
        public string Checks = "";

        public static PullRequest Parse(JObj o)
        {
            var head = o.Obj("head");
            return new PullRequest
            {
                Number = o.Int("number"), Title = o.Str("title"), Author = o.Obj("user").Str("login"), Head = head.Str("ref"), HeadSha = head.Str("sha"), HeadRepo = head.Obj("repo").Str("full_name"),
                Base = o.Obj("base").Str("ref"), BaseSha = o.Obj("base").Str("sha"), Body = o.Str("body"), State = o.Str("state"), Url = o.Str("html_url"), Draft = o.Bool("draft"),
                Merged = o.Bool("merged") || o.Str("merged_at").Length > 0, Mergeable = o.TryGetValue("mergeable", out var m) && m is bool b ? b : (bool?)null, MergeState = o.Str("mergeable_state"),
                Updated = DateTime.TryParse(o.Str("updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : default,
            };
        }
    }

    public sealed class PullFile { public string Path = "", From = "", Patch = ""; public char State = 'M'; public int Added, Removed; }

    /// <summary>One check of a commit: "ok", "bad", "run", "skip".</summary>
    public sealed class PullCheck { public string Name = "", State = "", Url = ""; }

    /// <summary>GitHub as far as pull requests need it; the rest is in GitHubMore.cs.</summary>
    public sealed partial class GitHubApi
    {
        public string Token = "", Owner = "", Name = "";
        /// <summary>The self-test has its own.</summary>
        public static string Server = "https://api.github.com";

        /// <summary>The project behind the address of a remote; null = it is not on GitHub.</summary>
        public static (string owner, string name)? Repo(string remote)
        {
            var m = Regex.Match(remote.Trim(), @"^(?:https?://(?:[^@/]+@)?github\.com/|git@github\.com:|ssh://git@github\.com/)([\w.-]+)/([\w.-]+?)(?:\.git)?/?$", RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : ((string, string)?)null;
        }

        /// <summary>"password=…" of git's answer: the key that git itself uses for GitHub.</summary>
        public static string TokenOf(string credential) => Regex.Match(credential, @"^password=(.+?)\r?$", RegexOptions.Multiline).Groups[1].Value;

        string Send(string method, string path, JObj? body, string accept = "application/vnd.github+json")
        {
#pragma warning disable SYSLIB0014
            var r = (HttpWebRequest)WebRequest.Create(Server + path);
#pragma warning restore SYSLIB0014
            r.Method = method;
            r.Timeout = r.ReadWriteTimeout = 30000;
            r.UserAgent = "ArtCore-Notepad/" + AppInfo.Version;
            r.Accept = accept;
            // the key goes to GitHub and nowhere else
            r.AllowAutoRedirect = false;
            r.Headers["X-GitHub-Api-Version"] = "2022-11-28";
            if (Token.Length > 0) r.Headers[HttpRequestHeader.Authorization] = "Bearer " + Token;
            try
            {
                if (body != null)
                {
                    var data = new UTF8Encoding(false).GetBytes(Json.Write(body, false));
                    r.ContentType = "application/json";
                    r.ContentLength = data.Length;
                    using (var s = r.GetRequestStream()) s.Write(data, 0, data.Length);
                }
                using (var a = r.GetResponse())
                using (var s = new StreamReader(a.GetResponseStream()!, Encoding.UTF8)) return s.ReadToEnd();
            }
            catch (WebException ex)
            {
                if (!(ex.Response is HttpWebResponse h)) throw new IOException(ex.Message, ex);
                string t = "";
                try { using (var s = new StreamReader(h.GetResponseStream()!, Encoding.UTF8)) t = s.ReadToEnd(); } catch (IOException) { }
                int code = (int)h.StatusCode;
                if (code == 401) throw new IOException(Loc.T("gh.badKey"), ex);
                string m = "";
                try { m = MessageOf(Json.ParseObject(t)); } catch (FormatException) { }
                if (code == 404) throw new IOException(Loc.T(Token.Length > 0 ? "gh.notFound" : "gh.needKey"), ex);
                if (code == 403 && m.IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0) throw new IOException(Loc.T("gh.limit"), ex);
                throw new IOException(m.Length > 0 ? m : code + " " + h.StatusDescription, ex);
            }
        }

        string At => "/repos/" + Owner + "/" + Name;
        static object? Read(string json) { try { return Json.Parse(json); } catch (FormatException ex) { throw new IOException(ex.Message, ex); } }
        static IEnumerable<JObj> List(object? o) => (o as List<object?> ?? new List<object?>()).OfType<JObj>();

        public List<PullRequest> Pulls(bool closed) => List(Read(Send("GET", At + "/pulls?state=" + (closed ? "closed" : "open") + "&sort=updated&direction=desc&per_page=" + (closed ? 30 : 100), null))).Select(PullRequest.Parse).ToList();

        public PullRequest Pull(int number) => PullRequest.Parse(Read(Send("GET", At + "/pulls/" + number, null)) as JObj ?? new JObj());

        public List<PullFile> Files(int number)
        {
            var r = new List<PullFile>();
            for (int page = 1; page <= 10; page++)
            {
                var l = List(Read(Send("GET", At + "/pulls/" + number + "/files?per_page=100&page=" + page, null))).ToList();
                r.AddRange(l.Select(o => new PullFile
                {
                    Path = o.Str("filename"), From = o.Str("previous_filename"), Patch = o.Str("patch"), Added = o.Int("additions"), Removed = o.Int("deletions"),
                    State = o.Str("status") == "added" ? 'A' : o.Str("status") == "removed" ? 'D' : o.Str("status") == "renamed" ? 'R' : 'M',
                }));
                if (l.Count < 100) break;
            }
            return r;
        }

        public List<PullCheck> Checks(string sha)
        {
            var r = List((Read(Send("GET", At + "/commits/" + sha + "/check-runs?per_page=100", null)) as JObj)?.Arr("check_runs")).Select(o => new PullCheck
            {
                Name = o.Str("name"), Url = o.Str("html_url"), State = o.Str("status") != "completed" ? "run" : StateOf(o.Str("conclusion")),
            }).ToList();
            // the older kind, from services outside of GitHub
            r.AddRange(List((Read(Send("GET", At + "/commits/" + sha + "/status", null)) as JObj)?.Arr("statuses")).Select(o => new PullCheck { Name = o.Str("context"), Url = o.Str("target_url"), State = o.Str("state") == "pending" ? "run" : o.Str("state") == "success" ? "ok" : "bad" }));
            return r.OrderBy(c => c.State == "bad" ? 0 : c.State == "run" ? 1 : c.State == "ok" ? 2 : 3).ToList();
        }

        static string StateOf(string c) => c == "success" ? "ok" : c == "neutral" || c == "skipped" || c == "stale" ? "skip" : "bad";

        public static string Together(IEnumerable<PullCheck> l)
        {
            var s = l.Select(c => c.State).ToList();
            return s.Contains("bad") ? "bad" : s.Contains("run") ? "run" : s.Contains("ok") ? "ok" : "";
        }

        /// <summary>The text of a file as it is in a commit; "" = it is not there.</summary>
        public string Text(string path, string sha)
        {
            try { return Send("GET", At + "/contents/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString)) + "?ref=" + sha, null, "application/vnd.github.raw+json"); }
            catch (IOException ex) when (ex.InnerException is WebException w && w.Response is HttpWebResponse h && h.StatusCode == HttpStatusCode.NotFound) { return ""; }
        }

        /// <summary>sha = the commit that was looked at: with a newer one GitHub refuses. how = merge, squash, rebase.</summary>
        public void Merge(int number, string sha, string how) => Send("PUT", At + "/pulls/" + number + "/merge", new JObj { ["sha"] = sha, ["merge_method"] = how });
    }
}
