using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArtCore.Notepad.Core
{
    /// <summary>A request to a site as it is written in the window.</summary>
    public sealed class HttpCall
    {
        public string Method = "GET", Url = "";
        /// <summary>name=value, one per line; in the address for GET and HEAD, in the body otherwise.</summary>
        public string Params = "";
        /// <summary>"form", "json" or "raw": what the body is for POST.</summary>
        public string Kind = "form";
        public string Body = "", Headers = "", Cookies = "";
        public bool Follow;

        public JObj ToJson() => new JObj { ["method"] = Method, ["url"] = Url, ["params"] = Params, ["kind"] = Kind, ["body"] = Body, ["headers"] = Headers, ["cookies"] = Cookies, ["follow"] = Follow };
        public static HttpCall FromJson(JObj o) => new HttpCall { Method = o.Str("method", "GET"), Url = o.Str("url"), Params = o.Str("params"), Kind = o.Str("kind", "form"), Body = o.Str("body"), Headers = o.Str("headers"), Cookies = o.Str("cookies"), Follow = o.Bool("follow") };

        static IEnumerable<string> Lines(string s) => s.Split('\n').Select(l => l.Trim('\r', ' ', '\t')).Where(l => l.Length > 0);

        /// <summary>Encoded for an address; what is %XX already stays so: info_hash=%12%AB…</summary>
        public static string Encode(string s)
        {
            var b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '%' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2])) { b.Append(s, i, 3); i += 2; }
                else if (c < 128) b.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' || c == '~' ? c.ToString() : "%" + ((int)c).ToString("X2"));
                else { int n = char.IsHighSurrogate(c) && i + 1 < s.Length ? 2 : 1; foreach (var x in Encoding.UTF8.GetBytes(s.Substring(i, n))) b.Append('%').Append(x.ToString("X2")); i += n - 1; }
            }
            return b.ToString();
        }

        public string Query => string.Join("&", Lines(Params).Select(l => { int e = l.IndexOf('='); return e < 0 ? Encode(l) : Encode(l.Substring(0, e)).Replace("%5B", "[").Replace("%5D", "]") + "=" + Encode(l.Substring(e + 1)); }));
        public bool HasBody => Method != "GET" && Method != "HEAD";

        public string Address
        {
            get
            {
                var u = Url.Trim();
                if (u.Length > 0 && !u.Contains("://")) u = "http://" + u;
                int hash = u.IndexOf('#');
                if (hash >= 0) u = u.Substring(0, hash);
                var q = Query;
                return HasBody || q.Length == 0 ? u : u + (u.Contains("?") ? u.EndsWith("?") || u.EndsWith("&") ? "" : "&" : "?") + q;
            }
        }

        /// <summary>The parts of an address back into lines, for changing them one by one.</summary>
        public static (string url, string query) Cut(string url)
        {
            int q = url.IndexOf('?');
            if (q < 0) return (url, "");
            return (url.Substring(0, q), string.Join("\r\n", url.Substring(q + 1).Split('&').Where(x => x.Length > 0).Select(x =>
            {
                int e = x.IndexOf('=');
                string n = e < 0 ? x : x.Substring(0, e), v = e < 0 ? "" : x.Substring(e + 1);
                // a value that is readable is shown so; bytes stay %XX
                string show(string s) { var d = Uri.UnescapeDataString(s.Replace('+', ' ')); return d.Any(c => c < 32 || c == '%' || c == '\uFFFD') || Encode(d) != Encode(s.Replace("+", "%20")) ? s : d; }
                return show(n) + (e < 0 ? "" : "=" + show(v));
            })));
        }

        /// <summary>Sends it. Any answer is an answer, also 404 and 500; IOException = there was none.</summary>
        public HttpAnswer Send(CancellationToken ct, int timeout = 100000, int most = 20 << 20)
        {
            if (!Uri.TryCreate(Address, UriKind.Absolute, out var uri) || uri.Scheme != "http" && uri.Scheme != "https") throw new IOException(Loc.T("http.badUrl"));
            var w = Stopwatch.StartNew();
            HttpWebRequest q;
            try
            {
#pragma warning disable SYSLIB0014
                q = (HttpWebRequest)WebRequest.Create(uri);
#pragma warning restore SYSLIB0014
                q.Method = Method;
                q.AllowAutoRedirect = Follow;
                q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                q.Timeout = q.ReadWriteTimeout = timeout;
                q.KeepAlive = false;
                if (uri.IsLoopback) q.Proxy = null;
                q.ServicePoint.Expect100Continue = false;
                q.UserAgent = "ArtCoreNotepad/" + AppInfo.Version;
                q.Accept = "*/*";
                // one's own computer has a certificate that nobody signed
                if (uri.IsLoopback || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".test", StringComparison.OrdinalIgnoreCase)) q.ServerCertificateValidationCallback = (a, b, c, d) => true;
                byte[]? data = null;
                if (HasBody)
                {
                    data = new UTF8Encoding(false).GetBytes(Kind == "form" ? Query : Body);
                    q.ContentType = Kind == "form" ? "application/x-www-form-urlencoded" : Kind == "json" ? "application/json; charset=utf-8" : "text/plain; charset=utf-8";
                }
                var cookies = string.Join("; ", Lines(Cookies).Select(c => c.TrimEnd(';')));
                if (cookies.Length > 0) q.Headers["Cookie"] = Latin(cookies);
                foreach (var l in Lines(Headers))
                {
                    int c = l.IndexOf(':');
                    if (c <= 0) throw new IOException(Loc.T("http.badHeader", l));
                    Header(q, l.Substring(0, c).Trim(), Latin(l.Substring(c + 1).Trim()));
                }
                using (ct.Register(q.Abort))
                {
                    if (data != null) { q.ContentLength = data.Length; using (var s = q.GetRequestStream()) s.Write(data, 0, data.Length); }
                    HttpWebResponse a;
                    try { a = (HttpWebResponse)q.GetResponse(); }
                    catch (WebException ex) when (ex.Response is HttpWebResponse h) { a = h; }
                    using (a)
                    {
                        var r = new HttpAnswer { Status = (int)a.StatusCode, Reason = a.StatusDescription ?? "", Url = a.ResponseUri?.AbsoluteUri ?? uri.AbsoluteUri, First = w.Elapsed.TotalMilliseconds, Version = "HTTP/" + a.ProtocolVersion };
                        for (int i = 0; i < a.Headers.Count; i++) foreach (var v in a.Headers.GetValues(i) ?? new string[0]) r.Headers.Add((a.Headers.GetKey(i), v));
                        var m = new MemoryStream();
                        using (var s = a.GetResponseStream()!)
                        {
                            var b = new byte[1 << 15];
                            int n;
                            while ((n = s.Read(b, 0, b.Length)) > 0) { if (m.Length + n > most) { r.Cut = true; break; } m.Write(b, 0, n); }
                        }
                        r.Body = m.ToArray();
                        r.Total = w.Elapsed.TotalMilliseconds;
                        return r;
                    }
                }
            }
            catch (WebException ex) { ct.ThrowIfCancellationRequested(); throw new IOException((ex.InnerException ?? ex).Message, ex); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is ProtocolViolationException || ex is NotSupportedException) { ct.ThrowIfCancellationRequested(); throw new IOException(ex.Message, ex); }
        }

        /// <summary>A header carries bytes: the letters of UTF-8 one by one.</summary>
        static string Latin(string s) => s.All(c => c < 128) ? s : string.Concat(Encoding.UTF8.GetBytes(s).Select(b => (char)b));

        static void Header(HttpWebRequest q, string n, string v)
        {
            switch (n.ToLowerInvariant())
            {
                case "user-agent": q.UserAgent = v; break;
                case "accept": q.Accept = v; break;
                case "referer": q.Referer = v; break;
                case "content-type": q.ContentType = v; break;
                case "host": q.Host = v; break;
                case "cookie": q.Headers["Cookie"] = (q.Headers["Cookie"] is string o && o.Length > 0 ? o + "; " : "") + v; break;
                case "content-length": case "connection": case "transfer-encoding": case "expect": break;         // the program knows them better
                default: q.Headers[n] = v; break;
            }
        }
    }

    public sealed class HttpAnswer
    {
        public int Status;
        public string Reason = "", Url = "", Version = "";
        public List<(string name, string value)> Headers = new List<(string, string)>();
        public byte[] Body = new byte[0];
        public double First, Total;
        public bool Cut;

        public string Header(string name) => Headers.FirstOrDefault(h => h.name.Equals(name, StringComparison.OrdinalIgnoreCase)).value ?? "";
        public string Type => Header("Content-Type");

        /// <summary>The body for reading: JSON in order, bencode as a tree, the rest in its encoding. lang = for the highlighting.</summary>
        public string Text(out string lang)
        {
            lang = "txt";
            if (Body.Length == 0) return "";
            var b = Bencode.Show(Body);
            if (b != null) return b;
            if (TextFile.LooksBinary(Body)) return Hex(Body);
            var m = Regex.Match(Type, @"charset\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase);
            var e = m.Success && TextEnc.All.FirstOrDefault(x => x.Id.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) is TextEnc t ? t : TextFile.Detect(Body);
            var s = e.Decode(Body);
            var k = s.TrimStart();
            if (Type.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0 || k.StartsWith("{") || k.StartsWith("[")) try { s = Json.Format(s); lang = "json"; return s; } catch (FormatException) { }
            lang = Type.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0 || k.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) || k.StartsWith("<html", StringComparison.OrdinalIgnoreCase) ? "html" : Type.Contains("xml") || k.StartsWith("<?xml") ? "xml" : Type.Contains("javascript") ? "js" : Type.Contains("css") ? "css" : "txt";
            return s;
        }

        static string Hex(byte[] b)
        {
            var r = new StringBuilder();
            for (int i = 0; i < Math.Min(b.Length, 4096); i += 16)
            {
                r.Append(i.ToString("X6")).Append("  ");
                for (int k = 0; k < 16; k++) r.Append(i + k < b.Length ? b[i + k].ToString("X2") + " " : "   ");
                r.Append(' ');
                for (int k = 0; k < 16 && i + k < b.Length; k++) r.Append(b[i + k] >= 32 && b[i + k] < 127 ? (char)b[i + k] : '.');
                r.Append('\n');
            }
            if (b.Length > 4096) r.Append("…\n");
            return r.ToString();
        }

        /// <summary>The cookies with those that came: changed, added, or gone when the site threw them away.</summary>
        public string Cookies(string before)
        {
            var l = before.Split('\n', ';').Select(x => x.Trim()).Where(x => x.Length > 0).Select(x => { int e = x.IndexOf('='); return (n: e < 0 ? x : x.Substring(0, e), v: e < 0 ? "" : x.Substring(e + 1)); }).ToList();
            foreach (var h in Headers.Where(h => h.name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)))
                // several in one line divided by commas, but the date has a comma too
                foreach (var one in Regex.Split(h.value, @",(?=\s*[^;,=\s]+=)"))
                {
                    var p = one.Split(';');
                    int e = p[0].IndexOf('=');
                    if (e <= 0) continue;
                    string n = p[0].Substring(0, e).Trim(), v = p[0].Substring(e + 1).Trim();
                    bool gone = p.Skip(1).Any(x => Regex.IsMatch(x, @"^\s*max-age\s*=\s*(0|-\d+)\s*$", RegexOptions.IgnoreCase) || Regex.Match(x, @"^\s*expires\s*=\s*(.+)$", RegexOptions.IgnoreCase) is Match d && d.Success && DateTime.TryParse(d.Groups[1].Value.Replace('-', ' '), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) && t < DateTime.UtcNow);
                    int i = l.FindIndex(x => x.n == n);
                    if (gone) { if (i >= 0) l.RemoveAt(i); }
                    else if (i >= 0) l[i] = (n, v);
                    else l.Add((n, v));
                }
            return string.Join("\r\n", l.Select(x => x.n + "=" + x.v));
        }
    }

    /// <summary>The answers of a tracker, readable.</summary>
    public static class Bencode
    {
        /// <summary>null = this is not bencode.</summary>
        public static string? Show(byte[] b)
        {
            if (b.Length < 2 || b[0] != 'd' || !(b[1] >= '0' && b[1] <= '9' || b[1] == 'e' && b.Length == 2)) return null;
            int i = 0;
            var r = new StringBuilder();
            try { Value(b, ref i, r, "", "", 0); }
            catch (Exception ex) when (ex is FormatException || ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException) { return null; }
            while (i < b.Length && (b[i] == '\n' || b[i] == '\r' || b[i] == ' ')) i++;
            if (i < b.Length) r.Append("\n\n").Append(Loc.T("http.after", b.Length - i)).Append('\n').Append(TextFile.Detect(b.Skip(i).ToArray()).Decode(b.Skip(i).Take(4000).ToArray()));
            return r.ToString();
        }

        static byte[] Str(byte[] b, ref int i)
        {
            int c = Array.IndexOf(b, (byte)':', i, Math.Min(12, b.Length - i));
            if (c < 0) throw new FormatException();
            int n = int.Parse(Encoding.ASCII.GetString(b, i, c - i), System.Globalization.NumberStyles.None);
            if (c + 1 + n > b.Length) throw new FormatException();
            var r = new byte[n];
            Buffer.BlockCopy(b, c + 1, r, 0, n);
            i = c + 1 + n;
            return r;
        }

        static string Text(byte[] v, string key)
        {
            if (key == "peers" && v.Length % 6 == 0 || key == "peers6" && v.Length % 18 == 0)
            {
                int n = key == "peers" ? 4 : 16;
                var l = new List<string>();
                for (int i = 0; i < v.Length; i += n + 2) { var ip = new IPAddress(v.Skip(i).Take(n).ToArray()); l.Add((n == 16 ? "[" + ip + "]" : ip.ToString()) + ":" + (v[i + n] << 8 | v[i + n + 1])); }
                return "(" + l.Count + ") " + string.Join(", ", l);
            }
            var s = Encoding.UTF8.GetString(v);
            return s.Any(c => c == '\uFFFD' || c < 32 && c != '\n' && c != '\r' && c != '\t') ? "0x" + string.Concat(v.Take(200).Select(x => x.ToString("x2"))) + (v.Length > 200 ? "… (" + v.Length + ")" : "") : "\"" + s + "\"";
        }

        static void Value(byte[] b, ref int i, StringBuilder r, string pad, string key, int depth)
        {
            if (depth > 60) throw new FormatException();
            if (b[i] == 'i') { int e = Array.IndexOf(b, (byte)'e', i); if (e < 0) throw new FormatException(); r.Append(long.Parse(Encoding.ASCII.GetString(b, i + 1, e - i - 1))); i = e + 1; return; }
            if (b[i] == 'l')
            {
                i++;
                if (b[i] == 'e') { i++; r.Append("[]"); return; }
                r.Append("[\n");
                while (b[i] != 'e') { r.Append(pad).Append("  "); Value(b, ref i, r, pad + "  ", "", depth + 1); r.Append('\n'); }
                i++;
                r.Append(pad).Append(']');
                return;
            }
            if (b[i] == 'd')
            {
                i++;
                if (b[i] == 'e') { i++; r.Append("{}"); return; }
                r.Append("{\n");
                while (b[i] != 'e')
                {
                    var k = Text(Str(b, ref i), "").Trim('"');
                    r.Append(pad).Append("  ").Append(k).Append(": ");
                    Value(b, ref i, r, pad + "  ", k, depth + 1);
                    r.Append('\n');
                }
                i++;
                r.Append(pad).Append('}');
                return;
            }
            r.Append(Text(Str(b, ref i), key));
        }
    }
}
