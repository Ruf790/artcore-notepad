using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace ArtCore.Notepad.Core
{
    public sealed class DebugFrame
    {
        public string File = "", Where = "";
        public int Line, Level;
    }

    public sealed class DebugValue
    {
        public string Name = "", FullName = "", Type = "", Class = "", Text = "";
        public int Children;
        public List<DebugValue> Items = new List<DebugValue>();

        /// <summary>As PHP would write it.</summary>
        public string Show
        {
            get
            {
                switch (Type)
                {
                    case "string": return "\"" + Text + "\"";
                    case "bool": return Text == "1" ? "true" : "false";
                    case "array": return "array(" + Children + ")";
                    case "object": return Class + (Text.Length > 0 ? " " + Text : "");
                    case "null": return "null";
                    case "uninitialized": return "—";
                    default: return Text;
                }
            }
        }

        public static DebugValue Parse(XElement e)
        {
            string a(string n) => (string?)e.Attribute(n) ?? "";
            var v = new DebugValue { Name = a("name"), FullName = a("fullname"), Type = a("type"), Class = a("classname"), Children = int.TryParse(a("numchildren"), out var c) ? c : 0 };
            // names with unusual characters come as elements in base64
            string sub(string n) { var x = e.Elements().FirstOrDefault(q => q.Name.LocalName == n); return x == null ? "" : Decode(x); }
            if (v.Name.Length == 0) v.Name = sub("name");
            if (v.FullName.Length == 0) v.FullName = sub("fullname");
            if (v.Class.Length == 0) v.Class = sub("classname");
            var val = e.Elements().FirstOrDefault(q => q.Name.LocalName == "value");
            v.Items = e.Elements().Where(q => q.Name.LocalName == "property").Select(Parse).ToList();
            if (v.Items.Count == 0) v.Text = val != null ? Decode(val) : Decode(e);
            return v;
        }

        static string Decode(XElement e)
        {
            var t = string.Concat(e.Nodes().OfType<XText>().Select(x => x.Value));
            if ((string?)e.Attribute("encoding") != "base64") return t;
            try { return new UTF8Encoding(false).GetString(Convert.FromBase64String(t)); } catch (FormatException) { return t; }
        }
    }

    /// <summary>A place to stop at: always, only when a condition is true, or not at all: it writes a text to the output instead.</summary>
    public sealed class DebugBreak
    {
        public string Path = "", Condition = "", Log = "";
        /// <summary>From 1.</summary>
        public int Line;

        /// <summary>"?$id == 5", "!id = {$id}" or "" as it is kept in the session.</summary>
        public string Note { get => Log.Length > 0 ? "!" + Log : Condition.Length > 0 ? "?" + Condition : ""; set { Log = value.StartsWith("!") ? value.Substring(1) : ""; Condition = value.StartsWith("?") ? value.Substring(1) : ""; } }

        /// <summary>"id = {$id}, user {$u['name']}" in pieces: the text and what PHP has to count. A lone $x needs no brackets.</summary>
        public static List<(string text, bool code)> Pieces(string log)
        {
            var r = new List<(string, bool)>();
            if (System.Text.RegularExpressions.Regex.IsMatch(log.Trim(), @"^\$\w+(?:(?:->|\[)[^\s{}]*)?$")) { r.Add((log.Trim(), true)); return r; }
            int from = 0;
            for (int i = 0; i < log.Length; i++)
            {
                if (log[i] != '{') continue;
                int d = 1, e = i + 1;
                char q = '\0';
                for (; e < log.Length && d > 0; e++)
                {
                    char c = log[e];
                    if (q != '\0') { if (c == '\\') e++; else if (c == q) q = '\0'; }
                    else if (c == '"' || c == '\'') q = c;
                    else if (c == '{') d++;
                    else if (c == '}') d--;
                }
                if (d > 0 || log.Substring(i + 1, e - i - 2).Trim().Length == 0) continue;
                if (i > from) r.Add((log.Substring(from, i - from), false));
                r.Add((log.Substring(i + 1, e - i - 2).Trim(), true));
                from = e;
                i = e - 1;
            }
            if (from < log.Length) r.Add((log.Substring(from), false));
            return r;
        }
    }

    /// <summary>Talks with Xdebug: waits on 127.0.0.1 until PHP connects, sets the breakpoints, steps, reads the variables (the DBGp protocol).</summary>
    public sealed class PhpDebugger : IDisposable
    {
        public int Port { get; }
        readonly TcpListener _listen;
        TcpClient? _tcp;
        Stream? _s;
        int _id;
        readonly Dictionary<int, TaskCompletionSource<XElement>> _wait = new Dictionary<int, TaskCompletionSource<XElement>>();
        bool _closed;
        readonly object _lock = new object();

        /// <summary>Where to stop (paths as PHP has them).</summary>
        public Func<List<DebugBreak>> Breakpoints = () => new List<DebugBreak>();
        readonly List<DebugBreak> _logs = new List<DebugBreak>();
        /// <summary>A place that only writes was passed.</summary>
        public Action<DebugBreak, string>? Logged;
        public bool StopOnErrors = true, StopAtStart;
        /// <summary>Called on a background thread: PHP stopped at this place; the text of an exception or "".</summary>
        public Action<string, int, string>? Stopped;
        public Action? Finished;
        public Action<string>? Started;
        public bool Active => _s != null;
        public bool Waiting { get; private set; }

        public PhpDebugger(int port)
        {
            Port = port;
            _listen = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            _listen.Start();
            new Thread(Accept) { IsBackground = true, Name = "xdebug" }.Start();
        }

        void Accept()
        {
            while (!_closed)
            {
                TcpClient c;
                try { c = _listen.AcceptTcpClient(); }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException) { return; }
                try { Serve(c); }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is System.Xml.XmlException || ex is FormatException) { }
                finally
                {
                    lock (_lock) { _s = null; _tcp = null; Waiting = false; foreach (var w in _wait.Values) w.TrySetException(new IOException("closed")); _wait.Clear(); }
                    c.Close();
                    if (!_closed) Finished?.Invoke();
                }
            }
        }

        /// <summary>length NUL xml NUL</summary>
        static XElement? Read(Stream s)
        {
            int len = 0, c;
            while ((c = s.ReadByte()) > 0) { if (c < '0' || c > '9' || len > 100000000) throw new FormatException(); len = len * 10 + c - '0'; }
            if (c < 0) return null;
            var b = new byte[len + 1];
            for (int n = 0; n < b.Length;) { int k = s.Read(b, n, b.Length - n); if (k <= 0) return null; n += k; }
            // it calls the answer iso-8859-1, but the texts in it are the bytes of the script
            using (var r = System.Xml.XmlReader.Create(new StringReader(new UTF8Encoding(false).GetString(b, 0, len)), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false })) return XElement.Load(r);
        }

        void Serve(TcpClient c)
        {
            c.NoDelay = true;
            var s = c.GetStream();
            var init = Read(s);
            if (init == null || init.Name.LocalName != "init") return;
            lock (_lock) { _tcp = c; _s = s; }
            Started?.Invoke(PathOf((string?)init.Attribute("fileuri") ?? ""));
            Task.Run(Begin);
            while (true)
            {
                var x = Read(s);
                if (x == null) return;
                if (!int.TryParse((string?)x.Attribute("transaction_id"), out var id)) continue;
                TaskCompletionSource<XElement>? w;
                lock (_lock) { if (_wait.TryGetValue(id, out w)) _wait.Remove(id); }
                w?.TrySetResult(x);
            }
        }

        async Task Begin()
        {
            try
            {
                await Send("feature_set", "-n max_children -v 200");
                await Send("feature_set", "-n max_data -v 4000");
                await Send("feature_set", "-n max_depth -v 1");
                await Send("feature_set", "-n extended_properties -v 1");
                if (StopOnErrors) foreach (var x in new[] { "Error", "Exception", "Fatal error", "Parse error" }) await Send("breakpoint_set", "-t exception -x \"" + x + "\"");
                lock (_logs) _logs.Clear();
                foreach (var b in Breakpoints()) await AddBreakpoint(b);
                await Go(StopAtStart ? "step_into" : "run");
            }
            catch (IOException) { }
        }

        public Task<XElement> Send(string command, string args = "", string? data = null)
        {
            var w = new TaskCompletionSource<XElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_lock)
            {
                if (_s == null) { w.SetException(new IOException("closed")); return w.Task; }
                int id = ++_id;
                _wait[id] = w;
                var t = command + " -i " + id + (args.Length > 0 ? " " + args : "") + (data != null ? " -- " + Convert.ToBase64String(new UTF8Encoding(false).GetBytes(data)) : "") + "\0";
                var b = new UTF8Encoding(false).GetBytes(t);
                try { _s.Write(b, 0, b.Length); }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { _wait.Remove(id); w.SetException(new IOException("closed", ex)); }
            }
            return w.Task;
        }

        /// <summary>run, step_into, step_over, step_out: comes back when PHP has stopped again or has finished.</summary>
        public async Task Go(string how)
        {
            Waiting = false;
            while (true)
            {
                var x = await Send(how);
                var st = (string?)x.Attribute("status");
                if (st == "break")
                {
                    var m = x.Elements().FirstOrDefault(e => e.Name.LocalName == "message");
                    var file = PathOf((string?)m?.Attribute("filename") ?? "");
                    int.TryParse((string?)m?.Attribute("lineno"), out var line);
                    var ex = (string?)m?.Attribute("exception") ?? "";
                    DebugBreak? log;
                    lock (_logs) log = ex.Length > 0 ? null : _logs.FirstOrDefault(b => b.Line == line && string.Equals(b.Path, file, StringComparison.OrdinalIgnoreCase));
                    if (log != null)
                    {
                        Logged?.Invoke(log, await Written(log.Log));
                        // on the way it does not stop; a step that ends here does
                        if (how == "run") continue;
                    }
                    Waiting = true;
                    Stopped?.Invoke(file, line, ex.Length > 0 ? ex + ": " + m!.Value : "");
                }
                else if (st == "stopping") try { await Send("run"); } catch (IOException) { }
                return;
            }
        }

        async Task<string> Written(string log)
        {
            var t = new StringBuilder();
            foreach (var p in DebugBreak.Pieces(log))
            {
                if (!p.code) { t.Append(p.text); continue; }
                var (v, error) = await Eval(p.text);
                t.Append(v == null ? "[" + (error.Length > 0 ? error : "?") + "]" : v.Type == "string" ? v.Text : v.Items.Count == 0 ? v.Show
                    : v.Show + " {" + string.Join(", ", v.Items.Take(20).Select(i => i.Name + ": " + i.Show)) + (v.Children > 20 ? ", …" : "") + "}");
            }
            return t.ToString();
        }

        public async Task Stop() { try { await Send("stop"); } catch (IOException) { } }

        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\0", "\\0") + "\"";

        public Task AddBreakpoint(string path, int line) => AddBreakpoint(new DebugBreak { Path = path, Line = line });

        public Task AddBreakpoint(DebugBreak b)
        {
            if (b.Log.Length > 0) lock (_logs) _logs.Add(b);
            var where = " -f " + Quote(UriOf(b.Path)) + " -n " + b.Line;
            return b.Condition.Length > 0 ? Send("breakpoint_set", "-t conditional" + where, b.Condition) : Send("breakpoint_set", "-t line" + where);
        }

        public async Task RemoveBreakpoint(string path, int line)
        {
            lock (_logs) _logs.RemoveAll(b => b.Line == line && string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));
            var all = await Send("breakpoint_list");
            foreach (var b in all.Elements().Where(e => e.Name.LocalName == "breakpoint"))
                if ((string?)b.Attribute("lineno") == line.ToString() && string.Equals(PathOf((string?)b.Attribute("filename") ?? ""), path, StringComparison.OrdinalIgnoreCase)) await Send("breakpoint_remove", "-d " + (string?)b.Attribute("id"));
        }

        public async Task<List<DebugFrame>> Stack() =>
            (await Send("stack_get")).Elements().Where(e => e.Name.LocalName == "stack").Select(e => new DebugFrame
            {
                File = PathOf((string?)e.Attribute("filename") ?? ""), Where = (string?)e.Attribute("where") ?? "", Line = (int?)e.Attribute("lineno") ?? 0, Level = (int?)e.Attribute("level") ?? 0,
            }).ToList();

        /// <summary>0 = the variables of the function, 1 = superglobals.</summary>
        public async Task<List<DebugValue>> Variables(int level, int context) =>
            (await Send("context_get", "-d " + level + " -c " + context)).Elements().Where(e => e.Name.LocalName == "property").Select(DebugValue.Parse).ToList();

        public async Task<DebugValue?> Property(string fullName, int level, int context)
        {
            var x = await Send("property_get", "-n " + Quote(fullName) + " -d " + level + " -c " + context);
            var p = x.Elements().FirstOrDefault(e => e.Name.LocalName == "property");
            return p == null ? null : DebugValue.Parse(p);
        }

        /// <summary>Any PHP expression. The error text in "error" when it does not work.</summary>
        public async Task<(DebugValue? value, string error)> Eval(string expression)
        {
            var x = await Send("eval", "", expression);
            var p = x.Elements().FirstOrDefault(e => e.Name.LocalName == "property");
            if (p != null) return (DebugValue.Parse(p), "");
            var er = x.Elements().FirstOrDefault(e => e.Name.LocalName == "error");
            return (null, er == null ? "" : er.Value.Trim());
        }

        public static string PathOf(string uri)
        {
            if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return uri;
            var p = Uri.UnescapeDataString(uri.Substring(7));
            if (p.Length > 2 && p[0] == '/' && p[2] == ':') p = p.Substring(1).Replace('/', '\\');
            return p;
        }

        public static string UriOf(string path)
        {
            if (path.Length > 1 && path[1] == ':') path = "/" + path.Replace('\\', '/');
            return "file://" + string.Join("/", path.Split('/').Select(x => x.Length == 2 && x[1] == ':' ? x : Uri.EscapeDataString(x)));
        }

        public void Dispose()
        {
            _closed = true;
            _listen.Stop();
            lock (_lock) { try { _s?.Dispose(); } catch (IOException) { } _tcp?.Close(); }
        }
    }
}
