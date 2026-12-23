using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    /// <summary>A language model on this computer behind an OpenAI-like address: Unsloth, Ollama, LM Studio, llama.cpp.</summary>
    public sealed class AiClient
    {
        public string Url = "", Key = "", Model = "";

        public static readonly (string name, string url)[] Known =
        {
            ("Unsloth", "http://127.0.0.1:8888/v1"), ("LM Studio", "http://127.0.0.1:1234/v1"), ("Ollama", "http://127.0.0.1:11434/v1"), ("llama.cpp", "http://127.0.0.1:8080/v1"),
        };

        /// <summary>Is the model on this computer or in the home network? Otherwise the code would leave it.</summary>
        public static bool Near(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
            if (u.IsLoopback) return true;
            if (!IPAddress.TryParse(u.Host, out var ip)) return u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
            var b = ip.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32);
        }

        HttpWebRequest Request(string path, int timeout)
        {
#pragma warning disable SYSLIB0014
            var r = (HttpWebRequest)WebRequest.Create(Url.TrimEnd('/') + path);
#pragma warning restore SYSLIB0014
            r.Timeout = r.ReadWriteTimeout = timeout;
            r.Proxy = null;
            r.ServicePoint.Expect100Continue = false;
            r.AllowAutoRedirect = false;
            if (Key.Length > 0) r.Headers[HttpRequestHeader.Authorization] = "Bearer " + Key;
            return r;
        }

        static string Error(WebException ex)
        {
            if (!(ex.Response is HttpWebResponse h)) return ex.Message;
            string t = "";
            try { using (var r = new StreamReader(h.GetResponseStream()!, Encoding.UTF8)) t = r.ReadToEnd(); } catch (IOException) { }
            if (h.StatusCode == HttpStatusCode.Unauthorized || h.StatusCode == HttpStatusCode.Forbidden) return Loc.T("ai.key");
            try { var o = Json.ParseObject(t); var m = o.Obj("error").Str("message", o.Str("error", o.Str("detail"))); if (m.Length > 0) return m; } catch (FormatException) { }
            return (int)h.StatusCode + " " + h.StatusDescription;
        }

        /// <summary>The names of the models; throws IOException with a text for the user.</summary>
        public List<string> Models(int timeout = 4000)
        {
            try
            {
                using (var a = Request("/models", timeout).GetResponse())
                using (var r = new StreamReader(a.GetResponseStream()!, Encoding.UTF8))
                    return Json.ParseObject(r.ReadToEnd()).Arr("data").OfType<JObj>().Select(o => o.Str("id")).Where(x => x.Length > 0).ToList();
            }
            catch (WebException ex) { throw new IOException(Error(ex), ex); }
            catch (FormatException ex) { throw new IOException(ex.Message, ex); }
        }

        /// <summary>Asks and gives the answer piece by piece; the thoughts of a thinking model are left out.</summary>
        public string Chat(string system, string user, int maxTokens, double temperature, Action<string>? piece, CancellationToken ct, int timeout = 120000)
        {
            var body = new JObj
            {
                ["model"] = Model, ["stream"] = true, ["max_tokens"] = maxTokens, ["temperature"] = temperature,
                ["messages"] = new List<object?> { new JObj { ["role"] = "system", ["content"] = system }, new JObj { ["role"] = "user", ["content"] = user } },
                // models of the Qwen kind think aloud otherwise; others do not know the word and ignore it
                ["chat_template_kwargs"] = new JObj { ["enable_thinking"] = false },
            };
            try
            {
                var q = Request("/chat/completions", timeout);
                q.Method = "POST";
                q.ContentType = "application/json";
                var data = new UTF8Encoding(false).GetBytes(Json.Write(body, false));
                q.ContentLength = data.Length;
                using (ct.Register(q.Abort))
                {
                    using (var s = q.GetRequestStream()) s.Write(data, 0, data.Length);
                    var all = new StringBuilder();
                    string shown = "";
                    using (var a = q.GetResponse())
                    using (var r = new StreamReader(a.GetResponseStream()!, Encoding.UTF8))
                    {
                        string? l;
                        while ((l = r.ReadLine()) != null)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (l.StartsWith("{")) { all.Append(Json.ParseObject(l + r.ReadToEnd()).Arr("choices").OfType<JObj>().Select(c => c.Obj("message").Str("content")).FirstOrDefault()); break; }
                            if (!l.StartsWith("data:")) continue;
                            l = l.Substring(5).Trim();
                            if (l == "[DONE]") break;
                            var o = Json.ParseObject(l);
                            var d = o.Arr("choices").OfType<JObj>().FirstOrDefault();
                            if (d == null) continue;
                            all.Append(d.Obj("delta").Str("content"));
                            var clean = NoThoughts(all.ToString());
                            if (piece != null && clean.Length > shown.Length) { piece(clean.Substring(shown.Length)); shown = clean; }
                        }
                    }
                    return NoThoughts(all.ToString());
                }
            }
            catch (WebException ex) { ct.ThrowIfCancellationRequested(); throw new IOException(Error(ex), ex); }
            catch (FormatException ex) { throw new IOException(ex.Message, ex); }
            catch (IOException) { ct.ThrowIfCancellationRequested(); throw; }
        }

        static string NoThoughts(string s)
        {
            s = Regex.Replace(s, @"^\s*<think>[\s\S]*?</think>\s*", "");
            return Regex.IsMatch(s, @"^\s*<think>") || s.Length < 8 && "<think>".StartsWith(s.TrimStart()) ? "" : s;
        }

        const string EditRules = "You change code in an editor. You get a piece of a file and what to do with it. Answer only with the whole changed piece that takes its place: no explanations, no Markdown fences. Keep the indentation, the style and everything that is not asked for. Comments and texts stay in their language.";

        /// <summary>The piece of code changed as it was asked. around = what stands before and after it, only to look at.</summary>
        public string Edit(string code, string wish, string language, string name, string before, string after, Action<string>? piece, CancellationToken ct)
        {
            if (before.Length > 3000) before = "…" + before.Substring(before.Length - 3000);
            if (after.Length > 1500) after = after.Substring(0, 1500) + "…";
            var t = Chat(EditRules, "File: " + name + " (" + language + ")\n" + (before.Trim().Length > 0 ? "<before>\n" + before + "\n</before>\n" : "") + (after.Trim().Length > 0 ? "<after>\n" + after + "\n</after>\n" : "") + "<code>\n" + code + "\n</code>\n\nTask: " + wish, Math.Max(1500, code.Length / 2 + 1500), 0.2, piece, ct, 600000);
            return EditText(t, code);
        }

        /// <summary>Takes away what models add in spite of the rules, brings back the indentation and the end of the piece.</summary>
        public static string EditText(string t, string code)
        {
            // a fence around everything; one inside of a comment stays
            var f = Regex.Match(t, @"^[^\n]*?```[\w+#-]*[ \t]*\r?\n([\s\S]*?)\r?\n?```\s*$|```[\w+#-]*[ \t]*\r?\n([\s\S]*?)\r?\n```");
            if (f.Success) t = f.Groups[1].Success ? f.Groups[1].Value : f.Groups[2].Value;
            t = Regex.Replace(t, @"^\s*<code>[ \t]*\r?\n?|\r?\n?[ \t]*</code>\s*$", "").Replace("\r", "").Trim('\n');
            if (t.Trim().Length == 0) return "";
            string lead(string s) { var first = s.Split('\n').FirstOrDefault(x => x.Trim().Length > 0) ?? ""; return first.Substring(0, first.Length - first.TrimStart(' ', '\t').Length); }
            string want = lead(code.Replace("\r", "")), got = lead(t);
            // moved to the left as a whole
            if (want.Length > got.Length && want.StartsWith(got, StringComparison.Ordinal)) t = string.Join("\n", t.Split('\n').Select(l => l.Trim().Length == 0 ? l : want.Substring(got.Length) + l));
            var nl = code.Contains("\r\n") ? "\r\n" : code.Contains("\n") || !code.Contains("\r") ? "\n" : "\r";
            var end = Regex.Match(code, @"[\r\n]*$").Value;
            return t.Replace("\n", nl) + end;
        }

        const string CommitRules = "You write commit messages. You get the changes and the last messages of the project. Answer only with the message: the first line says what was done in at most 70 letters, without a full stop. Only when the changes need it, an empty line and a few short points after it. No Markdown, no quotes. Write in the language of the last messages.";

        public string CommitMessage(string diff, IEnumerable<string> last, string language, CancellationToken ct)
        {
            if (diff.Length > 14000) diff = diff.Substring(0, 14000) + "\n…";
            var l = last.ToList();
            var t = Chat(CommitRules, (l.Count > 0 ? "Last messages:\n" + string.Join("\n", l) : "There are no messages yet, write in " + language + ".") + "\n\nChanges:\n" + diff, 300, 0.2, null, ct, 120000);
            t = Regex.Replace(t, @"^\s*```\w*\s*|\s*```\s*$", "").Trim().Trim('"', '`').Trim();
            return t;
        }

        const string CompleteRules = "You complete code in an editor. You get the code before the cursor and the code after it. Answer only with the text to insert at the cursor: no explanations, no Markdown, do not repeat the code that is already there. Usually one line or a few. If nothing fits, answer with nothing.";

        /// <summary>What could stand at the cursor.</summary>
        public string Complete(string before, string after, string language, CancellationToken ct)
        {
            if (before.Length > 6000) before = before.Substring(before.Length - 6000);
            if (after.Length > 2000) after = after.Substring(0, 2000);
            var t = Chat(CompleteRules, "Language: " + language + "\n<before>\n" + before + "</before>\n<after>" + after + "\n</after>", 160, 0.1, null, ct, 20000);
            return Trim(t, before, after);
        }

        /// <summary>Takes away what models add in spite of the rules: ``` fences, the beginning of the line, the code that follows.</summary>
        public static string Trim(string t, string before, string after)
        {
            var f = Regex.Match(t, @"```[\w+-]*\r?\n([\s\S]*?)(?:\r?\n```|$)");
            if (f.Success) t = f.Groups[1].Value;
            t = Regex.Replace(t, @"</?(?:before|after)>", "").TrimEnd();
            var line = before.Substring(Math.Max(before.LastIndexOf('\n'), before.LastIndexOf('\r')) + 1);
            if (line.Trim().Length > 0)
            {
                if (t.StartsWith(line, StringComparison.Ordinal)) t = t.Substring(line.Length);
                else if (t.StartsWith(line.TrimStart(), StringComparison.Ordinal)) t = t.Substring(line.TrimStart().Length);
            }
            else t = line.Length > 0 && t.StartsWith(line) ? t.Substring(line.Length) : t.TrimStart(' ', '\t');
            var rest = after.TrimStart('\r', '\n', ' ', '\t');
            int nl = rest.IndexOfAny(new[] { '\r', '\n' });
            var next = (nl < 0 ? rest : rest.Substring(0, nl)).TrimEnd();
            if (next.Length > 3) { int i = t.IndexOf("\n" + next, StringComparison.Ordinal); if (i < 0) { i = t.Replace("\r", "").IndexOf(next, StringComparison.Ordinal); if (i != 0) i = -1; } if (i >= 0) t = t.Substring(0, i); }
            return t.TrimEnd();
        }
    }
}
