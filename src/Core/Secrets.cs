using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>A password or a key that would go out with the files.</summary>
    public sealed class Secret
    {
        /// <summary>Line = 0: the whole file. Commit = "" for the files as they are now.</summary>
        public string Path = "", Kind = "", Shown = "", Commit = "";
        public int Line;
    }

    /// <summary>
    /// Looks for passwords and keys before a folder is published. It knows the keys of the usual services by their look,
    /// and "password = …" by its name. What it finds is worth a look; silence is no proof.
    /// </summary>
    public static class Secrets
    {
        static readonly (string kind, Regex rx)[] Known = new[]
        {
            ("private", @"-----BEGIN (?:[A-Z]+ )*PRIVATE KEY(?: BLOCK)?-----"),
            ("token", @"\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,}|glpat-[\w-]{20,}|xox[abprs]-[\w-]{10,}|AKIA[0-9A-Z]{16}|AIza[\w-]{35}|sk_live_[A-Za-z0-9]{16,}|sk-[\w-]{32,}|\d{8,10}:AA[\w-]{33})(?![\w-])"),
        }.Select(x => (x.Item1, new Regex(x.Item2, RegexOptions.CultureInvariant))).ToArray();

        static readonly Regex InUrl = new Regex(@"\b[a-z][a-z0-9+.-]*://[^\s/:@'""<>]+:(?<v>[^\s/@'""<>]{3,})@[\w.-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>'password' => '…', $db_pass = "…", "token": "…", password="…"</summary>
        static readonly Regex Quoted = new Regex(@"(?<k>[A-Za-z_][\w-]*)['""]?\]?\s*(?:=>|:=|=|:)\s*(?<q>['""])(?<v>[^'""\r\n]{4,200})\k<q>", RegexOptions.CultureInvariant);
        static readonly Regex Define = new Regex(@"\bdefine\s*\(\s*['""](?<k>\w+)['""]\s*,\s*(?<q>['""])(?<v>[^'""\r\n]{4,200})\k<q>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>DB_PASSWORD=… in .env, .ini, .yml</summary>
        static readonly Regex Plain = new Regex(@"^\s*(?:export\s+)?(?<k>[A-Za-z_][\w.-]*)\s*[=:]\s*(?<v>[^\s'""#;]{4,200})\s*$", RegexOptions.CultureInvariant);
        static readonly Regex Words = new Regex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+", RegexOptions.CultureInvariant);

        static readonly HashSet<string> Password = new HashSet<string> { "password", "passwd", "passphrase", "passkey", "pwd", "pass" };
        static readonly HashSet<string> Key = new HashSet<string> { "secret", "token", "apikey", "secretkey", "privatekey", "accesskey" };

        // most lines have none of these: no pattern is tried on them
        static readonly string[] Marks = { "-----BEGIN ", "ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_", "glpat-", "xox", "AKIA", "AIza", "sk_live_", "sk-", ":AA" };
        static readonly string[] Names = { "pass", "pwd", "secret", "token", "key" };

        /// <summary>"password", "token" or "": what the name of a variable says about its value.</summary>
        static string KindOf(string name)
        {
            var w = Words.Matches(name).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).ToList();
            if (w.Contains("public")) return "";           // publicKeyToken
            if (w.Any(Password.Contains)) return "password";
            if (w.Any(Key.Contains)) return "token";
            for (int i = 1; i < w.Count; i++) if (w[i] == "key" && Key.Contains(w[i - 1] + "key")) return "token";
            return "";
        }

        /// <summary>Not a name, a rule or an example, but something that could open a door.</summary>
        static bool Real(string v, bool settings)
        {
            if (v.Length < 4 || v.Any(c => c <= ' ' || c > '~')) return false;
            if ("$<{%[(&/\\".IndexOf(v[0]) >= 0 || v.Contains("${") || v.Contains("{{") || v.Contains("<?") || v.Contains("|") || v.Contains("()")) return false;
            if (v.Distinct().Count() < 3) return false;
            if (Regex.IsMatch(v, "example|changeme|change_me|placeholder|your|xxx|required|dummy|\\*\\*\\*", RegexOptions.IgnoreCase)) return false;
            // letters alone are mostly the name of a field; in a file of settings they are a password
            return v.Any(char.IsDigit) || settings && !Password.Contains(v.ToLowerInvariant()) && !Regex.IsMatch(v, "^(true|false|null|none)$", RegexOptions.IgnoreCase);
        }

        static string Hide(string v) => v.Length < 8 ? "•••" : v.Substring(0, 3) + "•••";

        static string Name(string path) => path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1).ToLowerInvariant();
        static bool Settings(string n) => Regex.IsMatch(n, @"^\.env|config|settings|\.(ini|cfg|conf|properties|ya?ml|toml)$");
        static bool Texts(string path) => Regex.IsMatch(path, @"(^|[/\\])(lang|languages?|locales?|i18n|translations?)[/\\]|\.lang\.php$", RegexOptions.IgnoreCase);

        /// <summary>A file that does not belong into a project whatever is in it; null = it may.</summary>
        public static Secret? InName(string path)
        {
            var n = Name(path);
            var kind = Regex.IsMatch(n, @"^\.env(\.|$)") && !Regex.IsMatch(n, "example|sample|dist|template") ? "env"
                : Regex.IsMatch(n, @"^id_(rsa|dsa|ecdsa|ed25519)$|\.(ppk|pfx|p12|kdbx|jks)$") ? "private"
                : n == ".htpasswd" ? "password"
                : Regex.IsMatch(n, @"\.sql\.(gz|zip|7z|bz2)$") ? "dump" : "";
            return kind.Length > 0 ? new Secret { Path = path, Kind = kind } : null;
        }

        static IEnumerable<(string kind, string value)> InLine(string line, bool settings, bool texts)
        {
            if (line.Length > 20000) yield break;
            bool any(string[] parts, StringComparison how) => parts.Any(p => line.IndexOf(p, how) >= 0);
            if (any(Marks, StringComparison.Ordinal))
                foreach (var (kind, rx) in Known)
                    foreach (Match m in rx.Matches(line)) yield return (kind, m.Value);
            if (line.IndexOf("://", StringComparison.Ordinal) >= 0)
                foreach (Match m in InUrl.Matches(line)) if (Real(m.Groups["v"].Value, true)) yield return ("password", m.Groups["v"].Value);
            if (texts || line.Length > 2000 || !any(Names, StringComparison.OrdinalIgnoreCase)) yield break;
            foreach (Match m in Quoted.Matches(line).Cast<Match>().Concat(Define.Matches(line).Cast<Match>()))
                if (KindOf(m.Groups["k"].Value) is var k && k.Length > 0 && Real(m.Groups["v"].Value, settings)) yield return (k, m.Groups["v"].Value);
            if (settings && Plain.Match(line) is var p && p.Success && KindOf(p.Groups["k"].Value) is var pk && pk.Length > 0 && Real(p.Groups["v"].Value, true)) yield return (pk, p.Groups["v"].Value);
        }

        public static List<Secret> InText(string path, string text)
        {
            var r = new List<Secret>();
            var n = Name(path);
            bool settings = Settings(n), texts = Texts(path);
            // a dump of a database: whatever it holds of people goes out with it
            if (n.EndsWith(".sql") && text.IndexOf("INSERT INTO", StringComparison.OrdinalIgnoreCase) >= 0 && Regex.Matches(text, @"INSERT INTO", RegexOptions.IgnoreCase).Count >= 5) r.Add(new Secret { Path = path, Kind = "dump" });
            int line = 0;
            foreach (var l in text.Split('\n'))
            {
                line++;
                foreach (var g in InLine(l.TrimEnd('\r'), settings, texts).GroupBy(x => x.value))
                    r.Add(new Secret { Path = path, Line = line, Kind = g.First().kind, Shown = g.First().kind == "private" ? "" : Hide(g.Key) });
                if (r.Count >= 200) break;
            }
            return r;
        }

        /// <summary>For git log -p -U0 --format=commit %H: what older commits brought in. It goes out too, even if it was removed later.</summary>
        public static readonly string[] LogArguments = { "log", "-p", "-U0", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "--src-prefix=a/", "--dst-prefix=b/", "--format=commit %H" };

        public static List<Secret> InLog(string log)
        {
            var r = new List<Secret>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string commit = "", path = "";
            int line = 0;
            bool settings = false, texts = false, head = true;
            foreach (var x in log.Split('\n'))
            {
                var l = x.TrimEnd('\r');
                if (l.StartsWith("commit ") && Regex.IsMatch(l, "^commit [0-9a-f]{40,64}$")) { commit = l.Substring(7); head = true; continue; }
                if (l.StartsWith("diff --git ")) { head = true; path = ""; continue; }
                if (head && l.StartsWith("+++ "))
                {
                    path = l.Substring(4).Trim('"');
                    path = path == "/dev/null" ? "" : path.StartsWith("b/") ? path.Substring(2).TrimEnd('\t') : path;
                    settings = Settings(Name(path)); texts = Texts(path);
                    if (path.Length > 0 && InName(path) is Secret f && seen.Add("file " + path)) { f.Commit = commit; r.Add(f); }
                    continue;
                }
                if (l.StartsWith("@@ ")) { head = false; var m = Regex.Match(l, @"\+(\d+)"); line = m.Success ? int.Parse(m.Groups[1].Value) - 1 : 0; continue; }
                if (head || path.Length == 0 || !l.StartsWith("+")) continue;
                line++;
                foreach (var (kind, value) in InLine(l.Substring(1), settings, texts))
                    if (seen.Add(path + "\n" + value)) r.Add(new Secret { Path = path, Line = line, Kind = kind, Commit = commit, Shown = kind == "private" ? "" : Hide(value) });
                if (r.Count >= 200) break;
            }
            return r;
        }

        /// <summary>The line for .gitignore that keeps one file out.</summary>
        public static string Ignore(string path) => "/" + Regex.Replace(path.Replace('\\', '/'), @"([\\*?\[\]#! ])", "\\$1");
    }
}
