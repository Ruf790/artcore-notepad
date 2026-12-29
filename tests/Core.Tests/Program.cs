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
        public static E Throws<E>(Action a) where E : Exception
        {
            try { a(); } catch (E ex) { return ex; }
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
            // git makes its files read-only
            foreach (var f in Directory.GetFiles(_tmp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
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

        // ------------------------------------------------------------------ 2.0: comparing

        static void Compare(string[] a, string[] b, int most)
        {
            var h = Diff.Lines(a, b);
            var r = a.ToList();
            foreach (var x in h.AsEnumerable().Reverse()) { r.RemoveRange(x.A, x.CountA); r.InsertRange(x.A, b.Skip(x.B).Take(x.CountB)); }
            A.Eq(string.Join("|", b), string.Join("|", r));
            A.True(h.Sum(x => x.CountA + x.CountB) <= most, "differences " + h.Sum(x => x.CountA + x.CountB) + " > " + most);
        }

        [Test] static void DiffTexts()
        {
            string[] s(string x) => x.Select(c => c.ToString()).ToArray();
            Compare(s("abcabba"), s("cbabac"), 7);
            Compare(s(""), s("abc"), 3);
            Compare(s("abc"), s(""), 3);
            Compare(s("abc"), s("abc"), 0);
            Compare(s("a{b}c{d}"), s("a{b}x{y}c{d}"), 4);
            var rnd = new Random(5);
            for (int k = 0; k < 300; k++)
            {
                var a = Enumerable.Range(0, rnd.Next(60)).Select(i => "" + rnd.Next(8)).ToArray();
                var b = a.ToList();
                int edits = rnd.Next(8);
                for (int e = 0; e < edits; e++) if (b.Count > 0 && rnd.Next(2) == 0) b.RemoveAt(rnd.Next(b.Count)); else b.Insert(rnd.Next(b.Count + 1), "" + rnd.Next(8));
                Compare(a, b.ToArray(), 120);
            }
            var big = Enumerable.Range(0, 60000).Select(i => "line " + i % 5000).ToArray();
            var big2 = big.Where((x, i) => i % 1000 != 7).ToArray();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Compare(big, big2, 400);
            A.True(sw.ElapsedMilliseconds < 5000, "slow: " + sw.ElapsedMilliseconds);
            A.Eq(0, Diff.Lines(s("a b"), s("a b"), true).Count);
            A.Eq(0, Diff.Lines(new[] { "  a  b" }, new[] { "a b " }, true).Count);
            A.Eq((4, 1, 2), Diff.Inside("$a =1;", "$a =22;") is var z ? z : z);
        }

        // ------------------------------------------------------------------ PHP

        static PhpFunctions? _php;
        static PhpFunctions Php { get { if (_php == null) { _php = new PhpFunctions(); _php.Load(File.ReadAllText(Path.Combine(Root, "data/php-functions.txt"))); } return _php; } }

        [Test] static void PhpVariables()
        {
            string v(string body) => string.Join(" ", PhpVars.Check("<?php\n" + body, Php, unused: false).Select(p => p.Message.Split(' ')[1]));
            string f(string body, string args = "") => v("function f(" + args + ") {\n" + body + "\n}");
            A.Eq("$totl", f("$total = 1; return $totl;"));
            A.Eq("", v("echo $outside;"));
            foreach (var ok in new[]
            {
                "foreach ($_GET as $k => $x) echo $k, $x;", "foreach ($this->rows as ['id' => $id, 'n' => [$a, $b]]) echo $id . $a . $b;", "global $db, $cfg; $db->query($cfg);", "static $n = 0, $m; $n++; $m++;",
                "try { } catch (A | B $e) { throw $e; }", "list($a, , $b) = g(); echo $a . $b;", "[$a, 'x' => $b] = g(); echo $a, $b;", "if (1) { } [$a, $b] = g(); return $a + $b;", "preg_match('/a/', 'b', $m); return $m[1];",
                "unknown_function($x); return $x;", "$stmt = 1; $stmt->bind_result($id, $name); return $id . $name;", "$a[] = 1; $b['x']['y'] = 2; return [$a, $b];", "return isset($x) ? 1 : $y ?? 2;", "if (empty($x)) return 1;",
                "extract($_POST); return $anything;", "include 'x.php'; return $fromInclude;", "$n = 'a'; return $$n . $other;", "$a = 1; $g = function ($b) use ($a, &$c) { $c = $b; return $a; }; return $c;", "$a = 1; return array_map(fn($x) => $x * $a, [1]);",
                "$x = &$y; return $y;", "$s = 'a'; return \"b $s {$s[0]} ${s}\";", "return <<<'A'\n $none\nA;", "/* $no */ // $no\n return 1; # $no", "return self::$count + static::$n;", "while ($row = g()) echo $row['a'];", "$c = new class(1) { public $p; function q() { return $this->p; } }; return $c;",
                "for ($i = 0; $i < 3; $i++) { }", "if (($x = g()) !== null) return $x;", "fscanf(STDIN, '%d', $n); return $n;", "$a ??= 1; return $a;", "return $http_response_header;",
            }) A.Eq("", f(ok), ok);
            A.Eq("$x", f("$a = fn($q) => $q + $x;"));
            A.Eq("$m", f("return strlen($m);"));
            A.Eq("$s", f("return \"a $s\";"));
            A.Eq("$html", f("$html .= 'x';"));
            A.Eq("$zz", f("return $zz->name;"));
            A.Eq("$b", f("$g = function () { return $b; };"));
            A.Eq("$q", v("class A { private int $p = 1; public static $s; function m(int $a = 5, ?string ...$r): int { return $a + $q + count($r); } }"));
            A.Eq("$m", f("return match(true) { $m > 1 => 2, default => 3 };"));
        }

        [Test] static void PhpSignatures()
        {
            A.True(Php.Count > 1500, "functions: " + Php.Count);
            A.Eq(true, Php.ByRef("preg_match", 2)!.Value);
            A.Eq(false, Php.ByRef("\\strlen", 0)!.Value);
            A.Eq(null, Php.ByRef("no_such", 0));
            A.Eq("string $string|int $offset|?int $length = null", string.Join("|", PhpFunctions.Params(Php.Get("substr")!)));
            A.Eq("$a = [1, 2]|$b = ')'|$c", string.Join("|", PhpFunctions.Params("f($a = [1, 2], $b = ')', $c): array")));
            A.Eq("", string.Join("|", PhpFunctions.Params("f(): int")));
            A.True(Php.Methods("bind_param").Any(m => m.StartsWith("mysqli_stmt::")));
        }

        [Test] static void PhpCallAt()
        {
            string c(string s) { var r = ProjectIndex.CallAt(s, s.Length); return r == null ? "-" : r.Value.name + (r.Value.method ? "()" : "") + ":" + r.Value.arg + "@" + s[r.Value.open]; }
            A.Eq("substr:1@(", c("<?php $a = substr($x, "));
            A.Eq("substr:0@(", c("<?php substr("));
            A.Eq("str_replace:2@(", c("<?php str_replace(['a', 'b'], \"x, y(\", "));
            A.Eq("f:1@(", c("<?php f(g(1, 2), "));
            A.Eq("bind_param():1@(", c("<?php $stmt->bind_param('ii', $a"));
            A.Eq("f:0@(", c("<?php f([1, 2, "));
            A.Eq("-", c("<?php f(1); "));
            A.Eq("-", c("<?php function f($a, "));
            A.Eq("-", c("<?php if (1) { "));
        }

        [Test] static void ProjectDefinitions()
        {
            var d = Path.Combine(_tmp, "project");
            Directory.CreateDirectory(Path.Combine(d, "inc"));
            File.WriteAllText(Path.Combine(d, "inc", "a.php"), "<?php\nconst LIMIT = 5;\ndefine('DEBUG', false);\n// function no() {}\nabstract class Torrent extends Base\n{\n    const string X = 'a';\n    public function find(int $id,\n        bool $all = false): ?array\n    {\n        return array_map(function ($x) { return $x; }, []);\n    }\n}\nfunction &helper($a) { }\n");
            File.WriteAllText(Path.Combine(d, "main.js"), "function filterRows(t) {\n}\n");
            var x = new ProjectIndex();
            x.Update(d, CancellationToken.None);
            string f(string n) => string.Join(";", x.Find(n).Concat(x.FindJs(n)).Select(y => y.Kind + " " + y.Title + " " + y.Line));
            A.Eq("function Torrent::find(int $id, bool $all = false): ?array 8", f("FIND"));
            A.Eq("function helper($a) 14", f("helper"));
            A.Eq("class Torrent 5", f("\\App\\Torrent"));
            A.Eq("const LIMIT 2", f("LIMIT"));
            A.Eq("const DEBUG 3", f("DEBUG"));
            A.Eq("const X 7", f("X"));
            A.Eq("function filterRows(t) 1", f("filterRows"));
            A.Eq("", f("no"));
            File.WriteAllText(Path.Combine(d, "main.js"), "function other() {\n}\n//\n");
            File.Delete(Path.Combine(d, "inc", "a.php"));
            x.Update(d, CancellationToken.None);
            A.Eq("|function other() 1|", f("filterRows") + "|" + f("other") + "|" + f("helper"));
        }

        [Test] static void PageScripts()
        {
            var s = "<?php $a = '<script>x'; ?>\n<script>\nlet a = <?= $x ?>;\nlet b = (1;\n</script>\n<script type=\"text/template\"><b></script>\n<script src=\"a.js\"></script>\n<script>let c; <?php if (1) { ?> let d; <?php } ?></script>\n<script type=module>import x from 'y'; export default 1</script>";
            var r = Checks.Scripts(s);
            A.Eq(2, r.Count);
            A.True(r[0].text.Length <= s.Length && r[0].text.Contains("let a = _") && !r[0].text.Contains("$"), r[0].text.Trim());
            A.True(!r[0].module && r[1].module);
            var node = Checks.Find("node", "");
            if (node.Length == 0) return;
            var p = Checks.PageScripts(s, node);
            A.Eq("4:;", string.Join(" ", p.Select(q => q.Line + ":" + s.Substring(q.Start, q.Length))));
        }

        [Test] static void RealPhpFunctions()
        {
            var php = Checks.Find("php", "");
            if (php.Length == 0) return;
            var x = new PhpFunctions();
            x.Load(Checks.Ask(php, "", PhpFunctions.DumpScript));
            A.True(x.Count > 500, "functions of this php: " + x.Count);
            A.True(x.Get("preg_match")!.Contains("&$matches"), x.Get("preg_match")!);
        }

        // ------------------------------------------------------------------ history, snippets, colours, git, macros

        [Test] static void History()
        {
            var p = "C:\\site\\a.php";
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            FileHistory.Add(p, new byte[] { 1 }, t);
            FileHistory.Add(p, new byte[] { 1 }, t.AddMinutes(1));
            FileHistory.Add(p.ToUpper(), new byte[] { 2, 3 }, t.AddMinutes(2));
            var l = FileHistory.List(p);
            A.Eq(2, l.Count);
            A.Eq("2,3", string.Join(",", FileHistory.Read(l[0])));
            A.Eq(t, l[1].Time);
            for (int i = 0; i < 80; i++) FileHistory.Add(p, new[] { (byte)i, (byte)9 }, t.AddHours(i + 1));
            A.Eq(60, FileHistory.List(p).Count);
            FileHistory.Add(p, new byte[] { 7, 7, 7 }, t.AddDays(200));
            A.Eq(5, FileHistory.List(p).Count);
        }

        [Test] static void SnippetFields()
        {
            Snippets.Load();
            var s = Snippets.Expand(Snippets.Get("php", "fore")!, "  ", "    ", "\r\n");
            A.Eq("foreach ($items as $item) {\r\n      \r\n  }", s.Text);
            A.Eq("items|item|", string.Join("|", s.Fields.Select(f => s.Text.Substring(f.start, f.len))));
            A.Eq("for ($i = 0; $i < count; $i++) {", Snippets.Expand(Snippets.Get("php", "for")!, "", "\t", "\n").Text.Split('\n')[0]);
            A.True(Snippets.Expand(Snippets.Get("php", "prep")!, "", "\t", "\n").Text.StartsWith("$stmt = $db->prepare("));
            A.Eq(null, Snippets.Get("php", "zzz"));
            A.True(Snippets.Get("ts", "log") != null && Snippets.Get("txt", "date") != null);
            foreach (var l in new[] { "php", "html", "js", "css", "sql" }) foreach (var w in Snippets.Words(l)) A.True(Snippets.Expand(Snippets.Get(l, w)!, "", "\t", "\n").Fields.Count > 0, w);
            File.WriteAllText(Snippets.FilePath, "{oops");
            A.Throws<FormatException>(Snippets.Load);
            A.True(Snippets.Get("php", "fore") != null, "the old list stays");
            File.Delete(Snippets.FilePath);
        }

        [Test] static void Colors()
        {
            string f(string s) => string.Join(" ", CssColors.Find(s).Select(c => s.Substring(c.start, c.len) + "=" + c.rgb.ToString("x6")));
            A.Eq("#d4453c=d4453c #fff=ffffff #11223344=112233 rgb(255, 0, 10)=ff000a rgba(1,2,3,.5)=010203 hsl(120, 100%, 50%)=00ff00", f("a { color: #d4453c; b: #fff; c: #11223344; d: rgb(255, 0, 10); e: rgba(1,2,3,.5); f: hsl(120, 100%, 50%) }"));
            A.Eq("", f("#header #add-x rgb(300,0,0)"));
            A.Eq("#0000ff80", CssColors.Replace("#ff000080", 0xff));
            A.Eq("#AABBCC", CssColors.Replace("#FFF", 0xaabbcc));
            A.Eq("rgba(0, 0, 255, .5)", CssColors.Replace("rgba(1,2,3, .5)", 0xff));
        }

        [Test] static void GitAnswers()
        {
            var s = GitStatus.Parse("## main...origin/main [ahead 2, behind 1]\0 M a.php\0M  папка/b.php\0R  new.php\0old.php\0?? x y.txt\0UU c.php\0 D d.php\0");
            A.Eq("main origin/main 2 1", s.Branch + " " + s.Upstream + " " + s.Ahead + " " + s.Behind);
            A.Eq("M:a.php M:папка/b.php:s R:new.php:s<old.php ?:x y.txt U:c.php:s D:d.php", string.Join(" ", s.Files.Select(f => f.State + ":" + f.Path + (f.Staged ? ":s" : "") + (f.From.Length > 0 ? "<" + f.From : ""))));
            A.Eq("main", GitStatus.Parse("## No commits yet on main\0").Branch);
            var d = Path.Combine(_tmp, "git");
            Directory.CreateDirectory(d);
            string git(string a) => Checks.Ask("git", "-C \"" + d + "\" -c user.name=Я -c user.email=a@b " + a, "");
            try { git("init -q -b main"); } catch (System.ComponentModel.Win32Exception) { return; }
            File.WriteAllText(Path.Combine(d, "a.txt"), "1\n2\n3\n4\n"); git("add ."); git("commit -q -m \"Первый коммит\"");
            git("mv a.txt b.txt"); git("commit -q -m two");
            var l = GitCommit.Parse(git("log --follow --name-only -z --format=" + GitCommit.Format + " -- b.txt"));
            A.Eq("two b.txt|Первый коммит a.txt", string.Join("|", l.Select(c => c.Subject + " " + c.Path)));
            A.Eq("Я", l[0].Author);
            A.True(Math.Abs((DateTime.UtcNow - l[0].Time).TotalMinutes) < 10);
        }

        [Test] static void MacroFile()
        {
            var m = new Dictionary<string, List<MacroStep>> { ["а"] = new List<MacroStep> { new MacroStep { Message = 2170, Text = "ж" }, new MacroStep { Command = "duplicate" }, new MacroStep { Message = 2300, W = 3 } } };
            Macros.Save(m);
            var r = Macros.Load()["а"];
            A.Eq("2170 0 ж |0 0  duplicate|2300 3  ", string.Join("|", r.Select(s => s.Message + " " + s.W + " " + s.Text + " " + s.Command)));
            A.True(r[1].Text == null);
        }

        // ------------------------------------------------------------------ Markdown

        static string Show(IEnumerable<MdBlock> b) => string.Join(" ", b.Select(x => x.Kind + (x.Level > 0 ? x.Level.ToString() : "") + (x.Checked != null ? (x.Checked.Value ? "[x]" : "[ ]") : "") + (x.Children.Count > 0 ? "(" + Show(x.Children) + ")" : "<" + x.Text.Replace("\n", "/") + ">")));
        static string Spans(string s) => string.Join("", Markdown.Inline(s).Select(x => (x.Bold ? "b" : "") + (x.Italic ? "i" : "") + (x.Code ? "c" : "") + (x.Strike ? "s" : "") + (x.Link.Length > 0 ? "@" + x.Link : "") + (x.Image.Length > 0 ? "!" + x.Image : "") + "{" + x.Text.Replace("\n", "/") + "}"));

        [Test] static void MarkdownBlocks()
        {
            A.Eq("Heading1<A> Paragraph<b/c> Heading2<D> Rule<>", Show(Markdown.Parse("# A #\nb\nc\n\nD\n---\n\n***")));
            A.Eq("List(Item(Paragraph<a> List(Item(Paragraph<b>))) Item[x](Paragraph<c>)) List1(Item(Paragraph<d>))", Show(Markdown.Parse("- a\n  - b\n- [x] c\n\n1. d")));
            A.Eq("Code<x/  y> Quote(Paragraph<q/r>)", Show(Markdown.Parse("```php\nx\n  y\n```\n> q\nr")));
            A.Eq("Table(Row(Cell<a> Cell<b>) Row(Cell<1> Cell<2|3>))", Show(Markdown.Parse("| a | b |\n|---|:-:|\n| 1 | 2\\|3 |")));
            A.Eq(3, Markdown.Parse("a\n\nb")[1].Line);
            foreach (var f in Directory.GetFiles(Root, "*.md")) A.True(Markdown.Parse(File.ReadAllText(f)).Count > 5, f);
            Markdown.Parse(string.Concat(Enumerable.Repeat("> - ", 200)) + "x");
        }

        [Test] static void MarkdownInline()
        {
            A.Eq("{a }b{b}{ }i{c}{ }c{d*e*}{ }s{f}", Spans("a **b** *c* `d*e*` ~~f~~"));
            A.Eq("@u{x }b@u{y}!i.png{alt}", Spans("[x **y**](u)![alt](i.png)"));
            A.Eq("{snake_case_name 2 * 3 * 4}", Spans("snake_case_name 2 * 3 * 4").Replace("}{", ""));
            A.Eq("{*a*}", Spans("\\*a\\*").Replace("}{", ""));
            A.Eq("{see }@https://a.bg/x_y{https://a.bg/x_y}{.}", Spans("see https://a.bg/x_y."));
            A.Eq("{a}{/}{b}", Spans("a  \nb"));
        }

        // ------------------------------------------------------------------ 3.0

        [Test] static void FuzzyFind()
        {
            var f = new[] { "admin/settings.php", "browse.php", "include/functions.php", "include/class_torrent.php", "details.php" };
            string g(string p) => Fuzzy.Find(f, p, x => x, 5).FirstOrDefault() ?? "-";
            A.Eq("browse.php", g("brw"));
            A.Eq("include/class_torrent.php", g("clto"));
            A.Eq("include/functions.php", g("funct"));
            A.Eq("-", g("xyz"));
            A.Eq("Сортировать", Fuzzy.Find(new[] { "Сохранить", "Сортировать" }, "cjhn", x => x, 5).First());
            A.Eq("Open", Fuzzy.Find(new[] { "Save", "Open" }, "щзут", x => x, 5).First());
            var at = new List<int>();
            A.True(Fuzzy.Score("gt", "get_torrents", at) != null);
            A.Eq("0,4", string.Join(",", at));
        }

        [Test] static void EmmetHtml()
        {
            string e(string a) => Emmet.Html(a) is string s ? Snippets.Expand(s, "", "  ", "|").Text : "-";
            A.Eq("<ul>|  <li class=\"item1\"></li>|  <li class=\"item2\"></li>|</ul>", e("ul>li.item$*2"));
            A.Eq("<div id=\"a\" class=\"b c\"></div>", e("#a.b.c"));
            A.Eq("<table>|  <tr>|    <td>1</td>|    <td></td>|  </tr>|</table>", e("table>.x".Replace(".x", "tr>td{1}+td")));
            A.Eq("<ul>|  <li class=\"x\"></li>|</ul>", e("ul>.x"));
            A.Eq("<a href=\"\">Текст</a>", e("a{Текст}"));
            A.Eq("<input type=\"password\" name=\"p\">", e("input:password[name=p]"));
            A.Eq("<div>|  <p></p>|</div>|<span></span>", e("div>p^span"));
            A.Eq("<dl>|  <dt></dt>|  <dd></dd>|  <dt></dt>|  <dd></dd>|</dl>", e("dl>(dt+dd)*2"));
            A.Eq("<img src=\"\" alt=\"\">", e("img"));
            foreach (var no in new[] { "hello", "a>", "(a", "a*", "x[", "привет", "a>b)", "", "li*999>li*999" }) A.Eq("-", e(no), no);
            A.Eq("ul>li", Emmet.Before("<b>ul>li"));
            A.Eq("a{x y}", Emmet.Before("  a{x y}"));
            A.Eq("li", Emmet.Before("text li"));
        }

        [Test] static void EmmetCss()
        {
            string c(string a) => Emmet.Css(a) is string s ? Snippets.Expand(s, "", "  ", "|").Text : "-";
            A.Eq("margin: 10px;", c("m10"));
            A.Eq("margin: 10px 20px auto;", c("m10-20-a"));
            A.Eq("margin-top: -5px;", c("mt-5"));
            A.Eq("width: 100%;", c("w100p"));
            A.Eq("font-size: 1.5em;", c("fz1.5"));
            A.Eq("line-height: 1.5;", c("lh1.5").Replace("em", ""));
            A.Eq("z-index: 10;", c("z10"));
            A.Eq("display: flex;", c("df"));
            A.Eq("color: #f00;", c("c#f00"));
            A.Eq("padding: 0;", c("p0"));
            A.Eq("-", c("color"));
        }

        [Test] static void TerminalScreen()
        {
            var reply = "";
            var t = new TermScreen(20, 5) { Reply = s => reply += s };
            t.Write("abc\r\n\x1b[31;1mКрасный\x1b[0m x\x1b]0;Заголовок\a");
            A.Eq("abc\nКрасный x", t.ScreenText());
            A.Eq("1 1", t.Line(1)[0].Fg + " " + t.Line(1)[0].Attr);
            A.Eq("Заголовок", t.Title);
            t.Write("\x1b[2J\x1b[H12345678901234567890ABC");
            A.Eq("12345678901234567890\nABC", t.ScreenText());
            t.Write("\x1b[1;1H\x1b[K\x1b[2;2HZ\x1b[6n\x1b[c");
            A.Eq("\nAZC", t.ScreenText());
            A.Eq("\x1b[2;3R\x1b[?1;2c", reply);
            t.Write("\x1b[2J\x1b[H1\r\n2\r\n3\r\n4\r\n5\r\n6\r\n7");
            A.Eq("3\n4\n5\n6\n7", t.ScreenText());
            A.Eq("1 2", t.Text(t.History - 2) + " " + t.Text(t.History - 1));
            t.Write("\x1b[?1049h\x1b[Hедитор\x1b[?25l");
            A.True(t.Alt && !t.CursorVisible && t.ScreenText() == "едитор");
            t.Write("\x1b[?1049l");
            A.Eq("3\n4\n5\n6\n7", t.ScreenText());
            t.Write("\x1b[2;4r\x1b[4;1H\nнов\x1b[r");
            A.Eq("3\n5\n6\nнов\n7", t.ScreenText());
            t.Write("\x1b[H\x1b[2L\x1b[38;2;1;2;3mх\x1b[48;5;200mу漢😀");
            A.Eq("ху漢😀\n\n3\n5\n6", t.ScreenText());
            A.Eq((1 << 24 | 0x010203) + " 200", t.Line(t.History)[0].Fg + " " + t.Line(t.History)[1].Bg);
            A.Eq(6, t.X);
            t.Resize(10, 3); t.Resize(30, 8);
            t.Write("\x1b[999;999H\x1b[999A\x1b[999P\x1b[999@\x1b[999X\x1b[999M\x1b[999S\x1b[0;0r");
            var rnd = new Random(1);
            var bits = new[] { "\x1b[", "\x1b]", "\x1b", ";", "?", "5", "12", "H", "J", "K", "m", "L", "r", "@", "漢", "a", "\n", "\r", "\b", "\t", "\a", "1049h", "1049l", "\uD83D" };
            for (int i = 0; i < 60000; i++) { t.Write(bits[rnd.Next(bits.Length)]); if (i % 500 == 0) t.Resize(rnd.Next(1, 60), rnd.Next(1, 30)); }
            A.True(t.Total >= t.Rows);
        }

        static string Renamed(string text, string mark, string name)
        {
            int pos = text.IndexOf(mark, StringComparison.Ordinal);
            var n = PhpName.At(text, pos + 1);
            if (n == null) return "-";
            var r = new System.Text.StringBuilder(text);
            foreach (var o in n.Find(text, "x").Where(o => !o.Doubt).Reverse()) r.Remove(o.Start, o.Length).Insert(o.Start, name);
            return r.ToString();
        }

        [Test] static void PhpRename()
        {
            A.Eq("<?php function f($b) { echo \"$b {$b}\"; return compact('b') + [$b]; } $a = 1;", Renamed("<?php function f($a) { echo \"$a {$a}\"; return compact('a') + [$a]; } $a = 1;", "$a", "b"));
            A.Eq("<?php $x = 1; $g = function ($y) use ($x) { $z = 2; return $x; }; $h = fn($q) => $x + $q; function k() { $z; $a; }".Replace("$x", "$n"),
                Renamed("<?php $x = 1; $g = function ($y) use ($x) { $z = 2; return $x; }; $h = fn($q) => $x + $q; function k() { $z; $a; }", "$x", "n"));
            A.Eq("<?php function k() { $a; } $a = 1; $f = fn($b) => $b;", Renamed("<?php function k() { $a; } $a = 1; $f = fn($a) => $a;", "$a) =>", "b"));
            A.Eq("<?php function go() {} go(); \\Ns\\go(); $o->load(); new load; class A { function load() {} } echo 'load';", Renamed("<?php function load() {} LOAD(); \\Ns\\load(); $o->load(); new load; class A { function load() {} } echo 'load';", "load", "go"));
            A.Eq("<?php class A { private $n; function name() { return $this->n . $name . self::$n; } }", Renamed("<?php class A { private $name; function name() { return $this->name . $name . self::$name; } }", "$name", "n"));
            A.Eq("<?php class B {} $x = new B; B::f(); function q(B $a): B {} $a instanceof B; A();", Renamed("<?php class A {} $x = new A; A::f(); function q(A $a): A {} $a instanceof A; A();", "A {", "B"));
            A.Eq("<?php $o->go(); function load() {} class A { function go() {} }", Renamed("<?php $o->load(); function load() {} class A { function load() {} }", "load", "go"));
            A.Eq("-", Renamed("<?php $this->x;", "$this", "a"));
            A.Eq("-", Renamed("<?php foreach ($a as $b) {}", "foreach", "a"));
            var c = PhpName.At("<?php function cmp($a) {} usort($x, 'cmp');", 16)!;
            A.Eq("False True", string.Join(" ", c.Find("<?php function cmp($a) {} usort($x, 'cmp');", "x").Select(o => o.Doubt)));
            A.True(PhpName.Good("имя_1") && !PhpName.Good("1a") && !PhpName.Good("a b"));
        }

        static string F(string lang, string s) => Formatter.Format(Languages.Get(lang), s, "  ", "\n");

        [Test] static void Format()
        {
            A.Eq("<?php\nif ($a == 1) {\n  f($a, $b);\n} else {\n  g([\n    1,\n    'x' => 2,\n  ]);\n}\n", F("php", "<?php\nif( $a==1 ){\nf($a,$b);\n}else{\ng([\n1,\n'x'=>2,\n]);\n}\n"));
            A.Eq("<?php\nswitch ($a) {\n  case 1:\n    f();\n    break;\n  default:\n    g();\n}", F("php", "<?php\nswitch($a){\ncase 1:\nf();\nbreak;\ndefault:\ng();\n}"));
            A.Eq("<?php\n$x = $db\n  ->a()\n  ->b();\nif ($a)\n  f();\ng();", F("php", "<?php\n$x = $db\n->a()\n    ->b();\nif ($a)\nf();\ng();"));
            A.Eq("<?php\nclass A\n{\n  /**\n   * x\n   */\n  function f()\n  {\n    $s = \"a\n  b\";\n    $h = <<<X\n  text\nX;\n    return 1;\n  }\n}", F("php", "<?php\nclass A\n{\n/**\n* x\n*/\nfunction f()\n{\n$s = \"a\n  b\";\n$h = <<<X\n  text\nX;\nreturn 1;\n}\n}"));
            A.Eq("<?php\nif ($a):\n  f();\nelse:\n  g();\nendif;\nh();", F("php", "<?php\nif ($a):\nf();\nelse:\ng();\nendif;\nh();"));
            A.Eq("<?php\nf(function ($x) {\n  return $x;\n}, 1);\ng();", F("php", "<?php\nf(function($x){\nreturn $x;\n}, 1);\ng();").Replace("function($x)", "function ($x)"));
            A.Eq("<?php\ndeclare(strict_types=1);\n$a = &$b;", F("php", "<?php\ndeclare(strict_types=1);\n$a=&$b;").Replace("=&", "= &"));
            A.Throws<FormatException>(() => F("php", "<?php if (1) {"));
            A.Eq("const a = `x\n  ${b}\n`;\nif (a) {\n  a\n    .b(/[{]/g, \"}\");\n}", F("js", "const a = `x\n  ${b}\n`;\nif(a){\na\n.b(/[{]/g, \"}\");\n}"));
            A.Eq("a,\nb:hover {\n  color: red;\n  background: url(x);\n}\n@media x {\n  c {\n    d: e;\n  }\n}", F("css", "a,\nb:hover{\ncolor: red;\nbackground: url(x);\n}\n@media x{\nc{\nd: e;\n}\n}"));
            A.Eq("{\n  \"a\": 1\n}", F("json", "{\"a\":1}"));
        }

        [Test] static void BlameAnswer()
        {
            var d = Path.Combine(_tmp, "blame");
            Directory.CreateDirectory(d);
            string git(string a, string i = "") => Checks.Ask("git", "-C \"" + d + "\" -c user.name=Вася -c user.email=a@b " + a, i);
            try { git("init -q -b main"); } catch (System.ComponentModel.Win32Exception) { return; }
            File.WriteAllText(Path.Combine(d, "a.txt"), "1\n2\n"); git("add ."); git("commit -q -m \"Первый\"");
            var b = BlameLine.Parse(git("blame --porcelain --contents - -- a.txt", "1\nновая\n2\n"));
            A.Eq("Первый False| True|Первый False", string.Join("|", b.Select(x => (x.Own ? "" : x.Subject) + " " + x.Own)));
            A.Eq("Вася", b[0].Author);
        }

        [Test] static void RealXdebug()
        {
            var php = Checks.Find("php", "");
            if (php.Length == 0 || !Checks.Ask(php, "-v", "").Contains("Xdebug")) { Console.WriteLine("     (no Xdebug here)"); return; }
            var f = Path.Combine(_tmp, "папка сайта");
            Directory.CreateDirectory(f);
            f = Path.Combine(f, "a b.php");
            File.WriteAllText(f, "<?php\nfunction sum(array $list, $name) {\n    $total = 0;\n    foreach ($list as $x) {\n        $total += $x;\n    }\n    return $total;\n}\n$r = sum([1, 2, 3], 'Имя \"x\"');\nthrow new RuntimeException('Беда');\n");
            var got = new System.Collections.Concurrent.BlockingCollection<string>();
            string next() => got.TryTake(out var s, 15000) ? s : "(nothing)";
            using (var d = new PhpDebugger(19003))
            {
                d.Breakpoints = () => new List<DebugBreak> { new DebugBreak { Path = f, Line = 5 }, new DebugBreak { Path = f, Line = 3, Log = "{$name}: {count($list)}, {$list}" }, new DebugBreak { Path = f, Line = 7, Condition = "$total == 100" } };
                d.Logged = (b, t) => got.Add(b.Line + " " + t);
                d.Stopped = (p, l, e) => got.Add(Path.GetFileName(p) + ":" + l + (e.Length > 0 ? " " + e : ""));
                d.Finished = () => got.Add("finished");
                var run = System.Threading.Tasks.Task.Run(() => Checks.Ask(php, "-d xdebug.mode=debug -d xdebug.start_with_request=yes -d xdebug.client_host=127.0.0.1 -d xdebug.client_port=19003 \"" + f + "\"", ""));
                A.Eq("3 Имя \"x\": 3, array(3) {0: 1, 1: 2, 2: 3}", next());                // written on the way, not stopped
                A.Eq("a b.php:5", next());
                var st = d.Stack().Result;
                A.Eq("sum:5 {main}:9", string.Join(" ", st.Select(x => x.Where + ":" + x.Line)));
                A.Eq(f, st[0].File);
                var v = d.Variables(0, 0).Result;
                A.Eq("$list=array(3) $name=\"Имя \"x\"\" $total=0 $x=1", string.Join(" ", v.OrderBy(x => x.Name).Select(x => x.Name + "=" + x.Show)));
                A.Eq("0=1 1=2 2=3", string.Join(" ", d.Property("$list", 0, 0).Result!.Items.Select(x => x.Name + "=" + x.Show)));
                A.Eq("42", d.Eval("$x + 41").Result.value!.Show);
                A.True(d.Eval("$x +").Result.value == null);
                d.Go("step_over").Wait();
                A.Eq("a b.php:5", next());                  // the next turn of the loop
                A.Eq("2", d.Eval("$x").Result.value!.Show);
                d.RemoveBreakpoint(f, 5).Wait();
                d.RemoveBreakpoint(f, 7).Wait();
                d.AddBreakpoint(new DebugBreak { Path = f, Line = 7, Condition = "$total == 6 && $name != ''" }).Wait();
                d.Go("run").Wait();
                A.Eq("a b.php:7", next());
                A.Eq("6", d.Variables(0, 0).Result.First(x => x.Name == "$total").Show);
                d.Go("run").Wait();
                A.Eq("a b.php:10 RuntimeException: Беда", next());
                d.Go("run").ContinueWith(_ => { }).Wait();
                A.True(next().Contains("Uncaught"));            // nobody catches it: once more, as an error
                d.Go("run").ContinueWith(_ => { }).Wait();
                A.Eq("finished", next());
                A.True(run.Wait(10000));
                A.True(!d.Active);
            }
            A.Eq("C:\\a b\\ж.php", PhpDebugger.PathOf(PhpDebugger.UriOf("C:\\a b\\ж.php")));
        }

        [Test] static void AiAnswers()
        {
            A.Eq("$x + 1;", AiClient.Trim("```php\n    return $x + 1;\n```", "function f() {\n    return ", "\n}"));
            A.Eq("foo();", AiClient.Trim("foo();\n}\n\nother", "a\n", "\n}\n\nother".Replace("}", "}end")).Split('\n')[0]);
            A.Eq("a();", AiClient.Trim("a();\nnext();", "", "\nnext();\nz"));
            A.True(AiClient.Near("http://127.0.0.1:8888/v1") && AiClient.Near("http://192.168.1.5:1/v1") && !AiClient.Near("https://api.example.com/v1") && !AiClient.Near("http://8.8.8.8/"));
            // a small server that answers like a local model
            var l = new System.Net.HttpListener();
            l.Prefixes.Add("http://127.0.0.1:18888/");
            l.Start();
            string seen = "";
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = l.GetContext();
                        seen = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd();
                        if (c.Request.Headers["Authorization"] != "Bearer k") { c.Response.StatusCode = 401; c.Response.Close(); continue; }
                        var t = c.Request.Url!.AbsolutePath == "/v1/models" ? "{\"data\":[{\"id\":\"qwen\"}]}"
                            : "data: {\"choices\":[{\"delta\":{\"content\":\"<think>hm\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"</think>При\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"вет\"}}]}\n\ndata: [DONE]\n\n";
                        var b = Encoding.UTF8.GetBytes(t);
                        c.Response.OutputStream.Write(b, 0, b.Length);
                        c.Response.Close();
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
            var a = new AiClient { Url = "http://127.0.0.1:18888/v1", Key = "k", Model = "qwen" };
            A.Eq("qwen", a.Models().Single());
            string parts = "";
            A.Eq("Привет", a.Chat("s", "вопрос", 10, 0, x => parts += x + "|", CancellationToken.None));
            A.Eq("При|вет|", parts);
            A.Eq("вопрос", (string)((JObj)Json.ParseObject(seen).Arr("messages")[1]!)["content"]!);
            a.Key = "";
            A.Throws<IOException>(() => a.Models());
            l.Stop();
        }

        // ------------------------------------------------------------------ 3.1

        [Test] static void MySql()
        {
            var ports = (Environment.GetEnvironmentVariable("ACN_MYSQL") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (ports.Length == 0) Console.WriteLine("     (no MySQL here)");
            foreach (var port in ports)
                foreach (var tls in new[] { false, true })
                    using (var c = new MySqlClient())
                    {
                        try { c.Connect("127.0.0.1", int.Parse(port), "acn", "па роль\"1", "", tls); }
                        catch (DbException ex) when (tls && ex.Message == Loc.T("db.noTls")) { continue; }
                        Console.WriteLine("     " + c.Version + (tls ? " TLS" : ""));
                        c.Query("DROP DATABASE IF EXISTS acn_test; CREATE DATABASE acn_test CHARACTER SET utf8mb4; USE acn_test", 0);
                        c.Query("CREATE TABLE t (id INT PRIMARY KEY AUTO_INCREMENT, name VARCHAR(200), data BLOB, price DECIMAL(8,2), at DATETIME NULL)", 0);
                        var nasty = "Жук 😀 'кавычки' \"two\" \\ back\r\nline\0zero %_";
                        var bin = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
                        var r = c.Query("INSERT INTO t (name, data, price) VALUES (" + SqlText.Value(nasty) + ", " + SqlText.Value(bin) + ", 12.50), (NULL, NULL, NULL)", 0)[0];
                        A.Eq("2 1", r.Affected + " " + r.LastId);
                        r = c.Query("SELECT * FROM t ORDER BY id", 100)[0];
                        A.Eq("id name data price at", string.Join(" ", r.Columns.Select(x => x.Name)));
                        A.Eq(nasty, (string)r.Rows[0][1]!);
                        A.True(((byte[])r.Rows[0][2]!).SequenceEqual(bin));
                        A.Eq("12.50", (string)r.Rows[0][3]!);
                        A.True(r.Rows[1][1] == null && r.Columns[0].Key && r.Columns[0].Number && !r.Columns[1].Binary);
                        A.Eq("t", r.EditTable(new[] { "id" }));
                        A.Eq("", c.Query("SELECT name FROM t", 9)[0].EditTable(new[] { "id" }));
                        A.Eq("", c.Query("SELECT a.*, b.id AS x FROM t a, t b", 9)[0].EditTable(new[] { "id" }));
                        var two = c.Query("SELECT 1; SELECT id FROM t", 1);
                        A.True(two.Count == 2 && two[1].Rows.Count == 1 && two[1].More);
                        var big = new string('я', 9000000);
                        c.Query("SET SESSION group_concat_max_len = 1000000", 0);
                        try { A.Eq(big.Length, ((string)c.Query("SELECT " + SqlText.Value(big), 1)[0].Rows[0][0]!).Length); } catch (DbException ex) when (ex.Code == 1153 || ex.Code == 2013) { c.Connect("127.0.0.1", int.Parse(port), "acn", "па роль\"1", "acn_test", tls); }
                        A.Eq(1064, A.Throws<DbException>(() => c.Query("SELEC 1", 1)).Code);
                        A.Eq("1", (string)c.Query("SELECT 1", 1)[0].Rows[0][0]!);
                        c.Query("SET sql_mode = 'NO_BACKSLASH_ESCAPES'", 0);
                        A.Eq("a\\'b", (string)c.Query("SELECT " + SqlText.Value("a\\'b", true), 1)[0].Rows[0][0]!);
                        c.Query("DROP DATABASE acn_test", 0);
                        A.Eq(1045, A.Throws<DbException>(() => new MySqlClient().Connect("127.0.0.1", int.Parse(port), "acn", "wrong", "", tls)).Code);
                    }
            A.Throws<DbException>(() => new MySqlClient().Connect("127.0.0.1", 1, "a", "", "", false, 3000));
        }

        // ------------------------------------------------------------------ 3.2: security, EXPLAIN, requests, keys

        /// <summary>tests/security.php: a line with "// 1 sql" must be found, the others must not.</summary>
        [Test] static void Security()
        {
            var text = File.ReadAllText(Path.Combine(Root, "tests/security.php")).Replace("\r", "");
            var sum = new SecuritySummary();
            PhpSecurity.Learn(text, sum);
            var two = new SecuritySummary();
            PhpSecurity.Learn(text, two, sum);
            var hits = PhpSecurity.Check(text, two);
            var lines = text.Split('\n');
            int line(int pos) => text.Take(pos).Count(c => c == '\n') + 1;
            var want = lines.Select((l, i) => (n: i + 1, m: Regex.Match(l, @"// \d+ (\w+)"))).Where(x => x.m.Success && !x.m.Value.Contains("14")).Select(x => x.n + " " + x.m.Groups[1].Value).Concat(new[] { "42 sql", "46 html", "47 html", "48 html" }).OrderBy(x => x).ToList();
            A.Eq(string.Join(", ", want), string.Join(", ", hits.Select(h => line(h.Start) + " " + h.Kind).OrderBy(x => x)));
            var one = hits.First(h => h.Kind == "quote");
            A.Eq("$_POST['name'] 5", one.From + " " + line(one.FromPos));
            A.True(one.Message.Contains("без кавычек"), one.Message);
            // MyBB: numbers by $clean_variables, templates, an array made safe in a loop
            string kinds(string php) => string.Join(" ", PhpSecurity.Check("<?php\n" + php, null).Select(h => h.Kind));
            A.Eq("", kinds("$db->simple_select('threads', '*', \"tid='{$mybb->input['tid']}'\");"));
            A.Eq("sql", kinds("$db->simple_select('threads', '*', \"subject='{$mybb->input['subject']}'\");"));
            A.Eq("", kinds("$a = $mybb->get_input('x', MyBB::INPUT_INT); $db->query(\"SELECT $a\");"));
            A.Eq("", kinds("$n = array('name' => $_POST['n'], 'b' => $_POST['b']); foreach ($n as $k => $v) { $n[$k] = $db->escape_string($v); } $db->insert_query('t', $n);"));
            A.Eq("", kinds("switch ($s = $_GET['s']) { } $o = $_GET['o']; switch ($o) { case 'a': $f = 1; break; default: $o = 'b'; } $db->query(\"SELECT * ORDER BY $o\");"));
            A.Eq("sql", kinds("$o = $_GET['o']; if ($x) { $o = 'b'; } $db->query(\"SELECT * ORDER BY $o\");"));
            A.Eq("", kinds("$u = $_POST; $row = $db->fetch_array($q); $row['x'] = $_GET['x']; $db->query(\"SELECT {$row['id']}\");"));
            foreach (var x in new[] { "<?php", "<?php if (", "<?php $a = [", "<?php function f($x) { return", "<?= ", "<?php foreach ($a as", "<?php \"{$a[\"", "<?php switch ($x) { default", "x" }) PhpSecurity.Check(x, null);
            for (int i = 0; i < text.Length; i += 7) PhpSecurity.Check(text.Substring(0, i), null);
        }

        /// <summary>What is safe is not reported, and the same code with the hole in it is.</summary>
        [Test] static void SecurityKnowsLists()
        {
            string kinds(string php)
            {
                php = "<?php\n" + php;
                SecuritySummary? known = null;
                for (int i = 0; i < 2; i++) { var now = new SecuritySummary(); PhpSecurity.Learn(php, now, known); known = now; }
                return string.Join(" ", PhpSecurity.Check(php, known).Select(h => h.Kind));
            }
            void both(string safe, string hole, string kind) { A.Eq("", kinds(safe), safe); A.Eq(kind, kinds(hole), hole); }
            const string ins = " $c = array_keys($i); $db->query(\"INSERT INTO t (\" . implode(',', $c) . \") VALUES (?)\", array_values($i));";
            both("$i = ['name' => $_POST['n'], 'x' => 1]; $i['y'] = $_POST['y'];" + ins, "$i = $_POST;" + ins, "sql");
            both("$i = array_merge(['name' => $_POST['n']], ['b' => $_POST['b']]);" + ins, "$i = array_merge(['name' => 1], $_POST);" + ins, "sql");
            both("$i = []; foreach (['a', 'b'] as $k) $i[$k] = $_POST[$k];" + ins, "$i = []; foreach ($_POST as $k => $v) $i[$k] = $v;" + ins, "sql");
            both("$i = ['a' => $_POST['a']];" + ins, "$i = [$_POST['a'] => 1];" + ins, "sql");
            both("$i = ['a' => $_POST['a']];" + ins, "$i = ['a' => $_POST['a']]; $db->query(\"SELECT \" . implode(',', $i));", "sql");
            const string q = " $db->query(\"SELECT * FROM t ORDER BY $s\");";
            both("$s = $_GET['s']; $s = isset(TYPES[$s]) ? $s : 'id';" + q, "$s = $_GET['s']; $s = isset($_GET['s']) ? $s : 'id';" + q, "sql");
            both("$s = isset(self::T[$_GET['s']]) ? $_GET['s'] : 'id';" + q, "$s = isset(self::T[$_GET['s']]) ? 'id' : $_GET['s'];" + q, "sql");
            both("$s = $_GET['s']; if (!isset($list[$s])) { $s = 'id'; }" + q, "$list = $_POST; $s = $_GET['s']; if (!isset($list[$s])) { $s = 'id'; }" + q, "sql");
            both("$s = $_GET['s']; if (isset($list[$s])) {" + q + " }", "$s = $_GET['s']; if (isset($seen[$s])) exit;" + q, "sql");
            both("$s = in_array($_GET['s'] ?? '', ['a', 'b'], true) ? (string)$_GET['s'] : 'a';" + q, "$s = in_array($_GET['z'] ?? '', ['a', 'b'], true) ? (string)$_GET['s'] : 'a';" + q, "sql");
            both("$s = in_array($mybb->get_input('s'), ['a']) ? $mybb->get_input('s') : 'a';" + q, "$s = in_array($mybb->get_input('z'), ['a']) ? $mybb->get_input('s') : 'a';" + q, "sql");
            both("function good($n) { return $n !== '' && preg_match('/^\\w+$/', $n); } $s = $_POST['s']; if (!good($s)) exit;" + q, "function good($n) { return $n !== '' && preg_match('/\\w+/', $n); } $s = $_POST['s']; if (!good($s)) exit;" + q, "sql");
            both("function only($n) { if (!in_array($n, FILES, true)) throw new X(); } $f = $_POST['f']; only($f); unlink($f);", "function only($n) { if (!in_array($n, FILES, true)) log_it(); } $f = $_POST['f']; only($f); unlink($f);", "path");
            both("$s = $_POST['s']; if (!$db->table_exists($db->escape_string($s))) exit;" + q, "$s = $_POST['s']; if (!$s) exit;" + q, "sql");
            const string w = "function w($x) { $w = ['1=1']; $p = []; if ($x) { $w[] = 'a = ?'; $p[] = $x; } return [implode(' AND ', $w), $p]; } ";
            both(w + "[$a, $p] = w($_GET['x']); $db->query(\"SELECT 1 WHERE $a\", $p);", w.Replace("'a = ?'", "\"a = '$x'\"") + "[$a, $p] = w($_GET['x']); $db->query(\"SELECT 1 WHERE $a\", $p);", "sql");
            both("$ok = preg_match('/^[a-z]+$/', $_GET['p']); if (!$ok) exit; echo $_GET['p'];", "$ok = preg_match('/[a-z]+/', $_GET['p']); if (!$ok) exit; echo $_GET['p'];", "html");
            const string h = " header('Location: ' . $u);";
            both("$u = $_GET['u']; if ($u[0] !== '/' || str_starts_with($u, '//')) $u = '/';" + h, "$u = $_GET['u']; if (!$u) $u = '/';" + h, "redirect");
            both("$u = $_GET['u']; if (!is_safe_url($u)) $u = '/';" + h, "$u = $_GET['u']; if (!str_starts_with($u, 'http')) $u = '/';" + h, "redirect");
            both("$u = 'a.php?' . http_build_query($_GET);" + h, "$u = $_GET['a'] . '?' . http_build_query($_GET);" + h, "redirect");
            both("move_uploaded_file($_FILES['f']['tmp_name'], 'a.jpg');", "move_uploaded_file($_FILES['f']['tmp_name'], 'up/' . $_FILES['f']['name']);", "path");
            const string cls = "class P { function parse_message($m, $o) { return $m; } } ";
            both(cls + "$o = ['allow_html'  =>  0]; echo $parser->parse_message($_POST['m'], $o);", cls + "$o = ['allow_html' => 1]; echo $parser->parse_message($_POST['m'], $o);", "html");
        }

        [Test] static void ExplainText()
        {
            var p = SqlExplain.Parse("SELECT a.x FROM db.`t 1` AS a LEFT JOIN u ON u.id = a.uid AND u.z = 1, w WHERE (a.cat = 5 AND visible=1) AND a.name LIKE 'x%' AND (a.k = 1 OR a.l = 2) AND a.size BETWEEN 1 AND 2 AND a.id IN (SELECT tid FROM inner1 WHERE q = 'a and b') GROUP BY a.x ORDER BY a.added DESC, a.id DESC LIMIT 5");
            A.Eq(2, p.Count);
            A.Eq("inner1 q=", p[0].Tables.Values.Single() + " " + p[0].Conds[0].Column + p[0].Conds[0].Kind);
            A.Eq("a:t 1 u:u w:w", string.Join(" ", p[1].Tables.Select(x => x.Key + ":" + x.Value)));
            A.Eq("id= uid= z= cat= visible= name< size< idin", string.Join(" ", p[1].Conds.Select(c => c.Column + c.Kind)));
            A.Eq("added True,id True", string.Join(",", p[1].Order.Select(o => o.column + " " + o.desc)));
            A.True(p[1].Or && p[1].Grouped);
            A.Eq("users email= usergroup", string.Join(" ", SqlExplain.Parse("UPDATE users SET usergroup = 2 WHERE email = 'x' ORDER BY usergroup").Select(s => s.Tables.Values.Single() + " " + s.Conds[0].Column + "= " + s.Order[0].column)));
            A.Eq("SELECT '?:a' , 1, 1, `a?`", SqlExplain.Fill("SELECT '?:a' , ?, :name_1, `a?`"));
            string php(string s) => SqlExplain.FromPhp("<?php\n" + s, 6 + s.IndexOf('^') );
            A.Eq("SELECT * FROM users WHERE uid='1' AND a=1", php("$q = $db->query(\"SELECT *^ FROM \".TABLE_PREFIX.\"users WHERE uid='{$mybb->user['uid']}' AND a=\" . intval($x));").Replace("^", ""));
            A.Eq("SELECT id FROM t LIMIT 1, 1", php("$s = 'SELECT id^ FROM t LIMIT ' . $a . ', ' . PER;").Replace("^", ""));
            A.Eq("", php("echo 'hel^lo';"));
        }

        [Test] static void ExplainServer()
        {
            foreach (var port in Servers())
                using (var c = Sql(port))
                {
                    c.Query("DROP DATABASE IF EXISTS acn_ex; CREATE DATABASE acn_ex; USE acn_ex; CREATE TABLE u (id INT PRIMARY KEY AUTO_INCREMENT, name VARCHAR(50), cat INT, added INT, KEY (name)); INSERT INTO u (name, cat, added) VALUES ('a', 1, 5), ('b', 2, 6), ('c', 3, 7), ('d', 4, 8)", 0);
                    for (int i = 0; i < 11; i++) c.Query("INSERT INTO u (name, cat, added) SELECT CONCAT(name, id), (cat * 7 + id) % 90, added + id FROM u", 0);
                    c.Query("ANALYZE TABLE u", 9);
                    var r = SqlExplain.Run(c, "SELECT * FROM u WHERE cat = ? ORDER BY added DESC LIMIT 20;");
                    A.Eq("2 cat,added", r.Level + " " + string.Join(",", r.Tips.Single().Columns));
                    c.Query(r.Tips[0].Sql, 0);
                    r = SqlExplain.Run(c, "SELECT * FROM u WHERE cat = 5 ORDER BY added DESC LIMIT 20");
                    A.Eq("0 0", r.Level + " " + r.Tips.Count);
                    r = SqlExplain.Run(c, "SELECT * FROM u WHERE name = 5");
                    A.True(r.Level == 2 && r.Tips.Count == 0 && r.Remarks.Single().Contains("текстовая"), string.Join("|", r.Remarks));
                    A.Eq(Loc.T("ex.const"), SqlExplain.Run(c, "SELECT * FROM u WHERE id = 5").Steps.Single().Text);
                    A.Throws<DbException>(() => SqlExplain.Run(c, "SELECT * FROM nothing"));
                    c.Query("DROP DATABASE acn_ex", 0);
                }
        }

        [Test] static void GrepOnServer()
        {
            if (Path.DirectorySeparatorChar == '\\') return;
            var d = Path.Combine(_tmp, "site it's");
            Directory.CreateDirectory(Path.Combine(d, "inc/.git"));
            void put(string n, byte[] b) => File.WriteAllBytes(Path.Combine(d, n), b);
            put("index.php", Encoding.UTF8.GetBytes("<?php\n\t$category = 'Привет'; // $1 a:b\nCategory\n"));
            put("inc/old.php", TextEnc.Get("windows-1251").Encode("<?php\r\n  $lang = 'Привет, $category';\r\n"));
            put("inc/.git/x.php", Encoding.UTF8.GetBytes("$category"));
            put("app.min.js", Encoding.UTF8.GetBytes(new string('x', 5000) + "$category\n"));
            put("pic.png", new byte[] { 0x89, 0, 1, (byte)'$', (byte)'c', (byte)'a', (byte)'t', (byte)'e', (byte)'g', (byte)'o', (byte)'r', (byte)'y' });
            string run(string text, string masks = "*.*", bool sub = true, bool cs = true, bool rx = false, bool word = false)
            {
                var q = new SearchQuery { Text = text, Case = cs, Regex = rx, Word = word };
                var i = new System.Diagnostics.ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true };
                i.ArgumentList.Add("-c"); i.ArgumentList.Add(Grep.Command(d, q, masks, sub));
                using (var p = System.Diagnostics.Process.Start(i)!)
                {
                    var m = new MemoryStream();
                    p.StandardOutput.BaseStream.CopyTo(m);
                    A.Eq("", p.StandardError.ReadToEnd());
                    return string.Join(" ", Grep.Parse(m.ToArray(), "/www", q.Build()).Select(h => h.Shown + ":" + h.Line + (h.MatchLength > 0 ? "=" + h.Text.Substring(h.Start, h.Length) : "")));
                }
            }
            A.Eq("app.min.js:1 inc/old.php:2=$category index.php:2=$category", run("$category"));
            A.Eq("inc/old.php:2=$category index.php:2=$category", run("$category", "*.php"));
            A.Eq("index.php:2=$category", run("$category", "*.php", false));
            A.Eq("inc/old.php:2=Привет index.php:2=Привет", run("Привет"));
            A.Eq("inc/old.php:2=Привет index.php:2=Привет", run("привет", "*.*", true, false));
            A.Eq("index.php:2=category index.php:3=Category", run("category", ".php", false, false, false, true));
            A.Eq("index.php:2=$1 a:b", run("\\$\\d\\s+a:b", "*.php", true, true, true));
            A.Eq("index.php:2=' index.php:2='", run("'", "index.php") + " " + run("'", "index.php"));
            A.Eq("", run("$(touch x)`id`"));
            A.Eq("inc/old.php:2=Прив\u0435т index.php:2=Прив\u0435т".Replace("inc/old.php:2=Привет ", ""), run("Прив[её]т", "*.php", true, true, true));
            A.True(!File.Exists(Path.Combine(d, "x")));
            A.Throws<ArgumentException>(() => Grep.Command("/", new SearchQuery { Text = "a\nb" }, "", true));
        }

        [Test] static void Http()
        {
            var c = new HttpCall { Url = "site.test/a.php?x=1#top", Params = "q=два слова & ещё\r\ninfo_hash=%12%AB%cd\nid[]=5\n\nflag" };
            A.Eq("http://site.test/a.php?x=1&q=%D0%B4%D0%B2%D0%B0%20%D1%81%D0%BB%D0%BE%D0%B2%D0%B0%20%26%20%D0%B5%D1%89%D1%91&info_hash=%12%AB%cd&id[]=5&flag", c.Address);
            var cut = HttpCall.Cut("http://a/b.php?q=%D0%B4%D0%B2%D0%B0+x&info_hash=%12%AB%CD&e=&z");
            A.Eq("http://a/b.php|q=два x|info_hash=%12%AB%CD|e=|z", cut.url + "|" + cut.query.Replace("\r\n", "|"));
            var back = HttpCall.FromJson(Json.ParseObject(Json.Write(c.ToJson())));
            A.Eq(c.Address, back.Address);
            // a small server of its own
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            l.Start();
            int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
            string got = "";
            HttpAnswer ask(HttpCall q, string answer, byte[]? body = null)
            {
                var t = System.Threading.Tasks.Task.Run(() =>
                {
                    using (var s = l.AcceptTcpClient())
                    {
                        var n = s.GetStream();
                        var b = new byte[65536]; int k = 0;
                        while (true)
                        {
                            k += n.Read(b, k, b.Length - k);
                            got = Encoding.UTF8.GetString(b, 0, k);
                            int h = got.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                            if (h < 0) continue;
                            var len = Regex.Match(got, @"Content-Length: (\d+)", RegexOptions.IgnoreCase);
                            if (!len.Success || k >= h + 4 + int.Parse(len.Groups[1].Value)) break;
                        }
                        body ??= new byte[0];
                        var a = Encoding.UTF8.GetBytes(answer.Replace("\n", "\r\n") + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n").Concat(body).ToArray();
                        n.Write(a, 0, a.Length);
                    }
                });
                q.Url = "http://127.0.0.1:" + port + q.Url;
                var r = q.Send(CancellationToken.None, 10000);
                t.Wait();
                return r;
            }
            var r1 = ask(new HttpCall { Method = "POST", Url = "/ajax.php", Params = "name=Жук\na=1", Cookies = "sid=1\nuid=5", Headers = "X-Requested-With: XMLHttpRequest\nUser-Agent: uTorrent/3.5" }, "HTTP/1.1 500 Oops\nContent-Type: application/json\nSet-Cookie: sid=2; path=/; expires=Wed, 01 Jan 2031 00:00:00 GMT\nSet-Cookie: uid=; Max-Age=0\nSet-Cookie: new=x", Encoding.UTF8.GetBytes("{\"a\":[1,2]}"));
            A.True(got.StartsWith("POST /ajax.php HTTP/1.1") && got.Contains("name=%D0%96%D1%83%D0%BA&a=1") && got.Contains("Cookie: sid=1; uid=5") && got.Contains("User-Agent: uTorrent/3.5") && got.Contains("X-Requested-With: XMLHttpRequest") && got.Contains("application/x-www-form-urlencoded"), got);
            A.Eq("500 Oops", r1.Status + " " + r1.Reason);
            A.True(r1.Text(out var lang).Contains("\n") && lang == "json", r1.Text(out _));
            A.Eq("sid=2|new=x", r1.Cookies("sid=1\nuid=5").Replace("\r\n", "|"));
            var peers = new byte[] { 10, 0, 0, 1, 0x1A, 0xE1, 127, 0, 0, 1, 0, 80 };
            var r2 = ask(new HttpCall { Url = "/announce.php?passkey=x", Params = "info_hash=%00%FF" }, "HTTP/1.1 200 OK\nContent-Type: text/plain", Encoding.ASCII.GetBytes("d8:intervali1800e5:peers12:").Concat(peers).Concat(Encoding.ASCII.GetBytes("e<br>")).ToArray());
            A.True(got.StartsWith("GET /announce.php?passkey=x&info_hash=%00%FF HTTP"), got);
            A.True(r2.Text(out _).Contains("interval: 1800") && r2.Text(out _).Contains("(2) 10.0.0.1:6881, 127.0.0.1:80") && r2.Text(out _).Contains("<br>"), r2.Text(out _));
            var r3 = ask(new HttpCall { Url = "/go", Headers = "Referer: http://x/" }, "HTTP/1.1 302 Found\nLocation: /login.php");
            A.Eq("302 /login.php", r3.Status + " " + r3.Header("location"));
            A.Throws<IOException>(() => new HttpCall { Url = "ftp://x" }.Send(CancellationToken.None));
            l.Stop();
            A.Throws<IOException>(() => new HttpCall { Url = "http://127.0.0.1:" + port }.Send(CancellationToken.None, 3000));
            A.Eq(null, Bencode.Show(Encoding.ASCII.GetBytes("define('x')")));
            A.Eq("{\n  failure reason: \"Нет\"\n}", Bencode.Show(Encoding.UTF8.GetBytes("d14:failure reason6:Нетe")));
        }

        [Test] static void Hotkeys()
        {
            foreach (var k in new[] { "Ctrl+N", "Ctrl+Shift+F", "Ctrl+Alt+C", "F3", "Shift+F12", "Alt+Left", "Ctrl+,", "Ctrl+`", "Ctrl+\\", "Alt+0", "Ctrl+Alt+Shift+F24", "Ctrl+Num5", "Ctrl+Enter", "Ctrl+=" }) { var (vk, m) = Hotkey.Parse(k); A.True(vk != 0, k); A.True(Hotkey.Same(k, Hotkey.Text(vk, m)), k + " " + Hotkey.Text(vk, m)); }
            A.Eq((0, 0), Hotkey.Parse("Ctrl+Num +"));
            A.Eq((0x7B, Hotkey.Shift), Hotkey.Parse("Shift+F12"));
            A.True(Hotkey.Same("Alt+Shift+F", "Shift+Alt+F") && !Hotkey.Same("", ""));
            A.Eq("||", Hotkey.Refuse('K', Hotkey.Ctrl) + "|" + Hotkey.Refuse(0x78, 0) + "|" + Hotkey.Refuse(0x26, Hotkey.Ctrl | Hotkey.Shift));
            A.Eq("keys.text keys.needCtrl keys.tabs keys.windows keys.notKey", string.Join(" ", Hotkey.Refuse('C', Hotkey.Ctrl), Hotkey.Refuse('C', Hotkey.Shift), Hotkey.Refuse('3', Hotkey.Ctrl), Hotkey.Refuse(0x09, Hotkey.Ctrl), Hotkey.Refuse(0x5B, 0)));
            // the commands of the program: no keys twice
            var used = Regex.Matches(File.ReadAllText(Path.Combine(Root, "src/Notepad/MainWindow.Commands.cs")), @"(?<![\w.])(?:Add|ed|sci)\(""(\w+)"", (?:Fa\.\w+|""""), ""([^""]+)""").Cast<Match>().Select(m => (id: m.Groups[1].Value, keys: m.Groups[2].Value.Replace(@"\\", @"\"))).Where(x => Hotkey.Parse(x.keys).vk != 0).ToList();
            A.True(used.Count > 60, used.Count + "");
            A.Eq("full,stepInto", string.Join(" ", used.GroupBy(x => Hotkey.Parse(x.keys)).Where(g => g.Count() > 1).Select(g => string.Join(",", g.Select(x => x.id)))));
        }

        // ------------------------------------------------------------------ a copy of a database

        static IEnumerable<string> Servers() => (Environment.GetEnvironmentVariable("ACN_MYSQL") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        static MySqlClient Sql(string port) { var c = new MySqlClient(); c.Connect("127.0.0.1", int.Parse(port), "acn", "па роль\"1", "", false); return c; }
        static string Cell(MySqlClient c, string q) => c.Query(q, 1)[0].Rows[0][0] as string ?? "NULL";

        [Test] static void SqlStreamCuts()
        {
            string cut(string s) { var q = new SqlStream(new MemoryStream(Encoding.UTF8.GetBytes(s))); var r = new List<string>(); for (byte[]? b; (b = q.Next()) != null;) r.Add(q.Line + ":" + Encoding.UTF8.GetString(b)); return string.Join("|", r); }
            A.Eq("2:SELECT 1|3:SELECT ';' -- x;\n, \"a;\\\"b\"|6:/*!40101 SET x=1 */", cut("-- hello; world\nSELECT 1;\n SELECT ';' -- x;\n, \"a;\\\"b\";\n# y;\n/*!40101 SET x=1 */;;"));
            A.Eq("2:CREATE TRIGGER a BEGIN x; y; END|4:SELECT `a;b`", cut("DELIMITER ;;\r\nCREATE TRIGGER a BEGIN x; y; END ;;\r\ndelimiter ;\r\nSELECT `a;b`"));
            A.Eq("1:'it''s;' x|1:b", cut("'it''s;' x;b;"));
            var big = new string('x', 300000);
            A.Eq("1:'" + big + "'|2:a", cut("'" + big + "';\na"));
            A.Eq("", cut(" \n-- nothing\n"));
        }

        [Test] static void DumpAndLoad()
        {
            foreach (var port in Servers())
                using (var c = Sql(port))
                {
                    c.Query("DROP DATABASE IF EXISTS `acn d``1`; DROP DATABASE IF EXISTS acn_d2; CREATE DATABASE `acn d``1` CHARACTER SET utf8mb4; CREATE DATABASE acn_d2 CHARACTER SET utf8mb4; USE `acn d``1`", 0);
                    c.Query("SET sql_mode = '', time_zone = '+03:00'", 0);
                    c.Query("CREATE TABLE a_peers (id INT AUTO_INCREMENT PRIMARY KEY, torrent INT NOT NULL, hash BINARY(20), raw BLOB, f FLOAT, d DOUBLE, p DECIMAL(20,6), flags BIT(10), at TIMESTAMP NULL, zero DATETIME NOT NULL DEFAULT '0000-00-00 00:00:00', e ENUM('да','нет'), s SET('a','b'), y YEAR, j JSON, g POINT, twice INT AS (torrent * 2) STORED, t1 LONGTEXT, FOREIGN KEY (torrent) REFERENCES `t 2` (id)) COMMENT 'Пиры; \\'x\\''".Replace(", FOREIGN KEY (torrent) REFERENCES `t 2` (id)", ""), 0);
                    c.Query("CREATE TABLE `t 2` (id INT PRIMARY KEY AUTO_INCREMENT, n VARCHAR(50) CHARACTER SET cp1251, KEY (n)); CREATE TABLE t3 (id INT, t INT, FOREIGN KEY (t) REFERENCES `t 2` (id)) ENGINE=InnoDB; CREATE TABLE cache (k INT)", 0);
                    c.Query("SET sql_mode = 'NO_AUTO_VALUE_ON_ZERO'", 0);
                    c.Query("INSERT INTO `t 2` VALUES (0, 'ноль'), (5, 'пять\\\\ \\'')", 0);
                    c.Query("INSERT INTO t3 VALUES (1, 5), (2, 0), (NULL, NULL); INSERT INTO cache VALUES (1), (2)", 0);
                    var bin = SqlText.Value(Enumerable.Range(0, 256).Select(i => (byte)i).ToArray());
                    c.Query("INSERT INTO a_peers (torrent, hash, raw, f, d, p, flags, at, zero, e, s, y, j, g, t1) VALUES (7, UNHEX('00010203040506070809FFFEFD27225C0A0D1A00'), " + bin + ", 1234567.891, 0.1, -12.5, b'1000000001', '2026-03-29 02:30:00', '0000-00-00', 'нет', 'a,b', 2026, '{\"x\": \"ж\\\\\\\"\"}', ST_GeomFromText('POINT(1.5 2)'), " + SqlText.Value("😀; -- не комментарий\n'\"\\\0\x1A") + "), (1, NULL, '', NULL, 1e300, NULL, NULL, NULL, '2026-01-01', NULL, '', NULL, NULL, NULL, '')", 0);
                    for (int i = 0; i < 3; i++) c.Query("INSERT INTO a_peers (torrent, raw, t1, d) SELECT torrent, RPAD('x', 40000, 'ab'), REPEAT('я', 9000), RAND() FROM a_peers", 0);
                    c.Query("CREATE VIEW a_view AS SELECT v.id, v.n FROM `t 2` v; CREATE VIEW `0 first` AS SELECT id AS `и``мя`, plus_one(id) AS x FROM a_view".Split(';')[0], 0);
                    c.Query("CREATE FUNCTION plus_one(a INT) RETURNS INT DETERMINISTIC NO SQL RETURN a + 1", 0);
                    c.Query("CREATE VIEW `0 first` AS SELECT id AS `и``мя`, plus_one(id) AS x FROM a_view", 0);
                    c.Query("CREATE PROCEDURE clean(IN d INT) BEGIN DELETE FROM cache WHERE k < d; /* ; */ SELECT 'a;b'; END", 0);
                    c.Query("CREATE TRIGGER t3_in BEFORE INSERT ON t3 FOR EACH ROW BEGIN IF NEW.id IS NULL THEN SET NEW.id = -1; END IF; END", 0);
                    c.Query("CREATE EVENT tidy ON SCHEDULE EVERY 1 DAY STARTS '2030-01-01 00:00:00' DO DELETE FROM cache", 0);
                    foreach (var name in new[] { "copy.sql", "copy.sql.gz" })
                    {
                        var f = Path.Combine(_tmp, name);
                        var d = new DbDump();
                        using (var o = Sql(port))
                        {
                            var l = DbDump.Tables(o, "acn d`1");
                            A.Eq("0 first a_peers a_view cache t 2 t3", string.Join(" ", l.Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal)));
                            l.First(x => x.Name == "cache").Data = false;
                            d.ToFile(o, "acn d`1", l, true, f, CancellationToken.None);
                        }
                        A.Eq("", string.Join(" ", d.Left));
                        A.Eq("6 21", d.TablesDone + " " + d.RowsDone);
                        c.Query("DROP DATABASE acn_d2; CREATE DATABASE acn_d2 CHARACTER SET utf8mb4", 0);
                        var r = new DbLoad(f);
                        r.Scan(CancellationToken.None);
                        A.Eq("True 0", r.Names + " " + r.Databases.Count);
                        A.True(r.Tables.Contains("t 2") && r.Tables.Contains("a_peers"), string.Join(" ", r.Tables));
                        using (var o = Sql(port)) r.Run(o, "acn_d2", true, false, CancellationToken.None);
                        c.Query("SET sql_mode = ''", 0);
                        foreach (var t in new[] { "a_peers", "t 2", "t3", "cache" })
                        {
                            A.Eq(Cell2(c, "SHOW CREATE TABLE `acn d``1`.`" + t + "`"), Cell2(c, "SHOW CREATE TABLE acn_d2.`" + t + "`"));
                            if (t != "cache") A.Eq(Digest(c, "`acn d``1`.`" + t + "`"), Digest(c, "acn_d2.`" + t + "`"), t);
                        }
                        A.Eq("0", Cell(c, "SELECT COUNT(*) FROM acn_d2.cache"));
                        A.Eq("6", Cell(c, "SELECT MAX(x) FROM acn_d2.`0 first`"));
                        A.Eq("1 2", Cell(c, "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = 'acn_d2'") + " " + Cell(c, "SELECT COUNT(*) FROM information_schema.ROUTINES WHERE ROUTINE_SCHEMA = 'acn_d2'"));
                        A.Eq("1", Cell(c, "SELECT COUNT(*) FROM information_schema.EVENTS WHERE EVENT_SCHEMA = 'acn_d2'"));
                        A.True(!File.Exists(f + ".part"));
                    }
                    // stopped in the middle: no file that looks whole
                    using (var o = Sql(port))
                    {
                        var stop = new CancellationTokenSource();
                        stop.Cancel();
                        A.Throws<OperationCanceledException>(() => new DbDump().ToFile(o, "acn d`1", DbDump.Tables(o, "acn d`1"), true, Path.Combine(_tmp, "half.sql"), stop.Token));
                        A.Eq(0, Directory.GetFiles(_tmp, "half*").Length);
                    }
                    // a file that chooses another database, has raw bytes, Windows letters, an error
                    File.WriteAllBytes(Path.Combine(_tmp, "old.sql"), new TextEncBytes().Add("CREATE DATABASE IF NOT EXISTS `acn_other`;\nUSE `acn_other`;\nDROP TABLE IF EXISTS old;\nCREATE TABLE old (n VARCHAR(50) CHARACTER SET utf8mb4, b VARBINARY(9));\nINSERT INTO old VALUES ('").Add(new byte[] { 0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2, 0x2C, 0x20, 0xEC, 0xE8, 0xF0 }).Add("', _binary '").Add(new byte[] { 0xFF, 1, 0xC0, 0x5C, 0x27 }).Add("');\nINSERT INTO nothing VALUES (1);\nINSERT INTO old VALUES ('x', 'y');\n").Bytes);
                    var b = new DbLoad(Path.Combine(_tmp, "old.sql"));
                    b.Scan(CancellationToken.None);
                    A.Eq("acn_other|old|cp1251", string.Join(",", b.Databases) + "|" + string.Join(",", b.Tables) + "|" + b.Charset);
                    using (var o = Sql(port)) A.True(A.Throws<DbException>(() => b.Run(o, "acn_d2", true, false, CancellationToken.None)).Message.Contains("6"));
                    b = new DbLoad(b.Path); b.Scan(CancellationToken.None);
                    using (var o = Sql(port)) b.Run(o, "acn_d2", true, true, CancellationToken.None);
                    A.Eq("1", b.Errors.Count.ToString());
                    A.Eq("Привет, мир FF01C027", Cell(c, "SELECT CONCAT(n, ' ', HEX(b)) FROM acn_d2.old LIMIT 1"));
                    A.Eq("2", Cell(c, "SELECT COUNT(*) FROM acn_d2.old"));
                    A.Eq("0", Cell(c, "SELECT COUNT(*) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = 'acn_other'"));
                    c.Query("DROP DATABASE `acn d``1`; DROP DATABASE acn_d2", 0);
                }
        }

        sealed class TextEncBytes { public byte[] Bytes = new byte[0]; public TextEncBytes Add(string s) => Add(Encoding.ASCII.GetBytes(s)); public TextEncBytes Add(byte[] b) { Bytes = Bytes.Concat(b).ToArray(); return this; } }
        static string Cell2(MySqlClient c, string q) => Regex.Replace((string)c.Query(q, 1)[0].Rows[0][1]!, @" AUTO_INCREMENT=\d+", "");
        static string Digest(MySqlClient c, string t) { var r = c.Query("SELECT * FROM " + t, 100000)[0]; return r.Rows.Count + " " + TextTools.Md5(string.Join("\n", r.Rows.Select(x => string.Join("|", x.Select(v => SqlText.Value(v)))))); }

        [Test] static void SqlParts()
        {
            string p(string s) => string.Join("|", SqlText.Split(s).Select(x => s.Substring(x.from, x.to - x.from)));
            A.Eq("select ';' a|update t set b = \"x;\"", p("select ';' a;\n\n update t set b = \"x;\" ; -- end;\n"));
            A.Eq("create procedure p() begin select 1; end|select 2", p("DELIMITER //\ncreate procedure p() begin select 1; end//\nDELIMITER ;\nselect 2;"));
            var q = "select 1;\nselect 2;\nselect 3";
            A.Eq("select 2", q.Substring(SqlText.At(q, 12)!.Value.from, 8));
            A.Eq("", SqlText.Danger("delete from t where id = 1"));
            A.True(SqlText.Danger("UPDATE t SET a = 'where'").Length > 0 && SqlText.Danger("/* x */ drop table t").Length > 0 && SqlText.Danger("delete from t").Length > 0);
            A.Eq("`a``b`", SqlText.Name("a`b"));
            var r = new DbResult { Columns = { new DbColumn { Name = "a", Field = "a" }, new DbColumn { Name = "b", Field = "b" } }, Rows = { new object?[] { "1;2", null } } };
            A.Eq("a;b\r\n\"1;2\";\r\n", SqlText.Csv(r));
            A.Eq("INSERT INTO `t` (`a`, `b`) VALUES ('1;2', NULL);\r\n", SqlText.Insert(r, "t", r.Rows, false));
        }

        static string Types(string text, params string[] others)
        {
            int pos = text.IndexOf('§');
            text = text.Remove(pos, 1);
            var php = new PhpFunctions();
            php.Load(File.ReadAllText(Path.Combine(Root, "data", "php-functions.txt")));
            var d = Path.Combine(_tmp, "types" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            for (int i = 0; i < others.Length; i++) File.WriteAllText(Path.Combine(d, "f" + i + ".php"), others[i]);
            var ix = new ProjectIndex();
            ix.Update(d, CancellationToken.None);
            var ty = ix.Types(PhpTypes.Scan(text, "x.php"), "x.php", php);
            var at = ty.At(text, pos);
            return at == null ? "-" : at.Value.cls + " " + string.Join(",", ty.Members(at.Value.cls).Where(m => m.Name.StartsWith(at.Value.word.TrimStart('$'), StringComparison.OrdinalIgnoreCase)).Select(m => m.Name).Take(6));
        }

        [Test] static void PhpMembers()
        {
            const string lib = "<?php\nnamespace App;\nabstract class Base { protected ?Db $db; public function log(string $x): void {} const MAX = 5; }\n/** @property int $magic */\nclass Torrent extends Base {\n  use Named;\n  private $files = [];\n  /** @var User */\n  public $owner;\n  public function __construct(private Db $base) { $this->cache = new Cache(); }\n  /** @return User|null */\n  public function user() {}\n  public static function find(int $id): ?static {}\n}\ntrait Named { public function title(): string {} }\nclass User { public string $name; function torrent(): Torrent {} }\nclass Db { function query($s): \\mysqli_result|bool {} }\nclass Cache { function get() {} }\n$db = new Db();\nfunction current_user(): User {}\n";
            A.Eq("Torrent magic,files,owner,__construct,base,cache", Types("<?php $t = new Torrent($x); $t->§", lib));
            A.Eq("User name", Types("<?php $t = new Torrent(); $t->user()->n§", lib));
            A.Eq("User name", Types("<?php $t->owner; function f(Torrent $t) { return $t->owner->n§", lib));
            A.Eq("Torrent user", Types("<?php $u = Torrent::find(5); if ($u) { $u->us§", lib));
            A.Eq("Torrent find", Types("<?php Torrent::f§", lib).Replace("files,", ""));
            A.Eq("mysqli_result fetch_assoc,fetch_array,fetch_all".Split(' ')[0], Types("<?php function x() { global $db; $r = $db->query('SELECT 1'); while ($a = $r->fetch_a§", lib).Split(' ')[0]);
            A.Eq("Db query", Types("<?php echo $db->q§", lib));
            A.Eq("-", Types("<?php function x() { $db->q§", lib));
            A.Eq("Db query", Types("<?php function x() { global $database; $database->q§", lib, "<?php function y(Db $database) {}"));
            A.Eq("User torrent", Types("<?php current_user()->t§", lib));
            A.Eq("Cache get", Types("<?php class My extends Torrent { function a() { $this->cache->g§ } }", lib));
            A.Eq("My own", Types("<?php class My extends Torrent { private $own; function a() { $this->ow§", lib).Replace(",owner", ""));
            A.Eq("Torrent title", Types("<?php class My extends Torrent { function a() { parent::ti§", lib));
            A.Eq("User name", Types("<?php (new Torrent)->user()?->n§", lib));
            A.Eq("mysqli prepare", Types("<?php function f(mysqli $d) { $d->prep§"));
            A.Eq("DateTime format", Types("<?php /** @var DateTime $q */ foreach ($a as $q) { echo $q->for§"));
            A.Eq("mysqli_stmt execute,execute_query".Split(',')[0], Types("<?php function f(mysqli $d) { $s = $d->prepare('x'); $s->exe§").Split(',')[0]);
            A.Eq("-", Types("<?php $a['x']->b§"));
            A.Eq("-", Types("<?php $unknown->b§"));
            A.Eq("RuntimeException getMessage".Split(' ')[0], Types("<?php try {} catch (RuntimeException $e) { $e->getM§").Split(' ')[0]);
        }

        [Test] static void SpellCheck()
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            Spelling.Load(Path.Combine(Root, "data", "spell"));
            Console.WriteLine("     loaded in " + w.ElapsedMilliseconds + " ms");
            foreach (var x in "раздача раздачами категория скачивающий Москва москвич елка ёлка переделать неправильный программистов проверяется файлы running translated unhappy cities wouldn't Torrent's books SQL HTTP fileName делаю".Split(' ')) A.True(Spelling.Good(x), x);
            foreach (var x in "раздочка котегория превет пограмма recieve teh seperate Teh".Split(' ')) A.True(!Spelling.Good(x), x);
            A.True(!Spelling.Good("cловарь"), "a Latin c");
            A.True(Spelling.Suggest("превет").Contains("привет"), string.Join(",", Spelling.Suggest("превет")));
            A.True(Spelling.Suggest("Recieve").Contains("Receive"), string.Join(",", Spelling.Suggest("Recieve")));
            string f(string t) => string.Join(" ", Spelling.Find(t, 0, t.Length).Select(x => t.Substring(x.start, x.len)));
            A.Eq("ошыбка", f("// ошыбка в get_usr() и $prce, см. http://exmple.com/abcd user@mial.ru config.jsn a.k.a xyzzy_1"));
        }

        [Test] static void DeployFolder()
        {
            var local = Path.Combine(_tmp, "deploy");
            foreach (var x in new[] { "inc", ".git", "node_modules/x" }) Directory.CreateDirectory(Path.Combine(local, x));
            foreach (var x in new[] { "a.php", "inc/b.php", "inc/c.php", ".git/config", "node_modules/x/y.js", "err.log" }) File.WriteAllText(Path.Combine(local, x), x);
            var r = new FakeRemote();
            r.F["/site/a.php"] = Encoding.UTF8.GetBytes("a.php");
            r.F["/site/inc/b.php"] = Encoding.UTF8.GetBytes("old!!!!!!");
            var d = Deploy.Load(local, "s1");
            d.Target("/site");
            string list(List<DeployItem> l) => string.Join(" ", l.OrderBy(x => x.Path).Select(x => x.Path + (x.New ? "+" : "") + (x.Foreign ? "!" : "")));
            var c = d.Compare(r, _ => { }, CancellationToken.None);
            A.Eq("inc/b.php inc/c.php+", list(c));
            var bak = Path.Combine(_tmp, "bak");
            foreach (var x in c) d.Send(r, x, bak);
            d.Save();
            A.Eq("old!!!!!!", File.ReadAllText(Path.Combine(bak, "inc", "b.php")));
            A.Eq("inc/b.php", Encoding.UTF8.GetString(r.F["/site/inc/b.php"]));
            d = Deploy.Load(local, "s1");
            A.Eq("", list(d.Compare(r, _ => { }, CancellationToken.None)));
            File.WriteAllText(Path.Combine(local, "a.php"), "new one");
            Directory.CreateDirectory(Path.Combine(local, "x/y"));
            File.WriteAllText(Path.Combine(local, "x/y/z.php"), "z");
            r.F["/site/a.php"] = Encoding.UTF8.GetBytes("changed there");
            c = d.Compare(r, _ => { }, CancellationToken.None);
            A.Eq("a.php! x/y/z.php+", list(c));
            foreach (var x in c) d.Send(r, x, bak);
            A.True(r.F.ContainsKey("/site/x/y/z.php") && r.D.Contains("/site/x/y"));
        }

        sealed class FakeRemote : IRemote
        {
            public Dictionary<string, byte[]> F = new Dictionary<string, byte[]>();
            public HashSet<string> D = new HashSet<string> { "/site", "/site/inc" };
            public void Connect() { }
            public bool Connected => true;
            public string Home => "/";
            RemoteItem It(string p) => new RemoteItem { Name = p.Substring(p.LastIndexOf('/') + 1), Path = p, Size = F[p].Length, Time = DateTime.MinValue };
            public List<RemoteItem> List(string dir) => D.Contains(dir) ? F.Keys.Where(k => RemoteSite.Parent(k) == dir).Select(It).ToList() : throw new RemoteException("no", 550);
            public RemoteItem? Stat(string p) => F.ContainsKey(p) ? It(p) : D.Contains(p) ? new RemoteItem { Path = p, Dir = true } : null;
            public byte[] Read(string p) => F[p];
            public byte[] ReadFrom(string p, long o) => F[p].Skip((int)o).ToArray();
            public void Write(string p, byte[] d) { if (!D.Contains(RemoteSite.Parent(p))) throw new RemoteException("no dir", 550); F[p] = d; }
            public void Rename(string a, string b) { }
            public void Delete(string p, bool d) { }
            public void MakeDir(string p) { if (!D.Contains(RemoteSite.Parent(p))) throw new RemoteException("no dir", 550); D.Add(p); }
            public void Dispose() { }
        }

        [Test] static void ErrorLog()
        {
            var l = LogLine.Parse("[20-Dec-2026 13:22:05 Europe/Sofia] PHP Warning:  Undefined variable $x in /home/me/site/inc/b.php on line 12");
            A.Eq("warning /home/me/site/inc/b.php 12 13:22", l.Level + " " + l.File + " " + l.Line + " " + l.Time?.ToString("HH:mm"));
            l = LogLine.Parse("PHP Fatal error:  Uncaught Error: Call to undefined function a() in C:\\xampp\\htdocs\\a.php:7");
            A.Eq("error C:\\xampp\\htdocs\\a.php 7", l.Level + " " + l.File + " " + l.Line);
            l = LogLine.Parse("[Sun Dec 20 13:22:05.123456 2026] [php:error] [pid 12] [client 1.2.3.4:5] PHP Fatal error:  x in /var/www/q w.php on line 3");
            A.Eq("error /var/www/q w.php 3", l.Level + " " + l.File + " " + l.Line);
            A.Eq("2026", l.Time?.Year.ToString() ?? "-");
            A.Eq("/a/b.php 9", LogLine.Parse("#0 /a/b.php(9): f()").File + " " + LogLine.Parse("#0 /a/b.php(9): f()").Line);
            A.Eq("", LogLine.Parse("hello").File);
            var all = new List<LogLine>();
            for (int i = 0; i < 3; i++) LogLine.Add(all, LogLine.Parse("[20-Dec-2026 13:22:0" + i + " UTC] same"));
            A.Eq("1 3", all.Count + " " + all[0].Times);
            var d = Path.Combine(_tmp, "logsite");
            Directory.CreateDirectory(Path.Combine(d, "inc"));
            File.WriteAllText(Path.Combine(d, "inc", "b.php"), "");
            A.Eq(Path.Combine(d, "inc", "b.php"), LogLine.Find("/home/me/site/inc/b.php", d));
            A.Eq("", LogLine.Find("/home/me/../../b.php", d));
        }

        [Test] static void GitConflicts()
        {
            var t = "a\r\n<<<<<<< HEAD\r\nmine\r\n=======\r\ntheirs\r\n>>>>>>> dev\r\nb\r\n<<<<<<< x\r\n||||||| base\r\nold\r\n=======\r\nnew\r\n>>>>>>> y";
            var c = Conflict.Find(t);
            A.Eq(2, c.Count);
            A.Eq("HEAD mine|theirs|dev 2", c[0].OurName + " " + c[0].Ours.Trim() + "|" + c[0].Theirs.Trim() + "|" + c[0].TheirName + " " + c[0].Line);
            A.Eq("|new", c[1].Ours + "|" + c[1].Theirs.Trim());
            foreach (var x in ((IEnumerable<Conflict>)c).Reverse()) t = t.Substring(0, x.Start) + x.Result(x.Line == 2 ? "both" : "theirs") + t.Substring(x.End);
            A.Eq("a\r\nmine\r\ntheirs\r\nb\r\nnew\r\n", t);
            A.Eq(0, Conflict.Find("=======\n<<<<<<< \nx").Count);
        }

        [Test] static void LanguageFiles()
        {
            var a = LangFiles.Read("<?php\n$l['hello'] = 'Hello, {1}!';\n$l['bye'] = \"Bye \" . $x . \"!\";\n$l['only'] = 'Only here';\n$l['a']['b'] = 'x';\n$l['same'] = 'The same text';\n$l['e'] = 'E';", false);
            A.Eq("hello=2 bye=3 only=4 a.b=5 same=6 e=7", string.Join(" ", a.Select(x => x.Key + "=" + x.Value.line)));
            var b = LangFiles.Read("<?php $l['hello'] = 'Привет!'; $l['bye'] = 'Пока'; $l['a']['b'] = 'й'; $l['same'] = 'The same text'; $l['e'] = ''; $l['x'] = 'лишнее';", false);
            A.Eq("hello:holes only:missing same:same e:empty x:extra", string.Join(" ", LangFiles.Compare("f", a, b).Select(p => p.Key + ":" + p.Kind)));
            A.Eq("a.b=1 a.c=2 d=3", string.Join(" ", LangFiles.Read("<?php return ['a' => ['b' => '1', 'c' => '2'], 'd' => '3'];", false).Select(x => x.Key + "=" + x.Value.value)));
            A.Eq("a.b=1 d=3", string.Join(" ", LangFiles.Read("<?php return array('a' => array('b' => '1'), 'd' => '3');", false).Select(x => x.Key + "=" + x.Value.value)));
            A.Eq("A_B=x", string.Join(" ", LangFiles.Read("<?php define('A_B', 'x');", false).Select(x => x.Key + "=" + x.Value.value)));
            A.Eq("a.b=1", string.Join(" ", LangFiles.Read("{\"a\":{\"b\":\"1\"}}", true).Select(x => x.Key + "=" + x.Value.value)));
        }

        [Test] static void TodoList()
        {
            var l = Todo.Find("<?php\n// TODO: убрать\n$todo = 1; # FIXME сломано\n/* HACK */ \n$x = 'TODO list';\n", "a.php");
            A.Eq("2 TODO  убрать|3 FIXME  сломано|4 HACK", string.Join("|", l.Select(x => x.Line + " " + x.Text)));
        }

        [Test] static void RegexTry()
        {
            A.Eq("a/b iu", RegexLab.Cut("~a/b~iu").pattern + " " + RegexLab.Cut("~a/b~iu").flags);
            A.Eq("'/a\\\\d\\'/i'".Replace("\\\\", "\\\\"), RegexLab.PhpString("a\\d'", "i"));
            var t = "Жук 12, кот 345";
            var h = RegexLab.Net("(?<w>\\w+) (\\d+)", "", t);
            A.Eq("Жук 12|кот 345", string.Join("|", h.Select(x => t.Substring(x.Start, x.Length))));
            var php = Checks.Find("php", "");
            if (php.Length == 0) return;
            var p = RegexLab.Php(php, "(?<w>\\w+) (\\d+)(x)?", "u", t, "$2");
            A.Eq("Жук 12|кот 345", string.Join("|", p.hits.Select(x => t.Substring(x.Start, x.Length))));
            A.Eq("w:Жук:0 2:12:4", string.Join(" ", p.hits[0].Groups.Where(g => g.start >= 0).Select(g => g.name + ":" + g.text + ":" + g.start)));
            A.Eq("12, 345", p.replaced!);
            A.True(A.Throws<FormatException>(() => RegexLab.Php(php, "(a", "", "a", null)).Message.Contains("parenthes"));
        }

        // ------------------------------------------------------------------ servers

        [Test] static void ServerLists()
        {
            var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
            string l(string s) { var i = FtpRemote.ParseList(s, now); return i == null ? "-" : (i.Dir ? "d " : i.Link ? "l " : "f ") + i.Name + " " + i.Size + " " + i.Time.ToString("yyyy-MM-dd HH:mm"); }
            A.Eq("d public html 4096 2026-12-18 21:45", l("drwxr-xr-x   5 user group     4096 Dec 18 21:45 public html"));
            A.Eq("f a.php 120 2025-12-25 01:00", l("-rw-r--r-- 1 user group 120 Dec 25 01:00 a.php"));
            A.Eq("f a.php 120 2024-02-29 00:00", l("-rw-r--r--. 1 1000 1000 120 Feb 29 2024 a.php"));
            A.Eq("l www 7 2026-01-02 00:00", l("lrwxrwxrwx 1 u g 7 Jan  2 2026 www -> /var/www"));
            A.Eq("-", l("total 12"));
            A.True(l("12-18-26  09:45PM       <DIR>          My Folder").StartsWith("d My Folder -1"));
            var m = FtpRemote.ParseMlsd("type=file;size=12;modify=20261220101112.5;unix.mode=0644; файл 1.php")!;
            A.Eq("файл 1.php 12 2026-12-20 10:11:12", m.Name + " " + m.Size + " " + m.Time.ToString("yyyy-MM-dd HH:mm:ss"));
            A.Eq(null, FtpRemote.ParseMlsd("type=cdir;modify=20261220101112; ."));
        }

        [Test] static void ServerPaths()
        {
            var s = new RemoteSite { Id = "a1" };
            var root = Path.Combine(AppPaths.DataDir, "servers", "a1");
            foreach (var p in new[] { "/a/../../../x.php", "/..\\..\\x", "/con", "/a:b|c?.php", "//x/./y" })
                A.True(Path.GetFullPath(s.LocalCopy(p)).StartsWith(root + Path.DirectorySeparatorChar), p + " → " + s.LocalCopy(p));
            A.Eq(Path.Combine(root, "var", "www", "index.php"), s.LocalCopy("/var/www/index.php"));
            A.Eq("/", RemoteSite.Parent("/a"));
            A.Eq("/a", RemoteSite.Parent("/a/b"));
            A.Eq("/a", RemoteSite.Join("/", "a"));
            RemoteSite.Save(new List<RemoteSite> { new RemoteSite { Id = "1", Host = "h", Port = 2222, Secret = "x", Trusted = "t" } });
            A.Eq("1 h 2222 x t /", RemoteSite.Load().Select(r => $"{r.Id} {r.Host} {r.Port} {r.Secret} {r.Trusted} {r.Folder}").Single());
        }

        /// <summary>tests/ftp_server.py runs beside the tests: ACN_FTP=port, ACN_FTPS=port.</summary>
        [Test] static void RealFtp()
        {
            foreach (var kind in new[] { "ftp", "ftps" })
            {
                if (!int.TryParse(Environment.GetEnvironmentVariable("ACN_" + kind.ToUpperInvariant()), out var port)) { Console.WriteLine("     (no " + kind + " server here)"); continue; }
                var site = new RemoteSite { Id = "t", Protocol = kind, Host = "localhost", Port = port, User = "user" };
                int asked = 0;
                A.Throws<RemoteException>(() => new FtpRemote(site, "wrong", (p, e) => true).Connect());
                if (kind == "ftps") A.Throws<RemoteException>(() => new FtpRemote(site, "пароль1", (p, e) => false).Connect());
                using (var c = new FtpRemote(site, "пароль1", (p, e) => { asked++; site.Trusted = p; return true; }))
                {
                    c.Connect();
                    A.Eq(kind == "ftps" ? 1 : 0, asked, "the certificate is asked about once");
                    c.MakeDir("/папка с пробелом");
                    var f = "/папка с пробелом/файл.php";
                    var data = Enumerable.Range(0, 300000).Select(i => (byte)i).ToArray();
                    c.Write(f, data);
                    A.True(c.Read(f).SequenceEqual(data), "the same bytes");
                    A.True(c.ReadFrom(f, 5).SequenceEqual(data.Skip(5)), "from the 5th byte");
                    c.Write(f, new byte[] { 1, 2, 3 });
                    A.Eq(3L, c.Stat(f)!.Size, "overwritten with a shorter one");
                    A.True(Math.Abs((c.Stat(f)!.Time - DateTime.UtcNow).TotalMinutes) < 2, "time " + c.Stat(f)!.Time);
                    A.Eq("файл.php", c.List("/папка с пробелом").Single().Name);
                    A.True(c.List("/").Any(i => i.Dir && i.Name == "папка с пробелом"));
                    A.Eq(null, c.Stat("/нет.php"));
                    A.Throws<RemoteException>(() => c.Read("/нет.php"));
                    A.Throws<RemoteException>(() => c.Delete("/a\r\nDELE b", false));
                    c.Rename(f, "/b.php");
                    c.Delete("/b.php", false);
                    c.Delete("/папка с пробелом", true);
                    A.Eq(0, c.List("/").Count);
                    A.Eq(kind == "ftps" ? 1 : 0, asked, "not asked again");
                }
            }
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
            var used = Regex.Matches(code, @"(?:Loc\.(?:T|Plural)|Sub|Head|Check|Choice|check|add|row|Ask)\(\s*""([a-z]+\.[^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).Where(k => !k.EndsWith(".")).ToList();
            used.AddRange(Regex.Matches(code, @"(?<![\w.])(?:Add|ed|sci)\(""(\w+)"", (?:Fa\.\w+|""""), """).Cast<Match>().Select(m => "cmd." + m.Groups[1].Value));
            used.AddRange(Regex.Matches(code, @"(?:tool|Button)\(Fa\.\w+, ""(\w+\.\w+)""").Cast<Match>().Select(m => m.Groups[1].Value));
            used.AddRange(Regex.Matches(code, @"Button\(Fa\.\w+, ""(\w+\.\w+)""").Cast<Match>().Select(m => m.Groups[1].Value + "Tip"));
            used.AddRange(Regex.Matches(code, @"head\(""(\w+\.\w+)""").Cast<Match>().Select(m => m.Groups[1].Value));
            used.AddRange("MADRNU".Select(c => "git.state" + c));
            used.AddRange(Regex.Matches(code, @"\? ""([a-z]+\.\w+)"" : ""([a-z]+\.\w+)""").Cast<Match>().SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value }));
            var rail = new[] { "git.state", "x.js", "x.php", "key", "folder", "search", "outline", "marks" };
            used.AddRange(Regex.Matches(File.ReadAllText(Path.Combine(Root, "src/Core/Json.cs")), @"Error\(""(\w+)""\)").Cast<Match>().Select(m => "json." + m.Groups[1].Value));
            used = used.Where(k => k != "json.").ToList();
            A.Eq("", string.Join(" ", used.Distinct().Where(k => !keys.ContainsKey(k) && !rail.Contains(k))), "texts that do not exist");
            A.True(used.Count(k => k.StartsWith("cmd.")) > 70, "commands found: " + used.Count(k => k.StartsWith("cmd.")));
            A.Eq("1 строка", Loc.Plural("st.lineCount", 1));
            A.Eq("12 строк", Loc.Plural("st.lineCount", 12));
            A.Eq("43 строки", Loc.Plural("st.lineCount", 43));
        }

        /// <summary>Every type that the installer registers has its icon, and the installer takes the list.</summary>
        [Test] static void FileTypeIcons()
        {
            var iss = File.ReadAllText(Path.Combine(Root, "setup-types.iss"));
            var ids = Regex.Matches(iss, @"\\icons\\(\w+)\.ico").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            A.True(ids.Count >= 20, ids.Count + "");
            foreach (var id in ids)
            {
                var f = Path.Combine(Root, "assets/files", id + ".ico");
                A.True(File.Exists(f), f);
                var b = File.ReadAllBytes(f);
                A.True(b[2] == 1 && b[4] >= 6, id + ": an icon with its sizes");
                A.True(iss.Contains("ru.Type_" + id + "=") && iss.Contains("en.Type_" + id + "="), id);
            }
            var exts = Regex.Matches(iss, @"Classes\\\.([\w]+)\\OpenWithProgids.*Tasks: fileassoc").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            A.Eq(exts.Count, exts.Distinct().Count());
            // a double click on .bat and .cmd must go on running them
            A.True(!exts.Contains("bat") && !exts.Contains("cmd") && !iss.Contains("ArtCoreNotepad.bat\"; Flags: uninsdeletekey"), "bat");
            A.True(iss.Contains(@"SystemFileAssociations\.bat\shell\ArtCoreNotepad.edit") && iss.Contains(@"SystemFileAssociations\.cmd\shell\ArtCoreNotepad.edit"), "Edit with");
            // what the program itself colours, it also takes from Explorer
            foreach (var e in new[] { "php", "js", "css", "html", "sql", "json", "txt", "md", "htaccess" }) A.True(exts.Contains(e), e);
            var setup = File.ReadAllText(Path.Combine(Root, "setup.iss"));
            A.True(setup.Contains("#include \"setup-types.iss\"") && setup.Contains(@"assets\files\*.ico"), "setup.iss");
        }

        static DbSchema Schema()
        {
            var s = new DbSchema { Database = "tracker" };
            s.Tables["mybb_users"] = new List<string> { "uid", "username", "email", "uploaded" };
            s.Tables["mybb_torrents"] = new List<string> { "tid", "name", "seeders", "leechers", "owner" };
            s.Tables["mybb_posts"] = new List<string> { "pid", "uid", "message" };
            s.Tables["mybb_threads"] = new List<string> { "tid", "subject" };
            s.Tables["peers"] = new List<string> { "ip", "port" };
            s.FindPrefix();
            return s;
        }

        static List<string> SqlAt(string code, DbSchema db)
        {
            int pos = code.IndexOf('|');
            code = code.Remove(pos, 1);
            var spot = code.StartsWith("<?") ? SqlComplete.InPhp(code, pos) : SqlComplete.InSql(code, pos);
            return spot == null ? new List<string>() : SqlComplete.Offer(spot, db);
        }

        [Test] static void SqlNamesFromTheDatabase()
        {
            var db = Schema();
            A.Eq("mybb_", db.Prefix);
            string j(string c) => string.Join(",", SqlAt(c, db));
            A.Eq("mybb_posts,mybb_threads,mybb_torrents,mybb_users,peers", j("SELECT * FROM |"));
            A.Eq("mybb_torrents", j("SELECT * FROM mybb_to|"));
            A.Eq("email,uid,uploaded,username", j("SELECT u.| FROM mybb_users u"));
            A.Eq("seeders", j("SELECT t.se| FROM mybb_torrents AS t JOIN mybb_users u ON u.uid = t.owner"));
            A.Eq("uid,uploaded,username", j("SELECT * FROM mybb_users WHERE u|"));
            A.Eq("uid,uploaded,username", j("SELECT * FROM mybb_users u, mybb_posts p WHERE p.uid = u.u|"));
            A.Eq("", j("SELECT * FROM mybb_users WHERE name = 'u|"));
            A.Eq("", j("SELECT * FROM mybb_users LIMIT |"));
            A.Eq("ip,port", j("INSERT INTO peers (|"));
            A.Eq("port", j("INSERT INTO peers (ip, p|"));
            A.Eq("ip,port", j("UPDATE peers SET |"));
            // the statement of a .sql file around the cursor
            A.Eq("ip,port", j("SELECT 1;\nSELECT | FROM peers;\nSELECT * FROM mybb_users;"));
            // in PHP
            A.Eq("mybb_posts,mybb_threads,mybb_torrents,mybb_users,peers", j("<?php $q = $db->query(\"SELECT * FROM |\");"));
            A.Eq("email,uid,uploaded,username", j("<?php $r = mysqli_query($c, 'SELECT u.| FROM mybb_users u WHERE u.uid = ' . (int)$id);"));
            // MyBB: TABLE_PREFIX."users"
            A.Eq("posts,threads,torrents,users", j("<?php $q = $db->query(\"SELECT * FROM \".TABLE_PREFIX.\"|\");"));
            A.Eq("users", j("<?php $q = $db->query(\"SELECT * FROM \".TABLE_PREFIX.\"us|\");"));
            A.Eq("email,uid,uploaded,username", j("<?php $q = $db->query(\"SELECT u.| FROM \".TABLE_PREFIX.\"users u\");"));
            A.Eq("users", j("<?php $q = $db->query(\"SELECT * FROM {$db->table_prefix}us|\");"));
            A.Eq("torrents", j("<?php $q = $db->simple_select(\"tor|\", \"*\");"));
            A.Eq("seeders", j("<?php $q = $db->simple_select(\"torrents\", \"tid, se|\");"));
            // a string that is not a query
            A.Eq("", j("<?php echo \"Select from |\";"));
            A.Eq("", j("<?php $q = \"SELECT * FROM users\"; $x = 'u|';"));
        }

        [Test] static void PhpDeeperCheck()
        {
            var php = new PhpFunctions();
            php.Load(File.ReadAllText(Path.Combine(Root, "data/php-functions.txt")));
            List<string> un(string code) => PhpVars.Check(code, php, undefined: false).Select(p => p.Message).ToList();
            A.Eq(1, un("<?php function f() { $a = 1; $b = 2; return $b; }").Count);
            A.True(un("<?php function f() { $a = 1; $b = 2; return $b; }")[0].Contains("$a"));
            // what is not reported
            A.Eq(0, un("<?php function f($p) { $p = 1; }").Count, "a parameter");
            A.Eq(0, un("<?php function f($l) { foreach ($l as $k => $v) { echo 1; } }").Count, "foreach");
            A.Eq(0, un("<?php function f() { global $g; $g = 1; }").Count, "global");
            A.Eq(0, un("<?php function f() { static $n = 0; $n = 1; }").Count, "static");
            A.Eq(0, un("<?php function f() { $a = 1; $b = 2; return compact('a', 'b'); }").Count, "compact");
            A.Eq(0, un("<?php function f() { $a = 1; echo \"x {$a} y\"; }").Count, "in a string");
            A.Eq(0, un("<?php function f() { $a = 1; include 'x.php'; }").Count, "include");
            A.Eq(0, un("<?php function f() { $t = 0; $g = function () use (&$t) { $t = 5; }; $g(); return $t; }").Count, "use by reference");
            A.Eq(0, un("<?php function f() { $i = 0; $i++; }").Count, "++");
            A.Eq(0, un("<?php function f() { $a = []; $r = &$a; $r = 1; return $a; }").Count, "a reference");
            A.Eq(0, un("<?php function f() { $a = null; $a ??= 1; }").Count, "??=");
            A.Eq(0, un("<?php $top = 1;").Count, "outside a function");
            A.Eq(0, un("<?php function f() { try { x(); } catch (Exception $e) { } }").Count, "catch");
            A.Eq(1, un("<?php function f() { $x = 1; $x = 2; }").Count, "only once");
            A.Eq(1, un("<?php class C { function m() { $q = $this->db->query('x'); return 1; } }").Count, "a method");
            // and the old check is still there
            A.Eq(1, PhpVars.Check("<?php function f() { return $nope; }", php, unused: false).Count);

            List<string> args(string code, ProjectIndex? ix = null) => PhpCalls.Check(code, php, ix == null ? null : ix.Find).Select(p => p.Message).ToList();
            A.Eq(1, args("<?php echo strlen();").Count, "too few");
            A.True(args("<?php echo strlen('a', 'b');")[0].Contains("strlen(): 2") || args("<?php echo strlen('a', 'b');")[0].Contains("strlen()"), args("<?php echo strlen('a', 'b');")[0]);
            A.Eq(0, args("<?php echo strlen('a'); echo str_replace('a', 'b', $s); echo sprintf('%s %s', 1, 2, 3); echo max(1, 2, 3, 4);").Count, "right");
            A.Eq(1, args("<?php echo str_replace('a', 'b');").Count, "str_replace with 2");
            A.Eq(0, args("<?php echo str_replace(...$a); echo htmlspecialchars(string: 'a');").Count, "spread and named");
            A.Eq(0, args("<?php echo implode(',', [1, 2],);").Count - 0, "a comma at the end");
            A.Eq(1, args("<?php echo mt_rand(1, 2, 3);").Count, "mt_rand");
            // functions of the file itself, and of classes
            var code = "<?php\nfunction add($a, $b = 1) { return $a + $b; }\nfunction any() { return func_get_args(); }\nclass T { function __construct($x) {} function m($a) { return $this->m(1, 2); } static function s() { return self::s(1); } }\n" +
                       "add(); add(1); add(1, 2); add(1, 2, 3); any(1, 2, 3, 4); $t = new T(); $t2 = new T(1); T::s(); T::s(5);";
            var l = args(code);
            A.Eq(6, l.Count, string.Join(" | ", l));
            foreach (var (who, n) in new[] { ("add():", 2), ("$this->m():", 1), ("new T():", 1), ("self::s():", 1), ("T::s():", 1) }) A.Eq(n, l.Count(m => m.StartsWith(who)), who);
            // two different ones with the same name: nothing is said
            A.Eq(0, args("<?php if (1) { function g($a) {} } else { function g($a, $b) {} } g(1, 2, 3);").Count);
        }

        static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
        static byte[] Cat(params byte[][] parts) => parts.SelectMany(x => x).ToArray();

        [Test] static void TorrentFiles()
        {
            var pieces = new byte[40];
            for (int i = 0; i < 40; i++) pieces[i] = (byte)(i * 7);
            // the keys of info are not in order: a writer that sorts again would change the hash
            var info = Cat(B("d5:filesld6:lengthi1000e4:pathl3:cd15:a.mp3eed6:lengthi24e4:pathl8:info.nfoeee4:name12:Альбом12:piece lengthi16384e6:pieces40:"), pieces, B("7:privatei1e6:source3:ACGe"));
            var file = Cat(B("d8:announce29:http://tracker-of.example/a/x13:announce-listll29:http://tracker-of.example/a/xel21:udp://backup.org:6969ee7:comment5:hello10:created by8:qBittorr13:creation datei1700000000e4:info"), info, B("e"));
            var t = TorrentFile.Load(file);
            string sha1(byte[] b) { using (var h = System.Security.Cryptography.SHA1.Create()) return string.Concat(h.ComputeHash(b).Select(x => x.ToString("x2"))); }
            var hash = sha1(info);
            A.Eq(hash, t.InfoHash);
            A.Eq("Альбом", t.Name);
            A.Eq(2, t.Files.Count);
            A.Eq("cd1/a.mp3", string.Join("/", t.Files[0].Path));
            A.Eq(1024L, t.TotalSize);
            A.Eq(2, t.Pieces);
            A.Eq(16384L, t.PieceLength);
            A.True(t.Private && t.Source == "ACG" && t.CreatedBy == "qBittorr" && t.Comment == "hello");
            A.Eq(2, t.AnnounceList.Count);
            A.Eq("", t.InfoHashV2);
            // nothing changed: the same bytes
            A.True(t.Save().SequenceEqual(file), "the same file");
            // a new announce, a tier more, a web seed, no comment: info stays byte for byte
            t.Announce = "https://tracker-of.example/announce.php?passkey=abc";
            t.AnnounceList = TorrentFile.Tiers("https://tracker-of.example/announce.php?passkey=abc\r\n\r\nudp://one:1\nudp://two:2\n\n\n");
            t.UrlList = new List<string> { "https://seed/x" };
            t.Comment = "";
            var saved = t.Save();
            var again = TorrentFile.Load(saved);
            A.Eq(hash, again.InfoHash);
            A.Eq("https://tracker-of.example/announce.php?passkey=abc", again.Announce);
            A.Eq("udp://one:1,udp://two:2", string.Join(",", again.AnnounceList[1]));
            A.Eq("https://seed/x", string.Join(",", again.UrlList));
            A.Eq("", again.Comment);
            A.True(Encoding.UTF8.GetString(saved).Contains("8:url-listl14:https://seed/xe"), "url-list");
            // the keys stay sorted
            var keys = again.Root.Dict.Select(p => p.Key).ToList();
            A.True(keys.SequenceEqual(keys.OrderBy(k => k, StringComparer.Ordinal)), string.Join(",", keys));
            A.True(again.Magnet().StartsWith("magnet:?xt=urn:btih:" + hash + "&dn=%D0%90"), again.Magnet());
            A.Eq("a\r\nb\r\n\r\nc", TorrentFile.TiersText(new List<List<string>> { new List<string> { "a", "b" }, new List<string> { "c" } }));
            // one file
            var one = TorrentFile.Load(B("d4:infod6:lengthi5e4:name5:a.txt12:piece lengthi16384e6:pieces0:ee"));
            A.True(one.Single && one.Files.Count == 1 && one.TotalSize == 5 && one.Announce == "");
            // v2: SHA-256 of the same info
            var v2info = B("d9:file treed5:a.txtd0:d6:lengthi5e11:pieces root0:eee12:meta versioni2e4:name5:a.txt12:piece lengthi16384ee");
            var v2 = TorrentFile.Load(Cat(B("d4:info"), v2info, B("e")));
            using (var h = System.Security.Cryptography.SHA256.Create()) A.Eq(string.Concat(h.ComputeHash(v2info).Select(x => x.ToString("x2"))), v2.InfoHashV2);
            A.True(v2.Single && v2.Files.Count == 1 && v2.Files[0].Length == 5 && !v2.HasV1, "v2 files");
            A.True(v2.Magnet().StartsWith("magnet:?xt=urn:btmh:1220"), v2.Magnet());
            // not a torrent
            A.Throws<FormatException>(() => TorrentFile.Load(B("d3:fooi1ee")));
            A.Throws<FormatException>(() => TorrentFile.Load(B("d4:infod")));
            A.Throws<FormatException>(() => TorrentFile.Load(B("hello")));
        }

        [Test] static void DbSchemaReads()
        {
            foreach (var port in Servers())
                using (var c = Sql(port))
                {
                    c.Query("DROP DATABASE IF EXISTS acn_names; CREATE DATABASE acn_names; CREATE TABLE acn_names.mybb_users (uid INT, username VARCHAR(20)); CREATE TABLE acn_names.mybb_posts (pid INT); CREATE TABLE acn_names.mybb_threads (tid INT); CREATE TABLE acn_names.peers (ip VARCHAR(45), port INT)", 0);
                    var s = DbSchema.Load(c, "acn_names");
                    A.Eq(4, s.Tables.Count, port);
                    A.Eq("uid,username", string.Join(",", s.Tables["mybb_users"]), port);
                    A.Eq("mybb_", s.Prefix, port);
                    A.Eq("mybb_users", s.Table("users"), port);
                    c.Query("DROP DATABASE acn_names", 0);
                }
        }

        // ------------------------------------------------------------------ 3.5

        static void InData(Action a)
        {
            var dir = Path.Combine(Path.GetTempPath(), "acn_35_" + Guid.NewGuid().ToString("N"));
            AppPaths.Override(dir);
            try { a(); } finally { AppPaths.Override(null); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] static void KeysOneAfterAnother()
        {
            A.Eq((((int)'K', Hotkey.Ctrl), ((int)'Z', 0)), Hotkey.Chord("Ctrl+K Z"));
            A.Eq((((int)'K', Hotkey.Ctrl), ((int)'O', Hotkey.Ctrl)), Hotkey.Chord("Ctrl+K Ctrl+O"));
            foreach (var k in new[] { "", "Ctrl+K", "Ctrl+Num +", "Ctrl+K nothing", "a b c" }) A.Eq(default, Hotkey.Chord(k), k);
            A.Eq((0, 0), Hotkey.Parse("Ctrl+K Z"), "never taken for one key");
        }

        [Test] static void ListOfSettings()
        {
            var fields = typeof(Settings).GetFields().Select(f => f.Name).ToList();
            foreach (var d in SettingsList.All)
            {
                A.True(d.Kind == SettingKind.Special || fields.Contains(d.Id), "a field: " + d.Id);
                foreach (var k in new[] { d.TitleKey, d.NoteKey, d.Section }) A.True(k.Length == 0 || Loc.Both(k).Length == 2, "a text: " + k);
                if (d.Kind == SettingKind.Check) A.True(d.Default is bool, d.Id);
                A.True(!d.ForFolder || d.HasValue, d.Id);
            }
            A.Eq(SettingsList.All.Count, SettingsList.All.Select(d => d.Id).Distinct().Count(), "once each");
            string find(string q) => string.Join(" ", SettingsList.All.Where(d => SettingsList.Fits(d, q)).Select(d => d.Id));
            A.Eq("Font FontSize", find("шрифт"));
            A.Eq("Font FontSize", find("font"), "in the other language too");
            A.Eq("FontSize", find("размер шрифт"));
            A.Eq("", find("нет такой настройки"));
            A.Eq(SettingsList.All.Count, SettingsList.All.Count(d => SettingsList.Fits(d, " ")));
            A.Eq("0+5 14+5", string.Join(" ", SettingsList.Hits("Шрифт, размер ШРИФТа", "шрифт").Select(h => h.at + "+" + h.length)));
            A.Eq("1+3", string.Join(" ", SettingsList.Hits("xabcx", "ab bc").Select(h => h.at + "+" + h.length)), "overlapping words are one piece");
            var s = new Settings { Language = "en" };
            A.Eq("", string.Join(" ", SettingsList.All.Where(d => d.Changed(s)).Select(d => d.Id)), "nothing is changed at the start");
            s.FontSize = 14; s.Spell = false;
            A.Eq("FontSize Spell", string.Join(" ", SettingsList.All.Where(d => d.Changed(s)).Select(d => d.Id)));
        }

        [Test] static void SettingsOfAFolder() => InData(() =>
        {
            var s = new Settings { TabSize = 4 };
            A.True(!s.EnterFolder(@"D:\web"));
            s.SetForFolder("TabSize", 2);
            s.SetForFolder("NewEncoding", "windows-1251");
            A.Eq(2, s.TabSize);
            A.Eq(4, Settings.FromJson(s.ToJson()).TabSize, "settings.json keeps the user's value");
            s.SetUser("TabSize", 3);
            A.Eq(2, s.TabSize, "the folder has its own");
            A.True(s.EnterFolder(@"D:\other"));
            A.Eq((3, "utf-8"), (s.TabSize, s.NewEncoding));
            var t = Settings.FromJson(s.ToJson());
            A.True(t.EnterFolder(@"d:\WEB\"), "the same folder after a new start");
            A.Eq((2, "windows-1251"), (t.TabSize, t.NewEncoding));
            t.ClearForFolder("TabSize");
            A.Eq((3, false), (t.TabSize, t.IsForFolder("TabSize")));
            t.EnterFolder("");
            A.Eq((3, "utf-8"), (t.TabSize, t.NewEncoding));
            // a damaged or foreign file changes nothing
            File.WriteAllText(FolderSettings.FilePath, "{\"d:\\\\web\":{\"TabSize\":\"x\",\"AiUrl\":\"http://somebody\",\"Nothing\":1,\"TabSize2\":4}}");
            A.True(!t.EnterFolder(@"D:\web") && t.TabSize == 3 && t.AiUrl == "");
            File.WriteAllText(FolderSettings.FilePath, "{broken");
            t.EnterFolder("");
            A.True(!t.EnterFolder(@"D:\web"));
        });

        [Test] static void PlacesOfThePanels()
        {
            var s = Settings.FromJson("{\"SidePlace\":\"top\",\"PanelPlace\":\"right\",\"PanelWidth\":5}");
            A.Eq(("left", "right", 200), (s.SidePlace, s.PanelPlace, s.PanelWidth));
            var d = SessionData.FromJson(new SessionData { Tabs = { new SessionTab { Path = "a.php", Preview = true }, new SessionTab { Path = "b.php", Pinned = true } } }.ToJson());
            A.True(d.Tabs[0].Preview && !d.Tabs[0].Pinned && !d.Tabs[1].Preview && d.Tabs[1].Pinned);
        }

        [Test] static void Walkthroughs()
        {
            var commands = Regex.Matches(File.ReadAllText(Path.Combine(Root, "src/Notepad/MainWindow.Commands.cs")), @"(?<![\w.])(?:Add|ed|sci)\(""(\w+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            var s = new Settings();
            foreach (var g in Guide.All)
            {
                foreach (var k in g.Steps.SelectMany(x => new[] { x.TitleKey, x.TextKey }).Concat(new[] { g.TitleKey, g.TextKey })) A.True(Loc.Both(k).Length == 2, k);
                foreach (var x in g.Steps) A.True(x.Command == "" || commands.Contains(x.Command), x.Command);
                A.Eq(0, g.Count(s));
            }
            // names that are put together in the code
            foreach (var k in new[] { "problems", "output", "terminal", "results", "db", "log" }) A.True(Loc.Both("bot." + k).Length == 2, k);
            foreach (var k in new[] { "terminal", "results", "db", "log" }) A.True(Loc.Both("bot.none." + k).Length == 2, k);
            foreach (var k in new[] { "welcome", "settings" }) A.True(Loc.Both("page." + k).Length == 2, k);
            var first = Guide.All[0];
            first.Mark(s, first.Steps[1], true);
            first.Mark(s, first.Steps[1], true);
            var back = Settings.FromJson(s.ToJson());
            A.Eq((1, true, false), (first.Count(back), first.Done(back, first.Steps[1]), first.Done(back, first.Steps[0])), "kept");
            first.Mark(back, first.Steps[1], false);
            A.Eq(0, first.Count(back));
            // what the program sees for itself does not depend on a tick
            var my = Guide.All.First(g => g.Id == "mysql");
            foreach (var f in Guide.Facts.Concat(Guide.Results)) A.True(Guide.All.Any(g => g.Steps.Any(x => x.Id == f)), f);
            A.True(my.Done(back, my.Steps[0], x => x == "dbAdd") && !my.Done(back, my.Steps[0], x => false));
            my.Mark(back, my.Steps[0], true);
            A.True(!my.Done(back, my.Steps[0], x => false), "ticked by hand, but there is no database");
            A.True(Guide.Used(back, x => x.Id == "dbRun") && !Guide.Used(back, x => x.Id == "dbRun") && !Guide.Used(back, x => x.Id == "dbAdd"));
            A.Eq(2, my.Count(back, x => true));
        }

        // ------------------------------------------------------------------ 3.6

        [Test] static void CommentOverAFunction()
        {
            var text = "<?php\n/**\n * Список раздач категории.\n *\n * Берёт только видимые:\n * - новые\n * - старые\n *\n * @param mysqli $db соединение\n * @param array<int, string> $names имена,\n *        через запятую\n * @param int ...$ids\n * @param $any {@see Foo} всё\n * @return array{id: int, name: string}|null строки или null\n * @throws RuntimeException когда базы нет\n * @deprecated вместо неё get_all()\n */\n#[Pure]\nfunction get(mysqli $db) {}\n\n// первая\n// вторая\nfunction b() {}\n\n$x = 1; /* не сюда */\nfunction c() {}\n/** Только строка */\nfunction d() {}\n\n/** Файл */\n\nfunction e() {}";
            int line(string f) => text.Substring(0, text.IndexOf("function " + f, StringComparison.Ordinal)).Count(c => c == '\n') + 1;
            var d = PhpDoc.Parse(PhpDoc.Above(text, line("get")));
            A.Eq("Список раздач категории.\n\nБерёт только видимые:\n- новые\n- старые", d.Summary);
            A.Eq("mysqli $db соединение|array<int, string> $names имена, через запятую|int $ids | $any Foo всё", string.Join("|", d.Params.Select(p => p.type + " " + p.name + " " + p.text)));
            A.Eq(("array{id: int, name: string}|null", "строки или null"), (d.Return, d.ReturnText));
            A.Eq((true, "вместо неё get_all()", "RuntimeException когда базы нет"), (d.IsDeprecated, d.Deprecated, string.Join("|", d.Throws)));
            A.Eq("первая вторая", PhpDoc.Parse(PhpDoc.Above(text, line("b"))).Summary);
            A.Eq("", PhpDoc.Above(text, line("c")), "a comment behind code");
            A.Eq("Только строка", PhpDoc.Parse(PhpDoc.Above(text, line("d"))).Summary);
            A.Eq("", PhpDoc.Above(text, line("e")), "an empty line between");
            foreach (var n in new[] { 0, 1, 2, 500 }) PhpDoc.Above(text, n);
            A.True(PhpDoc.Parse("").Empty && PhpDoc.Parse("/** */").Empty && PhpDoc.Parse("// ------------\n// ============").Empty);
            var one = PhpDoc.Parse("/** Адрес. @deprecated вместо него url() */");
            A.Eq(("Адрес.", true, "вместо него url()"), (one.Summary, one.IsDeprecated, one.Deprecated));
            A.Eq("id пользователя", PhpDoc.Parse("/** @var int $id id пользователя */").Summary);
        }

        [Test] static void ChangesSinceTheCommit()
        {
            string show(string a, string b) => string.Join(" ", LineChange.Between(LineChange.Cut(a), LineChange.Cut(b)).Select(c => "" + c.Kind + c.Line + "," + c.Count + "<" + string.Join("/", c.Old) + ">"));
            A.Eq("", show("a\r\nb\r\n", "a\nb\n"), "the ends of lines are not a change");
            A.Eq("~1,1<b>", show("a\nb\nc", "a\nB\nc"));
            A.Eq("+1,2<>", show("a\nc", "a\nx\ny\nc"));
            A.Eq("-0,0<b>", show("a\nb\nc", "a\nc"));
            A.Eq("--1,0<a>", show("a\nb", "b"), "the first line is gone: the gap is before everything");
            A.Eq("+0,3<> ", show("", "a\nb\nc\n") + " ");
            A.True(new LineChange { Kind = '-', Line = -1 }.Has(0) && !new LineChange { Kind = '~', Line = 3, Count = 2 }.Has(5));
            // every change taken back, in any order, gives the old text
            var rnd = new Random(36);
            for (int turn = 0; turn < 400; turn++)
            {
                var old = Enumerable.Range(0, rnd.Next(1, 14)).Select(_ => "l" + rnd.Next(6)).ToArray();
                var now = old.ToList();
                for (int k = rnd.Next(5); k >= 0; k--) { int at = rnd.Next(now.Count + 1); if (rnd.Next(2) == 0) now.Insert(at, "n" + rnd.Next(4)); else if (at < now.Count && now.Count > 1) now.RemoveAt(at); }
                var t = now.ToArray();
                for (int guard = 0; guard < 40; guard++) { var c = LineChange.Between(old, t); if (c.Count == 0) break; t = c[rnd.Next(c.Count)].Undo(t); }
                A.Eq(string.Join("|", old), string.Join("|", t));
            }
        }

        // ------------------------------------------------------------------ 3.7

        [Test] static void OnePlaceOfAFile()
        {
            // each change put into the old text alone: the others stay, all one after another give the new text
            var rnd = new Random(37);
            foreach (var eol in new[] { "\n", "\r\n" })
                for (int turn = 0; turn < 400; turn++)
                {
                    var old = string.Join(eol, Enumerable.Range(0, rnd.Next(1, 12)).Select(_ => "l" + rnd.Next(6))) + (rnd.Next(2) == 0 ? eol : "");
                    var l = LineChange.Cut(old).ToList();
                    for (int k = rnd.Next(5); k >= 0; k--) { int at = rnd.Next(l.Count + 1); if (rnd.Next(2) == 0) l.Insert(at, "n" + rnd.Next(4)); else if (at < l.Count && l.Count > 1) l.RemoveAt(at); }
                    var now = l.ToArray();
                    int was = LineChange.Between(LineChange.Cut(old), now).Count;
                    for (int guard = 0; guard < 40 && was > 0; guard++)
                    {
                        var all = LineChange.Between(LineChange.Cut(old), now);
                        if (all.Count == 0) break;
                        var c = all[rnd.Next(all.Count)];
                        old = c.Apply(old, now.Skip(c.Kind == '-' ? 0 : c.Line).Take(c.Count).ToList(), eol);
                    }
                    A.Eq(string.Join("|", now), string.Join("|", LineChange.Cut(old)));
                    if (eol == "\r\n") A.True(!Regex.IsMatch(old, "(?<!\r)\n|\r(?!\n)"), "the ends of lines stay whole");
                }
            // ends of lines that are mixed in the file are not touched
            var two = "a\r\nb\nc\r\nd\n";
            var x = LineChange.Between(LineChange.Cut(two), LineChange.Cut("a\nB\nc\nD\n"));
            A.Eq("a\r\nB\r\nc\r\nd\n", x[0].Apply(two, new[] { "B" }, "\n"));
        }

        [Test] static void CommandsOfTheUser()
        {
            var l = OwnCommand.Parse(OwnCommand.Default);
            A.Eq(3, l.Count);
            A.Eq(("php", "selection", "replace", 2), (l[0].Run, l[0].Input, l[0].Output, l[0].Args.Count));
            A.Eq(0, OwnCommand.Parse("{}").Count);
            string bad(string json) => A.Throws<FormatException>(() => OwnCommand.Parse("{\"commands\":[" + json + "]}")).Message;
            bad("{\"name\":\"x\"}");
            A.True(bad("{\"name\":\"x\",\"run\":\"a\",\"input\":\"all\"}").Contains("all"));
            A.True(bad("{\"name\":\"x\",\"run\":\"a\",\"output\":\"mail\"}").Contains("mail"));
            bad("{\"name\":\"x\",\"run\":\"a\",\"input\":\"none\",\"output\":\"replace\"}");
            bad("{\"name\":\"x\",\"run\":\"a\"},{\"name\":\"x\",\"run\":\"b\"}");
            var c = new OwnCommand { Args = new List<string> { "-l", "{file}:{line}", "{unknown}", "{word}{word}" } };
            var places = new Dictionary<string, string> { ["file"] = @"D:\my {line} site\a.php", ["line"] = "12", ["word"] = "$x" };
            A.Eq(@"-l|D:\my {line} site\a.php:12|{unknown}|$x$x", string.Join("|", c.Fill(places, out var no)!), "what was put in is not looked at again");
            places["file"] = "";
            A.True(c.Fill(places, out no) == null && no == "{file}");
            A.True(OwnCommand.SafeForBatch(@"D:\site\a b.php") && !OwnCommand.SafeForBatch("a & calc") && !OwnCommand.SafeForBatch("%PATH%"));
        }

        // ------------------------------------------------------------------ 3.8

        static string Project38()
        {
            var d = Path.Combine(_tmp, "p38");
            if (Directory.Exists(d)) Directory.Delete(d, true);
            void put(string n, string t) { var f = Path.Combine(d, n); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, t); }
            put("include/languages/english/browse.lang.php", "<?php\n$language['browse'] = array\n(\n\t'title' => 'Title',\n\t'old'   => 'Old one',\n\t'state_on' => 'On'   // the last\n);\n?>");
            put("include/languages/russian/browse.lang.php", "<?php\r\n$language['browse'] = [\r\n    'title' => 'Заголовок', 'x' => ['title2' => 1],\r\n    'old' => 'Старое',\r\n    'state_on' => 'Вкл',\r\n    'only' => 'Только тут',\r\n];\r\n");
            put("include/lib.php", "<?php\nfunction used($a) { return $a; }\nfunction dead($a) { return dead($a - 1); }\nfunction by_name() {}\nfunction update_stats() {}\nclass A { public function go() {} public function never() {} public function __get($x) {} }\nclass B extends A { public function hook() {} }\n");
            put("include/forgotten.php", "<?php // nobody asks for it\n");
            put("page.php", "<?php\nrequire 'include/lib.php';\n$lang->load('browse');\necho used(1), $lang->browse['title'], $lang->browse['state_' . $s];\narray_map('by_name', []); $f = 'update_' . $x; $a = new A(); $a->go();\n// dead() only in a comment, forgotten\n");
            put("index.php", "<a href=\"page.php\">x</a>");
            return d;
        }

        [Test] static void MissingTranslations()
        {
            var d = Project38();
            var ix = LangIndex.Read(d);
            A.Eq("english,russian", string.Join(",", ix.Languages.OrderBy(x => x)));
            string at(string php) => string.Join(" ", ix.Check("<?php\n" + php).Select(p => p.Line + ":" + p.Fix.Replace("\t", ".")));
            A.Eq("", at("echo $lang->browse['title'] . \"{$lang->browse['old']}\";"));
            A.Eq("2:lang.browse.only 3:lang.browse.new", at("echo $lang->browse['only'];\necho \"a {$lang->browse['new']}\";"));
            A.Eq("", at("echo $lang->browse['no'] ?? 'x', isset($lang->browse['no']), $lang->other['no'], $lang->browse[$k]; $lang->browse['no'] = 1; // $lang->browse['no']"));
            A.Eq("2:lang.browse.title2", at("echo $lang->browse['title2'];"), "a key inside of another array is not one of the group");
            A.True(ix.Check("<?php echo $lang->browse['only'];")[0].Message.Contains("english"));
            // the new line looks like the one before it
            var en = File.ReadAllText(Path.Combine(d, "include/languages/english/browse.lang.php"));
            A.Eq(en.Replace("'On'   // the last\n", "'On',   // the last\n\t'new' => 'It\\'s \\\\ new',\n"), LangIndex.Add(en, "browse", "new", "It's \\ new", "\n"));
            var ru = File.ReadAllText(Path.Combine(d, "include/languages/russian/browse.lang.php"));
            var two = LangIndex.Add(ru, "browse", "new", "Новое", "\r\n")!;
            A.Eq(ru.Replace("'Только тут',\r\n", "'Только тут',\r\n    'new' => 'Новое',\r\n"), two);
            A.Eq(null, LangIndex.Add(ru, "other", "new", "x", "\n"));
            foreach (var s in new[] { "<?php $l['g'] = [];", "<?php $l['g'] = array('a' => 1);", "<?php $l['g'] = array('a' => array(1, 2)); $l['h'] = ['b' => 2,];" })
                A.True(LangIndex.Groups(LangIndex.Add(s, "g", "new", "x", "\n")!)["g"].ContainsKey("new"), s);
            // what has not changed is not read again
            var again = LangIndex.Read(d, ix);
            A.True(ReferenceEquals(again.FileOf("english", "browse"), ix.FileOf("english", "browse")));
        }

        /// <summary>The other ways to keep translations: MyBB, phpBB / CodeIgniter, Laravel.</summary>
        [Test] static void TranslationsOfOtherSites()
        {
            string site(string name, params (string file, string text)[] files)
            {
                var d = Path.Combine(_tmp, name);
                if (Directory.Exists(d)) Directory.Delete(d, true);
                foreach (var x in files) { var f = Path.Combine(d, x.file); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, x.text); }
                return d;
            }
            string at(LangIndex ix, string php) => string.Join(" ", ix.Check("<?php\n" + php).Select(p => p.Line + ":" + p.Fix.Replace("\t", " ").Substring(5)));

            var mybb = LangIndex.Read(site("mybb", ("inc/languages/english/global.lang.php", "<?php\n$l['a'] = \"A\";\n$l['b'] = 'B {1}';\n"), ("inc/languages/english/member.lang.php", "<?php\n$l['login'] = 'Log in';\n"), ("inc/languages/german/global.lang.php", "<?php\n$l['a'] = 'A';\n"), ("inc/languages/german/member.lang.php", "<?php\n$l['login'] = 'Los';\n")));
            A.Eq("2:$l b 2:$l no", at(mybb, "echo $lang->a, $lang->b, \"{$lang->no}\", $lang->load('member'), $lang->language, $lang->sprintf($lang->a, 1), $l['row']; $lang->set = 1;"));
            A.Eq("global.lang.php", mybb.FileOf("german", "$l", "b")!.Relative);
            A.Eq("member.lang.php", mybb.FileOf("english", "$l", "no", "<?php $lang->load('member');")!.Relative);
            A.Eq("<?php\n$l['login'] = 'Los';\n$l['no'] = 'Nein';\n", LangIndex.Add("<?php\n$l['login'] = 'Los';\n", "$l", "no", "Nein", "\n"));
            A.Eq("<?php $l['x'] = 'a';\n$l['no'] = 'b'; ?>", LangIndex.Add("<?php $l['x'] = 'a'; ?>", "$l", "no", "b", "\n"));

            var ci = LangIndex.Read(site("ci", ("language/english/page_lang.php", "<?php\n$lang['title'] = 'Title';\n$row['x'] = 1;\n"), ("language/french/page_lang.php", "<?php\n$lang['title'] = 'Titre';\n")));
            A.Eq("2:$lang nope", at(ci, "echo $lang['title'], $lang['nope'], $row['zzz'], $lang['q'] ?? '', $lang['deep']['er']; $lang['w'] = 1;"));

            var l5 = LangIndex.Read(site("l5", ("lang/en/page.php", "<?php\n\nreturn [\n    'title' => 'Title',\n    'form' => [\n        'send' => 'Send',\n    ],\n];\n"), ("lang/de/page.php", "<?php\n\nreturn [\n    'title' => 'Titel',\n    'form' => [\n        'send' => 'Senden',\n    ],\n];\n")));
            A.Eq("2:@page form.no 2:@page no", at(l5, "echo __('page.title'), trans('page.form.send'), __('page.form'), __('page.form.no'), __('page.no', ['a' => 1]), __('other.x'), __('Plain text'); // __('page.never')"));
            A.Eq(1, l5.Check("<p>{{ __('page.nix') }}</p>").Count, "a template");
            var de = "<?php\n\nreturn [\n    'title' => 'Titel',\n    'form' => [\n        'send' => 'Senden',\n    ],\n];\n";
            A.Eq(de.Replace("    ],\n];", "    ],\n    'no' => 'Nein',\n];"), LangIndex.Add(de, "@page", "no", "Nein", "\n"));
            A.Eq(de.Replace("'Senden',\n", "'Senden',\n        'no' => 'Nein',\n"), LangIndex.Add(de, "@page", "form.no", "Nein", "\n"));
            A.Eq(de.Replace("    ],\n];", "    ],\n    'new' => ['a' => 'b'],\n];"), LangIndex.Add(de, "@page", "new.a", "b", "\n"));
            A.Eq(null, LangIndex.Add(de, "@page", "title.x", "b", "\n"));
            A.Eq("$lang->a $lang['a'] __('p.a') $lang->g['a']", string.Join(" ", new[] { "$l", "$lang", "@p", "g" }.Select(g => LangIndex.Show(g, "a"))));
            // a site without translations is left alone
            A.Eq(0, LangIndex.Read(site("none", ("a.php", "<?php echo $lang->x;"))).Check("<?php echo $lang->x['a'];").Count);
        }

        [Test] static void UnusedCode()
        {
            var d = Project38();
            var texts = Directory.GetFiles(d, "*.php", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
            var l = DeadCode.Find(d, texts, LangIndex.Read(d));
            // the fullest language is looked at for the strings
            A.Eq("file forgotten.php|function dead|method never", string.Join("|", l.Where(x => x.Kind != "string").Select(x => x.Kind + " " + x.Name).OrderBy(x => x, StringComparer.Ordinal)));
            A.Eq(3, l.First(x => x.Name == "dead").Line);
            var s = string.Join(" ", l.Where(x => x.Kind == "string").Select(x => x.Name));
            A.True(s.Contains("browse['old']") && !s.Contains("title']") && !s.Contains("state_on"), s);
        }

        [Test] static void ReviewedFindings()
        {
            var h = new FileHit { Path = Path.Combine(_tmp, "p", "A.php"), Line = 5, Text = "$db->query( \"x\" );" };
            var root = Path.Combine(_tmp, "p");
            Reviewed.Set(root, Reviewed.Id(root, h, "sec:sql"), true);
            h.Line = 9; h.Text = "$db->query(  \"x\" );";
            A.True(Reviewed.Of(root).Contains(Reviewed.Id(root, h, "sec:sql")), "another line number is the same finding");
            A.True(!Reviewed.Of(root).Contains(Reviewed.Id(root, h, "sec:html")) && Reviewed.Of(_tmp).Count == 0);
            h.Text = "$db->query(\"y\");";
            A.True(!Reviewed.Of(root).Contains(Reviewed.Id(root, h, "sec:sql")), "a changed line is a new one");
            h.Text = "$db->query( \"x\" );";
            Reviewed.Set(root, Reviewed.Id(root, h, "sec:sql"), false);
            A.Eq(0, Reviewed.Of(root).Count);
        }

        [Test] static void ScratchCode()
        {
            string code(string s) => PhpScratch.Code(s, out _);
            A.Eq("<?php echo 1;", code("<?php echo 1;"));
            A.Eq("<?php\nvar_dump(strlen('a;b')\n);", code(" strlen('a;b') "));
            A.Eq("<?php\necho 1;", code("echo 1"));
            A.Eq("<?php\n$a = 1;\n$b = 2;", code("$a = 1;\n$b = 2;"));
            A.Eq("<?php\nif ($a) { b(); }", code("if ($a) { b(); }"));
            PhpScratch.Code("$x", out int line);
            A.Eq(2, line);
            A.True(PhpScratch.Default.StartsWith("<?php\n// ") && PhpScratch.Default.Contains("\n// require 'config.php';"));
        }

        // ------------------------------------------------------------------ 3.9: JavaScript and CSS

        [Test] static void ScriptDeclarations()
        {
            string scan(string s, string f = "x.js") => string.Join(" | ", JsCode.Scan(s, f).Select(d => d.Line + " " + d.Kind[0] + " " + d.Title));
            A.Eq("1 f load(a, b = 2) | 2 f save() | 3 f sum(x) | 4 f pow(x, y) | 5 v LIMIT", scan("function load(a, b = 2) {}\nconst save = async function() { let inner = 1; };\nlet sum = x => x;\nvar pow = async (x, y) => x ** y;\nconst LIMIT = 5;\n"));
            A.Eq("1 c Cart | 3 f Cart::add(id, { n = 1 } = {}) | 4 f Cart::total() | 5 f Cart::on(e) | 6 f Cart::#hid()", scan("class Cart extends Base {\n  constructor(x) { super(x); if (x) { go(); } }\n  async add(id, { n = 1 } = {}) { return `a${ this.total() }b`; }\n  get total() { return 1; }\n  static on = (e) => { };\n  #hid() {}\n}"));
            A.Eq("1 v api | 2 f api::get(u) | 3 f api::post(u, d) | 4 f api::del(id)", scan("const api = {\n  get(u) { return fetch(u); },\n  post: function (u, d) {},\n  del: id => 1, name: 'x' };"));
            A.Eq("1 f Menu::open(a) | 2 f highlight() | 3 f run(q)", scan("Menu.prototype.open = function (a) { };\n$.fn.highlight = function() {};\nwindow.run = (q) => 1;"));
            // a regular expression, a comment and a string are not code
            A.Eq("4 f real()", scan("// function no1() {}\n/* function no2() {} */ var a = /function no3() {}/.test('function no4() {}'),\n b = x / 2 / function() {};\nfunction real() {}").Replace("2 v a | ", ""));
            A.Eq("1 f typed(a: string, b?: number) | 2 f arrow(x: T) | 3 c Row", scan("export function typed(a: string, b?: number): Promise<void> {}\nexport const arrow = <T>(x: T): T => x;\ninterface Row { id: number }", "x.ts"));
            var page = "<?php $x = 1; ?>\n<a onclick=\"openBox(5); return false\" href='#'>openBox</a>\n<script>\nfunction openBox(id) { var u = '<?= $x ?>'; go(<?php echo $x; ?>); } // openBox\n</script>\n<script type=\"text/template\">function none(){}</script>";
            A.Eq("4 openBox", string.Join(" ", ProjectIndex.Scan(page, "x.php").Where(d => d.Js).Select(d => d.Line + " " + d.Name)));
            A.Eq(2, JsCode.Uses(page, "x.php", "openBox").Count, "the declaration and onclick");
            A.Eq("Cart||api|null|Cart", string.Join("|", new[] { ("const c = new Cart(1);\nc.ad", ""), ("foo.length; ad", ""), ("api.po", ""), ("x().po", ""), ("class Cart { add() { if (1) { this.to", "") }.Select(x => JsCode.Before(x.Item1, x.Item1.Length) ?? "null")));
            A.Eq(("post", "api", 1, 8), JsCode.CallAt("api.post(u(1, 2), {a: 1, b: 2}, ".Substring(0, 18), 18)!.Value);
            A.Eq(2, JsCode.CallAt("api.post(u, {a: 1, b: 2}, ", 26)!.Value.arg);
        }

        [Test] static void StyleNames()
        {
            var css = "/* .no */\n.btn, .btn-big:hover { color: #fff; background: url(a.png) }\n@media (max-width: 50.5em) {\n  #top .btn > .icon::after { content: '.none' }\n}\n@keyframes a { 50.5% { opacity: .5 } }\n.sm\\:x{}";
            A.Eq("2 .btn main|2 .btn-big|4 #top|4 .btn|4 .icon|7 .sm:x main", string.Join("|", CssCode.Scan(css, "a.css").Select(x => x.Line + " " + x.Name + (x.Main ? " main" : ""))));
            var scss = "$c: #fff;\n.card { // .no\n  &-title { a: b }\n  &:hover .in { a: b }\n  .x-#{$i} { a: b }\n}";
            A.Eq(".card|.card-title|.in", string.Join("|", CssCode.Scan(scss, "a.scss").Select(x => x.Name)));
            A.Eq("3 .box", string.Join("|", CssCode.Scan("<p>\n<style>\n.box { a: b }\n</style>", "a.php").Select(x => x.Line + " " + x.Name)));
            string at(string s, string f = "a.php") { int i = s.IndexOf('|'); return CssCode.NameAt(s.Remove(i, 1), i, f); }
            A.Eq(".b-c", at("<p class=\"a b-|c d\">"));
            A.Eq(".row", at("<p class=\"a <?= $x > 1 ? 'y' : 'n' ?> r|ow\">"));
            A.Eq("#top", at("<p class='x' id=\"t|op\">"));
            A.Eq("", at("<p class='x'>t|op</p>"));
            A.Eq(".on", at("el.classList.add('x', 'o|n')", "a.js"));
            A.Eq(".menu", at("$('.m|enu li').hide()", "a.js"));
            A.Eq("", at("$('.menu l|i').hide()", "a.js"));
            A.Eq("#a", at("document.getElementById('|a')", "a.js"));
            A.Eq("", at("foo('|a')", "a.js"));
            A.Eq(".btn", at(".b|tn { color: red }", "a.css"));
            A.Eq("", at(".btn { color: #f|ff }", "a.css"));
            A.Eq(2, CssCode.Uses("<b class=\"on\">on</b><i class='x on'></i><i class='on-x'>", ".on").Count);
            var names = CssCode.Scan(".used{} .dead{} .state-red{} .js-hook{} .lib{}", "a.css");
            A.Eq(".dead|.lib", string.Join("|", CssCode.Unused(names, new[] { "<b class=\"used\">", "x = 'state-' + c; q('.js-hook')" }).Select(x => x.Name)));
            A.Eq(0, CssCode.Unused(CssCode.Scan(".lib{}", "/s/bootstrap.min.css"), new[] { "" }).Count, "a library is left alone");
        }

        [Test] static void ScriptsAndStylesOfTheProject()
        {
            var d = Path.Combine(_tmp, "js39");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "a.js"), "function render(row) {}\n");
            File.WriteAllText(Path.Combine(d, "a.php"), "<?php function render($x) {} ?><b class=\"hot\">");
            File.WriteAllText(Path.Combine(d, "s.css"), "p .hot { a: b }\n.hot { a: b }\n");
            var ix = new ProjectIndex();
            ix.Update(d, CancellationToken.None);
            A.Eq("a.php", Path.GetFileName(ix.Find("render").Single().Path));
            A.Eq("a.js", Path.GetFileName(ix.FindJs("render").Single().Path));
            A.Eq(0, ix.FindJs("Render").Count);
            A.Eq("2 1", string.Join(" ", ix.FindCss(".hot").Select(x => x.Line)));
        }

        // ------------------------------------------------------------------ 3.9: PHP: a function, a variable, a comment

        static bool Ref39(string name, bool method, int arg) => !method && (name == "preg_match" && arg == 2 || name == "sort" && arg == 0 || name == "bump" && arg == 0);

        static (string s, int a, int b) Marked(string x) { int a = x.IndexOf("⟦"), b = x.IndexOf("⟧") - 1; return (x.Replace("⟦", "").Replace("⟧", ""), a, b); }

        /// <summary>The program must say the same before and after.</summary>
        static void SameRun(string marked, string expected, bool variable = false)
        {
            var (s, a, b) = Marked(marked);
            var r = variable ? PhpExtract.Variable(s, a, b, "part", "\n") : PhpExtract.Function(s, a, b, "part", "    ", "\n", Ref39);
            A.True(r.Text.Contains(expected), expected + "\n---\n" + r.Text);
            A.Eq(variable ? "$part" : "part", r.Text.Substring(r.Start, r.Length));
            var php = Checks.Find("php", "");
            if (php.Length == 0) return;
            string x = Checks.Ask(php, "-d display_errors=1 -d html_errors=0 -d log_errors=0", s), y = Checks.Ask(php, "-d max_execution_time=2 -d display_errors=1 -d html_errors=0 -d log_errors=0", r.Text);
            string clean(string o) => Regex.Replace(o, @" on line \d+", "");
            A.True(x.Length > 0 && !x.Contains("Parse error"), "the sample itself: " + x);
            A.Eq(clean(x), clean(y), r.Text);
        }

        static string Refused(string marked, bool variable = false)
        {
            var (s, a, b) = Marked(marked);
            return A.Throws<RefactorException>(() => { if (variable) PhpExtract.Variable(s, a, b, "part", "\n"); else PhpExtract.Function(s, a, b, "part", "    ", "\n", Ref39); }).Message;
        }

        [Test] static void ExtractFunction()
        {
            SameRun("<?php\nfunction f(int $a, ?string $s = null) {\n    $b = 2;\n    ⟦$c = $a + $b;\n    $d = $c * 2;⟧\n    echo $c, $d, $s;\n}\nf(1);\n", "[$c, $d] = part($a, $b);");
            SameRun("<?php\nfunction f(int $a, ?string $s = null) {\n    ⟦echo $a, $s;\n    $t = 1;⟧\n    $t = 5; echo $t;\n}\nf(1);\n", "    part($a, $s);\n    $t = 5;");
            SameRun("<?php\nfunction f(int $a, string $s = null, $x = []) {\n    ⟦echo $a, $s, count($x);⟧\n}\n@f(1);\n", "function part(int $a, ?string $s, $x) {\n");
            SameRun("<?php\nfunction f($a) {\n    $a .= 'x';\n    ⟦$n = strlen($a);\n    return $n + 1;⟧\n}\necho f('abc');\n", "    return part($a);\n");
            SameRun("<?php\nfunction f($l) {\n    $sum = 0;\n    foreach ($l as $k => $v) {\n        ⟦if ($v > 1) {\n            $sum += $v;\n        }⟧\n    }\n    return $sum;\n}\necho f([1, 2, 3]);\n", "        $sum = part($v, $sum);\n");
            // a value of the round before is used in the next one
            SameRun("<?php\nfunction f() {\n    for ($i = 0; $i < 4; $i++) {\n        ⟦if ($i % 2 == 0) { $last = $i; }\n        echo $last;⟧\n    }\n}\nf();\n", "$last = part($i, $last ?? null);");
            SameRun("<?php\nfunction f($s) {\n    ⟦if (preg_match('/(\\d+)/', $s, $m)) {\n        $n = (int)$m[1];\n    } else {\n        $n = 0;\n    }⟧\n    echo $n, count($m);\n}\nf('a12');\n", "] = part($s);");
            SameRun("<?php\nfunction f(array $l) {\n    ⟦sort($l);\n    foreach ($l as &$x) $x *= 2;\n    unset($x);⟧\n    echo implode(',', $l);\n}\nf([3, 1]);\n", "$l = part($l);");
            SameRun("<?php\nfunction bump(&$x) { $x++; }\nfunction f(&$a) {\n    ⟦bump($a);⟧\n}\n$z = 1; f($z); echo $z;\n", "    $a = part($a);");
            SameRun("<?php\nclass A {\n    private $n = 3;\n    /** x */\n    public function f($a) {\n        ⟦$r = $this->n + $a;\n\n        $t = <<<X\n  keep\n  X;\n        echo $t;⟧\n        return $r;\n    }\n    static function g() { ⟦⟧ }\n}\necho (new A)->f(1);\n".Replace(" ⟦⟧ ", " "), "        $r = $this->part($a);\n        return $r;\n    }\n\n    private function part($a) {\n        $r = $this->n + $a;\n\n        $t = <<<X\n  keep\n  X;\n        echo $t;\n\n        return $r;\n    }\n");
            SameRun("<?php\nclass A {\n    public static function f($a) {\n        ⟦echo $a, self::class;⟧\n    }\n}\nA::f(1);\n", "self::part($a);");
            SameRun("<?php\n$a = 5;\n⟦$b = $a * 2;\necho $b;⟧\necho $b + 1;\n", "$b = part($a);");
            SameRun("<?php\n$a = 5;\n⟦$b = $a * 2;⟧\n?>\n<p><?= $b ?></p>\n", "$b = part($a);");
            SameRun("<?php\nfunction f($n) {\n    $k = 2;\n    $g = function ($x) use ($k) {\n        ⟦$y = $x * $k;\n        echo $y;⟧\n        return $y;\n    };\n    echo $g($n);\n}\nf(4);\n", "        $y = part($x, $k);");
            SameRun("<?php\nfunction f($n) {\n    $k = 2;\n    ⟦$g = fn($x) => $x * $k;\n    $h = function ($z) use ($n) { if ($z) return $z; return $n; };\n    echo $g($n), $h(0);⟧\n}\nf(4);\n", "    part($k, $n);");
            SameRun("<?php\nfunction f($a) {\n    if ($a) ⟦echo 'x', $a;⟧\n    else echo 'y';\n}\nf(1); f(0);\n", "if ($a) part($a);");
            SameRun("<?php\nfunction f($a) {\n    ⟦foreach ($a as $x) { if ($x == 2) continue; if ($x == 4) break; echo $x; }⟧\n}\nf([1,2,3,4,5]);\n", "    part($a);");
            SameRun("<?php\n$total = 1;\nfunction add() { global $total; ⟦$total += 5;⟧ }\nadd(); echo $total;\n", "$total = part($total);");
            SameRun("<?php\nfunction f($a) {\n    list($x, $y) = $a;\n    ⟦[$y, $x] = [$x, $y];⟧\n    echo $x, $y;\n}\nf([1,2]);\n", "[$y, $x] = part(");

            A.Eq(Loc.T("ext.statements"), Refused("<?php\nfunction f() { $a = ⟦1 + 2⟧; }"));
            A.Eq(Loc.T("ext.whole"), Refused("<?php\nfunction f() { ⟦if (1) { echo 1;⟧ } }"));
            A.Eq(Loc.T("ext.return"), Refused("<?php\nfunction f($a) { ⟦if ($a) { return 1; }\necho 2;⟧ }"));
            A.Eq(Loc.T("ext.break", "continue"), Refused("<?php\nforeach ([1] as $a) { ⟦if ($a) continue;\necho 2;⟧ }"));
            A.True(Refused("<?php\nfunction f($a) { ⟦extract($a);⟧ }").Contains("extract()"));
            A.True(Refused("<?php\nfunction f($a) { ⟦include 'x.php';⟧ }").Contains("include"));
            A.Eq(Loc.T("ext.exists", "part"), Refused("<?php\nfunction part() {}\n⟦echo 1;⟧"));
            A.Eq(Loc.T("ext.statements"), Refused("<?php\nif (1) { ⟦if (2) { echo 1; }⟧ else { echo 2; } }"));
            A.Eq(Loc.T("ext.cannot", "bind_result()"), Refused("<?php\nfunction f($s) { ⟦$s->bind_result($a);⟧ $s->fetch(); echo $a; }").Replace("bind_result", "bind_result"));
        }

        [Test] static void ExtractVariable()
        {
            SameRun("<?php\n$a = [1, 2];\necho ⟦count($a) * 2⟧, 'x';\n", "$part = count($a) * 2;\necho $part, 'x';", true);
            SameRun("<?php\nfunction f($r) {\n    if (⟦strlen($r['x'])⟧ > 2) {\n        echo 1;\n    }\n}\nf(['x' => 'abc']);\n", "    $part = strlen($r['x']);\n    if ($part > 2) {", true);
            SameRun("<?php\n$a = 1;\n⟦strlen('x');⟧\necho $a;\n", "$part = strlen('x');\necho", true);
            SameRun("<?php\nforeach (⟦[1, 2]⟧ as $x) echo $x;\n", "$part = [1, 2];\nforeach ($part as $x)", true);
            SameRun("<?php\nswitch (1) {\n    case 1:\n        echo ⟦'a' . 'b'⟧;\n}\n", "        $part = 'a' . 'b';\n        echo $part;", true);
            A.Eq(Loc.T("ext.sometimes"), Refused("<?php\n$a = null;\nif ($a && ⟦$a['x']⟧) echo 1;", true));
            A.Eq(Loc.T("ext.sometimes"), Refused("<?php\nwhile (⟦next($a)⟧) echo 1;", true));
            A.Eq(Loc.T("ext.sometimes"), Refused("<?php\nif ($a) echo ⟦f()⟧;", true));
            A.Eq(Loc.T("ext.sometimes"), Refused("<?php\n$f = fn($x) => ⟦$x + 1⟧;", true));
            A.Eq(Loc.T("ext.expression"), Refused("<?php\necho $a * ⟦$b + 1⟧;", true));
            A.Eq(Loc.T("ext.expression"), Refused("<?php\necho $a->⟦b()⟧;", true));
            A.Eq(Loc.T("ext.target"), Refused("<?php\n⟦$a['x']⟧ = 1;", true));
            A.Eq(Loc.T("ext.exists", "$part"), Refused("<?php\n$part = 1;\necho ⟦f(1)⟧;", true));
        }

        [Test] static void DocBlocks()
        {
            string doc(string s) { int p = s.IndexOf('|'); return PhpExtract.Doc(s.Remove(p, 1), p, "\n").Text; }
            A.Eq("<?php\nclass A {\n    /**\n     * \n     *\n     * @param int         $id\n     * @param string|null $name\n     * @param bool        $all\n     * @param mixed       ...$more\n     * @return array|null\n     * @throws RuntimeException\n     */\n    public function find(int $id, ?string $name, $all = false, ...$more)\n    {\n        if (!$id) throw new RuntimeException('x');\n        if ($all) return [];\n        return null;\n    }\n}",
                 doc("<?php\nclass A {\n    public function f|ind(int $id, ?string $name, $all = false, ...$more)\n    {\n        if (!$id) throw new RuntimeException('x');\n        if ($all) return [];\n        return null;\n    }\n}").Replace("false       $all", "bool        $all"));
            A.True(doc("<?php\nfunction f() {\n    echo |1;\n}").Contains(" * @return void\n"));
            A.True(doc("<?php\nfunction f($a) {| return $a > 1; }").Contains(" * @param mixed $a\n * @return mixed\n"));
            A.True(doc("<?php\nfunction f(): ?int {| return 1; }").Contains(" * @return int|null\n"));
            A.Eq("<?php\n/**\n * X\n * @param int $a\n * @param string $b\n * @return int\n */\nfunction f(int $a, string $b) {}", doc("<?php\n/**\n * X\n * @param int $a\n * @return int\n */\nfunction |f(int $a, string $b) {}"));
            A.Eq(Loc.T("doc.full"), A.Throws<RefactorException>(() => doc("<?php\n/**\n * X\n */\nfunction |f() {}")).Message);
            A.Eq(Loc.T("doc.noFunction"), A.Throws<RefactorException>(() => doc("<?php\n$a |= 1;")).Message);
        }

        [Test] static void ExtractKeepsTheMeaning()
        {
            // random programs: what they print is the same before and after
            if (Checks.Find("php", "").Length == 0) return;
            var rnd = new Random(int.TryParse(Environment.GetEnvironmentVariable("ACN_FUZZ"), out var seed) ? seed : 39);
            int done = 0, no = 0, bad = 0;
            for (int n = 0; n < (seed > 0 ? 1500 : 160); n++)
            {
                string gen(int depth, bool loop)
                {
                    string v() => "$" + "abcd"[rnd.Next(4)];
                    string ex() { switch (rnd.Next(7)) { case 0: return rnd.Next(9).ToString(); case 1: return v() + " + 1"; case 2: return v() + " * " + v(); case 3: return "(" + v() + " > 3 ? " + v() + " : 2)"; case 4: return "$l[" + rnd.Next(3) + "]"; case 5: return "count($l)"; default: return v(); } }
                    var o = "";
                    for (int i = 0, m = 1 + rnd.Next(4); i < m; i++)
                    {
                        var ind = new string(' ', 4 * depth);
                        switch (rnd.Next(depth > 3 ? 6 : 11))
                        {
                            case 0: case 1: o += ind + v() + " = " + ex() + " % 1000;\n"; break;
                            case 2: o += ind + v() + " += " + ex() + ";\n"; break;
                            case 3: o += ind + "echo " + ex() + ", ' ';\n"; break;
                            case 4: o += ind + "$l[] = " + ex() + ";\n"; break;
                            case 5: o += ind + (loop && rnd.Next(3) == 0 ? "if (" + ex() + " > 5) " + (rnd.Next(2) == 0 ? "break" : "continue") + ";\n" : "[" + v() + ", $e] = [" + ex() + ", " + ex() + "];\n"); break;
                            case 6: case 7: o += ind + "if (" + ex() + " > " + rnd.Next(5) + ") {\n" + gen(depth + 1, loop) + ind + "}" + (rnd.Next(2) == 0 ? " else {\n" + gen(depth + 1, loop) + ind + "}" : "") + "\n"; break;
                            case 8: o += ind + "for ($i" + depth + " = 0; $i" + depth + " < 3; $i" + depth + "++) {\n" + gen(depth + 1, true) + ind + "}\n"; break;
                            case 9: o += ind + "foreach (array_slice($l, 0, 3) as $k => " + v() + ") {\n" + gen(depth + 1, true) + ind + "}\n"; break;
                            default: o += ind + "$f = function ($a) use (" + v() + ".x) { $b = $a + 1; return $b; }; echo $f(" + v() + ");\n"; o = o.Replace(".x)", ")"); break;
                        }
                    }
                    return o;
                }
                var src = "<?php\nfunction t($a, $b, $c, $d, $l) {\n    $e = 0; $k = 0; $i1 = $i2 = $i3 = $i4 = 0;\n" + gen(1, false) + "    echo \"|\", $a, ' ', $b, ' ', $c, ' ', $d, ' ', $e, ' ', $k, ' ', implode(',', array_slice($l, 0, 20));\n}\nt(1, 2, 3, 4, [5, 6, 7]);\n";
                src = src.Replace("use ($a)", "use ($c)");
                var lines = src.Split('\n');
                int l0 = 3 + rnd.Next(Math.Max(1, lines.Length - 8)), l1 = l0 + rnd.Next(Math.Max(1, lines.Length - 6 - l0));
                int a = lines.Take(l0).Sum(x => x.Length + 1), b = lines.Take(l1 + 1).Sum(x => x.Length + 1);
                PhpExtract r;
                try { r = PhpExtract.Function(src, a, Math.Min(b, src.Length), "part", "    ", "\n", Ref39); } catch (RefactorException) { no++; continue; }
                var php = Checks.Find("php", "");
                string x1 = Checks.Ask(php, "-d max_execution_time=2 -d display_errors=1 -d html_errors=0 -d log_errors=0", src), y1 = Checks.Ask(php, "-d max_execution_time=2 -d display_errors=1 -d html_errors=0 -d log_errors=0", r.Text);
                done++;
                string c1(string z) => Regex.Replace(z, @" on line \d+", "");
                if (c1(x1) != c1(y1) && bad++ < 2) Console.WriteLine("DIFF\n" + src + "\n-----\n" + r.Text + "\n" + x1 + "\n" + y1);
            }
            Console.WriteLine($"     {done} random programs kept their output, {no} selections refused");
            A.Eq(0, bad);
        }

        [Test] static void VersionsOfPhp()
        {
            string at(string v, string code, params string[] own) => string.Join("|", PhpVersions.Check("<?php\n" + code, v, n => own.Contains(n)).Select(p => (p.Warning ? "~" : "!") + ("<?php\n" + code).Substring(p.Start, p.Length)));
            A.Eq("!mysql_query|!each", at("8.0", "mysql_query('x'); while (list($a) = each($b)) {}"));
            A.Eq("~each|~create_function", at("7.4", "each($b); create_function('', '');"));
            A.Eq("", at("8.5", "$o->each($b); A::mysql_query(1); function each2() {} // each($x)\n/* mysql_query(1) */ 'mysql_query(1)';"));
            A.Eq("", at("8.5", "if (!function_exists('utf8_encode')) {} utf8_encode($x); curl_close($c);", "curl_close"));
            A.Eq("~utf8_encode|~curl_close|~imagedestroy", at("8.5", "utf8_encode($x); curl_close($c); imagedestroy($i);"));
            A.Eq("~utf8_encode", at("8.4", "utf8_encode($x); curl_close($c); imagedestroy($i);"));
            A.Eq("!str_contains|!?->|!match|!public", at("7.4", "str_contains($a, 'b'); $a?->b(); $x = match($a) { 1 => 2 }; class A { function __construct(public int $x) {} }"));
            A.Eq("!enum|!readonly|!...", at("8.0", "enum E { case A; }\nclass B { public readonly int $x; }\n$f = strlen(...); f(...$x);"));
            A.Eq("", at("8.5", "enum E: string { case A = 'a'; case B = 'b'; }\nclass B { public readonly int $x; function f(?int $a = null, int|null $b = null, $c = null, mixed $d = null) {} }"));
            A.Eq("~int $a|~B|C $c", at("8.4", "function f(int $a = null, string $b = '', B|C $c = null) {}"));
            A.Eq("!(real)|!$php_errormsg", at("8.0", "$a = (real)$b; echo $php_errormsg;"));
            A.Eq("~(integer)|~(boolean)", at("8.5", "$a = (integer)$b; return (boolean) $c; f(integer);"));
            A.Eq("~${b", at("8.2", "$x = \"a ${b} {$c} $d\"; $y = '${b}';"));
            A.Eq("!{", at("8.0", "$c = $s{0}; if ($a) { $b = 1; } foreach ($x as $y) { f(); } function() use ($x) { g(); };"));
            A.Eq("!'/a/e'", at("7.4", "preg_replace('/a/e', 'b', $c); preg_replace('/ae/i', 'b', $c);"));
            A.Eq("!'magic_quotes_gpc'|~FILTER_SANITIZE_STRING", at("8.1", "ini_set('magic_quotes_gpc', 0); filter_var($x, FILTER_SANITIZE_STRING);"));
            A.Eq("!Foo", at("8.0", "class Foo { function Foo() {} }"));
            A.Eq("~fputcsv", at("8.4", "fputcsv($f, $r); fputcsv($f, $r, ',', '\"', ''); fputcsv($f, $r, escape: '');"));
            A.Eq("!implode|!parse_str", at("8.0", "implode($a, ','); implode(',', $a); parse_str($x); parse_str($x, $y);"));
            A.True(PhpVersions.Check("<?php strftime('%d');", "8.1", n => false)[0].Message.Contains("date()"));
            // what the lists say about functions is what the installed PHP says
            var php = Checks.Find("php", "");
            if (php.Length == 0) return;
            var ver = Checks.Ask(php, "", "<?php echo PHP_MAJOR_VERSION, '.', PHP_MINOR_VERSION;").Trim();
            if (!PhpVersions.All.Contains(ver)) return;
            var gone = PhpVersions.Removed(ver).ToList();
            var have = Checks.Ask(php, "", "<?php foreach (" + "['" + string.Join("','", gone) + "']" + " as $f) if (function_exists($f)) echo $f, ' ';").Trim();
            A.Eq("", have, "removed, but there in " + ver);
            var here = PhpVersions.Known(ver).ToList();
            var dep = Checks.Ask(php, "", "<?php foreach (" + "['" + string.Join("','", here) + "']" + " as $f) if (function_exists($f) && !(new ReflectionFunction($f))->isDeprecated()) echo $f, ' ';").Trim();
            A.Eq("", dep, "deprecated here, but not in " + ver);
        }

        [Test] static void WholeGitHistory()
        {
            // d = a merge of b and c, both from a
            string c(string id, string par, string refs = "") => "\u0001" + id + "\u0002" + par + "\u0002Я\u0002" + "100\u0002" + refs + "\u0002s " + id + "\u0002body\n";
            var l = LogCommit.Parse(c("d", "b c", "HEAD -> main, origin/main, origin/HEAD, tag: 1.0") + "\0" + c("c", "a", "side") + "\0" + c("b", "a") + "\0" + c("a", ""));
            A.Eq("0 1 0 0", string.Join(" ", l.Select(x => x.Lane)));
            A.Eq("main,origin/main,tag: 1.0", string.Join(",", l[0].Refs));
            A.True(l[0].Head && !l[1].Head && l[0].Parents.Length == 2 && l[0].Subject == "s d" && l[0].Body == "body");
            A.Eq("0>0 0>1", string.Join(" ", l[0].Lines.Select(x => x.from + ">" + x.to)));
            A.Eq("0>0 1>1", string.Join(" ", l[1].Lines.OrderBy(x => x.from).Select(x => x.from + ">" + x.to)));
            A.True(l[2].Lines.Any(x => x.from == 1 && x.to == 0) && l[2].Lines.Any(x => x.from == 0 && x.to == 0) && l[3].Lines.Count == 0, string.Join(" ", l[2].Lines));
            A.True(l[1].Color != l[0].Color && l[2].Color == l[0].Color);
            A.True(l[1].Fits("side") && l[1].Fits("s Я") && !l[1].Fits("zzz"));
            A.Eq("A new.txt|D old.txt|R b.txt a.txt|M x.txt", string.Join("|", LogCommit.Files("A\0new.txt\0D\0old.txt\0R100\0a.txt\0b.txt\0M\0x.txt\0").Select(f => (f.State + " " + f.Path + " " + f.From).Trim())));
            A.Eq("stash@{0} моё|stash@{1} main: abc text", string.Join("|", GitStash.Parse("stash@{0}\u0002" + "5\u0002On main: моё\nstash@{1}\u0002" + "5\u0002WIP on main: abc text\n").Select(x => x.Name + " " + x.Text)));
        }

        [Test] static void TwoFolders()
        {
            string a = Path.Combine(_tmp, "fa"), b = Path.Combine(_tmp, "fb");
            foreach (var d in new[] { a, b }) { Directory.CreateDirectory(Path.Combine(d, "x")); Directory.CreateDirectory(Path.Combine(d, ".git")); File.WriteAllText(Path.Combine(d, ".git", d == a ? "1" : "2"), ""); }
            File.WriteAllText(Path.Combine(a, "same.txt"), "1"); File.WriteAllText(Path.Combine(b, "same.txt"), "1");
            File.WriteAllText(Path.Combine(a, "x", "dif.txt"), "1"); File.WriteAllText(Path.Combine(b, "x", "dif.txt"), "2");
            File.WriteAllText(Path.Combine(a, "eol.txt"), "1\n2\n3\n"); File.WriteAllText(Path.Combine(b, "eol.txt"), "1\r\n2\r\n3\r\n");
            File.WriteAllText(Path.Combine(a, "left.txt"), "1"); File.WriteAllText(Path.Combine(b, "x", "right.txt"), "1");
            var e = new List<string>();
            A.Eq("e eol.txt|< left.txt|= same.txt|! x/dif.txt|> x/right.txt", string.Join("|", FolderCompare.Run(a, b, e, CancellationToken.None).Select(x => x.State + " " + x.Path)));
            FolderCompare.Copy(Path.Combine(a, "x", "dif.txt"), Path.Combine(b, "x", "dif.txt"));
            FolderCompare.Copy(Path.Combine(a, "left.txt"), Path.Combine(b, "new", "left.txt"));
            A.Eq("1", File.ReadAllText(Path.Combine(b, "x", "dif.txt")));
            A.Eq(1, FileHistory.List(Path.Combine(b, "x", "dif.txt")).Count, "the old text is kept");
            A.Eq(0, e.Count);
        }

        [Test] static void EditorConfigFiles()
        {
            A.Eq("111010110", string.Concat(new[] { ("*", "a/b.c"), ("*.php", "x/y.php"), ("*.{js,ts}", "a.ts"), ("*.{js,ts}", "a.css"), ("src/**.js", "src/a/b.js"), ("src/*.js", "src/a/b.js"), ("[Mm]akefile", "x/makefile"), ("a{1..3}.txt", "a2.txt"), ("/top.txt", "x/top.txt") }.Select(x => EditorConfig.Fits(x.Item1, x.Item2) ? "1" : "0")));
            var d = Path.Combine(_tmp, "ec", "sub", "deep");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(_tmp, "ec", ".editorconfig"), "[*]\nindent_style = tab\n");
            File.WriteAllText(Path.Combine(_tmp, "ec", "sub", ".editorconfig"), "# x\nroot = true\n\n[*]\nindent_style = space\nindent_size = 2 ; two\nend_of_line = lf\ninsert_final_newline = true\ntrim_trailing_whitespace = true\n[*.md]\ntrim_trailing_whitespace = false\n[*.php]\nindent_size=4\ncharset = utf-8-bom\n");
            var c = EditorConfig.For(Path.Combine(d, "a.php"));
            A.True(c.Tabs == false && c.Size == 4 && c.LineEnd == Eol.Lf && c.Trim == true && c.FinalNewLine == true && c.Charset == "utf-8-bom");
            A.Eq("a\nb\n", c.Apply("a  \r\nb"));
            A.True(EditorConfig.For(Path.Combine(d, "a.md")).Trim == false && EditorConfig.For(Path.Combine(d, "a.md")).Size == 2);
            A.True(EditorConfig.For(Path.Combine(_tmp, "ec", "x.txt")).Tabs == true && EditorConfig.For(Path.Combine(_tmp, "x.txt")).Empty);
        }

        [Test] static void TagsOfAPage()
        {
            string close(string t) { int p = t.IndexOf('|'); return HtmlTags.Close(t.Remove(p, 1), p); }
            string end(string t) { int p = t.IndexOf('|'); return HtmlTags.End(t.Remove(p, 1), p); }
            string pair(string t) { int p = t.IndexOf('|'); t = t.Remove(p, 1); var r = HtmlTags.Partner(t, p); return r == null ? "" : t.Substring(r.Value.at, r.Value.length) + "@" + r.Value.at + " " + t.Substring(r.Value.other, r.Value.length) + "@" + r.Value.other; }
            A.Eq("</div>", close("<div>|"));
            A.Eq("</div>", close("<div><div>|</div>"));
            A.Eq("", close("<div>|</div>"));
            A.Eq("", close("<div class='a'><p>x</p>|</div>"));
            A.Eq("", close("<br>|"));
            A.Eq("", close("<img src='a>b'>|"));
            A.Eq("", close("<x-card/>|"));
            A.Eq("</a>", close("<a href=\"<?= $a > 1 ? 'x' : \"y\" ?>\">|"));
            A.Eq("", close("<?php if ($a <b>|1) ?>"));
            A.Eq("", close("<!-- <div>| -->"));
            A.Eq("", close("if (a <b && c>|d)</b>"));
            A.Eq("div>", end("<div><p>текст</|"));
            A.Eq("b>", end("<div><b>x</|</div>"));
            A.Eq("", end("<div></div></|"));
            A.Eq("div@1 div@19", pair("<d|iv><div>x</div></div>"));
            A.Eq("div@19 div@1", pair("<div><div>x</div></d|iv>"));
            A.Eq("", pair("<div>a|</div>"));
            A.Eq("ul@1 ul@16", pair("<ul|><li>a<li>b</ul>"));
            A.Eq("a@1 a@31", pair("<a|><!-- </a> --><?= '</a>' ?></a>"));
            A.Eq("div@1 div@36", pair("<d|iv><script>if (a<div) '</p>'</script></div>".Replace("'</p>'", "x")));
            A.Eq("", HtmlTags.Close("<Br>", 4));
            A.Eq("</Br>", HtmlTags.Close("<Br>", 4, true));
        }

        [Test] static void PlacesOfUse()
        {
            var t = "<?php\nfunction load($a) {}\nclass Shop extends Base { function add(int $n, ?Item $i): Shop { return $this->load($n); } }\n// load(1) add\nload(1); load(2);\n$s = new Shop; $s->add(1, null); Shop::add(2);\narray_map('load', $x); usort($l, [$s, 'add']); $x['load'] = 1; echo 'load';\n#[Load(1)] f(load: 1);\n";
            var c = PhpUses.Count(t);
            int n(string k) => c.TryGetValue(k, out var x) ? x : 0;
            A.Eq(3, n("f:load"));
            A.Eq(3, n("m:add"));
            A.Eq(1, n("m:load"));
            A.Eq(3, n("c:shop"));
            A.Eq(1, n("c:item"));
            A.Eq(1, n("c:base"));
            foreach (var u in PhpUses.Scan(t)) A.Eq(u.Key.Substring(2), t.Substring(u.Start, u.Length).ToLowerInvariant());
            A.Eq("m:add", PhpUses.KeyOf(new Definition { Kind = "function", Class = "Shop", Name = "Add" }));

            // of the whole project, the open text as it is now
            var dir = Path.Combine(_tmp, "uses");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "a.php"), t);
            File.WriteAllText(Path.Combine(dir, "b.php"), "<?php load(5);");
            var ix = new ProjectIndex();
            ix.Update(dir, CancellationToken.None);
            A.Eq(4, ix.Uses("f:load", "", new Dictionary<string, int>()));
            A.Eq(6, ix.Uses("f:load", Path.Combine(dir, "b.php"), PhpUses.Count("<?php load(1); load(2); load(3);")));
        }

        [Test] static void FileInTheFolder()
        {
            A.True(ProjectFolder.Holds(@"D:\web", @"d:\Web\include\a.php"));
            A.True(ProjectFolder.Holds(@"D:\web\", @"D:\web\a.php"));
            A.True(ProjectFolder.Holds(@"D:\", @"D:\a.php"));
            A.True(!ProjectFolder.Holds(@"D:\web", @"D:\web2\a.php"), "a name that only begins the same");
            A.True(!ProjectFolder.Holds(@"D:\web", @"D:\a.php") && !ProjectFolder.Holds("", @"D:\a.php") && !ProjectFolder.Holds(@"D:\web", ""));
        }

        [Test] static void FolderOfAFile()
        {
            var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\GitHub\tracker\.git", @"D:\web\.htaccess", @"D:\web\include\.htaccess", @"C:\Users\me\package.json", @"D:\.git" };
            string of(string p, params string[] known) => ProjectFolder.Of(p, known, there.Contains, @"C:\Users\me");
            A.Eq(@"D:\GitHub\tracker", of(@"D:\GitHub\tracker\include\a.php", @"D:\GitHub"), "the repository, not the folder over it");
            A.Eq(@"D:\web", of(@"D:\web\include\a.php"), "the highest one with a sign");
            A.Eq(@"D:\web", of(@"D:\web\chat.php", @"D:\"), "a whole drive is no project");
            A.Eq(@"E:\old", of(@"E:\old\x\a.php", @"D:\web", @"E:\old\"), "open before");
            A.Eq("", of(@"C:\Users\me\Downloads\a.txt"), "a file on its own");
            A.Eq("", of(@"C:\xampp\php\logs\php_error_log", @"D:\web"));
            A.Eq("", of(@"D:\a.php"));
            A.Eq("", of(""));
            A.True(ProjectFolder.Twins(@"D:\web", @"D:\web\include\a.php", @"D:\GitHub\tracker", @"d:\github\tracker\Include\a.php"));
            A.True(!ProjectFolder.Twins(@"D:\web", @"D:\web\a.php", @"D:\GitHub\tracker", @"D:\GitHub\tracker\include\a.php"), "another place");
            A.True(!ProjectFolder.Twins(@"D:\web", @"D:\web\a.php", @"D:\web\", @"D:\web\a.php") && !ProjectFolder.Twins("", @"D:\a.php", @"D:\web", @"D:\web\a.php"));
        }

        [Test] static void NamesOfValues()
        {
            var php = Php;
            string h(string t) => string.Join(" / ", PhpHints.Find("<?php\nfunction rows($db, int $category, $page = 1, ...$more) {}\nfunction one($x) {}\n" + t, php, null).Select(x => x.Key + " " + x.Value));
            A.Eq("3 category: 3  ·  page: 1", h("rows($db, 3, 1);"));
            A.Eq("3 db: null  ·  category: -2  ·  page: []", h("rows(null, -2, []);"));
            A.Eq("", h("rows($db, $category, page: 1); one(5); rows(...$a);"));
            A.Eq("", h("rows($db, $c, $d, 1, 2);"));
            A.Eq("4 category: 'очень длинный те…", h("rows($db,\n 'очень длинный текст запроса', $p);"));
        }

        [Test] static void BreakNotes()
        {
            string p(string s) => string.Join("|", DebugBreak.Pieces(s).Select(x => (x.code ? "=" : "") + x.text));
            A.Eq("id |=$id|, имя |=$u['a}b']|!", p("id {$id}, имя {$u['a}b']}!"));
            A.Eq("=$user->name", p(" $user->name "));
            A.Eq("просто {} текст {", p("просто {} текст {"));
            A.Eq("=array_map(function($x) { return $x; }, $a)", p("{array_map(function($x) { return $x; }, $a)}"));
            A.Eq("$a и $b", p("$a и $b"));
            var b = new DebugBreak { Note = "?$id == 5" };
            A.Eq("$id == 5", b.Condition);
            b.Note = "!x {$x}";
            A.Eq("x {$x}", b.Log);
            A.Eq("!x {$x}", b.Note);
        }

        [Test] static void EditsOfTheModel()
        {
            A.Eq("    if ($a) {\r\n        b();\r\n    }\r\n", AiClient.EditText("Конечно:\n```php\nif ($a) {\n    b();\n}\n```\n", "    b();\r\n"));
            A.Eq("    b(1);", AiClient.EditText("<code>\n    b(1);\n</code>", "    b();"));
            A.Eq("/**\n * ```x```\n */\nf();\n", AiClient.EditText("/**\n * ```x```\n */\nf();", "f();\n"));
            A.Eq("", AiClient.EditText("```\n\n```", "f();"));
        }

        [Test] static void PullRequests()
        {
            string r(string s) => GitHubApi.Repo(s) is var x && x != null ? x.Value.owner + "/" + x.Value.name : "";
            A.Eq("Ruf790/artcore-notepad", r("https://github.com/Ruf790/artcore-notepad.git"));
            A.Eq("Ruf790/a.b", r("git@github.com:Ruf790/a.b"));
            A.Eq("a/b", r("https://user:key@github.com/a/b/"));
            A.Eq("", r("https://gitlab.com/a/b.git"));
            A.Eq("", r("https://github.com.evil.com/a/b"));
            A.Eq("gho_x", GitHubApi.TokenOf("protocol=https\nhost=github.com\nusername=u\npassword=gho_x\r\n"));
            var l = new System.Net.HttpListener();
            l.Prefixes.Add("http://127.0.0.1:18890/");
            l.Start();
            string put = "", auth = "";
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = l.GetContext();
                        var u = c.Request.Url!.PathAndQuery;
                        auth = c.Request.Headers["Authorization"] ?? "";
                        string t = "{\"message\":\"Not Found\"}";
                        if (c.Request.HttpMethod == "PUT") { put = u + new StreamReader(c.Request.InputStream).ReadToEnd(); if (!put.Contains("abc")) { c.Response.StatusCode = 409; t = "{\"message\":\"Head branch was modified\"}"; } else t = "{\"merged\":true}"; }
                        else if (u.Contains("/pulls?state=open")) t = "[{\"number\":7,\"title\":\"Скидки\",\"user\":{\"login\":\"ruf\"},\"head\":{\"ref\":\"sale\",\"sha\":\"abc\",\"repo\":{\"full_name\":\"o/n\"}},\"base\":{\"ref\":\"main\",\"sha\":\"def\"},\"body\":null,\"state\":\"open\",\"draft\":false,\"merged_at\":null,\"updated_at\":\"2026-12-23T10:00:00Z\"}]";
                        else if (u.Contains("/files")) t = "[{\"filename\":\"a b.php\",\"status\":\"renamed\",\"previous_filename\":\"c.php\",\"additions\":2,\"deletions\":1}]";
                        else if (u.Contains("/check-runs")) t = "{\"check_runs\":[{\"name\":\"tests\",\"status\":\"completed\",\"conclusion\":\"success\"},{\"name\":\"windows\",\"status\":\"in_progress\",\"conclusion\":null}]}";
                        else if (u.Contains("/status")) t = "{\"statuses\":[{\"context\":\"ci\",\"state\":\"failure\"}]}";
                        else if (u.Contains("/contents/a%20b.php?ref=abc")) t = "<?php // текст\n";
                        else c.Response.StatusCode = 404;
                        var b = Encoding.UTF8.GetBytes(t);
                        c.Response.OutputStream.Write(b, 0, b.Length);
                        c.Response.Close();
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
            var was = GitHubApi.Server;
            GitHubApi.Server = "http://127.0.0.1:18890";
            try
            {
                var g = new GitHubApi { Owner = "o", Name = "n", Token = "key" };
                var p = g.Pulls(false).Single();
                A.Eq("7 Скидки ruf sale main", p.Number + " " + p.Title + " " + p.Author + " " + p.Head + " " + p.Base);
                A.Eq("Bearer key", auth);
                A.True(!p.Merged && p.Mergeable == null && p.Body == "");
                var f = g.Files(7).Single();
                A.Eq("R a b.php c.php +2 -1", f.State + " " + f.Path + " " + f.From + " +" + f.Added + " -" + f.Removed);
                var k = g.Checks("abc");
                A.Eq("bad ci, run windows, ok tests", string.Join(", ", k.Select(x => x.State + " " + x.Name)));
                A.Eq("bad", GitHubApi.Together(k));
                A.Eq("run", GitHubApi.Together(k.Skip(1)));
                A.Eq("<?php // текст\n", g.Text("a b.php", "abc"));
                A.Eq("", g.Text("нет.php", "abc"));
                g.Merge(7, "abc", "squash");
                A.True(put.StartsWith("/repos/o/n/pulls/7/merge") && put.Contains("squash"), put);
                try { g.Merge(7, "old", "merge"); A.True(false); } catch (IOException ex) { A.Eq("Head branch was modified", ex.Message); }
                try { g.Pull(9); A.True(false); } catch (IOException ex) { A.Eq(Loc.T("gh.notFound"), ex.Message); }
            }
            finally { GitHubApi.Server = was; l.Stop(); }
        }

        [Test] static void GitHubMore()
        {
            A.Eq("my-shop", GitHubApi.RepoName(" my shop! "));
            A.Eq("a.b_c", GitHubApi.RepoName(".a.b_c."));
            A.Eq("", GitHubApi.RepoName("Магазин"));
            string a(string s) => GitHubApi.CloneAddress(s);
            A.Eq("https://github.com/Ruf790/artcore-notepad.git", a("Ruf790/artcore-notepad"));
            A.Eq("https://github.com/a/b.git", a("https://github.com/a/b/tree/main/src"));
            A.Eq("https://github.com/a/b.git", a(" https://github.com/a/b.git "));
            A.Eq("git@github.com:a/b.git", a("git@github.com:a/b.git"));
            A.Eq("https://gitlab.com/x/y", a("https://gitlab.com/x/y"));
            // nothing that runs a program or is taken for an option
            foreach (var x in new[] { "", "ext::sh -c whoami", "--upload-pack=x", "-a/b", "file:///c:/x", "C:\\x", "ssh://-oProxyCommand=x/y", "a b/c" }) A.Eq("", a(x), x);
            A.Eq("b|c|y", string.Join("|", GitHubApi.FolderOf("https://github.com/a/b.git"), GitHubApi.FolderOf("git@h:c.git"), GitHubApi.FolderOf("https://h/x/y/")));
            A.Eq("", GitHubApi.FolderOf("https://h/.."));
            A.Eq("1.0.1|v1.4.10|2.0.0-rc2|1.0.0|build-010", string.Join("|", new[] { "1.0.0", "v1.4.9", "2.0.0-rc1", "", "build-009" }.Select(GitHubApi.NextTag)));
            A.True(new[] { "1.0", "v1.0-rc1", "claude/x-1" }.All(GitHubApi.GoodRef));
            foreach (var x in new[] { "", "-a", "a b", "a..b", "a.lock", "/a", "a/", "a~1", "a:b", "@{x", "a.", "a/.b" }) A.True(!GitHubApi.GoodRef(x), x);

            var l = new System.Net.HttpListener();
            l.Prefixes.Add("http://127.0.0.1:18891/");
            l.Start();
            var seen = new List<string>();
            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        var c = l.GetContext();
                        var u = c.Request.HttpMethod + " " + c.Request.Url!.PathAndQuery;
                        var body = new StreamReader(c.Request.InputStream).ReadToEnd();
                        lock (seen) seen.Add(u + " " + body);
                        int code = 200;
                        string t;
                        if (u == "GET /user") t = "{\"login\":\"ivan\",\"id\":3000000000,\"name\":null}";
                        else if (u.StartsWith("GET /user/repos")) t = u.EndsWith("page=1") ? "[" + string.Join(",", Enumerable.Range(0, 100).Select(i => "{\"name\":\"r" + i + "\",\"full_name\":\"ivan/r" + i + "\",\"private\":true,\"description\":null}")) + "]" : "[{\"name\":\"last\",\"full_name\":\"ivan/last\"}]";
                        else if (u == "POST /user/repos") { if (body.Contains("\"taken\"")) { code = 422; t = "{\"message\":\"Repository creation failed.\",\"errors\":[{\"resource\":\"Repository\",\"code\":\"custom\",\"field\":\"name\",\"message\":\"name already exists on this account\"}]}"; } else t = "{\"name\":\"shop\",\"clone_url\":\"https://github.com/ivan/shop.git\"}"; }
                        else if (u.StartsWith("GET /repos/o/n/issues?")) t = "[{\"number\":5,\"title\":\"Не ищет\",\"user\":{\"login\":\"p\"},\"comments\":2,\"labels\":[{\"name\":\"bug\"}],\"state\":\"open\"},{\"number\":6,\"title\":\"PR\",\"pull_request\":{}}]";
                        else if (u.Contains("/issues/7/comments") && u.StartsWith("GET")) t = "[{\"user\":{\"login\":\"b\"},\"body\":\"второй\",\"created_at\":\"2026-12-02T10:00:00Z\"}]";
                        else if (u.Contains("/pulls/7/reviews")) t = "[{\"user\":{\"login\":\"a\"},\"body\":\"\",\"state\":\"APPROVED\",\"submitted_at\":\"2026-12-03T10:00:00Z\"},{\"user\":{\"login\":\"a\"},\"body\":\"\",\"state\":\"COMMENTED\",\"submitted_at\":\"2026-12-01T10:00:00Z\"}]";
                        else if (u.Contains("/pulls/7/comments")) t = "[{\"user\":{\"login\":\"a\"},\"body\":\"первый\",\"path\":\"x.php\",\"line\":null,\"original_line\":9,\"created_at\":\"2026-12-01T10:00:00Z\"}]";
                        else if (u.Contains("/git/ref/tags/1.0")) t = "{\"ref\":\"refs/tags/1.0\"}";
                        else if (u.Contains("/assets")) t = "{}";
                        else if (u.Contains("/generate-notes")) t = "{\"body\":\"* PR 1\"}";
                        else if (u.Contains("/releases")) { var one = "{\"id\":77,\"tag_name\":\"1.1\",\"name\":\"1.1\",\"draft\":true,\"upload_url\":\"http://127.0.0.1:18891/repos/o/n/releases/77/assets{?name,label}\",\"assets\":[{\"name\":\"a.exe\",\"size\":3000000000,\"download_count\":4}]}"; t = u.StartsWith("GET") && !u.Contains("/77") ? "[" + one + "]" : one; }
                        else if (u.StartsWith("POST") || u.StartsWith("PATCH")) t = "{\"number\":8,\"head\":{\"ref\":\"sale\"}}";
                        else { code = 404; t = "{\"message\":\"Not Found\"}"; }
                        c.Response.StatusCode = code;
                        var b = Encoding.UTF8.GetBytes(t);
                        c.Response.OutputStream.Write(b, 0, b.Length);
                        c.Response.Close();
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
            string last() { lock (seen) return seen[seen.Count - 1]; }
            var was = GitHubApi.Server;
            GitHubApi.Server = "http://127.0.0.1:18891";
            try
            {
                var g = new GitHubApi { Owner = "o", Name = "n", Token = "key" };
                A.Eq("ivan 3000000000 ", g.Me().Login + " " + g.Me().Id + " " + g.Me().Name);
                var r = g.Repos();
                A.True(r.Count == 101 && r[0].Private && r[0].About == "" && r[100].FullName == "ivan/last", r.Count + "");
                A.Eq("https://github.com/ivan/shop.git", g.CreateRepo("shop", "о", true).CloneUrl);
                A.True(last().Contains("\"private\":true"), last());
                try { g.CreateRepo("taken", "", true); A.True(false); } catch (IOException ex) { A.Eq("name already exists on this account", ex.Message); }
                var i = g.Issues(false).Single();
                A.Eq("5 Не ищет p 2 bug", i.Number + " " + i.Title + " " + i.Author + " " + i.Notes + " " + i.Labels[0]);
                A.Eq("line x.php:9 первый; второй;ok  ", string.Join(";", g.Talk(7, true).Select(n => n.Kind + " " + n.Place + (n.Place == "" ? "" : " ") + n.Text + (n.Kind == "ok" ? " " : ""))));
                A.Eq("sale", g.CreatePull("T", "sale", "main", "B", true).Head);
                A.True(last().StartsWith("POST /repos/o/n/pulls {") && last().Contains("\"draft\":true") && last().Contains("\"base\":\"main\""), last());
                g.SetOpen(7, false);
                A.True(last().StartsWith("PATCH /repos/o/n/issues/7") && last().Contains("closed"), last());
                g.Say(7, "да");
                A.True(last().StartsWith("POST /repos/o/n/issues/7/comments") && last().Contains("да"), last());
                A.True(g.HasTag("1.0") && !g.HasTag("2.0"));
                A.Eq("* PR 1", g.NotesFor("1.1", "main", "1.0"));
                var rel = g.Releases().Single();
                A.True(rel.Draft && rel.Id == 77 && rel.Files[0].Size == 3000000000 && rel.Files[0].Downloads == 4);
                g.PublishDraft(77);
                A.True(last().StartsWith("PATCH /repos/o/n/releases/77") && last().Contains("\"draft\":false"), last());
                var f = Path.Combine(_tmp, "файл 1.zip");
                File.WriteAllText(f, "содержимое");
                double part = 0;
                g.Upload(rel, f, x => part = x, CancellationToken.None);
                A.True(part == 1 && last().Contains("/77/assets?name=" + Uri.EscapeDataString("файл 1.zip")) && last().EndsWith("содержимое"), last());
                int n0 = seen.Count;
                try { g.Upload(new Release { UploadUrl = "https://uploads.github.com.evil.com/x{?name}" }, f, null, CancellationToken.None); A.True(false); } catch (IOException) { }
                A.Eq(n0, seen.Count, "the key does not go anywhere else");
            }
            finally { GitHubApi.Server = was; l.Stop(); }
        }

        [Test] static void PasswordsBeforePublishing()
        {
            string at(string path, string text) => string.Join(" ", Secrets.InText(path, text).Select(s => s.Line + s.Kind));
            var key = "ghp_" + new string('a', 20) + "1234567890123456";
            A.Eq("2password", at("include/config.php", "<?php\n$config['database']['password'] = 'qwerty';\n$config['database']['table'] = 'mybb';"));
            A.Eq("1password", at("a.php", "define('DB_PASSWORD', 'se7en!x');"));
            A.Eq("1password 2token", at(".env", "DB_PASSWORD=letmein\nAPP_KEY_SECRET=abc123def\nDEBUG=true\nPASSWORD_MIN=8"));
            A.Eq("1token", at("a.js", "fetch(u, {headers: {a: '" + key + "'}})"));
            A.Eq("1private", at("k.pem", "-----BEGIN " + "RSA PRIVATE KEY-----\nMII"));
            A.Eq("1password", at("a.php", "$u = 'https://user:s3cretX@host.com/x.git';"));
            A.Eq("1token", at("bot.py", "BOT_TOKEN = '123456789:AA" + "Hdqwertyuiopasdfghjklzxcvbnm12345'"));
            // names of fields, rules, examples, translations, code
            foreach (var (p, t) in new[]
            {
                ("a.php", "$password = $_POST['password'];"), ("a.php", "'password' => 'required|min:8',"), ("a.php", "$token = md5($x);"), ("form.html", "<input type=\"password\" name=\"password2\">"),
                ("a.php", "$pass = 'password';"), ("lang/ru/user.lang.php", "$l['password'] = 'Password1';"), ("a.php", "$lang['password'] = 'Введите пароль 1';"), ("config.php", "$config['password'] = 'changeme';"),
                ("config.php", "$config['password'] = '';"), ("a.js", "const token = \"${x}1\";"), ("a.css", "--token: \"\\f007\";"), ("a.php", "$bypass = 'abc12345';"), ("a.php", "$compass = 'n0rth-west';"), ("a.md", "https://user:<password1>@host/x"),
                (".env.example", "PASSWORD=your_password1"),
            }) A.Eq("", at(p, t), p + ": " + t);
            A.Eq("0dump", at("db.sql", string.Concat(Enumerable.Repeat("INSERT INTO `users` VALUES (1);\n", 6))));
            A.Eq("", at("install.sql", "CREATE TABLE x (id INT);"));
            A.Eq("env private dump  ", string.Join(" ", new[] { "a/.env", "id_rsa", "b.sql.gz", ".env.example", "id_rsa.pub" }.Select(x => Secrets.InName(x)?.Kind ?? "")));
            var one = Secrets.InText("c.php", "$db_pass = 'qwerty123456';")[0];
            A.True(!one.Shown.Contains("123456"), "never shown in full");
            A.Eq("/a/my\\ file\\[1\\].php", Secrets.Ignore("a\\my file[1].php"));

            // what older commits brought in and later ones took away
            if (Checks.Find("git", "").Length == 0) return;
            var d = Path.Combine(_tmp, "secrets");
            Directory.CreateDirectory(d);
            string git(string a)
            {
                var psi = new System.Diagnostics.ProcessStartInfo("git", a) { WorkingDirectory = d, RedirectStandardOutput = true, UseShellExecute = false };
                using (var p = System.Diagnostics.Process.Start(psi)!) { var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return o; }
            }
            git("init -q"); git("config user.email t@example.com"); git("config user.name t");
            File.WriteAllText(Path.Combine(d, "my config.php"), "<?php\n\n$db_password = 'tr0ub4dor';\n");
            File.WriteAllText(Path.Combine(d, ".env"), "X=1\n");
            git("add -A"); git("commit -q -m one");
            File.WriteAllText(Path.Combine(d, "my config.php"), "<?php\n\n$db_password = getenv('P');\n");
            File.Delete(Path.Combine(d, ".env"));
            git("add -A"); git("commit -q -m two");
            var log = Secrets.InLog(git(string.Join(" ", Secrets.LogArguments.Select(x => "\"" + x + "\""))));
            A.Eq(".env env 0, my config.php password 3", string.Join(", ", log.Select(s => s.Path + " " + s.Kind + " " + s.Line).OrderBy(x => x, StringComparer.Ordinal)));
            A.True(log.All(s => s.Commit.Length == 40));
        }

        [Test] static void NumbersAndBytes()
        {
            string n(string f, int s, int c, bool al = false) => string.Join(" ", Numbering.Make(f, s, c, al));
            A.Eq("1 2 3", n("1", 1, 3));
            A.Eq("08 09 10", n("08", 1, 3));
            A.Eq("id-9) id-11)", n("id-9)", 2, 2));
            A.Eq("(-1) (0) (1)", n("(-1)", 1, 3));
            A.Eq(" 9. 10.", n("9.", 1, 2, true));
            A.Eq("y z aa", n("y", 1, 3));
            A.Eq("5 0 -5", n("5", -5, 3));
            A.Throws<FormatException>(() => n("", 1, 2));
            var f = Path.Combine(_tmp, "b.bin");
            var data = new byte[70000];
            data[3] = 65; data[65535] = 0xDE; data[65536] = 0xAD; data[69999] = 1;
            File.WriteAllBytes(f, data);
            using (var h = new HexFile(f))
            {
                A.Eq(4375, h.Rows);
                A.Eq(("00000000", "00 00 00 41 00 00 00 00  00 00 00 00 00 00 00 00 ", "···A············"), h.Row(0));
                A.Eq(65535L, h.Find(HexFile.Pattern("DE AD"), 0, CancellationToken.None));
                A.Eq(3L, h.Find(HexFile.Pattern("A"), 60000, CancellationToken.None), "round");
                A.Eq(-1L, h.Find(HexFile.Pattern("нет"), 0, CancellationToken.None));
            }
            A.Eq("0xDEAD|face", string.Join("|", HexFile.Pattern("0xDEAD").Length == 2 ? "0xDEAD" : "?", Encoding.UTF8.GetString(HexFile.Pattern("face"))));
        }

        /// <summary>The welcome page stayed at 3.8 up to 4.0.1: now a version without its news does not get through the tests.</summary>
        [Test] static void NewsOfThisVersion()
        {
            A.Eq(News.Minor(AppInfo.Version), News.All[0].Version, "News.All needs an entry for this version");
            if (!AppInfo.Version.EndsWith(".0")) A.Eq(AppInfo.Version, News.Fixes[0], "News.Fixes needs an entry for this version");
            A.Eq("4.0", News.Minor("4.0.2"));
            A.Eq("4.0.2|4.0.1", string.Join("|", News.FixesOf("4.0")));
            A.True(News.All.Select(v => new Version(v.Version)).SequenceEqual(News.All.Select(v => new Version(v.Version)).OrderByDescending(v => v)), "the newest first");

            var commands = Regex.Matches(File.ReadAllText(Path.Combine(Root, "src/Notepad/MainWindow.Commands.cs")), @"(?<![\w.])(?:Add|ed|sci)\(""(\w+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            var icons = File.ReadAllText(Path.Combine(Root, "src/Notepad/MainWindow.Pages.cs"));
            var things = News.All.SelectMany(v => v.Things).ToList();
            A.Eq(things.Count, things.Select(t => t.Id).Distinct().Count());
            foreach (var t in things)
            {
                A.True(Loc.Both(t.TitleKey).Length == 2 && Loc.Both(t.TextKey).Length == 2, t.Id);
                A.True(t.Command == "" || commands.Contains(t.Command), t.Command);
                A.True(icons.Contains("[\"" + t.Id + "\"] = Fa."), "icon of " + t.Id);
            }
            foreach (var f in News.Fixes) A.True(Loc.Both("fix." + f).Length == 2, f);
            // no number of a version by hand in the texts of the page
            foreach (var x in Loc.Both("wel.news")) A.True(x.Contains("{0}") && !Regex.IsMatch(x, @"\d\.\d"), x);
        }

        [Test] static void SameVersionEverywhere()
        {
            A.True(File.ReadAllText(Path.Combine(Root, "src/Notepad/ArtCoreNotepad.csproj")).Contains("<Version>" + AppInfo.Version + "</Version>"), "csproj");
            A.True(File.ReadAllText(Path.Combine(Root, "src/Notepad/ArtCoreNotepad.csproj")).Contains("<FileVersion>" + AppInfo.Version + ".0</FileVersion>"), "csproj FileVersion");
            A.True(File.ReadAllText(Path.Combine(Root, "setup.iss")).Contains("#define AppVersion   \"" + AppInfo.Version + "\""), "setup.iss");
        }
    }
}
