using System;
using System.IO;

namespace ArtCore.Notepad.Core
{
    /// <summary>Name, version and the places where the program keeps its files.</summary>
    public static class AppInfo
    {
        public const string Name = "ArtCore Notepad";
        public const string Version = "3.7.1";
        public const string Repo = "Ruf790/artcore-notepad";
        public const string RepoUrl = "https://github.com/" + Repo;
        public const string ExeName = "ArtCoreNotepad.exe";
    }

    /// <summary>portable.ini next to the exe keeps everything in .\Data; ARTCORE_NOTEPAD_DATA overrides (tests, self-test).</summary>
    public static class AppPaths
    {
        static string? _override = Environment.GetEnvironmentVariable("ARTCORE_NOTEPAD_DATA");

        public static void Override(string? dir) => _override = string.IsNullOrEmpty(dir) ? null : dir;

        public static string AppDir => AppDomain.CurrentDomain.BaseDirectory;

        public static bool IsPortable => string.IsNullOrEmpty(_override) && File.Exists(Path.Combine(AppDir, "portable.ini"));

        public static string DataDir
        {
            get
            {
                if (!string.IsNullOrEmpty(_override)) return _override!;
                if (IsPortable) return Path.Combine(AppDir, "Data");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ArtCoreNotepad");
            }
        }

        /// <summary>The themes that come with the program; the user's own ones are in DataDir\themes.</summary>
        public static string ThemesDir => Path.Combine(AppDir, "themes");
        public static string UserThemesDir => Path.Combine(DataDir, "themes");
        /// <summary>Texts of the tabs that have not been saved yet.</summary>
        public static string BackupDir => Path.Combine(DataDir, "backup");

        public static string DataFile(string name)
        {
            Directory.CreateDirectory(DataDir);
            return Path.Combine(DataDir, name);
        }

        /// <summary>Writes next to the file first: a crash in the middle never leaves half of it.</summary>
        public static void WriteAtomic(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }
}
