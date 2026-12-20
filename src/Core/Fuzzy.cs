using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ArtCore.Notepad.Core
{
    /// <summary>"brwph" finds browse.php: the letters in their order, better when they begin words or stand together.</summary>
    public static class Fuzzy
    {
        /// <summary>Null = does not fit. Higher is better; the places of the letters are in "at".</summary>
        public static int? Score(string pattern, string text, List<int>? at = null)
        {
            at?.Clear();
            if (pattern.Length == 0) return 0;
            int best = int.MinValue;
            List<int>? bestAt = null;
            // a whole piece is worth more than letters here and there
            int whole = text.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (whole >= 0)
            {
                best = 1000 + pattern.Length * 10 + (whole == 0 ? 200 : Begins(text, whole) ? 120 : 0) - text.Length;
                bestAt = Enumerable.Range(whole, pattern.Length).ToList();
            }
            var q = pattern.Replace(" ", "");
            if (bestAt == null && q.Length > 0 && Inside(q, text))
            {
                // score[p, i] = the best when letter p of the pattern stands at i
                int n = text.Length, m = q.Length;
                var sc = new int[m, n];
                var from = new int[m, n];
                for (int p = 0; p < m; p++)
                {
                    int run = int.MinValue / 2, runAt = -1;
                    for (int i = 0; i < n; i++)
                    {
                        sc[p, i] = int.MinValue / 2;
                        from[p, i] = -1;
                        if (p > 0 && i > 0 && sc[p - 1, i - 1] >= run) { run = sc[p - 1, i - 1]; runAt = i - 1; }
                        if (!Same(text[i], q[p])) continue;
                        int own = Begins(text, i) ? 20 : 2;
                        if (p == 0) { sc[p, i] = own; continue; }
                        if (runAt < 0) continue;
                        sc[p, i] = run + own;
                        from[p, i] = runAt;
                        if (sc[p - 1, i - 1] + 15 + (own == 20 ? 5 : 0) >= sc[p, i]) { sc[p, i] = sc[p - 1, i - 1] + 15 + (own == 20 ? 5 : 0); from[p, i] = i - 1; }
                    }
                }
                int end = 0;
                for (int i = 1; i < n; i++) if (sc[m - 1, i] > sc[m - 1, end]) end = i;
                best = sc[m - 1, end] - n / 8;
                bestAt = new List<int>();
                for (int p = m - 1, i = end; p >= 0 && i >= 0; i = from[p, i], p--) bestAt.Insert(0, i);
            }
            if (bestAt == null) return null;
            at?.AddRange(bestAt);
            return best;
        }

        static bool Inside(string q, string text)
        {
            int p = 0;
            foreach (var c in text) if (p < q.Length && Same(c, q[p])) p++;
            return p == q.Length;
        }

        static bool Same(char a, char b) => char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
        static bool Begins(string s, int i) => i == 0 || !char.IsLetterOrDigit(s[i - 1]) || char.IsUpper(s[i]) && char.IsLower(s[i - 1]);

        const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`", Ru = "йцукенгшщзхъфывапролджэячсмитьбюё";

        /// <summary>"cjhn" typed with the wrong keyboard layout → "сорт", and back.</summary>
        public static string OtherLayout(string s)
        {
            var b = new StringBuilder();
            bool ru = s.Any(c => Ru.IndexOf(char.ToLowerInvariant(c)) >= 0);
            foreach (var c in s)
            {
                int i = (ru ? Ru : En).IndexOf(char.ToLowerInvariant(c));
                b.Append(i < 0 ? c : (ru ? En : Ru)[i]);
            }
            return b.ToString();
        }

        public static List<T> Find<T>(IEnumerable<T> items, string pattern, Func<T, string> text, int max)
        {
            pattern = pattern.Trim();
            if (pattern.Length == 0) return items.Take(max).ToList();
            List<T> go(string p) => items.Select((x, i) => (x, i, s: Score(p, text(x)))).Where(x => x.s != null).OrderByDescending(x => x.s).ThenBy(x => x.i).Take(max).Select(x => x.x).ToList();
            var r = go(pattern);
            return r.Count > 0 ? r : go(OtherLayout(pattern));
        }
    }

    // ------------------------------------------------------------------ Git: who wrote a line

    public sealed class BlameLine
    {
        public string Id = "", Author = "", Subject = "";
        public DateTime Time;
        public bool Own => Id.Trim('0').Length == 0;

        /// <summary>The answer of "git blame --porcelain": one entry per line of the file.</summary>
        public static List<BlameLine> Parse(string s)
        {
            var known = new Dictionary<string, BlameLine>();
            var r = new List<BlameLine>();
            BlameLine? cur = null;
            foreach (var l in s.Split('\n'))
            {
                if (l.StartsWith("\t")) { if (cur != null) r.Add(cur); cur = null; continue; }
                if (cur == null)
                {
                    int sp = l.IndexOf(' ');
                    if (sp < 40) continue;
                    var id = l.Substring(0, sp);
                    if (!known.TryGetValue(id, out cur)) known[id] = cur = new BlameLine { Id = id };
                }
                else if (l.StartsWith("author ")) cur.Author = l.Substring(7).TrimEnd('\r');
                else if (l.StartsWith("author-time ") && long.TryParse(l.Substring(12).Trim(), out var t)) cur.Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t);
                else if (l.StartsWith("summary ")) cur.Subject = l.Substring(8).TrimEnd('\r');
            }
            return r;
        }
    }
}
