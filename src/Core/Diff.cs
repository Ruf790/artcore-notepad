using System;
using System.Collections.Generic;
using System.Linq;

namespace ArtCore.Notepad.Core
{
    /// <summary>Lines A … A+CountA of the left text became B … B+CountB of the right one. From 0.</summary>
    public sealed class Hunk
    {
        public int A, CountA, B, CountB;
    }

    /// <summary>Compares texts by lines: first the lines that are unique on both sides (so functions keep together), between them Myers' algorithm.</summary>
    public static class Diff
    {
        public static List<Hunk> Lines(IList<string> a, IList<string> b, bool ignoreSpace = false)
        {
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            int[] map(IList<string> s) => s.Select(x =>
            {
                var k = ignoreSpace ? string.Join(" ", x.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : x;
                if (!ids.TryGetValue(k, out var i)) ids[k] = i = ids.Count;
                return i;
            }).ToArray();
            int[] x1 = map(a), x2 = map(b);
            var same = new List<(int a, int b)>();
            Walk(x1, 0, x1.Length, x2, 0, x2.Length, same, 0);
            var r = new List<Hunk>();
            int pa = 0, pb = 0;
            same.Add((x1.Length, x2.Length));
            foreach (var m in same)
            {
                if (m.a > pa || m.b > pb) r.Add(new Hunk { A = pa, CountA = m.a - pa, B = pb, CountB = m.b - pb });
                pa = m.a + 1;
                pb = m.b + 1;
            }
            return r;
        }

        static void Walk(int[] a, int a0, int a1, int[] b, int b0, int b1, List<(int, int)> same, int depth)
        {
            while (a0 < a1 && b0 < b1 && a[a0] == b[b0]) same.Add((a0++, b0++));
            int tail = 0;
            while (a0 < a1 && b0 < b1 && a[a1 - 1] == b[b1 - 1]) { a1--; b1--; tail++; }
            if (a0 < a1 && b0 < b1)
            {
                var anchors = depth < 64 ? Anchors(a, a0, a1, b, b0, b1) : new List<(int, int)>();
                if (anchors.Count > 0)
                {
                    int pa = a0, pb = b0;
                    foreach (var x in anchors)
                    {
                        Walk(a, pa, x.Item1, b, pb, x.Item2, same, depth + 1);
                        same.Add(x);
                        pa = x.Item1 + 1;
                        pb = x.Item2 + 1;
                    }
                    Walk(a, pa, a1, b, pb, b1, same, depth + 1);
                }
                else Myers(a, a0, a1, b, b0, b1, same);
            }
            for (int i = 0; i < tail; i++) same.Add((a1 + i, b1 + i));
        }

        /// <summary>Lines that occur once on each side, in the longest order that both sides share.</summary>
        static List<(int, int)> Anchors(int[] a, int a0, int a1, int[] b, int b0, int b1)
        {
            var ca = new Dictionary<int, int>();          // line → its place, -1 = more than once
            for (int i = a0; i < a1; i++) ca[a[i]] = ca.ContainsKey(a[i]) ? -1 : i;
            var cb = new Dictionary<int, int>();
            for (int i = b0; i < b1; i++) cb[b[i]] = cb.ContainsKey(b[i]) ? -1 : i;
            var p = new List<(int a, int b)>();
            for (int i = a0; i < a1; i++) if (ca[a[i]] == i && cb.TryGetValue(a[i], out var j) && j >= 0) p.Add((i, j));
            if (p.Count == 0) return new List<(int, int)>();
            // longest growing row of b
            var top = new List<int>();
            var back = new int[p.Count];
            for (int i = 0; i < p.Count; i++)
            {
                int lo = 0, hi = top.Count;
                while (lo < hi) { int mid = (lo + hi) / 2; if (p[top[mid]].b < p[i].b) lo = mid + 1; else hi = mid; }
                back[i] = lo > 0 ? top[lo - 1] : -1;
                if (lo == top.Count) top.Add(i); else top[lo] = i;
            }
            var r = new List<(int, int)>();
            for (int i = top[top.Count - 1]; i >= 0; i = back[i]) r.Add(p[i]);
            r.Reverse();
            return r;
        }

        static void Myers(int[] a, int a0, int a1, int[] b, int b0, int b1, List<(int, int)> same)
        {
            int n = a1 - a0, m = b1 - b0, max = Math.Min(n + m, 1500);       // more differences than that: one big block
            var v = new int[2 * max + 3];
            var trace = new List<int[]>();
            int off = max + 1;
            for (int d = 0; d <= max; d++)
            {
                var copy = new int[2 * d + 3];
                Array.Copy(v, off - d - 1, copy, 0, copy.Length);
                trace.Add(copy);
                for (int k = -d; k <= d; k += 2)
                {
                    int x = k == -d || k != d && v[off + k - 1] < v[off + k + 1] ? v[off + k + 1] : v[off + k - 1] + 1;
                    int y = x - k;
                    while (x < n && y < m && a[a0 + x] == b[b0 + y]) { x++; y++; }
                    v[off + k] = x;
                    if (x < n || y < m) continue;
                    var r = new List<(int, int)>();
                    for (int dd = d; dd >= 0 && (x > 0 || y > 0); dd--)
                    {
                        var t = trace[dd];
                        int at(int kk) => t[kk + dd + 1];
                        int kx = x - y;
                        int pk = kx == -dd || kx != dd && at(kx - 1) < at(kx + 1) ? kx + 1 : kx - 1;
                        int px = dd == 0 ? 0 : at(pk), py = dd == 0 ? 0 : px - pk;
                        while (x > px && y > py && x > 0 && y > 0) { x--; y--; r.Add((a0 + x, b0 + y)); }
                        x = px; y = py;
                    }
                    r.Reverse();
                    same.AddRange(r);
                    return;
                }
            }
        }

        /// <summary>What differs inside two lines: the common beginning and end are left out.</summary>
        public static (int start, int lenA, int lenB) Inside(string a, string b)
        {
            int p = 0, max = Math.Min(a.Length, b.Length);
            while (p < max && a[p] == b[p]) p++;
            int e = 0;
            while (e < max - p && a[a.Length - 1 - e] == b[b.Length - 1 - e]) e++;
            return (p, a.Length - p - e, b.Length - p - e);
        }
    }
}
