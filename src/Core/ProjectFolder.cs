using System;

namespace ArtCore.Notepad.Core
{
    public static class ProjectFolder
    {
        /// <summary>The file is in the folder or below it: D:\web2\a.php is not in D:\web.</summary>
        public static bool Holds(string folder, string path) =>
            folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
