using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ArtCore.Notepad.Core
{
    /// <summary>settings.json. Every public field is saved under its own name; unknown and wrong values fall back to the defaults.</summary>
    public sealed class Settings
    {
        public string Theme = "system";
        public string Language = "";
        public bool ClassicBars;
        public bool SidePanel = true;
        public string SideView = "folder";
        public int SideWidth = 240;
        public int ResultsHeight = 180;
        /// <summary>Where the panels are: the side panel "left" or "right", the panel with the terminal "bottom" or "right".</summary>
        public string SidePlace = "left", PanelPlace = "bottom";
        public int PanelWidth = 420;
        public bool ShowRail = true, ShowPath = true, MenuInTitle, TabRows;
        /// <summary>A click in the tree opens a file in a tab that the next one takes.</summary>
        public bool PreviewTabs = true;
        public bool OpenEditors = true;
        /// <summary>A file from Explorer brings its own folder into the panel.</summary>
        public bool FollowFolder = true;
        /// <summary>The welcome page at the start when no file is open.</summary>
        public bool Welcome = true;
        /// <summary>Finished steps of the walkthroughs, "guide:step".</summary>
        public List<string> GuideSteps = new List<string>();
        public string Folder = "";

        public string Font = "Consolas";
        public int FontSize = 11;
        public int Zoom;
        public int TabSize = 4;
        public bool UseTabs;
        public bool WordWrap;
        public bool ShowSpaces;
        public bool ShowEol;
        public bool LineNumbers = true;
        public bool IndentGuides = true;
        public bool MiniMap = true;
        public bool CaretLine = true;
        /// <summary>The PHP code of a page on a faint yellow ground, as in Notepad++.</summary>
        public bool PhpTint = true;

        public bool AutoComplete = true;
        public bool AutoBrackets = true;
        /// <summary>A tag closes itself, its other end is renamed with it.</summary>
        public bool CloseTags = true;
        /// <summary>"7 places" over a function; the names of the parameters behind a call.</summary>
        public bool Lens = true, ParamHints = true;
        /// <summary>What the model was asked to do the last time.</summary>
        public string AiWish = "";
        /// <summary>Encrypted by Windows; "" = the key that git uses.</summary>
        public string GitHubKey = "";
        /// <summary>Where projects were cloned to the last time.</summary>
        public string CloneDir = "";
        public bool AutoIndent = true;
        public bool HighlightWord = true;
        public bool TrimOnSave;

        public string NewEncoding = "utf-8";
        public string NewEol = "CrLf";
        public string NewLanguage = "txt";

        public bool CheckErrors = true;
        /// <summary>Paths chosen by hand; "" = the program looks for them.</summary>
        public string PhpPath = "", NodePath = "";
        /// <summary>The version of PHP that the code was last checked for.</summary>
        public string PhpTarget = "8.5";
        /// <summary>.editorconfig of the project counts for its files.</summary>
        public bool EditorConfig = true;
        /// <summary>What was copied here is kept until the program is closed.</summary>
        public bool ClipHistory = true;

        /// <summary>Server id / database whose names the hints show: the one opened last in the panel.</summary>
        public string NamesDb = "";
        public bool CheckVars = true, CheckUnused = true, CheckArgs = true, CheckLang = true, SqlNames = true, PhpTips = true, CssColors = true;
        public string Server = "";

        /// <summary>The shell of a new terminal: powershell, pwsh, cmd, bash.</summary>
        public string Shell = "powershell";
        /// <summary>The address of the site on the user's own web server; "" = PHP's built-in server.</summary>
        public string SiteUrl = "";
        public string DebugMode = "page";
        public bool DebugErrors = true;
        public List<string> Watches = new List<string>();
        /// <summary>The log that is watched: a path here, or "server|path".</summary>
        public string LogPath = "";
        public List<string> Projects = new List<string>();
        public List<string> RecentFolders = new List<string>();
        /// <summary>Shortcuts that the user changed: "command=Ctrl+K", "command=" for none.</summary>
        public List<string> Keys = new List<string>();
        public bool Spell = true;

        public bool Sticky = true, BracketColors = true, Blame = true, Emmet = true;
        /// <summary>The strip beside the numbers shows the changes since the last commit.</summary>
        public bool GitMarks = true;

        public bool AiAuto;
        public string AiUrl = "", AiKey = "", AiModel = "";

        public bool KeepSession = true;
        public bool AutoUpdate = true;
        public string LastUpdateCheck = "";

        public int X = int.MinValue, Y = int.MinValue, W = 1280, H = 820;
        public bool Maximized;

        public List<string> Recent = new List<string>();
        public List<string> FindHistory = new List<string>();
        public List<string> ReplaceHistory = new List<string>();
        public string FindMasks = "*.*";
        /// <summary>Ctrl+F opens the window of Notepad++ (true) or the bar over the text.</summary>
        public bool FindWindow = true;
        public bool FindWrap = true, FindBack, FindDot, FindSub = true, MarkBookmarks, MarkPurge = true;
        /// <summary>"focus" = see-through when the window has no focus, "always", "off".</summary>
        public string FindAlphaMode = "focus";
        public int FindAlpha = 190;
        public string FindDir = "";
        /// <summary>The two folders compared last.</summary>
        public List<string> LastFolders = new List<string>();

        static readonly FieldInfo[] Fields = typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance);

        public static string FilePath => AppPaths.DataFile("settings.json");

        public static Settings Load()
        {
            try { return File.Exists(FilePath) ? FromJson(File.ReadAllText(FilePath, Encoding.UTF8)) : new Settings(); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { return new Settings(); }
        }

        public static Settings FromJson(string json)
        {
            var o = Json.ParseObject(json);
            var s = new Settings();
            foreach (var f in Fields)
            {
                if (!o.TryGetValue(f.Name, out var v)) continue;
                if (f.FieldType == typeof(string) && v is string str) f.SetValue(s, str);
                else if (f.FieldType == typeof(bool) && v is bool b) f.SetValue(s, b);
                else if (f.FieldType == typeof(int) && v is double) f.SetValue(s, o.Int(f.Name));
                else if (f.FieldType == typeof(List<string>)) f.SetValue(s, o.Strings(f.Name));
            }
            s.FontSize = Math.Min(72, Math.Max(6, s.FontSize));
            s.TabSize = Math.Min(16, Math.Max(1, s.TabSize));
            s.SideWidth = Math.Min(800, Math.Max(150, s.SideWidth));
            s.ResultsHeight = Math.Min(800, Math.Max(80, s.ResultsHeight));
            s.PanelWidth = Math.Min(1600, Math.Max(200, s.PanelWidth));
            if (s.SidePlace != "right") s.SidePlace = "left";
            if (s.PanelPlace != "right") s.PanelPlace = "bottom";
            s.Zoom = Math.Min(40, Math.Max(-8, s.Zoom));
            return s;
        }

        public string ToJson()
        {
            var o = new JObj();
            foreach (var f in Fields) o[f.Name] = User(f.Name);
            return Json.Write(o);
        }

        // ------------------------------------------------------------------ values of a folder over the user's

        /// <summary>The user's own values of the settings that the open folder has changed.</summary>
        readonly Dictionary<string, object?> _user = new Dictionary<string, object?>();
        public string OverFolder { get; private set; } = "";

        static FieldInfo Field(string id) => Fields.First(f => f.Name == id);

        public object? Value(string id) => Field(id).GetValue(this);
        /// <summary>What the user chose for all folders.</summary>
        public object? User(string id) => _user.TryGetValue(id, out var v) ? v : Value(id);
        public bool IsForFolder(string id) => _user.ContainsKey(id);

        static object? Convert(FieldInfo f, object? v) =>
            f.FieldType == typeof(bool) && v is bool || f.FieldType == typeof(string) && v is string || f.FieldType == typeof(int) && v is int ? v : f.FieldType == typeof(int) && v is double d && d > 0 && d < 1000 ? (int)d : null;

        /// <summary>Another folder is open: its values take the place of the last one's. True = something changed.</summary>
        public bool EnterFolder(string folder)
        {
            if (string.Equals(folder, OverFolder, StringComparison.OrdinalIgnoreCase)) return false;
            bool was = _user.Count > 0;
            foreach (var x in _user) Field(x.Key).SetValue(this, x.Value);
            _user.Clear();
            OverFolder = folder;
            foreach (var x in FolderSettings.Of(folder))
            {
                var d = SettingsList.All.FirstOrDefault(s => s.Id == x.Key && s.ForFolder);
                if (d == null) continue;
                var v = Convert(Field(d.Id), x.Value);
                if (v == null) continue;
                _user[d.Id] = Value(d.Id);
                Field(d.Id).SetValue(this, v);
            }
            return was || _user.Count > 0;
        }

        /// <summary>The value for all folders; a folder with its own one keeps it.</summary>
        public void SetUser(string id, object? value)
        {
            if (_user.ContainsKey(id)) _user[id] = value; else Field(id).SetValue(this, value);
        }

        public void SetForFolder(string id, object value)
        {
            if (OverFolder.Length == 0) return;
            FolderSettings.Set(OverFolder, id, value);
            if (!_user.ContainsKey(id)) _user[id] = Value(id);
            Field(id).SetValue(this, value);
        }

        public void ClearForFolder(string id)
        {
            if (!_user.TryGetValue(id, out var v)) return;
            FolderSettings.Set(OverFolder, id, null);
            Field(id).SetValue(this, v);
            _user.Remove(id);
        }

        public void Save() => AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(ToJson()));

        public Eol NewEolValue => Enum.TryParse<Eol>(NewEol, out var e) ? e : Eol.CrLf;

        public static void Push(List<string> list, string value, int max)
        {
            if (value.Length == 0) return;
            list.RemoveAll(x => string.Equals(x, value, StringComparison.Ordinal));
            list.Insert(0, value);
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
        }

        public void AddRecent(string path)
        {
            Recent.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
            Push(Recent, path, 20);
        }
    }

    // ------------------------------------------------------------------ session

    /// <summary>One tab as it is kept between starts.</summary>
    public sealed class SessionTab
    {
        /// <summary>The server file this tab is a copy of ("" = none), as RemoteFile writes it.</summary>
        public string Remote = "";
        public string Path = "", Title = "", Language = "", Encoding = "utf-8", Eol = "CrLf";
        /// <summary>The file in the backup folder with the text that is not saved yet; "" = the disk has everything.</summary>
        public string Backup = "";
        public int Caret, Anchor, FirstLine;
        public bool Pinned, Preview;
        public List<int> Folds = new List<int>(), Marks = new List<int>(), Breaks = new List<int>();
        public List<string> BreakNotes = new List<string>();
        /// <summary>When the text was taken from the disk (ticks): the file may have changed since.</summary>
        public long Stamp;
    }

    public sealed class SessionData
    {
        public List<SessionTab> Tabs = new List<SessionTab>();
        public int Active;

        public static string FilePath => AppPaths.DataFile("session.json");

        public string ToJson()
        {
            var tabs = new List<object?>();
            foreach (var t in Tabs)
                tabs.Add(new JObj
                {
                    ["path"] = t.Path, ["remote"] = t.Remote, ["title"] = t.Title, ["language"] = t.Language, ["encoding"] = t.Encoding, ["eol"] = t.Eol, ["backup"] = t.Backup,
                    ["caret"] = t.Caret, ["anchor"] = t.Anchor, ["firstLine"] = t.FirstLine, ["pinned"] = t.Pinned, ["preview"] = t.Preview, ["stamp"] = t.Stamp.ToString(),
                    ["folds"] = t.Folds, ["marks"] = t.Marks, ["breaks"] = t.Breaks, ["breakNotes"] = t.BreakNotes,
                });
            return Json.Write(new JObj { ["active"] = Active, ["tabs"] = tabs });
        }

        public static SessionData FromJson(string json)
        {
            var o = Json.ParseObject(json);
            var s = new SessionData { Active = o.Int("active") };
            foreach (var x in o.Arr("tabs"))
            {
                if (!(x is JObj t)) continue;
                long.TryParse(t.Str("stamp"), out var stamp);
                s.Tabs.Add(new SessionTab
                {
                    Path = t.Str("path"), Remote = t.Str("remote"), Title = t.Str("title"), Language = t.Str("language"), Encoding = t.Str("encoding", "utf-8"), Eol = t.Str("eol", "CrLf"),
                    Backup = t.Str("backup"), Caret = t.Int("caret"), Anchor = t.Int("anchor"), FirstLine = t.Int("firstLine"), Pinned = t.Bool("pinned"), Preview = t.Bool("preview"), Stamp = stamp,
                    Folds = t.Arr("folds").OfType<double>().Select(d => (int)d).ToList(), Marks = t.Arr("marks").OfType<double>().Select(d => (int)d).ToList(), Breaks = t.Arr("breaks").OfType<double>().Select(d => (int)d).ToList(), BreakNotes = t.Arr("breakNotes").OfType<string>().ToList(),
                });
            }
            return s;
        }

        public static SessionData Load()
        {
            try { return File.Exists(FilePath) ? FromJson(File.ReadAllText(FilePath, Encoding.UTF8)) : new SessionData(); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // keep the broken file: the backups it names may still be needed
                try { File.Copy(FilePath, FilePath + ".broken", true); } catch (Exception) { }
                return new SessionData();
            }
        }

        public void Save() => AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(ToJson()));

        // A backup is the text in UTF-8, whatever encoding the file has.

        public static string BackupPath(string name) => System.IO.Path.Combine(AppPaths.BackupDir, System.IO.Path.GetFileName(name));

        public static void WriteBackup(string name, string text) => AppPaths.WriteAtomic(BackupPath(name), new UTF8Encoding(false).GetBytes(text));

        public static string? ReadBackup(string name)
        {
            try { return name.Length > 0 && File.Exists(BackupPath(name)) ? new UTF8Encoding(false).GetString(File.ReadAllBytes(BackupPath(name))) : null; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        public static void DeleteBackup(string name)
        {
            if (name.Length == 0) return;
            try { File.Delete(BackupPath(name)); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Backups that no tab needs any more.</summary>
        public static void CleanBackups(ICollection<string> used)
        {
            if (!Directory.Exists(AppPaths.BackupDir)) return;
            foreach (var f in Directory.GetFiles(AppPaths.BackupDir, "*.txt"))
                if (!used.Contains(System.IO.Path.GetFileName(f))) DeleteBackup(System.IO.Path.GetFileName(f));
        }
    }

    // ------------------------------------------------------------------ updates

    public sealed class UpdateInfo
    {
        public string Version = "", Notes = "", Url = "", Page = "";
        public long Size;
    }

    /// <summary>The same scheme as the other ArtCore programs: GitHub Releases → Setup.exe → silent install.</summary>
    public static class Updates
    {
        public const string Api = "https://api.github.com/repos/" + AppInfo.Repo + "/releases/latest";
        public const string ReleasesPage = AppInfo.RepoUrl + "/releases/latest";

        public static int[] Parse(string v)
        {
            var r = new List<int>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(v ?? "", @"\d{1,9}"))
                if (r.Count < 4) r.Add(int.Parse(m.Value));
            return r.ToArray();
        }

        public static bool IsNewer(string candidate, string current)
        {
            int[] a = Parse(candidate), b = Parse(current);
            for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
                if (x != y) return x > y;
            }
            return false;
        }

        /// <summary>The release from GitHub's answer when it is newer than this build and has an installer (null otherwise).</summary>
        public static UpdateInfo? FromReleaseJson(string json, string current)
        {
            var o = Json.ParseObject(json);
            if (o.Bool("draft") || o.Bool("prerelease") || !IsNewer(o.Str("tag_name"), current)) return null;
            foreach (var a in o.Arr("assets").OfType<JObj>())
            {
                var n = a.Str("name");
                if (!n.StartsWith("ArtCoreNotepad-Setup", StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                return new UpdateInfo
                {
                    Version = o.Str("tag_name").TrimStart('v', 'V'), Notes = o.Str("body"), Page = o.Str("html_url", ReleasesPage),
                    Url = a.Str("browser_download_url"), Size = a.Long("size"),
                };
            }
            return null;
        }
    }
}
