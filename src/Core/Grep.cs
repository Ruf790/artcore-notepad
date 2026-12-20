using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>Search in the files of a server: grep runs there, only the lines that fit come here.</summary>
    public static class Grep
    {
        public const int MaxLines = 5000;

        /// <summary>'…' for the shell: nothing in it means anything.</summary>
        public static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

        static bool Ascii(string s) => s.All(c => c < 128);

        /// <summary>Letters that are not English as bytes: the server's language settings do not matter then.</summary>
        static string Bytes(byte[] b) => "\"$(printf '" + string.Concat(b.Select(x => "\\" + Convert.ToString(x, 8).PadLeft(3, '0'))) + "')\"";

        public static string Command(string folder, SearchQuery q, string masks, bool sub)
        {
            if (q.Text.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0) throw new ArgumentException(Loc.T("grep.oneLine"));
            bool ascii = Ascii(q.Text);
            var o = new StringBuilder("grep -I -n -H --null");
            o.Append(q.Regex ? " -P" : " -F");
            if (!q.Case) o.Append(" -i");
            if (q.Word) o.Append(" -w");
            o.Append(" -m 1000");
            var l = masks.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(m => m.StartsWith(".") ? "*" + m : m).ToList();
            if (l.Count == 0 || l.Contains("*") || l.Contains("*.*")) l.Clear();
            foreach (var m in l) o.Append(" --include=").Append(Quote(m));
            if (sub) foreach (var d in FolderSearch.SkipDirs) o.Append(" --exclude-dir=").Append(Quote(d));
            if (ascii) o.Append(" -e ").Append(Quote(q.Text));
            else
            {
                o.Append(" -e ").Append(Bytes(Encoding.UTF8.GetBytes(q.Text)));
                // old files in Windows-1251 are found too; not with -i or a pattern, there the letters must be known
                var w = TextEnc.Get("windows-1251");
                if (!q.Regex && w.CanEncode(q.Text)) foreach (var v in q.Case ? new[] { q.Text } : new[] { q.Text, q.Text.ToLowerInvariant(), q.Text.ToUpperInvariant(), char.ToUpperInvariant(q.Text[0]) + q.Text.Substring(1).ToLowerInvariant() }.Distinct()) o.Append(" -e ").Append(Bytes(w.Encode(v)));
            }
            // in the language "C" a byte is a letter: files of every encoding are read as text; big and small Russian letters need UTF-8
            bool utf = !ascii && (!q.Case || q.Regex);
            if (utf) o.Replace("grep -I", "grep -a", 0, 7);
            var run = "LC_ALL=" + (utf ? "C.UTF-8 " : "C ") + (sub ? o + " -r ." : "find . -maxdepth 1 -type f -exec " + o + " {} +");
            // cut: one line of a .min.js may be a megabyte
            return "cd " + Quote(folder) + " || exit 3; " + run + " | LC_ALL=C cut -b1-1200 | head -n " + (MaxLines + 1);
        }

        /// <summary>The lines "name\0number:text" as results; the text in the encoding that it seems to have.</summary>
        public static List<FileHit> Parse(byte[] output, string folder, Regex rx)
        {
            var r = new List<FileHit>();
            int i = 0;
            while (i < output.Length && r.Count < MaxLines)
            {
                int e = Array.IndexOf(output, (byte)'\n', i);
                if (e < 0) e = output.Length;
                int z = Array.IndexOf(output, (byte)0, i, e - i);
                int c = z < 0 ? -1 : Array.IndexOf(output, (byte)':', z, e - z);
                if (c > 0 && int.TryParse(Encoding.ASCII.GetString(output, z + 1, c - z - 1), out var line))
                {
                    var name = Encoding.UTF8.GetString(output, i, z - i);
                    if (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
                    var b = new byte[e - c - 1];
                    Buffer.BlockCopy(output, c + 1, b, 0, b.Length);
                    // the cut may have gone through a letter
                    var t = Encoding.UTF8.GetString(b);
                    if (t.TrimEnd('\uFFFD').IndexOf('\uFFFD') >= 0) t = TextFile.Detect(b).Decode(b);
                    t = t.TrimEnd('\r', '\uFFFD').Replace('\0', ' ');
                    var m = rx.Match(t);
                    int a = 0;
                    while (a < (m.Success ? m.Index : t.Length) && (t[a] == ' ' || t[a] == '\t')) a++;
                    if (m.Success && m.Index - a > 120) a = m.Index - 60;
                    var show = t.Substring(a, Math.Min(300, t.Length - a));
                    int s = m.Success ? Math.Min(m.Index - a, show.Length) : 0;
                    r.Add(new FileHit { Path = RemoteSite.Join(folder, name), Shown = name, Line = line, Text = show, Start = s, Length = m.Success ? Math.Min(m.Length, show.Length - s) : 0, Index = m.Success ? m.Index : 0, MatchLength = m.Success ? m.Length : 0 });
                }
                i = e + 1;
            }
            return r.OrderBy(h => h.Shown, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Line).ToList();
        }
    }
}
