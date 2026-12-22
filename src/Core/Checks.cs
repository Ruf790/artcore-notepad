using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ArtCore.Notepad.Core
{
    /// <summary>A mistake in the text: where it is (characters of the whole text) and what is wrong.</summary>
    public sealed class Problem
    {
        /// <summary>From 1.</summary>
        public int Line;
        public int Start, Length;
        public string Message = "";
        public bool Warning;
        /// <summary>What can be done about it, "" = only by hand.</summary>
        public string Fix = "";
    }

    /// <summary>Looks for mistakes. PHP and JavaScript are asked from php.exe and node.exe: they only read the text, nothing is run.</summary>
    public static class Checks
    {
        public const int MaxLength = 3 << 20;

        public static bool Can(Language l, string path)
        {
            switch (l.Id)
            {
                case "php": case "xml": case "css": case "scss": return true;
                case "json": return true;
                case "html": return !Regex.IsMatch(path, @"\.(vue|svelte)$", RegexOptions.IgnoreCase);
                case "js": return !path.EndsWith(".jsx", StringComparison.OrdinalIgnoreCase);
                default: return false;
            }
        }

        /// <summary>The program this language needs: "php", "node" or "" when the check is built in.</summary>
        public static string Needs(Language l) => l.Id == "php" ? "php" : l.Id == "js" ? "node" : "";

        public static List<Problem> Run(Language l, string text, string exe)
        {
            if (text.Length > MaxLength || text.Trim().Length == 0) return new List<Problem>();
            switch (l.Id)
            {
                case "php": return Php(text, exe);
                case "js": return Node(text, exe);
                case "json": return JsonText(text);
                case "xml": return Xml(text);
                case "css": return Css(text, false);
                case "scss": return Css(text, true);
                case "html": return Html(text);
                default: return new List<Problem>();
            }
        }

        // ------------------------------------------------------------------ places

        sealed class Lines
        {
            public readonly string S;
            readonly List<int> _start = new List<int> { 0 };
            public Lines(string s)
            {
                S = s;
                for (int i = 0; i < s.Length; i++) if (s[i] == '\n' || s[i] == '\r' && (i + 1 >= s.Length || s[i + 1] != '\n')) _start.Add(i + 1);
            }
            public int Count => _start.Count;
            public int Start(int line) => _start[Math.Max(0, Math.Min(_start.Count, line) - 1)];
            public string Text(int line)
            {
                int a = Start(line), b = line < _start.Count ? _start[line] : S.Length;
                return S.Substring(a, b - a).TrimEnd('\r', '\n');
            }
            public int LineOf(int pos) { int i = _start.BinarySearch(pos); return i >= 0 ? i + 1 : ~i; }

            /// <summary>The whole line without its indent.</summary>
            public Problem Whole(int line, string message, bool warning = false)
            {
                line = Math.Max(1, Math.Min(line, Count));
                while (line > 1 && Text(line).Trim().Length == 0) line--;
                var t = Text(line);
                int lead = t.Length - t.TrimStart().Length;
                return new Problem { Line = line, Start = Start(line) + lead, Length = t.Trim().Length, Message = message, Warning = warning };
            }

            public Problem At(int pos, int length, string message, bool warning = false)
            {
                pos = Math.Max(0, Math.Min(pos, S.Length));
                int line = LineOf(pos), end = Start(line) + Text(line).Length;
                if (pos >= end) return Whole(line, message, warning);
                return new Problem { Line = line, Start = pos, Length = Math.Max(1, Math.Min(length, end - pos)), Message = message, Warning = warning };
            }
        }

        public static Problem At(string text, int pos, int length, string message, bool warning) => new Lines(text).At(pos, length, message, warning);

        // ------------------------------------------------------------------ JavaScript inside of pages

        /// <summary>The scripts of a page, each as the whole text with everything else blank: the places stay the same.
        /// A value printed by PHP becomes a name; a script that is put together by PHP blocks is left out.</summary>
        public static List<(string text, bool module)> Scripts(string s)
        {
            var r = new List<(string, bool)>();
            // tags inside of PHP code (echo '<script>…') are not tags of the page
            var page = Regex.Replace(s, @"<\?[\s\S]*?(?:\?>|\z)", x => new string('\x01', x.Length));
            foreach (Match m in Regex.Matches(page, @"<script\b([^>]*)>([\s\S]*?)</script\s*>", RegexOptions.IgnoreCase))
            {
                if (Regex.IsMatch(m.Groups[1].Value, @"\bsrc\s*=", RegexOptions.IgnoreCase) || m.Groups[2].Value.Trim().Length == 0) continue;
                var type = Regex.Match(m.Groups[1].Value, @"\btype\s*=\s*[""']?([^""'\s>]*)", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
                if (type != "" && type != "module" && !type.EndsWith("/javascript") && !type.EndsWith("/ecmascript")) continue;
                var code = Regex.Replace(s.Substring(m.Groups[2].Index, m.Groups[2].Length), @"<\?(?:=|php\s+echo\b)[\s\S]*?\?>", x => "_" + Regex.Replace(x.Value.Substring(1), @"[^\r\n]", "_"));
                if (code.Contains("<?") || Regex.IsMatch(code, @"_[\r\n]+_")) continue;
                var b = new StringBuilder(Regex.Replace(s.Substring(0, m.Groups[2].Index), @"[^\r\n]", " "));
                r.Add((b.Append(code).ToString(), type == "module"));
                if (r.Count >= 12) break;
            }
            return r;
        }

        public static List<Problem> PageScripts(string text, string node)
        {
            var r = new List<Problem>();
            if (text.Length <= MaxLength) foreach (var x in Scripts(text)) r.AddRange(Node(x.text, node, x.module));
            return r;
        }

        // ------------------------------------------------------------------ PHP

        static List<Problem> Php(string text, string exe) =>
            ParsePhp(text, Ask(exe, "-n -d display_errors=1 -d log_errors=0 -d html_errors=0 -d short_open_tag=1 -d memory_limit=512M -l", text));

        /// <summary>"Parse error: syntax error, unexpected token "}" in Standard input code on line 5".</summary>
        public static List<Problem> ParsePhp(string text, string output)
        {
            var r = new List<Problem>();
            var l = new Lines(text);
            foreach (Match m in Regex.Matches(output, @"^(?:PHP )?(Parse error|Fatal error|Warning|Deprecated|Notice):\s+(.+?) in (?:Standard input code|-) on line (\d+)\s*$", RegexOptions.Multiline))
            {
                var msg = m.Groups[2].Value;
                int line = int.Parse(m.Groups[3].Value);
                bool warn = !m.Groups[1].Value.EndsWith("error");
                // a bracket that was not closed: where it was opened is worth more than the end of the file
                var open = Regex.Match(msg, @"^Unclosed '(.)'(?: on line (\d+))?");
                if (open.Success)
                {
                    int ol = open.Groups[2].Success ? int.Parse(open.Groups[2].Value) : line;
                    int at = l.Text(ol).LastIndexOf(open.Groups[1].Value, StringComparison.Ordinal);
                    r.Add(at < 0 ? l.Whole(ol, msg) : l.At(l.Start(ol) + at, 1, msg));
                    continue;
                }
                var bad = Regex.Match(msg, "unexpected (?:token|variable|identifier|integer|double-quoted string|single-quoted string|string content|fully qualified name|qualified name|floating-point number)? ?\"(.+?)\"(?:,|$)");
                int col = bad.Success ? l.Text(line).IndexOf(bad.Groups[1].Value, StringComparison.Ordinal) : -1;
                if (col >= 0)
                {
                    // the first thing of the line is not expected: usually the line before has no ";"
                    int prev = line - 1;
                    while (prev > 0 && l.Text(prev).Trim().Length == 0) prev--;
                    if (prev > 0 && l.Text(line).Substring(0, col).Trim().Length == 0 && msg.StartsWith("syntax error") && !bad.Groups[1].Value.StartsWith("}") && !Regex.IsMatch(l.Text(prev), @"([;{}(,\[:?.=+\-*/&|<>]|\*/|<\?php)\s*$"))
                        msg += "\n" + Loc.T("check.semicolon", prev);
                    r.Add(l.At(l.Start(line) + col, bad.Groups[1].Value.Length, msg, warn));
                }
                else r.Add(l.Whole(line, msg, warn));
            }
            return r;
        }

        // ------------------------------------------------------------------ JavaScript

        static List<Problem> Node(string text, string exe, bool module = false)
        {
            // node tells modules from scripts by the extension
            var file = Path.Combine(Path.GetTempPath(), "acn-" + Guid.NewGuid().ToString("N") + (module || Regex.IsMatch(text, @"^\s*(import\b(?!\s*\()|export\b)", RegexOptions.Multiline) ? ".mjs" : ".cjs"));
            try
            {
                File.WriteAllText(file, text, new UTF8Encoding(false));
                return ParseNode(text, Ask(exe, "--check \"" + file + "\"", ""));
            }
            finally { try { File.Delete(file); } catch (IOException) { } }
        }

        /// <summary>path:LINE, the line itself, a row with ^^^ under the place, "SyntaxError: …".</summary>
        public static List<Problem> ParseNode(string text, string output)
        {
            var r = new List<Problem>();
            var m = Regex.Match(output, @":(\d+)\r?\n(.*)\r?\n([ \t]*)(\^+)\s*\r?\n[\s\S]*?^(\w*Error: .+?)\r?$", RegexOptions.Multiline);
            var l = new Lines(text);
            if (m.Success) r.Add(l.At(l.Start(int.Parse(m.Groups[1].Value)) + m.Groups[3].Length, m.Groups[4].Length, m.Groups[5].Value.Replace("SyntaxError: ", "")));
            else if ((m = Regex.Match(output, @":(\d+)\r?\n[\s\S]*?^SyntaxError: (.+?)\r?$", RegexOptions.Multiline)).Success) r.Add(l.Whole(int.Parse(m.Groups[1].Value), m.Groups[2].Value));
            return r;
        }

        // ------------------------------------------------------------------ built in: JSON, XML, CSS, HTML

        public static List<Problem> JsonText(string text)
        {
            var r = new List<Problem>();
            try { Json.Parse(BlankComments(text)); }
            catch (JsonException ex) { r.Add(new Lines(text).At(ex.Position, 1, ex.What)); }
            return r;
        }

        /// <summary>Comments of JSONC become spaces: the places stay the same.</summary>
        static string BlankComments(string s)
        {
            var b = new StringBuilder(s);
            bool str = false;
            for (int i = 0; i < s.Length; i++)
            {
                if (str) { if (s[i] == '\\') i++; else if (s[i] == '"' || s[i] == '\n') str = false; continue; }
                if (s[i] == '"') { str = true; continue; }
                if (s[i] != '/' || i + 1 >= s.Length || s[i + 1] != '/' && s[i + 1] != '*') continue;
                int end;
                if (s[i + 1] == '/') { end = s.IndexOfAny(new[] { '\r', '\n' }, i); if (end < 0) end = s.Length; }
                else { end = s.IndexOf("*/", i + 2, StringComparison.Ordinal); if (end < 0) return b.ToString(); end += 2; }
                for (int k = i; k < end; k++) if (s[k] != '\r' && s[k] != '\n') b[k] = ' ';
                i = end - 1;
            }
            return b.ToString();
        }

        public static List<Problem> Xml(string text)
        {
            var r = new List<Problem>();
            try
            {
                // nothing is loaded from outside, entities of a DOCTYPE are not expanded
                using (var x = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF')), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = true }))
                    while (x.Read()) { }
            }
            catch (XmlException ex)
            {
                // an entity declared in the ignored DOCTYPE is not a mistake
                if (Regex.IsMatch(text, "<!DOCTYPE[^>]*\\[") && ex.Message.Contains("entity")) return r;
                var l = new Lines(text);
                var msg = Regex.Replace(ex.Message, @"\s*Line \d+, position \d+\.$", "");
                r.Add(ex.LineNumber < 1 ? l.Whole(l.Count, msg) : l.At(l.Start(ex.LineNumber) + Math.Max(0, ex.LinePosition - 1), WordAt(text, l.Start(ex.LineNumber) + Math.Max(0, ex.LinePosition - 1)), msg));
            }
            return r;
        }

        static bool AfterEquals(string s, int k)
        {
            while (--k > 0 && char.IsWhiteSpace(s[k])) { }
            return k > 0 && s[k] == '=';
        }

        static int WordAt(string s, int i)
        {
            int n = 0;
            while (i + n < s.Length && (char.IsLetterOrDigit(s[i + n]) || s[i + n] == '-' || s[i + n] == ':' || s[i + n] == '_')) n++;
            return Math.Max(1, n);
        }

        public static List<Problem> Css(string s, bool scss)
        {
            var r = new List<Problem>();
            var l = new Lines(s);
            var open = new Stack<int>();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (e < 0) { r.Add(l.At(i, 2, Loc.T("check.comment"))); return r; }
                    i = e + 1;
                }
                else if (scss && c == '/' && i + 1 < s.Length && s[i + 1] == '/' && (i == 0 || s[i - 1] != ':'))
                {
                    while (i + 1 < s.Length && s[i + 1] != '\n') i++;
                }
                else if (c == '"' || c == '\'')
                {
                    int k = i + 1;
                    while (k < s.Length && s[k] != c && s[k] != '\n') { if (s[k] == '\\') { k++; if (k + 1 < s.Length && s[k] == '\r') k++; } k++; }
                    if (k >= s.Length || s[k] == '\n') r.Add(l.At(i, int.MaxValue / 2, Loc.T("check.quote")));
                    i = k;
                }
                else if (c == '(' && i >= 3 && string.CompareOrdinal(s, i - 3, "url", 0, 3) == 0 && Regex.IsMatch(s.Substring(i + 1, Math.Min(20, s.Length - i - 1)), @"^\s*[^\s'""]"))
                {
                    int e = s.IndexOfAny(new[] { ')', '\n' }, i);       // an address without quotes: anything may be inside
                    if (e < 0 || s[e] == '\n') { r.Add(l.At(i, 1, Loc.T("check.unclosed", "("))); i = e < 0 ? s.Length : e; }
                    else i = e;
                }
                else if (c == '{' || c == '(' || c == '[') open.Push(i);
                else if (c == '}' || c == ')' || c == ']')
                {
                    char want = c == '}' ? '{' : c == ')' ? '(' : '[';
                    if (open.Count > 0 && s[open.Peek()] == want) { open.Pop(); continue; }
                    if (c == '}' && open.Any(p => s[p] == '{'))
                    {
                        while (s[open.Peek()] != '{') { int p = open.Pop(); r.Add(l.At(p, 1, Loc.T("check.unclosed", s[p]))); }
                        open.Pop();
                    }
                    else r.Add(l.At(i, 1, Loc.T("check.extra", c)));
                }
                if (r.Count > 50) return r;
            }
            foreach (var p in open.Reverse()) r.Add(l.At(p, 1, Loc.T("check.unclosed", s[p])));
            return r;
        }

        static readonly HashSet<string> Void = new HashSet<string>("area base br col embed hr img input link meta param source track wbr basefont bgsound frame keygen".Split(' '));
        /// <summary>HTML lets these stay open.</summary>
        static readonly HashSet<string> Optional = new HashSet<string>("p li dt dd option optgroup tr td th thead tbody tfoot colgroup caption html head body rb rt rtc rp".Split(' '));

        public static List<Problem> Html(string s)
        {
            var r = new List<Problem>();
            var l = new Lines(s);
            var open = new List<(string name, int at)>();
            int foreign = 0;
            for (int i = s.IndexOf('<'); i >= 0 && i < s.Length && r.Count < 50; i = i + 1 < s.Length ? s.IndexOf('<', i + 1) : -1)
            {
                int skip(string end) { int e = s.IndexOf(end, i, StringComparison.Ordinal); return e < 0 ? s.Length : e + end.Length - 1; }
                if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0)
                {
                    if (s.IndexOf("-->", i, StringComparison.Ordinal) < 0) { r.Add(l.At(i, 4, Loc.T("check.comment"))); return r; }
                    i = skip("-->");
                    continue;
                }
                if (string.CompareOrdinal(s, i, "<?", 0, 2) == 0) { i = skip("?>"); continue; }
                if (string.CompareOrdinal(s, i, "<![CDATA[", 0, 9) == 0) { i = skip("]]>"); continue; }
                bool close = i + 1 < s.Length && s[i + 1] == '/';
                int n = i + (close ? 2 : 1), k = n;
                while (k < s.Length && (char.IsLetterOrDigit(s[k]) || s[k] == '-' || s[k] == ':')) k++;
                if (k == n || !char.IsLetter(s[n])) continue;
                var name = s.Substring(n, k - n).ToLowerInvariant();
                // to the end of the tag, past the quoted values
                int start = i;
                while (k < s.Length && s[k] != '>')
                {
                    if (s[k] == '<' && string.CompareOrdinal(s, k, "<?", 0, 2) == 0) { int e = s.IndexOf("?>", k, StringComparison.Ordinal); if (e < 0) return r; k = e + 2; continue; }
                    if (s[k] == '<') { r.Add(l.At(start, name.Length + (close ? 2 : 1), Loc.T("check.tagEnd", name))); break; }
                    if ((s[k] == '"' || s[k] == '\'') && AfterEquals(s, k))
                    {
                        int e = s.IndexOf(s[k], k + 1);
                        if (e < 0) { r.Add(l.At(k, int.MaxValue / 2, Loc.T("check.quote"))); return r; }
                        k = e;
                    }
                    k++;
                }
                if (k >= s.Length) { r.Add(l.At(start, name.Length + (close ? 2 : 1), Loc.T("check.tagEnd", name))); return r; }
                i = s[k] == '<' ? k - 1 : k;
                if (Void.Contains(name)) continue;
                if (!close)
                {
                    bool self = s[k] == '>' && s[k - 1] == '/';
                    if (name == "svg" || name == "math") { if (!self) foreign++; }
                    if (self && (foreign > 0 || name == "svg" || name == "math")) continue;
                    if (name == "script" || name == "style" || name == "textarea" || name == "title")
                    {
                        int e = s.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                        if (e < 0) { r.Add(l.At(start, name.Length + 1, Loc.T("check.unclosedTag", name))); return r; }
                        e = s.IndexOf('>', e);
                        i = e < 0 ? s.Length : e;
                        continue;
                    }
                    open.Add((name, start));
                    continue;
                }
                if (name == "svg" || name == "math") foreign = Math.Max(0, foreign - 1);
                int at = open.FindLastIndex(o => o.name == name);
                if (at < 0) { if (name != "p") r.Add(l.At(start, name.Length + 3, Loc.T("check.extraTag", name))); continue; }
                for (int q = at + 1; q < open.Count; q++)
                    if (!Optional.Contains(open[q].name)) r.Add(l.At(open[q].at, open[q].name.Length + 1, Loc.T("check.unclosedTag", open[q].name)));
                open.RemoveRange(at, open.Count - at);
            }
            foreach (var o in open) if (!Optional.Contains(o.name)) r.Add(l.At(o.at, o.name.Length + 1, Loc.T("check.unclosedTag", o.name)));
            return r.OrderBy(p => p.Start).ToList();
        }

        // ------------------------------------------------------------------ php.exe, node.exe

        /// <summary>Gives the text to the program and reads its answer; a program that hangs is ended after 10 seconds.</summary>
        public static string Ask(string exe, string args, string input)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetTempPath(),
            };
            using (var p = Process.Start(psi)!)
            {
                var o = new StringBuilder();
                DataReceivedEventHandler add = (s, e) => { if (e.Data != null) lock (o) o.Append(e.Data).Append('\n'); };
                p.OutputDataReceived += add;
                p.ErrorDataReceived += add;
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                var feed = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var b = new UTF8Encoding(false).GetBytes(input);
                        p.StandardInput.BaseStream.Write(b, 0, b.Length);
                        p.StandardInput.Close();
                    }
                    catch (IOException) { }      // it did not want to read everything
                });
                if (!p.WaitForExit(10000)) { try { p.Kill(); } catch (InvalidOperationException) { } throw new TimeoutException(Path.GetFileName(exe)); }
                p.WaitForExit();                 // the rest of the output
                lock (o) return o.ToString();
            }
        }

        /// <summary>The path from the settings, then PATH, then the usual folders of PHP packs; of several the newest.</summary>
        public static string Find(string name, string chosen)
        {
            var exe = name + (Path.DirectorySeparatorChar == '\\' ? ".exe" : "");
            if (chosen.Length > 0) return File.Exists(chosen) ? chosen : File.Exists(Path.Combine(chosen, exe)) ? Path.Combine(chosen, exe) : "";
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { var p = Path.Combine(d.Trim().Trim('"'), exe); if (Path.IsPathRooted(p) && File.Exists(p)) return p; }
                catch (ArgumentException) { }
            }
            var found = new List<string>();
            void look(string dir, bool versions)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    if (File.Exists(Path.Combine(dir, exe))) found.Add(Path.Combine(dir, exe));
                    if (versions) foreach (var d in Directory.GetDirectories(dir)) if (File.Exists(Path.Combine(d, exe))) found.Add(Path.Combine(d, exe));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            if (Path.DirectorySeparatorChar != '\\') return "";
            foreach (var pf in new[] { "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" })
            {
                var b = Environment.GetEnvironmentVariable(pf);
                if (string.IsNullOrEmpty(b)) continue;
                look(Path.Combine(b, name == "node" ? "nodejs" : "PHP"), true);
                look(Path.Combine(b, "Programs", name == "node" ? "nodejs" : "PHP"), true);
            }
            if (name == "php")
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.Name))
                    foreach (var d in new[] { "php", @"tools\php", @"xampp\php", @"laragon\bin\php", @"wamp64\bin\php", @"wamp\bin\php", @"OpenServer\modules\php", @"OSPanel\modules\php", @"OSPanel\modules", @"nginx\php", @"Apache24\php" })
                        look(Path.Combine(drive, d), true);
            return found.OrderByDescending(Version).FirstOrDefault() ?? "";
        }

        static Version Version(string exe)
        {
            try { var v = FileVersionInfo.GetVersionInfo(exe); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart); }
            catch (Exception) { return new Version(0, 0, 0); }
        }

        /// <summary>"8.5.12" from "php -v" or "node -v"; "" when the program does not answer like one.</summary>
        public static string VersionOf(string exe)
        {
            try { var m = Regex.Match(Ask(exe, "-v", ""), @"^(?:PHP |v)(\d+\.\d+\.\d+)", RegexOptions.Multiline); return m.Success ? m.Groups[1].Value : ""; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException || ex is TimeoutException || ex is InvalidOperationException) { return ""; }
        }
    }
}
