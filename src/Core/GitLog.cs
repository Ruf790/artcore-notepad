using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>A commit in the history of the whole repository and its place in the picture of the branches.</summary>
    public sealed class LogCommit
    {
        public string Id = "", Author = "", Subject = "", Body = "";
        public string[] Parents = new string[0];
        /// <summary>Branches and tags that stand here: "main", "origin/main", "tag: 1.0"; Head = the branch that is open.</summary>
        public List<string> Refs = new List<string>();
        public bool Head;
        public DateTime Time;

        /// <summary>The column of the dot, its colour, and the lines to the next row: from column → to column, colour.</summary>
        public int Lane, Color;
        public List<(int from, int to, int color)> Lines = new List<(int, int, int)>();
        /// <summary>Columns taken in this row or below it.</summary>
        public int Width;
        public string Short => Id.Length > 8 ? Id.Substring(0, 8) : Id;

        public const string Format = "%x01%H%x02%P%x02%an%x02%ct%x02%D%x02%s%x02%b";

        public static List<LogCommit> Parse(string s)
        {
            var r = new List<LogCommit>();
            foreach (var x in s.Split('\x01').Skip(1))
            {
                var z = x.Split('\x02');
                if (z.Length < 7) continue;
                long.TryParse(z[3], out var t);
                var c = new LogCommit { Id = z[0], Parents = z[1].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), Author = z[2], Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t), Subject = z[5], Body = z[6].Trim('\0', '\n', '\r', ' ') };
                foreach (var f in z[4].Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (f == "HEAD") { c.Head = true; continue; }
                    if (f.StartsWith("HEAD -> ", StringComparison.Ordinal)) { c.Head = true; c.Refs.Insert(0, f.Substring(8)); continue; }
                    if (!f.EndsWith("/HEAD", StringComparison.Ordinal)) c.Refs.Add(f);
                }
                r.Add(c);
            }
            Draw(r);
            return r;
        }

        /// <summary>Every column waits for one commit; children stand above their parents (--topo-order or --date-order).</summary>
        static void Draw(List<LogCommit> all)
        {
            var wait = new List<(string id, int color)?>();
            int colors = 0;
            int free() { int i = wait.FindIndex(w => w == null); if (i < 0) { wait.Add(null); i = wait.Count - 1; } return i; }
            foreach (var c in all)
            {
                int me = wait.FindIndex(w => w?.id == c.Id);
                if (me < 0) { me = free(); wait[me] = (c.Id, colors++); }
                c.Lane = me;
                c.Color = wait[me]!.Value.color;
                var before = wait.ToList();
                // the other columns that waited for this commit end here
                for (int i = 0; i < wait.Count; i++) if (wait[i]?.id == c.Id) wait[i] = null;
                var to = new List<(int lane, int color)>();
                for (int p = 0; p < c.Parents.Length; p++)
                {
                    int at = wait.FindIndex(w => w?.id == c.Parents[p]);
                    if (at < 0) { at = p == 0 ? me : free(); wait[at] = (c.Parents[p], p == 0 ? c.Color : colors++); }
                    to.Add((at, p == 0 && at != me ? c.Color : wait[at]!.Value.color));
                }
                for (int i = 0; i < before.Count; i++) if (before[i] != null && before[i]!.Value.id != c.Id) c.Lines.Add((i, i, before[i]!.Value.color));
                foreach (var x in to) c.Lines.Add((me, x.lane, x.color));
                while (wait.Count > 0 && wait[wait.Count - 1] == null) wait.RemoveAt(wait.Count - 1);
                c.Width = Math.Max(before.Count, Math.Max(wait.Count, me + 1));
            }
            // a branch that ends in a commit bends into its dot in the row above it
            for (int i = 0; i + 1 < all.Count; i++)
            {
                var next = all[i + 1];
                var here = all[i];
                for (int k = 0; k < here.Lines.Count; k++)
                {
                    var l = here.Lines[k];
                    if (l.to != next.Lane && !next.Lines.Any(n => n.from == l.to && n.to == l.to) && !(next.Lines.Any(n => n.from == l.to))) here.Lines[k] = (l.from, next.Lane, l.color);
                }
            }
        }

        /// <summary>The answer of "git diff-tree --name-status -z -r --root": the files of one commit.</summary>
        public static List<GitFile> Files(string s)
        {
            var r = new List<GitFile>();
            var p = s.Split('\0');
            for (int i = 0; i + 1 < p.Length;)
            {
                var st = p[i++].Trim();
                if (st.Length == 0) continue;
                if (st[0] == 'R' || st[0] == 'C') { if (i + 1 >= p.Length) break; r.Add(new GitFile { State = 'R', From = p[i], Path = p[i + 1] }); i += 2; }
                else r.Add(new GitFile { State = st[0] == 'A' || st[0] == 'D' ? st[0] : 'M', Path = p[i++] });
            }
            return r;
        }

        /// <summary>Every word is in the subject, the name, the number or a branch.</summary>
        public bool Fits(string search) => search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(w => Has(Subject, w) || Has(Body, w) || Has(Author, w) || Id.StartsWith(w, StringComparison.OrdinalIgnoreCase) || Refs.Any(f => Has(f, w)));
        static bool Has(string s, string w) => s.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0;
    }

    /// <summary>Changes that were put aside.</summary>
    public sealed class GitStash
    {
        public string Name = "", Text = "";
        public DateTime Time;
        public const string Format = "%gd%x02%ct%x02%gs";

        public static List<GitStash> Parse(string s) => s.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\x02')).Where(p => p.Length == 3)
            .Select(p => new GitStash { Name = p[0], Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(long.TryParse(p[1], out var t) ? t : 0), Text = Regex.Replace(p[2], @"^(?:WIP on|On) ([^:]+): ", m => m.Value.StartsWith("WIP") ? m.Groups[1].Value + ": " : "") }).ToList();
    }
}
