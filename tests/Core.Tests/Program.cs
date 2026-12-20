using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad.Tests
{
    [AttributeUsage(AttributeTargets.Method)] sealed class TestAttribute : Attribute { }

    static class A
    {
        public static void True(bool v, string what = "") { if (!v) throw new Exception("expected true: " + what); }
        public static void Eq<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"expected <{expected}> got <{actual}> {what}");
        }
        public static void Throws<E>(Action a) where E : Exception
        {
            try { a(); } catch (E) { return; }
            throw new Exception("expected " + typeof(E).Name);
        }
    }

    static class Program
    {
        static string _tmp = "";
        static string Root => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../.."));

        static int Main(string[] args)
        {
            _tmp = Path.Combine(Path.GetTempPath(), "acn-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(_tmp);
            AppPaths.Override(Path.Combine(_tmp, "data"));
            int pass = 0, fail = 0;
            foreach (var m in typeof(Program).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.GetCustomAttribute<TestAttribute>() != null))
            {
                if (args.Length > 0 && m.Name.IndexOf(args[0], StringComparison.OrdinalIgnoreCase) < 0) continue;
                Loc.SetLanguage("ru");
                try { m.Invoke(null, null); pass++; }
                catch (TargetInvocationException ex) { fail++; Console.WriteLine("FAIL " + m.Name + ": " + ex.InnerException); }
            }
            Directory.Delete(_tmp, true);
            Console.WriteLine($"{pass} passed, {fail} failed");
            return fail == 0 && pass > 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ JSON

        [Test] static void JsonRoundTrip()
        {
            var o = Json.ParseObject("{\"a\":[1,2.5,-3e2,true,null,\"\\u0416\\n\\\"\"],\"b\":{\"c\":\"д\"}}");
            A.Eq(Json.Write(o, false), Json.Write(Json.Parse(Json.Write(o)), false));
            A.Eq("Ж\n\"", (string)o.Arr("a")[5]!);
            foreach (var bad in new[] { "", "{", "[1,]", "{\"a\" 1}", "\"abc", "01x", "{} x", "nul" }) A.Throws<FormatException>(() => Json.Parse(bad));
        }

        [Test] static void JsonFormatKeepsNumbers() => A.Eq("{\n  \"id\": 12345678901234567890,\n  \"p\": 1.10,\n  \"e\": []\n}", Json.Format("{\"id\":12345678901234567890,\"p\":1.10,\"e\":[]}"));

        // ------------------------------------------------------------------ encodings

        const string Russian = "Привет, мир! Это проверка кодировки: список раздач, фильтр и поиск по категории.\r\nВторая строка.";
        const string Bulgarian = "Здравейте! Това е проверка на кодировката: търсене, филтър и списък с торенти в тракера.";

        [Test] static void DetectsCyrillic()
        {
            foreach (var id in new[] { "windows-1251", "koi8-r", "cp866", "utf-8", "utf-8-bom", "utf-16le", "utf-16be" })
                foreach (var text in new[] { Russian, Bulgarian, "<?php\n// Список раздач\necho 'Ошибка входа';\n$a = 1;\n", "ПРИВЕТ МИР, ВСЕ ПРОПИСНЫЕ БУКВЫ" })
                {
                    var t = TextFile.FromBytes(TextEnc.Get(id).Encode(text));
                    A.Eq(id, t.Encoding.Id, text.Substring(0, 12));
                    A.Eq(text, t.Text, id);
                    A.True(!t.Lossy, id);
                }
        }

        [Test] static void DetectsWestern()
        {
            foreach (var s in new[] { "Les élèves étaient déjà là, à côté de la fenêtre.", "Größe: für Österreich geändert", "El niño comió piña en España" })
                A.Eq("windows-1252", TextFile.Detect(TextEnc.Get("windows-1252").Encode(s)).Id, s);
        }

        [Test] static void Utf8Check()
        {
            A.True(TextFile.IsUtf8(Encoding.UTF8.GetBytes("a ж € 😀")));
            A.True(!TextFile.IsUtf8(new byte[] { 0xC0, 0x80 }));
            A.True(!TextFile.IsUtf8(new byte[] { 0xED, 0xA0, 0x80 }));
            A.True(!TextFile.IsUtf8(new byte[] { 0xD0 }));
            A.Eq("utf-8", TextFile.Detect(new byte[0]).Id);
        }

        [Test] static void EveryEncodingRoundTrips()
        {
            foreach (var e in TextEnc.All) { A.Eq("Plain 123\r\n", e.Decode(e.Encode("Plain 123\r\n")), e.Id); A.True(e.CanEncode("abc")); }
            A.True(!TextEnc.Get("windows-1251").CanEncode("日本"));
            A.True(TextEnc.Get("utf-8").CanEncode("日本 😀"));
        }

        [Test] static void BinaryIsLossy()
        {
            A.True(TextFile.LooksBinary(new byte[] { 0x50, 0x4B, 3, 4, 0, 0 }));
            A.True(!TextFile.LooksBinary(TextEnc.Get("utf-16le").Encode("abc")));
            A.True(TextFile.FromBytes(new byte[] { 0x61, 0xC3 }, TextEnc.Get("utf-8")).Lossy);
        }

        [Test] static void LineEnds()
        {
            A.Eq(Eol.CrLf, TextFile.DetectEol("a\r\nb\r\nc\n", Eol.Lf));
            A.Eq(Eol.Lf, TextFile.DetectEol("a\nb", Eol.CrLf));
            A.Eq(Eol.Cr, TextFile.DetectEol("a\rb", Eol.CrLf));
            A.Eq(Eol.Lf, TextFile.DetectEol("abc", Eol.Lf));
        }

        [Test] static void SaveShorterFile()
        {
            var p = Path.Combine(_tmp, "s.txt");
            TextFile.Save(p, "a long text that was here", TextEnc.Get("utf-8"));
            TextFile.Save(p, "Ж", TextEnc.Get("windows-1251"));
            A.Eq(1L, new FileInfo(p).Length);
            A.Eq((byte)0xC6, File.ReadAllBytes(p)[0]);
        }

        // ------------------------------------------------------------------ lines

        [Test] static void LineOperations()
        {
            A.Eq("а\r\nБ\r\nв\r\n", LineOps.SortAsc("в\r\nа\r\nБ\r\n"));
            A.Eq("в\nБ\nа", LineOps.SortDesc("а\nв\nБ"));
            A.Eq("f2\nf10\nf100\nx", LineOps.SortNumeric("f100\nx\nf10\nf2"));
            A.Eq("a\nb\n", LineOps.Unique("a\nb\na\nb\n"));
            A.Eq("a\nb", LineOps.RemoveEmpty("a\n\n  \nb"));
            A.Eq("a\r\n  b\r\n", LineOps.TrimEnd("a \t\r\n  b  \r\n"));
            A.Eq("a b c", LineOps.Join("a\n   b\n\tc"));
            A.Eq("a   b", LineOps.TabsToSpaces("a\tb", 4));
            A.Eq("\t\t x  y", LineOps.SpacesToTabs("         x  y", 4));
            A.Eq("c\nb\na", LineOps.Reverse("a\nb\nc"));
            A.Eq("", LineOps.SortAsc(""));
            A.Eq("пРИВЕТ", LineOps.InvertCase("Привет"));
            A.Eq("Список Раздач", LineOps.TitleCase("список РАЗДАЧ"));
        }

        [Test] static void Comments()
        {
            var src = "    if (a) {\r\n\r\n        b();\r\n    }";
            var c = LineOps.ToggleComment(src, "//");
            A.Eq("    // if (a) {\r\n\r\n    //     b();\r\n    // }", c);
            A.Eq(src, LineOps.ToggleComment(c, "//"));
            A.Eq("rem dir", LineOps.ToggleComment("dir", "rem "));
            A.Eq("dir", LineOps.ToggleComment("REM dir", "rem "));
            A.Eq("  /* x */\n", LineOps.ToggleBlockComment("  x\n", "/*", "*/"));
            A.Eq("  x\n", LineOps.ToggleBlockComment("  /* x */\n", "/*", "*/"));
        }

        [Test] static void Tools()
        {
            A.Eq("Привет", TextTools.Base64Decode(TextTools.Base64Encode("Привет").TrimEnd('=')));
            A.Eq("a%20%26%20%D0%B6", TextTools.UrlEncode("a & ж"));
            A.Eq("a & ж", TextTools.UrlDecode("a%20%26+%D0%B6"));
            A.Eq("<a \"b\">", TextTools.HtmlDecode(TextTools.HtmlEncode("<a \"b\">")));
            A.Eq("d41d8cd98f00b204e9800998ecf8427e", TextTools.Md5(""));
            A.Throws<FormatException>(() => TextTools.Base64Decode("!!!"));
        }

        // ------------------------------------------------------------------ search

        static string[] Find(string text, SearchQuery q) => q.Build().Matches(text).Cast<Match>().Select(m => m.Value).ToArray();

        [Test] static void SearchModes()
        {
            A.Eq(2, Find("Ж ж", new SearchQuery { Text = "ж" }).Length);
            A.Eq(1, Find("Ж ж", new SearchQuery { Text = "ж", Case = true }).Length);
            A.Eq(1, Find("кот котик", new SearchQuery { Text = "кот", Word = true }).Length);
            A.Eq(1, Find("$a $ab", new SearchQuery { Text = "$a", Word = true }).Length);
            A.Eq(1, Find("a.b axb", new SearchQuery { Text = "a.b" }).Length);
            A.Eq(1, Find("a\tb", new SearchQuery { Text = "a\\tb", Extended = true }).Length);
            A.Eq("A", Find("xAx", new SearchQuery { Text = "\\x41", Extended = true, Case = true })[0]);
            A.Throws<ArgumentException>(() => new SearchQuery { Text = "(", Regex = true }.Build());
        }

        [Test] static void RegexAndLineEnds()
        {
            A.Eq("abc|def", string.Join("|", Find("abc\r\ndef", new SearchQuery { Text = ".+", Regex = true })));
            A.Eq("c|f", string.Join("|", Find("abc\r\ndef", new SearchQuery { Text = "\\w$", Regex = true })));
            A.Eq("c|f", string.Join("|", Find("abc\ndef\n", new SearchQuery { Text = "\\w$", Regex = true })));
            A.Eq("a|d", string.Join("|", Find("abc\r\ndef", new SearchQuery { Text = "^\\w", Regex = true })));
            A.Eq("$.", Find("x$.", new SearchQuery { Text = "[$.]+", Regex = true })[0]);
            A.Eq("$.", Find("x$.", new SearchQuery { Text = "\\$\\.", Regex = true })[0]);
            A.Eq("a;\r\nb;", new SearchQuery { Text = "$", Regex = true }.ReplaceAll("a\r\nb", ";", out int n));
            A.Eq(2, n);
        }

        [Test] static void Replacements()
        {
            var q = new SearchQuery { Text = "(\\w+)=(\\w+)", Regex = true };
            A.Eq("b=a", q.ReplaceAll("a=b", "$2=$1", out _));
            A.Eq("b=a\n", q.ReplaceAll("a=b", "\\2=\\1\\n", out _));
            A.Eq("$1", new SearchQuery { Text = "x" }.ReplaceAll("x", "$1", out _));
            A.Eq("a\tb", new SearchQuery { Text = "-", Extended = true }.ReplaceAll("a-b", "\\t", out _));
        }

        [Test] static void ByteMap()
        {
            var s = "aж€😀z";
            var m = new Utf8Map(s);
            foreach (var i in new[] { 0, 1, 2, 3, 5, 6, 2 }) A.Eq(Encoding.UTF8.GetByteCount(s.Substring(0, i)), m.ToByte(i), i.ToString());
            foreach (var i in new[] { 0, 1, 2, 3, 5, 6 }) A.Eq(i, Utf8Map.ToChar(s, Encoding.UTF8.GetByteCount(s.Substring(0, i))));
        }

        [Test] static void FolderFindAndReplace()
        {
            var d = Path.Combine(_tmp, "site");
            Directory.CreateDirectory(Path.Combine(d, "include"));
            Directory.CreateDirectory(Path.Combine(d, ".git"));
            File.WriteAllBytes(Path.Combine(d, "a.php"), TextEnc.Get("windows-1251").Encode("<?php\r\n  // Список раздач\r\n  $список = 1;\r\n"));
            File.WriteAllText(Path.Combine(d, "include", "b.php"), "<?php\n$x = 'список';");
            File.WriteAllText(Path.Combine(d, "c.css"), "/* список */");
            File.WriteAllText(Path.Combine(d, ".git", "x.php"), "список");
            File.WriteAllBytes(Path.Combine(d, "bin.php"), new byte[] { 1, 0, 2 });
            var q = new SearchQuery { Text = "список" };
            var fs = new FolderSearch { Root = d, Masks = "*.php" };
            var hits = fs.Find(q, _ => null, CancellationToken.None);
            A.Eq(3, hits.Count);
            A.Eq(1, fs.Skipped);
            A.Eq(2, hits[0].Line);
            A.Eq("// Список раздач", hits[0].Text);
            A.Eq("Список", hits[0].Text.Substring(hits[0].Start, hits[0].Length));
            A.Eq(2, FolderSearch.ReplaceInFile(Path.Combine(d, "a.php"), q, "перечень"));
            A.Eq("<?php\r\n  // перечень раздач\r\n  $перечень = 1;\r\n", TextFile.Load(Path.Combine(d, "a.php")).Text);
            A.Eq("windows-1251", TextFile.Load(Path.Combine(d, "a.php")).Encoding.Id);
            A.Throws<IOException>(() => FolderSearch.ReplaceInFile(Path.Combine(d, "a.php"), new SearchQuery { Text = "перечень" }, "日本"));
            A.True(FolderSearch.MaskRegex("*.php;.css").IsMatch("X.CSS"));
            A.True(!FolderSearch.MaskRegex("*.php").IsMatch("a.php5"));
        }

        // ------------------------------------------------------------------ languages

        [Test] static void LanguageByName()
        {
            foreach (var p in new[] { ("a.php", "php"), ("X.HTML", "html"), ("Makefile", "make"), (".htaccess", "htaccess"), ("a.unknown", "txt"), ("setup.iss", "inno"), ("a.tar.json", "json") })
                A.Eq(p.Item2, Languages.Detect(p.Item1).Id, p.Item1);
            A.Eq("php", Languages.Detect("x", "<?php echo 1;").Id);
            A.Eq("python", Languages.Detect(null, "#!/usr/bin/env python3").Id);
            A.Eq(Languages.All.Count, Languages.All.Select(l => l.Id).Distinct().Count());
            var ext = Languages.All.SelectMany(l => l.Ext).GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key);
            A.Eq("", string.Join(" ", ext), "extension of two languages");
        }

        static string Names(string lang, string text) => string.Join(" ", Languages.Outline(Languages.Get(lang), text).Select(o => o.Name + ":" + o.Line));

        [Test] static void Outlines()
        {
            A.Eq("Torrent:2 find:4 helper:7", Names("php", "<?php\nfinal class Torrent\n{\n    public static function find(int $id): array { if ($a) { } }\n}\n\nfunction &helper() {}"));
            A.Eq("App:1 run:3 load:6 go:8", Names("js", "export class App {\n  // x\n  async run(a) {\n  }\n}\nfunction load() {}\n\nconst go = async (x) => {\n"));
            A.Eq("A:1 f:2 g:3", Names("python", "class A:\n    def f(self):\nasync def g():\n"));
            A.Eq("P:1 Main:3 Get:7", Names("cs", "public static class P\n{\n    static int Main(string[] a)\n    {\n        if (x) { }\n    }\n    static T Get<T>(int x) => default;\n}"));
            A.Eq("main:1", Names("cpp", "int main(int argc, char **argv) {\n  for (int i = 0; i < 3; i++) {\n  }\n  return 0;\n}"));
            A.Eq("Setup:1 Files:3", Names("ini", "[Setup]\na=1\n[Files]\r\n"));
        }

        // ------------------------------------------------------------------ mistakes

        static string P(string lang, string text, string exe = "") => string.Join("; ", Checks.Run(Languages.Get(lang), text, exe).Select(p => p.Line + (p.Warning ? "w" : "") + ":" + text.Substring(p.Start, p.Length) + ":" + p.Message.Split('\n')[0]));

        [Test] static void JsonMistakes()
        {
            A.Eq("", P("json", "{\r\n  // comment\r\n  \"a\": [1, 2], /* x */ \"b\": \"//no\"\r\n}"));
            A.Eq("2:\":Здесь ожидалось «,» или «}»", P("json", "{\"a\": 1\n\"b\": 2}"));
            A.Eq("1:]:Здесь ожидалось значение", P("json", "[1,]"));
            A.True(P("json", "{\"a\": \"x\n}").StartsWith("1:\""), P("json", "{\"a\": \"x\n}"));
        }

        [Test] static void XmlMistakes()
        {
            A.Eq("", P("xml", "<?xml version=\"1.0\"?>\n<!DOCTYPE a [<!ENTITY x \"1\">]>\n<a>&x;<b/></a>"));
            A.True(P("xml", "<a>\n  <b>\n</a>").StartsWith("3:a:"), P("xml", "<a>\n  <b>\n</a>"));
            A.True(P("xml", "<a>").StartsWith("1:"));
        }

        [Test] static void CssMistakes()
        {
            A.Eq("", P("css", "/* } */ a[href=\"}\"] { color: red; background: url(data:image/png;base64,x//y==) }\n@media (min-width: 1px) { b { content: '\\'' } }"));
            A.Eq("1:{:Скобка «{» не закрыта", P("css", "a { color: red;\nb { color: blue; }"));
            A.Eq("2:}:Лишняя скобка «}»", P("css", "a { }\n}"));
            A.Eq("1:(:Скобка «(» не закрыта", P("css", "a { width: calc(1px; }"));
            A.Eq("1:/*:Комментарий не закрыт", P("css", "/* a { }"));
            A.Eq("", P("scss", "// it's\na { b { c: 1 } }"));
        }

        [Test] static void HtmlMistakes()
        {
            A.Eq("", P("html", "<!DOCTYPE html>\n<html><head><meta charset=utf-8><title>a < b</title><script>if (a < b) { '<div>' }</script></head>\n<body><ul><li>1<li>2</ul><p>a<p>b<br><img src=\"a>b\" alt='it\"s'><table><tr><td>1<tr><td>2</table><svg><path d=\"M0\"/></svg>\n<?php if ($a > 1) echo '</div>'; ?></body></html>"));
            A.Eq("1:<div:Тег <div> не закрыт", P("html", "<div><b>x</b>"));
            A.Eq("1:<span:Тег <span> не закрыт", P("html", "<div><span>x</div>"));
            A.Eq("2:</div>:Лишний закрывающий тег </div>", P("html", "<div></div>\n</div>"));
            A.Eq("1:<div:У тега <div> нет «>»", P("html", "<div class=\"a\"\n<b>x</b></div>").Split(';')[0]);
            A.Eq("", P("html", "5 < 6 and a <3"));
        }

        [Test] static void PhpOutput()
        {
            string p(string text, string outp) { Loc.SetLanguage("ru"); return string.Join("; ", Checks.ParsePhp(text, outp).Select(x => x.Line + (x.Warning ? "w" : "") + ":" + text.Substring(x.Start, x.Length) + ":" + x.Message.Replace("\n", "|"))); }
            A.Eq("3:$b:syntax error, unexpected variable \"$b\"|Возможно, не хватает «;» в конце строки 2", p("<?php\r\n$a = 1\r\n$b = 2;\r\n", "PHP Parse error:  syntax error, unexpected variable \"$b\" in Standard input code on line 3\r\nErrors parsing Standard input code\r\n"));
            A.Eq("2:{:Unclosed '{' on line 2", p("<?php\nif (1) {\n echo 1;\n", "Parse error: Unclosed '{' on line 2 in Standard input code on line 4\n"));
            A.Eq("2w:f($a);:Optional parameter", p("<?php\n  f($a);", "\nDeprecated: Optional parameter in Standard input code on line 2\nNo syntax errors detected in Standard input code"));
            A.Eq("", p("<?php", "No syntax errors detected in Standard input code"));
        }

        [Test] static void RealPhp()
        {
            var php = Checks.Find("php", "");
            if (php.Length == 0) { Console.WriteLine("     (no php here)"); return; }
            Console.WriteLine("     php " + Checks.VersionOf(php) + " " + php);
            A.True(Checks.VersionOf(php).Length > 0, "version");
            A.Eq("", P("php", "<?php\n$имя = 'Ж';\necho \"$имя\\n\";\n", php));
            A.True(P("php", "<?php\n// Ж\n$a = 1\n$b = 2;\n", php).StartsWith("4:$b:syntax error"), P("php", "<?php\n// Ж\n$a = 1\n$b = 2;\n", php));
            A.True(P("php", "<?php\nfunction a() {\n  if (1) {\n}\n", php).StartsWith("2:{:Unclosed"), "unclosed");
            A.True(P("php", "<?php\nfunction a() {}\nfunction a() {}\n", php).StartsWith("3:"), "declared twice");
            // nothing is run
            var f = Path.Combine(_tmp, "run.txt");
            A.Eq("", P("php", "<?php file_put_contents('" + f.Replace('\\', '/') + "', '1');", php));
            A.True(!File.Exists(f), "the code was run");
            // a text larger than the pipe, with the answer at the end
            A.True(P("php", "<?php\n" + string.Concat(Enumerable.Repeat("$a[] = 'строка';\n", 60000)) + "$b = ;", php).StartsWith("60002:;:"), "a big text");
        }

        [Test] static void RealNode()
        {
            var node = Checks.Find("node", "");
            if (node.Length == 0) { Console.WriteLine("     (no node here)"); return; }
            Console.WriteLine("     node " + Checks.VersionOf(node));
            A.Eq("", P("js", "import a from 'b';\nexport const x = async () => { await a; };\n", node));
            A.Eq("", P("js", "const fs = require('fs');\nimport('x');\n", node));
            A.Eq("2:;:Unexpected token ';'", P("js", "let a = 1;\nlet b = (2;\n", node));
            A.Eq("3:a:Identifier 'a' has already been declared", P("js", "export {};\nlet a;\nlet a;\n", node));
        }

        // ------------------------------------------------------------------ themes

        [Test] static void ThemeFiles()
        {
            ThemeDef.LoadAll(Path.Combine(Root, "themes"));
            A.Eq("", string.Join(", ", ThemeDef.Errors));
            A.Eq("dark black light paper mint sakura sky lavender peach snow", string.Join(" ", ThemeDef.All.Select(t => t.Id)));
            A.Eq("dark", ThemeDef.Pick("system", true).Id);
            A.Eq("light", ThemeDef.Pick("system", false).Id);
            A.Eq("dark", ThemeDef.Pick("no such", false).Id);
            foreach (var t in ThemeDef.All)
            {
                // what is read must be readable: WCAG contrast with its background
                foreach (var p in new[] { ("text", "editor", 7.0), ("text", "window", 7), ("text", "panel", 7), ("muted", "chrome", 3.6), ("muted", "panel", 4), ("lineNumber", "editor", 2.6), ("accentText", "accent", 3) })
                    A.True(Contrast(t[p.Item1], t[p.Item2]) >= p.Item3, $"{t.Id}: {p.Item1} on {p.Item2} = {Contrast(t[p.Item1], t[p.Item2]):0.0}");
                foreach (Tok k in Enum.GetValues(typeof(Tok))) A.True(Contrast(t.Token(k), t["editor"]) >= (k == Tok.Added ? 2.7 : 3.2), $"{t.Id}: {k} = {Contrast(t.Token(k), t["editor"]):0.0}");
            }
        }

        static double Contrast(int a, int b)
        {
            double L(int c) { double f(int v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * f(c >> 16 & 255) + 0.7152 * f(c >> 8 & 255) + 0.0722 * f(c & 255); }
            double x = L(a), y = L(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        [Test] static void BrokenUserTheme()
        {
            var d = Path.Combine(_tmp, "themes");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "bad.json"), "{\"colors\":{\"text\":\"red\"}}");
            File.WriteAllText(Path.Combine(d, "mine.json"), "{\"name\":\"Mine\",\"dark\":true,\"colors\":{\"accent\":\"#0f0\"}}");
            ThemeDef.LoadAll(Path.Combine(_tmp, "nothing"), d);
            A.Eq(1, ThemeDef.Errors.Count);
            A.Eq(0x00ff00, ThemeDef.All.Single(t => t.Id == "mine")["accent"]);
            A.Eq(3, ThemeDef.All.Count);
        }

        // ------------------------------------------------------------------ settings, session, updates

        [Test] static void SettingsRoundTrip()
        {
            var s = new Settings { Theme = "mint", TabSize = 2, WordWrap = true };
            s.AddRecent("C:\\a.txt"); s.AddRecent("C:\\b.txt"); s.AddRecent("c:\\A.TXT");
            s.Save();
            var r = Settings.Load();
            A.Eq(s.ToJson(), r.ToJson());
            A.Eq("c:\\A.TXT C:\\b.txt", string.Join(" ", r.Recent));
            A.Eq(4, Settings.FromJson("{\"TabSize\":\"x\",\"Unknown\":1}").TabSize);
            A.Eq(72, Settings.FromJson("{\"FontSize\":1e9}").FontSize);
            File.WriteAllText(Settings.FilePath, "{broken");
            A.Eq("system", Settings.Load().Theme);
        }

        [Test] static void SessionRoundTrip()
        {
            var s = new SessionData { Active = 1 };
            s.Tabs.Add(new SessionTab { Path = "C:\\a.php", Stamp = 638000000000000001, Folds = { 3, 8 }, Marks = { 5 }, Pinned = true });
            s.Tabs.Add(new SessionTab { Title = "новый 1", Backup = "x.txt", Caret = 7 });
            s.Save();
            A.Eq(s.ToJson(), SessionData.Load().ToJson());
            A.Eq(638000000000000001, SessionData.Load().Tabs[0].Stamp);
            SessionData.WriteBackup("x.txt", "Текст\r\n");
            SessionData.WriteBackup("old.txt", "1");
            SessionData.CleanBackups(new[] { "x.txt" });
            A.Eq("Текст\r\n", SessionData.ReadBackup("x.txt"));
            A.Eq(null, SessionData.ReadBackup("old.txt"));
            A.Eq(null, SessionData.ReadBackup(""));
        }

        [Test] static void UpdateCheck()
        {
            A.True(Updates.IsNewer("v1.0.1", "1.0.0"));
            A.True(Updates.IsNewer("1.10", "1.9.5"));
            A.True(!Updates.IsNewer("1.0", "1.0.0"));
            var json = "{\"tag_name\":\"v9.1.0\",\"body\":\"n\",\"html_url\":\"p\",\"assets\":[{\"name\":\"ArtCoreNotepad-portable.zip\"},{\"name\":\"ArtCoreNotepad-Setup-9.1.0.exe\",\"size\":5,\"browser_download_url\":\"u\"}]}";
            var u = Updates.FromReleaseJson(json, "1.0.0")!;
            A.Eq("9.1.0 u 5", u.Version + " " + u.Url + " " + u.Size);
            A.True(Updates.FromReleaseJson(json, "9.1.0") == null);
            A.True(Updates.FromReleaseJson(json.Replace("Setup", "Other"), "1.0.0") == null);
        }

        // ------------------------------------------------------------------ texts, version

        [Test] static void EveryTextExists()
        {
            var keys = Loc.All().ToDictionary(k => k.Key, k => k.Value);
            foreach (var k in keys)
            {
                A.True(k.Value[0].Length > 0 && k.Value[1].Length > 0, k.Key);
                string ph(string s) => string.Join(",", Regex.Matches(s, @"\{\d\}").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(x => x));
                A.Eq(ph(k.Value[0]), ph(k.Value[1]), k.Key);
                A.True(!Regex.IsMatch(k.Value[1], @"\p{IsCyrillic}"), "Russian in the English text: " + k.Key);
            }
            var code = string.Join("\n", Directory.GetFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.EndsWith("SelfTest.cs")).Select(File.ReadAllText));
            var used = Regex.Matches(code, @"(?:Loc\.(?:T|Plural)|Sub|Head|Check|Choice|check|add)\(\s*""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).Where(k => !k.EndsWith(".")).ToList();
            used.AddRange(Regex.Matches(code, @"(?<![\w.])(?:Add|ed|sci)\(""(\w+)"", (?:Fa\.\w+|""""), """).Cast<Match>().Select(m => "cmd." + m.Groups[1].Value));
            used.AddRange(Regex.Matches(code, @"\? ""([a-z]+\.\w+)"" : ""([a-z]+\.\w+)""").Cast<Match>().SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value }));
            var rail = new[] { "key", "folder", "search", "outline", "marks" };
            used.AddRange(Regex.Matches(File.ReadAllText(Path.Combine(Root, "src/Core/Json.cs")), @"Error\(""(\w+)""\)").Cast<Match>().Select(m => "json." + m.Groups[1].Value));
            used = used.Where(k => k != "json.").ToList();
            A.Eq("", string.Join(" ", used.Distinct().Where(k => !keys.ContainsKey(k) && !rail.Contains(k))), "texts that do not exist");
            A.True(used.Count(k => k.StartsWith("cmd.")) > 70, "commands found: " + used.Count(k => k.StartsWith("cmd.")));
            A.Eq("1 строка", Loc.Plural("st.lineCount", 1));
            A.Eq("12 строк", Loc.Plural("st.lineCount", 12));
            A.Eq("43 строки", Loc.Plural("st.lineCount", 43));
        }

        [Test] static void SameVersionEverywhere()
        {
            A.True(File.ReadAllText(Path.Combine(Root, "src/Notepad/ArtCoreNotepad.csproj")).Contains("<Version>" + AppInfo.Version + "</Version>"), "csproj");
            A.True(File.ReadAllText(Path.Combine(Root, "src/Notepad/ArtCoreNotepad.csproj")).Contains("<FileVersion>" + AppInfo.Version + ".0</FileVersion>"), "csproj FileVersion");
            A.True(File.ReadAllText(Path.Combine(Root, "setup.iss")).Contains("#define AppVersion   \"" + AppInfo.Version + "\""), "setup.iss");
        }
    }
}
