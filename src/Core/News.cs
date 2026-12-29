using System.Collections.Generic;
using System.Linq;

namespace ArtCore.Notepad.Core
{
    /// <summary>
    /// What is new, version by version, for the welcome page. The number in its title is AppInfo.Version itself.
    /// A new version needs an entry here: a test fails without one, so the page cannot fall behind the program again.
    /// </summary>
    public sealed class News
    {
        /// <summary>"4.0", without the third number: the corrections belong to the version they correct.</summary>
        public string Version = "";
        public List<NewThing> Things = new List<NewThing>();

        /// <summary>Texts are "news.id" and "news.idText".</summary>
        public sealed class NewThing
        {
            public string Id = "";
            /// <summary>The command of the Try it button; "" = nothing to run.</summary>
            public string Command = "";
            public string TitleKey => "news." + Id;
            public string TextKey => "news." + Id + "Text";
        }

        static News Of(string version, params (string id, string command)[] things) => new News { Version = version, Things = things.Select(t => new NewThing { Id = t.id, Command = t.command }).ToList() };

        /// <summary>The newest one first.</summary>
        public static readonly List<News> All = new List<News>
        {
            Of("4.2", ("follow", ""), ("switchFolder", "side"), ("twins", ""), ("gitFile", "")),
            Of("4.1", ("hubSign", "hubSign"), ("clone", "clone"), ("publish", "publish"), ("newPull", "newPull"), ("issues", "newIssue"), ("release", "newRelease")),
            Of("4.0", ("lens", ""), ("tags", ""), ("breaks", ""), ("aiEdit", "aiEdit"), ("gitHub", "gitHub")),
            Of("3.9", ("web", ""), ("gitLog", "gitLog"), ("refactor", ""), ("phpVersion", "phpVersion"), ("folders", "folders"), ("small", "")),
            Of("3.8", ("scratch", "scratch"), ("dead", "deadCode"), ("strings", ""), ("review", "secCheck")),
            Of("3.7", ("cursors", ""), ("piece", ""), ("own", "ownCommands")),
            Of("3.6", ("hover", ""), ("peek", ""), ("changes", "nextChange")),
            Of("3.5", ("search", "quickOpen"), ("layout", "layout"), ("zen", "zen"), ("tabs", ""), ("editors", "side"), ("panel", "problems"), ("status", ""), ("settings", "settings"), ("guides", "")),
        };

        /// <summary>Versions that only correct something, the newest first. The text is "fix.version".</summary>
        public static readonly List<string> Fixes = new List<string> { "4.0.2", "4.0.1" };

        /// <summary>"4.0.2" → "4.0".</summary>
        public static string Minor(string version) => string.Join(".", version.Split('.').Take(2));

        /// <summary>Corrections of a version: "4.0" → 4.0.2, 4.0.1.</summary>
        public static IEnumerable<string> FixesOf(string minor) => Fixes.Where(f => Minor(f) == minor);

        /// <summary>One line for the first page: the names of what the newest version brought.</summary>
        public static string Short => string.Join("  ·  ", All[0].Things.Select(t => Loc.T(t.TitleKey)));
    }
}
