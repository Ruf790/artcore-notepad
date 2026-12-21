using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>A command of the user's own: a program that gets the text and gives something back. From commands.json in the data folder,
    /// never from a project: a folder from somewhere else must not bring programs to run.</summary>
    public sealed class OwnCommand
    {
        public string Name = "", Run = "", Keys = "";
        public List<string> Args = new List<string>();
        /// <summary>What the program reads: "selection" (the whole text when nothing is selected), "text", "none".</summary>
        public string Input = "selection";
        /// <summary>Where its answer goes: "replace" what was read, "insert" at the cursor, "new" tab, "panel" below.</summary>
        public string Output = "panel";
        /// <summary>The file is saved first.</summary>
        public bool Save;

        public static string FilePath => AppPaths.DataFile("commands.json");

        public static string Default => Json.Write(new JObj
        {
            ["commands"] = new List<object?>
            {
                Example(Loc.T("own.ex1"), "php", new[] { "-r", "foreach (file('php://stdin', FILE_IGNORE_NEW_LINES) as $l) echo var_export($l, true), \",\\n\";" }, "selection", "replace", ""),
                Example(Loc.T("own.ex2"), "php", new[] { "-r", "$t = stream_get_contents(STDIN); echo 'md5: ', md5($t), \"\\nsha1: \", sha1($t), \"\\nbytes: \", strlen($t), \"\\n\";" }, "selection", "panel", ""),
                Example(Loc.T("own.ex3"), "git", new[] { "log", "--oneline", "-20", "--", "{file}" }, "none", "panel", ""),
            },
        });

        static JObj Example(string name, string run, string[] args, string input, string output, string keys) =>
            new JObj { ["name"] = name, ["run"] = run, ["args"] = args.ToList(), ["input"] = input, ["output"] = output, ["keys"] = keys, ["save"] = false };

        public static List<OwnCommand> Load() => File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath, Encoding.UTF8)) : new List<OwnCommand>();

        public static List<OwnCommand> Parse(string json)
        {
            var r = new List<OwnCommand>();
            foreach (var x in Json.ParseObject(json).Arr("commands").OfType<JObj>())
            {
                var c = new OwnCommand { Name = x.Str("name").Trim(), Run = x.Str("run").Trim(), Keys = x.Str("keys").Trim(), Args = x.Strings("args"), Input = x.Str("input", "selection"), Output = x.Str("output", "panel"), Save = x.Bool("save") };
                if (c.Name.Length == 0 || c.Run.Length == 0) throw new FormatException(Loc.T("own.needName", r.Count + 1));
                if (r.Any(y => y.Name == c.Name)) throw new FormatException(Loc.T("own.twice", c.Name));
                if (!new[] { "selection", "text", "none" }.Contains(c.Input)) throw new FormatException(c.Name + ": \"input\": \"" + c.Input + "\" (selection, text, none)");
                if (!new[] { "replace", "insert", "new", "panel" }.Contains(c.Output)) throw new FormatException(c.Name + ": \"output\": \"" + c.Output + "\" (replace, insert, new, panel)");
                if (c.Output == "replace" && c.Input == "none") throw new FormatException(c.Name + ": " + Loc.T("own.nothing"));
                r.Add(c);
            }
            return r;
        }

        /// <summary>The arguments with {file}, {folder}, {word} and so on filled in. Null = a place is not known here (a text that was never saved).</summary>
        public List<string>? Fill(IDictionary<string, string> places, out string missing)
        {
            string no = "";
            var r = Args.Select(a => Regex.Replace(a, @"\{(file|name|folder|project|line|word)\}", m =>
            {
                if (places.TryGetValue(m.Groups[1].Value, out var v) && v.Length > 0) return v;
                no = m.Value;
                return "";
            })).ToList();
            missing = no;
            return no.Length > 0 ? null : r;
        }

        /// <summary>cmd.exe reads the arguments of a .bat file once more: what it would take for commands is not passed.</summary>
        public static bool SafeForBatch(string arg) => arg.IndexOfAny(new[] { '"', '%', '&', '|', '<', '>', '^', '!', '\r', '\n' }) < 0;
    }
}
