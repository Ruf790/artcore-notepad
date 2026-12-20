using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ArtCore.Notepad.Core
{
    /// <summary>A colour scheme: the window and the code at once. One JSON file each, so a theme can be changed or added without building the program.</summary>
    public sealed class ThemeDef
    {
        public string Id = "", Ru = "", En = "";
        public bool Dark, User;
        public int Order = 1000;
        readonly Dictionary<string, int> _c = new Dictionary<string, int>();

        public string Title => Loc.Lang == "en" ? En : Ru;

        /// <summary>0xRRGGBB.</summary>
        public int this[string key] => _c[key];

        public static readonly string[] Keys =
        {
            "accent", "accentText", "window", "chrome", "panel", "editor", "field", "text", "muted", "border", "hover", "selected",
            "lineNumber", "caretLine", "selection", "match", "wordMatch", "indentGuide", "changed", "saved",
            "keyword", "type", "string", "comment", "number", "variable", "function", "operator", "preproc", "tag", "attribute", "error", "header",
        };

        public int Token(Tok t)
        {
            switch (t)
            {
                case Tok.Keyword: return this["keyword"];
                case Tok.Type: return this["type"];
                case Tok.String: return this["string"];
                case Tok.Comment: return this["comment"];
                case Tok.Number: return this["number"];
                case Tok.Variable: return this["variable"];
                case Tok.Function: return this["function"];
                case Tok.Operator: return this["operator"];
                case Tok.Preproc: return this["preproc"];
                case Tok.Tag: return this["tag"];
                case Tok.Attr: return this["attribute"];
                case Tok.Error: case Tok.Removed: return this["error"];
                case Tok.Added: return this["saved"];
                case Tok.Header: return this["header"];
                default: return this["text"];
            }
        }

        /// <summary>A theme may leave keys out: they are taken from the built-in light or dark one.</summary>
        public static ThemeDef Parse(string id, string json)
        {
            var o = Json.ParseObject(json);
            var t = new ThemeDef { Id = id, Dark = o.Bool("dark"), Order = o.Int("order", 1000) };
            t.En = o.Str("en", o.Str("name", id));
            t.Ru = o.Str("ru", t.En);
            var colors = o.Obj("colors");
            var def = Json.ParseObject(t.Dark ? FallbackDark : FallbackLight);
            foreach (var k in Keys)
            {
                if (colors.Str(k).Length > 0) t._c[k] = Color(colors.Str(k), k);
                else t._c[k] = Color(def.Str(k), k);
            }
            return t;
        }

        static int Color(string s, string key)
        {
            var h = s.TrimStart('#');
            if (h.Length == 3) h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
            if (h.Length != 6 || !int.TryParse(h, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)) throw new FormatException("colour \"" + key + "\": " + s);
            return v;
        }

        public const string FallbackDark = @"{""accent"":""#d4453c"",""accentText"":""#ffffff"",""window"":""#1d1f23"",""chrome"":""#17191c"",""panel"":""#1d1f23"",""editor"":""#23262b"",""field"":""#1d1f23"",
""text"":""#dde1e7"",""muted"":""#969eaa"",""border"":""#32363d"",""hover"":""#2e3238"",""selected"":""#3a2a2b"",""lineNumber"":""#67707d"",""caretLine"":""#2b2f35"",""selection"":""#3d4a5f"",
""match"":""#b5862c"",""wordMatch"":""#7f8fa6"",""indentGuide"":""#3a3f47"",""changed"":""#e0a030"",""saved"":""#3fae6a"",
""keyword"":""#e8806f"",""type"":""#e0b060"",""string"":""#9ccc7f"",""comment"":""#7d8794"",""number"":""#e0b060"",""variable"":""#7fb8e8"",""function"":""#d6a7ec"",""operator"":""#c3cad4"",
""preproc"":""#e8806f"",""tag"":""#e8806f"",""attribute"":""#e0b060"",""error"":""#ff6b61"",""header"":""#7fb8e8""}";

        public const string FallbackLight = @"{""accent"":""#d4453c"",""accentText"":""#ffffff"",""window"":""#f5f6f8"",""chrome"":""#e6e9ed"",""panel"":""#f5f6f8"",""editor"":""#ffffff"",""field"":""#ffffff"",
""text"":""#1e2329"",""muted"":""#626c78"",""border"":""#d8dce2"",""hover"":""#e9ecf0"",""selected"":""#f9dedb"",""lineNumber"":""#8b94a0"",""caretLine"":""#f1f3f6"",""selection"":""#bcd6f5"",
""match"":""#ffc93c"",""wordMatch"":""#8fb7e0"",""indentGuide"":""#dfe3e8"",""changed"":""#e0a030"",""saved"":""#3fae6a"",
""keyword"":""#1a4fc0"",""type"":""#0b7285"",""string"":""#8a5a00"",""comment"":""#23853b"",""number"":""#c2410c"",""variable"":""#174a7c"",""function"":""#7a35b0"",""operator"":""#3a424d"",
""preproc"":""#c62828"",""tag"":""#1a4fc0"",""attribute"":""#b3261e"",""error"":""#d32f2f"",""header"":""#7a35b0""}";

        // ------------------------------------------------------------------ the list

        public static List<ThemeDef> All { get; private set; } = new List<ThemeDef>();
        /// <summary>Broken theme files: shown in Settings instead of being silently skipped.</summary>
        public static readonly List<string> Errors = new List<string>();

        public static void LoadAll(params string[] dirs)
        {
            var d = new Dictionary<string, ThemeDef>(StringComparer.OrdinalIgnoreCase);
            Errors.Clear();
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) continue;
                foreach (var f in Directory.GetFiles(dirs[i], "*.json"))
                {
                    var id = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    try
                    {
                        var t = Parse(id, File.ReadAllText(f, Encoding.UTF8));
                        t.User = i > 0;
                        d[id] = t;
                    }
                    catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { Errors.Add(Path.GetFileName(f) + ": " + ex.Message); }
                }
            }
            if (!d.ContainsKey("dark")) d["dark"] = new Func<ThemeDef>(() => { var t = Parse("dark", "{\"dark\":true,\"ru\":\"Тёмная\",\"en\":\"Dark\"}"); t.Order = 1; return t; })();
            if (!d.ContainsKey("light")) d["light"] = new Func<ThemeDef>(() => { var t = Parse("light", "{\"ru\":\"Светлая\",\"en\":\"Light\"}"); t.Order = 3; return t; })();
            All = d.Values.OrderBy(t => t.Order).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>"system" follows Windows: the light or the dark theme.</summary>
        public static ThemeDef Pick(string id, bool systemDark)
        {
            if (id == "system") id = systemDark ? "dark" : "light";
            return All.FirstOrDefault(t => t.Id == id) ?? All.First(t => t.Id == "dark");
        }
    }
}
