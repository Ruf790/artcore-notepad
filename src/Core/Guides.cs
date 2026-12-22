using System;
using System.Collections.Generic;
using System.Linq;

namespace ArtCore.Notepad.Core
{
    public sealed class GuideStep
    {
        public string Id = "";
        /// <summary>The command that the button of the step runs; "" = a step to read.</summary>
        public string Command = "";
        public string TitleKey => "guide." + Id;
        public string TextKey => "guide." + Id + "Text";
    }

    /// <summary>The walkthroughs of the welcome page. A finished step is kept in Settings.GuideSteps as "guide:step".</summary>
    public sealed class Guide
    {
        public string Id = "";
        public List<GuideStep> Steps = new List<GuideStep>();
        public string TitleKey => "guide." + Id;
        public string TextKey => "guide." + Id + "Text";

        static Guide Of(string id, params (string id, string command)[] steps) => new Guide { Id = id, Steps = steps.Select(s => new GuideStep { Id = s.id, Command = s.command }).ToList() };

        public static readonly List<Guide> All = new List<Guide>
        {
            Of("first", ("theme", "theme"), ("folder", "openFolder"), ("find", "quickOpen"), ("layout", "layout"), ("settings", "settings"), ("zen", "zen")),
            Of("php", ("phpExe", "settings"), ("problems", "problems"), ("definition", "definition"), ("site", "run"), ("debug", "debug"), ("security", "secCheck")),
            Of("mysql", ("dbAdd", "dbAdd"), ("dbNames", "complete"), ("dbRun", "sqlRun"), ("dbExplain", "sqlExplain"), ("dbBackup", "dbBackup")),
            Of("server", ("serverAdd", "serverAdd"), ("serverSave", ""), ("ssh", "ssh"), ("deploy", "deploy"), ("log", "log")),
        };

        string Key(GuideStep s) => Id + ":" + s.Id;
        /// <summary>Steps that the program can see for itself: a database, a folder, a server is there or it is not. Nobody ticks them.</summary>
        public static readonly HashSet<string> Facts = new HashSet<string> { "dbAdd", "folder", "serverAdd", "phpExe" };
        /// <summary>Steps that count when the work was really done, not when the button was pressed.</summary>
        public static readonly HashSet<string> Results = new HashSet<string> { "dbNames", "dbRun", "dbExplain", "dbBackup" };

        /// <param name="fact">Id of a step → what is so now.</param>
        public bool Done(Settings o, GuideStep s, Func<string, bool>? fact = null) => fact != null && Facts.Contains(s.Id) ? fact(s.Id) : o.GuideSteps.Contains(Key(s));
        public int Count(Settings o, Func<string, bool>? fact = null) => Steps.Count(s => Done(o, s, fact));

        /// <summary>Something was used: its steps are done. True = there was one that was not yet.</summary>
        public static bool Used(Settings o, Func<GuideStep, bool> which)
        {
            bool any = false;
            foreach (var g in All) foreach (var s in g.Steps) if (!Facts.Contains(s.Id) && which(s) && !g.Done(o, s)) { g.Mark(o, s, true); any = true; }
            return any;
        }

        public void Mark(Settings o, GuideStep s, bool done)
        {
            o.GuideSteps.Remove(Key(s));
            if (done) o.GuideSteps.Add(Key(s));
        }
    }
}
