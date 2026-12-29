using System;
using System.Collections.Generic;

namespace ArtCore.Notepad.Core
{
    public static class ProjectFolder
    {
        /// <summary>The file is in the folder or below it: D:\web2\a.php is not in D:\web.</summary>
        public static bool Holds(string folder, string path) =>
            folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        static readonly string[] Signs = { "composer.json", "package.json", ".htaccess", ".editorconfig", ".vscode", ".idea" };

        static string Up(string path)
        {
            int i = path.TrimEnd('\\').LastIndexOf('\\');
            return i <= 2 ? "" : path.Substring(0, i);      // never a whole drive
        }

        /// <summary>The project that a file belongs to: its git repository, else a folder that was open before (the newest first),
        /// else the highest folder that looks like a project. "" = the file is on its own: a log, a note in Downloads.</summary>
        public static string Of(string path, IEnumerable<string> known, Func<string, bool> exists, string home = "")
        {
            for (var d = Up(path); d.Length > 0; d = Up(d)) if (exists(d + "\\.git")) return d;
            foreach (var k in known) if (k.TrimEnd('\\').Length > 2 && Holds(k, path)) return k.TrimEnd('\\');
            var best = "";
            for (var d = Up(path); d.Length > 0; d = Up(d))
            {
                if (string.Equals(d, home.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) break;
                foreach (var s in Signs) if (exists(d + "\\" + s)) { best = d; break; }
            }
            return best;
        }

        /// <summary>Two copies of one file: the same place inside two different folders.</summary>
        public static bool Twins(string rootA, string a, string rootB, string b) =>
            Holds(rootA, a) && Holds(rootB, b) && !string.Equals(rootA.TrimEnd('\\'), rootB.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Substring(rootA.TrimEnd('\\').Length), b.Substring(rootB.TrimEnd('\\').Length), StringComparison.OrdinalIgnoreCase);
    }
}
