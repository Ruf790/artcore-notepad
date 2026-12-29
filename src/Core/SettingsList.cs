using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ArtCore.Notepad.Core
{
    public enum SettingKind { Check, Choice, Text, Special }

    /// <summary>One line of the page of settings.</summary>
    public sealed class SettingDef
    {
        /// <summary>The field of Settings; for a special one the name of what the page builds.</summary>
        public string Id = "";
        public string Section = "", TitleKey = "", NoteKey = "";
        public SettingKind Kind;
        /// <summary>May have a value of its own in a folder.</summary>
        public bool ForFolder;

        public string Title => Loc.T(TitleKey).TrimEnd('…');
        public string Note => NoteKey.Length > 0 ? Loc.T(NoteKey) : "";
        FieldInfo? Field => typeof(Settings).GetField(Id);
        public bool HasValue => Field != null;

        static readonly Settings Defaults = new Settings();
        public object? Default => Field?.GetValue(Defaults);
        /// <summary>The language of the interface is chosen at the first start: it is never "changed".</summary>
        public bool Changed(Settings s) => HasValue && Id != "Language" && !Equals(s.User(Id), Default);
    }

    public static class SettingsList
    {
        public static readonly List<SettingDef> All = Make();
        public static List<string> Sections => All.Select(x => x.Section).Distinct().ToList();

        static List<SettingDef> Make()
        {
            var l = new List<SettingDef>();
            string section = "";
            void head(string key) => section = key;
            void add(string key, string id, SettingKind kind, bool folder = false, string note = "") => l.Add(new SettingDef { Id = id, Section = section, TitleKey = key, NoteKey = note, Kind = kind, ForFolder = folder });
            void check(string key, string id, bool folder = false, string note = "") => add(key, id, SettingKind.Check, folder, note);

            head("set.look");
            add("theme", "Theme", SettingKind.Choice);
            add("set.themeFiles", "themes", SettingKind.Special, note: "set.themeFilesNote");
            add("set.language", "Language", SettingKind.Choice);
            check("set.classic", "ClassicBars");

            head("set.layout");
            add("lay.side", "SidePlace", SettingKind.Choice);
            add("lay.panel", "PanelPlace", SettingKind.Choice);
            check("lay.rail", "ShowRail");
            check("lay.path", "ShowPath");
            check("cmd.minimap", "MiniMap");
            check("lay.menu", "MenuInTitle", note: "lay.menuNote");
            check("lay.rows", "TabRows");
            check("set.previewTabs", "PreviewTabs", note: "set.previewTabsNote");
            check("set.openEditors", "OpenEditors");
            check("set.follow", "FollowFolder", note: "set.followNote");
            check("wel.atStart", "Welcome");

            head("set.text");
            add("set.font", "Font", SettingKind.Choice);
            add("set.size", "FontSize", SettingKind.Choice);
            add("set.tab", "TabSize", SettingKind.Choice, true);
            check("set.useTabs", "UseTabs", true);
            check("cmd.wrap", "WordWrap", true);
            check("cmd.numbers", "LineNumbers");
            check("cmd.guides", "IndentGuides");
            check("set.caretLine", "CaretLine");
            check("cmd.phpTint", "PhpTint");
            check("cmd.sticky", "Sticky");
            check("cmd.bracketColors", "BracketColors");
            check("cmd.blame", "Blame", true);
            check("cmd.gitMarks", "GitMarks", true, "set.gitMarksNote");
            check("set.lens", "Lens", true, "set.lensNote");
            check("set.paramHints", "ParamHints", true, "set.paramHintsNote");

            head("set.typing");
            check("set.complete", "AutoComplete", true);
            check("set.sqlNames", "SqlNames", true);
            check("set.phpTips", "PhpTips");
            check("set.colors", "CssColors");
            check("cmd.spell", "Spell", true);
            check("set.emmet", "Emmet");
            check("set.brackets", "AutoBrackets");
            check("set.tags", "CloseTags");
            check("set.indent", "AutoIndent");
            check("set.word", "HighlightWord");
            check("set.findWindow", "FindWindow");

            head("set.check");
            check("set.checkOn", "CheckErrors", true);
            check("set.checkVars", "CheckVars", true);
            check("set.checkUnused", "CheckUnused", true);
            check("set.checkArgs", "CheckArgs", true);
            check("set.checkLang", "CheckLang", true);
            add("set.php", "PhpPath", SettingKind.Special, true, "set.phpNote");
            add("set.node", "NodePath", SettingKind.Special, true, "set.nodeNote");

            head("set.run");
            add("set.siteUrl", "SiteUrl", SettingKind.Text, false, "set.siteUrlTip");

            head("set.files");
            add("set.newEnc", "NewEncoding", SettingKind.Choice, true);
            add("set.newEol", "NewEol", SettingKind.Choice, true);
            add("set.newLang", "NewLanguage", SettingKind.Choice, true);
            check("set.trim", "TrimOnSave", true);
            check("set.editorconfig", "EditorConfig", true, "set.editorconfigNote");
            check("set.clips", "ClipHistory", false, "set.clipsNote");
            check("set.session", "KeepSession");

            head("set.ai");
            add("set.aiUrl", "AiUrl", SettingKind.Special);
            add("set.aiKey", "AiKey", SettingKind.Special, note: "set.aiKeyTip");
            add("set.aiModel", "AiModel", SettingKind.Special);
            check("cmd.aiAuto", "AiAuto");

            head("set.program");
            add("cmd.keys", "keys", SettingKind.Special, note: "set.keysNote");
            add("cmd.defaultApps", "defaultApps", SettingKind.Special, note: "assoc.tip");
            check("set.update", "AutoUpdate");
            add("cmd.update", "update", SettingKind.Special);
            return l;
        }

        /// <summary>Every word of the search is in the name, the explanation or the section (of either language).</summary>
        public static bool Fits(SettingDef d, string search)
        {
            var all = string.Join("\n", new[] { d.TitleKey, d.NoteKey, d.Section }.Where(k => k.Length > 0).SelectMany(Loc.Both)) + "\n" + d.Id;
            return Words(search).All(w => all.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static string[] Words(string search) => search.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>The pieces of the text that were searched for, in order, not overlapping.</summary>
        public static List<(int at, int length)> Hits(string text, string search)
        {
            var on = new bool[text.Length];
            foreach (var w in Words(search))
                for (int i = text.IndexOf(w, StringComparison.OrdinalIgnoreCase); i >= 0; i = i + 1 < text.Length ? text.IndexOf(w, i + 1, StringComparison.OrdinalIgnoreCase) : -1)
                    for (int k = 0; k < w.Length && i + k < on.Length; k++) on[i + k] = true;
            var r = new List<(int, int)>();
            for (int i = 0; i < on.Length; i++)
            {
                if (!on[i]) continue;
                int a = i;
                while (i < on.Length && on[i]) i++;
                r.Add((a, i - a));
            }
            return r;
        }
    }

    /// <summary>Values that hold only in one folder: folders.json, next to settings.json (nothing is put into the user's folder).</summary>
    public static class FolderSettings
    {
        public static string FilePath => AppPaths.DataFile("folders.json");
        static string Name(string folder) => folder.TrimEnd('\\', '/').ToLowerInvariant();

        static JObj Read()
        {
            try { return File.Exists(FilePath) ? Json.ParseObject(File.ReadAllText(FilePath, Encoding.UTF8)) : new JObj(); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { return new JObj(); }
        }

        public static JObj Of(string folder) => folder.Length == 0 ? new JObj() : Read().Obj(Name(folder));

        /// <summary>null = the folder has no value of its own any more.</summary>
        public static void Set(string folder, string id, object? value)
        {
            var all = Read();
            var f = all.Obj(Name(folder));
            f.Remove(id);
            if (value != null) f[id] = value;
            all.Remove(Name(folder));
            if (f.Count > 0) all[Name(folder)] = f;
            AppPaths.WriteAtomic(FilePath, new UTF8Encoding(false).GetBytes(Json.Write(all)));
        }
    }
}
