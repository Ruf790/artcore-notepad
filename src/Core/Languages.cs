using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>What a piece of code is; every theme has a colour for each.</summary>
    public enum Tok { Text, Keyword, Type, String, Comment, Number, Variable, Function, Operator, Preproc, Tag, Attr, Error, Added, Removed, Header }

    public sealed class Language
    {
        public string Id = "", Title = "", Lexer = "";
        public string[] Ext = new string[0];
        /// <summary>Whole file names (Makefile, .htaccess).</summary>
        public string[] Names = new string[0];
        public string[] Keywords = new string[0];
        /// <summary>"number:token" pairs of the lexer's styles, "a-b:token" for ranges.</summary>
        public Dictionary<int, Tok> Styles = new Dictionary<int, Tok>();
        public string LineComment = "", BlockOpen = "", BlockClose = "";
        public string IconKey = "txt";
        /// <summary>Lines that start a function, a class, a section: group "n" is the name.</summary>
        public Regex? Outline;
        public bool IndentAfterColon;
    }

    public sealed class OutlineItem
    {
        public string Name = "";
        /// <summary>From 1.</summary>
        public int Line;
        public int Indent;
    }

    public static class Languages
    {
        public static readonly List<Language> All = new List<Language>();
        public static Language Plain => All[0];

        public static Language Get(string? id) => All.FirstOrDefault(l => l.Id == id) ?? Plain;

        /// <summary>By the whole name, the extension, then the first line (#!, &lt;?php, &lt;?xml).</summary>
        public static Language Detect(string? path, string? firstLine = null)
        {
            if (!string.IsNullOrEmpty(path))
            {
                var name = Path.GetFileName(path)!;
                var l = All.FirstOrDefault(x => x.Names.Contains(name, StringComparer.OrdinalIgnoreCase));
                if (l != null) return l;
                var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
                l = All.FirstOrDefault(x => x.Ext.Contains(ext));
                if (l != null) return l;
            }
            var f = (firstLine ?? "").TrimStart('\uFEFF', ' ', '\t');
            if (f.StartsWith("<?php")) return Get("php");
            if (f.StartsWith("<?xml")) return Get("xml");
            if (f.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) || f.StartsWith("<html", StringComparison.OrdinalIgnoreCase)) return Get("html");
            if (f.StartsWith("#!"))
            {
                if (f.Contains("python")) return Get("python");
                if (f.Contains("php")) return Get("php");
                if (f.Contains("node")) return Get("js");
                if (f.Contains("perl")) return Get("perl");
                if (f.Contains("ruby")) return Get("ruby");
                if (f.Contains("sh")) return Get("bash");
            }
            return Plain;
        }

        public static string Filter()
        {
            return string.Join("|", All.Where(l => l.Ext.Length > 0).OrderBy(l => l.Title, StringComparer.OrdinalIgnoreCase)
                                       .Select(l => l.Title + "|" + string.Join(";", l.Ext.Select(e => "*." + e))));
        }

        public static List<OutlineItem> Outline(Language lang, string text)
        {
            var r = new List<OutlineItem>();
            if (lang.Outline == null) return r;
            int line = 1, pos = 0;
            try
            {
                for (var m = lang.Outline.Match(text); m.Success && r.Count < 5000; m = m.NextMatch())
                {
                    var g = m.Groups["n"];
                    if (!g.Success) g = m;
                    for (; pos < g.Index; pos++)
                        if (text[pos] == '\n' || text[pos] == '\r' && (pos + 1 >= text.Length || text[pos + 1] != '\n')) line++;
                    var name = g.Value.Trim();
                    if (name.Length == 0 || NotNames.Contains(name)) continue;
                    var ind = m.Groups["i"];
                    r.Add(new OutlineItem { Name = name, Line = line, Indent = ind.Success ? ind.Value.Replace("\t", "    ").Length : 0 });
                }
            }
            catch (RegexMatchTimeoutException) { }
            return r;
        }

        // "else if (…) {" looks like a C function to a regular expression
        static readonly HashSet<string> NotNames = new HashSet<string> { "if", "for", "while", "switch", "catch", "return", "else", "foreach", "using", "lock", "function", "new", "throw", "sizeof", "do" };

        // ------------------------------------------------------------------ definitions

        static Dictionary<int, Tok> St(string spec)
        {
            var d = new Dictionary<int, Tok>();
            foreach (var p in spec.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = p.Split(':');
                var tok = Codes[kv[1]];
                foreach (var part in kv[0].Split(','))
                {
                    var ab = part.Split('-');
                    for (int i = int.Parse(ab[0]); i <= int.Parse(ab[ab.Length - 1]); i++) d[i] = tok;
                }
            }
            return d;
        }

        static readonly Dictionary<string, Tok> Codes = new Dictionary<string, Tok>
        {
            ["k"] = Tok.Keyword, ["y"] = Tok.Type, ["s"] = Tok.String, ["c"] = Tok.Comment, ["n"] = Tok.Number, ["v"] = Tok.Variable, ["f"] = Tok.Function,
            ["o"] = Tok.Operator, ["p"] = Tok.Preproc, ["t"] = Tok.Tag, ["a"] = Tok.Attr, ["e"] = Tok.Error, ["+"] = Tok.Added, ["-"] = Tok.Removed, ["h"] = Tok.Header, ["x"] = Tok.Text,
        };

        static Language Add(string id, string title, string lexer, string ext, string styles, string line = "", string open = "", string close = "", string? outline = null, string icon = "code", string names = "", params string[] kw)
        {
            var l = new Language
            {
                Id = id, Title = title, Lexer = lexer, Ext = ext.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries),
                Names = names.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), Styles = St(styles), LineComment = line, BlockOpen = open, BlockClose = close,
                Outline = outline == null ? null : new Regex(outline, RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)),
                IconKey = icon, Keywords = kw,
            };
            All.Add(l);
            return l;
        }

        const string CStyles = "1-3,15,23,24:c 4:n 5:k 6,7,12,13,20-22:s 9:p 10:o 14:s 16:y 17,18:c 19:y 27:n";
        const string HtmlStyles = "1,2,11:t 3,4:a 5:n 6,7:s 8:x 9,20,29:c 10:n 12,13,18:p 14:t 17:c 19:s 21-28:p 40,41:x 42-44:c 45:n 46:x 47:k 48,49,51:s 50:o 52,53:s " +
                                  "104:v 118:x 119,120:s 121:k 122:n 123:v 124,125:c 126:v 127:o";

        const string CFunc = @"^(?<i>[ \t]*)(?:[\w:<>,\*&~\[\]\.\?]+[ \t]+)+[\*&]*(?<n>[\w:~]+)[ \t]*\([^;{}()]*(?:\([^()]*\)[^;{}()]*)*\)[^;{}=]*(?=\{)";
        const string CsFunc = @"^(?<i>[ \t]*)(?:(?:(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|async|override|virtual|extern|unsafe|new|final|export|default)[ \t]+)*(?:class|interface|struct|enum|record)[ \t]+(?<n>\w+)|(?:[\w<>,\[\]\.\?]+[ \t]+)+(?<n>\w+)[ \t]*(?:<[\w, ]+>)?\([^;{}]*?\)[^;{}=()]*(?=\{|=>))";
        const string JsFunc = @"^(?<i>[ \t]*)(?:(?:export[ \t]+)?(?:default[ \t]+)?(?:async[ \t]+)?(?:function\*?|class)[ \t]+(?<n>[\w$]+)|(?:export[ \t]+)?(?:const|let|var)[ \t]+(?<n>[\w$]+)[ \t]*=[ \t]*(?:async[ \t]*)?(?:function\b|\([^()\r\n]*\)[ \t]*=>|[\w$]+[ \t]*=>)|(?:static[ \t]+|async[ \t]+|get[ \t]+|set[ \t]+)*(?<n>[\w$]+)[ \t]*\([^()\r\n]*\)[ \t]*(?=\{))";
        const string PhpFunc = @"^(?<i>[ \t]*)(?:(?:abstract|final|public|private|protected|static|readonly)[ \t]+)*(?:function[ \t]+&?|class[ \t]+|interface[ \t]+|trait[ \t]+|enum[ \t]+)(?<n>\w+)";

        const string PhpKw = "abstract and array as bool boolean break callable case catch class clone const continue declare default die do double echo else elseif empty enddeclare endfor endforeach endif endswitch endwhile enum exit extends false final finally float fn for foreach from function global goto if implements include include_once instanceof insteadof int integer interface isset iterable list match mixed namespace never new null object or parent print private protected public readonly real require require_once return self static strict_types string switch throw trait true try unset use var void while xor yield __class__ __dir__ __file__ __function__ __line__ __method__ __namespace__ __trait__";
        const string JsKw = "abstract arguments as async await boolean break case catch class const continue debugger declare default delete do else enum export extends false finally for from function get if implements import in infer instanceof interface is keyof let module namespace never new null number of package private protected public readonly return set static string super switch symbol this throw true try type typeof undefined unknown var void while with yield";
        const string HtmlKw = "!doctype a abbr address area article aside audio b base bdi bdo blockquote body br button canvas caption center cite code col colgroup data datalist dd del details dfn dialog div dl dt em embed fieldset figcaption figure font footer form frame frameset h1 h2 h3 h4 h5 h6 head header hgroup hr html i iframe img input ins kbd label legend li link main map mark marquee menu meta meter nav noscript object ol optgroup option output p param picture pre progress q rp rt ruby s samp script search section select slot small source span strike strong style sub summary sup svg table tbody td template textarea tfoot th thead time title tr track tt u ul var video wbr " +
            "accept action align allow alt async autocomplete autofocus autoplay bgcolor border cellpadding cellspacing charset checked class color cols colspan content controls coords crossorigin datetime defer dir disabled download draggable enctype for form formaction frameborder headers height hidden high href hreflang http-equiv id inputmode integrity ismap itemprop kind label lang language list loading loop low max maxlength media method min multiple muted name nonce novalidate nowrap onblur onchange onclick onclose onerror onfocus oninput onkeydown onkeyup onload onmousedown onmouseout onmouseover onscroll onsubmit open optimum pattern placeholder poster preload property readonly rel required reversed role rows rowspan sandbox scope selected shape size sizes span spellcheck src srcdoc srcset start step style tabindex target text title translate type usemap valign value width wrap xmlns";
        const string SqlKw = "action add after all alter analyze and any as asc auto_increment autoincrement avg before begin between bigint binary bit blob bool boolean both by call cascade case cast change char character charset check coalesce collate column columns comment commit concat constraint convert count create cross current_date current_time current_timestamp cursor database databases date datetime day dec decimal declare default delayed delete desc describe distinct div double drop dual duplicate each else elseif enclosed end engine enum escape escaped event except exec execute exists exit explain false fetch float for force foreign from fulltext function global go goto grant group group_concat having high_priority hour identity if ifnull ignore in index infile inner innodb insert int integer intersect interval into is join json key keys kill last_insert_id leading leave left length like limit lines linear load local lock long longblob longtext loop low_priority match max mediumblob mediumint mediumtext merge min minute mod modify month myisam natural next no not now null numeric offset on only open optimize option or order out outer outfile over partition precision prepare primary procedure purge range read real recursive references regexp release rename repeat replace require restrict return returning returns revoke right rlike rollback row rows schema second select separator serial session set show smallint sql start starting status straight_join substring sum table tables temporary terminated text then time timestamp tinyblob tinyint tinytext to top trailing transaction trigger trim true truncate union unique unlock unsigned update usage use using uuid values varbinary varchar varying view when where while window with write year zerofill";
        const string PyKw = "False None True and as assert async await break case class continue def del elif else except finally for from global if import in is lambda match nonlocal not or pass raise return try while with yield";
        const string PyKw2 = "abs all any bin bool bytearray bytes callable chr classmethod compile complex dict dir divmod enumerate eval exec filter float format frozenset getattr globals hasattr hash help hex id input int isinstance issubclass iter len list locals map max memoryview min next object oct open ord pow print property range repr reversed round self set setattr slice sorted staticmethod str sum super tuple type vars zip";
        const string CsKw = "abstract add alias and as ascending async await base break case catch checked class const continue default delegate descending do else enum equals event explicit extern false finally fixed for foreach from get global goto group if implicit in init interface internal into is join let lock nameof namespace new not notnull null on operator or orderby out override params partial private protected public readonly record ref remove required return scoped sealed select set sizeof stackalloc static struct switch this throw true try typeof unchecked unmanaged unsafe using value virtual volatile when where while with yield";
        const string CsTypes = "bool byte char decimal double dynamic float int long nint nuint object sbyte short string uint ulong ushort var void";
        const string CppKw = "alignas alignof and asm auto break case catch class co_await co_return co_yield concept const const_cast consteval constexpr constinit continue decltype default delete do dynamic_cast else enum explicit export extern false final for friend goto if import inline module mutable namespace new noexcept not nullptr operator or override private protected public register reinterpret_cast requires return sizeof static static_assert static_cast struct switch template this thread_local throw true try typedef typeid typename union using virtual volatile while";
        const string CppTypes = "bool char char8_t char16_t char32_t double float int int8_t int16_t int32_t int64_t long short signed size_t ssize_t std string string_view uint8_t uint16_t uint32_t uint64_t unsigned vector void wchar_t";
        const string JavaKw = "abstract assert break case catch class const continue default do else enum exports extends false final finally for goto if implements import instanceof interface module native new null package permits private protected public record requires return sealed static strictfp super switch synchronized this throw throws transient true try var volatile while yield";
        const string KotlinKw = "abstract actual annotation as break by catch class companion const constructor continue crossinline data delegate do dynamic else enum expect external false final finally for fun get if import in infix init inline inner interface internal is it lateinit noinline null object open operator out override package private protected public reified return sealed set super suspend tailrec this throw true try typealias val var vararg when where while";
        const string GoKw = "break case chan const continue default defer else fallthrough false for func go goto if import interface iota map nil package range return select struct switch true type var";
        const string BashKw = "alias bg bind break builtin case cd chmod chown command continue cp cut declare do done echo elif else esac eval exec exit export false fg fi find for function getopts grep head if in kill let ln local ls mkdir mv popd printf pushd pwd read readonly return rm rmdir sed select set shift sleep sort source sudo tail tar test then time touch trap true type typeset ulimit umask unalias uniq unset until wait wc while xargs awk cat curl wget";
        const string PsKw = "begin break catch class continue data define do dynamicparam else elseif end enum exit filter finally for foreach from function hidden if in param process return static switch throw trap try until using while";
        const string LuaKw = "and break do else elseif end false for function goto if in local nil not or repeat return then true until while";
        const string BatKw = "assoc attrib bcdedit break call cd chcp chdir choice cls cmd color comp copy date defined del dir do echo else endlocal equ erase errorlevel exist exit fc find findstr for format ftype geq goto gtr if in label leq lss md mkdir more move neq net not nul path pause ping popd powershell print prompt pushd rd reg rem ren rename replace rmdir robocopy sc set setlocal shift sort start subst taskkill tasklist time timeout title tree type ver verify vol where wmic xcopy";
        const string CssProps = "align-content align-items align-self all animation animation-delay animation-direction animation-duration animation-fill-mode animation-iteration-count animation-name animation-play-state animation-timing-function appearance aspect-ratio backdrop-filter backface-visibility background background-attachment background-blend-mode background-clip background-color background-image background-origin background-position background-repeat background-size border border-bottom border-bottom-color border-bottom-left-radius border-bottom-right-radius border-bottom-style border-bottom-width border-collapse border-color border-image border-left border-left-color border-left-style border-left-width border-radius border-right border-right-color border-right-style border-right-width border-spacing border-style border-top border-top-color border-top-left-radius border-top-right-radius border-top-style border-top-width border-width bottom box-shadow box-sizing caption-side caret-color clear clip clip-path color column-count column-gap columns content cursor direction display empty-cells filter flex flex-basis flex-direction flex-flow flex-grow flex-shrink flex-wrap float font font-family font-feature-settings font-size font-style font-variant font-weight gap grid grid-area grid-auto-columns grid-auto-flow grid-auto-rows grid-column grid-gap grid-row grid-template grid-template-areas grid-template-columns grid-template-rows height hyphens inset isolation justify-content justify-items justify-self left letter-spacing line-height list-style list-style-image list-style-position list-style-type margin margin-bottom margin-left margin-right margin-top mask max-height max-width min-height min-width mix-blend-mode object-fit object-position opacity order outline outline-color outline-offset outline-style outline-width overflow overflow-wrap overflow-x overflow-y padding padding-bottom padding-left padding-right padding-top perspective place-content place-items pointer-events position quotes resize right rotate row-gap scale scroll-behavior scrollbar-color scrollbar-width tab-size table-layout text-align text-decoration text-indent text-overflow text-shadow text-transform top transform transform-origin transform-style transition transition-delay transition-duration transition-property transition-timing-function translate unicode-bidi user-select vertical-align visibility white-space width will-change word-break word-spacing word-wrap writing-mode z-index zoom";
        const string CssPseudo = "active after any-link before checked default disabled empty enabled first-child first-letter first-line first-of-type focus focus-visible focus-within has hover indeterminate invalid is lang last-child last-of-type link marker not nth-child nth-last-child nth-last-of-type nth-of-type only-child only-of-type optional placeholder placeholder-shown read-only read-write required root selection target valid visited where";

        static Languages()
        {
            Add("txt", "Text", "", "txt log text nfo diz srt sub", "", icon: "txt");
            Add("php", "PHP", "hypertext", "php php3 php4 php5 php7 phtml inc tpl", HtmlStyles, "//", "/*", "*/", PhpFunc, "php", "", HtmlKw, JsKw, "", "", PhpKw);
            Add("html", "HTML", "hypertext", "html htm shtml xhtml vue svelte hta", HtmlStyles, "", "<!--", "-->", null, "html", "", HtmlKw, JsKw, "", "", PhpKw);
            Add("css", "CSS", "css", "css", "1:t 2:a 3,18,20,21:f 4:f 5:o 6,15,17,19:k 7:k 8:s 9:c 10:a 11:p 12,22:p 13,14:s 16:a 23:v", "", "/*", "*/", @"^(?<i>[ \t]*)(?<n>[^\s{}@/*;][^{};\r\n]*?)[ \t]*(?=\{)", "css", "", CssProps, CssPseudo);
            Add("scss", "SCSS / LESS", "css", "scss less sass", "1:t 2:a 3,18,20,21:f 4:f 5:o 6,15,17,19:k 7:k 8:s 9:c 10:a 11:p 12,22:p 13,14:s 16:a 23:v", "//", "/*", "*/", @"^(?<i>[ \t]*)(?<n>[^\s{}/*;][^{};\r\n]*?)[ \t]*(?=\{)", "css", "", CssProps, CssPseudo);
            Add("js", "JavaScript", "cpp", "js mjs cjs jsx", CStyles, "//", "/*", "*/", JsFunc, "js", "", JsKw, "Array Boolean Date Error JSON Map Math Number Object Promise Proxy Reflect RegExp Set String Symbol WeakMap WeakSet console document exports globalThis module process require window $ jQuery");
            Add("ts", "TypeScript", "cpp", "ts tsx mts cts", CStyles, "//", "/*", "*/", JsFunc, "js", "", JsKw, "Array Boolean Date Error JSON Map Math Number Object Partial Promise Readonly Record RegExp Set String Symbol any bigint console document window");
            Add("json", "JSON", "json", "json jsonc json5 webmanifest map", "1:n 2,3:s 4:v 5:n 6,7:c 8:o 9,10:s 11,12:k 13:e", "//", "/*", "*/", null, "json", "composer.lock .babelrc .eslintrc .prettierrc", "false true null");
            Add("sql", "SQL", "sql", "sql mysql", "1-3,13,15,17,18:c 4:n 5:k 6,7:s 8,9:p 10,24:o 16,19-22:y 23:v", "-- ", "/*", "*/", @"^(?<i>[ \t]*)(?i:create|alter)[ \t]+(?i:or[ \t]+replace[ \t]+)?(?i:temporary[ \t]+)?(?i:table|view|procedure|function|trigger|index)[ \t]+(?i:if[ \t]+not[ \t]+exists[ \t]+)?(?<n>[\w`""\.\[\]]+)", "sql", "", SqlKw);
            Add("python", "Python", "python", "py pyw pyi", "1,12:c 2:n 3,4,6,7,13,16-19:s 5:k 8:y 9:f 10:o 14:y 15:p", "#", "", "", @"^(?<i>[ \t]*)(?:async[ \t]+)?(?:def|class)[ \t]+(?<n>\w+)", "python", "SConstruct", PyKw, PyKw2).IndentAfterColon = true;
            Add("cs", "C#", "cpp", "cs csx", CStyles, "//", "/*", "*/", CsFunc, "code", "", CsKw, CsTypes);
            Add("cpp", "C / C++", "cpp", "c h cpp cxx cc hpp hxx hh ino rc", CStyles, "//", "/*", "*/", CFunc, "code", "", CppKw, CppTypes);
            Add("java", "Java", "cpp", "java", CStyles, "//", "/*", "*/", CsFunc, "java", "", JavaKw, "boolean byte char double float int long short void String Object Integer List Map");
            Add("kotlin", "Kotlin", "cpp", "kt kts", CStyles, "//", "/*", "*/", @"^(?<i>[ \t]*)(?:\w+[ \t]+)*(?:fun(?:[ \t]+<[^>]+>)?|class|object|interface)[ \t]+(?:[\w<>?]+\.)*(?<n>\w+)", "code", "", KotlinKw, "Any Array Boolean Byte Char Double Float Int List Long Map Set Short String Unit");
            Add("go", "Go", "cpp", "go", CStyles, "//", "/*", "*/", @"^(?<i>)(?:func[ \t]+(?:\([^)]*\)[ \t]*)?|type[ \t]+)(?<n>\w+)", "code", "", GoKw, "any bool byte complex128 complex64 error float32 float64 int int16 int32 int64 int8 rune string uint uint16 uint32 uint64 uint8 uintptr append cap close copy delete len make new panic print println recover");
            Add("swift", "Swift", "cpp", "swift", CStyles, "//", "/*", "*/", @"^(?<i>[ \t]*)(?:\w+[ \t]+)*(?:func|class|struct|enum|protocol|extension)[ \t]+(?<n>\w+)", "code", "", "actor as associatedtype async await break case catch class continue convenience default defer deinit do else enum extension fallthrough false fileprivate final for func guard if import in init inout internal is lazy let mutating nil open operator override private protocol public repeat required rethrows return self static struct subscript super switch throw throws true try typealias unowned var weak where while", "Any Array Bool Character Dictionary Double Float Int Set String UInt Void");
            Add("rust", "Rust", "rust", "rs", "1-4:c 5:n 6:k 7-12:y 13-15,21-25:s 16:o 18:a 19:f 20:e", "//", "/*", "*/", @"^(?<i>[ \t]*)(?:pub(?:\([^)]*\))?[ \t]+)?(?:(?:async|const|unsafe)[ \t]+)*(?:fn|struct|enum|trait|mod|impl(?:<[^>]*>)?)[ \t]+(?<n>\w+)", "code", "", "as async await break const continue crate dyn else enum extern false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type union unsafe use where while", "bool char f32 f64 i128 i16 i32 i64 i8 isize str u128 u16 u32 u64 u8 usize Box Option Result String Vec Some None Ok Err");
            Add("xml", "XML", "xml", "xml xaml svg rss atom xsl xslt xsd wsdl csproj vbproj vcxproj props targets config manifest resx plist kml gpx fb2 opml ui nuspec", HtmlStyles, "", "<!--", "-->", null, "code", "");
            Add("ini", "INI", "props", "ini inf cfg cnf conf properties reg url desktop editorconfig env toml", "1:c 2:h 3:o 4:p 5:v", ";", "", "", @"^[ \t]*\[(?<n>[^\]\r\n]+)\]", "gear", ".env .gitconfig .editorconfig php.ini");
            Add("htaccess", "Apache", "conf", "htaccess vhost", "1:c 2:n 4:a 5:v 6:s 7:o 8:n 9:k", "#", "", "", null, "gear", ".htaccess .htpasswd httpd.conf apache2.conf",
                "acceptpathinfo action adddefaultcharset addencoding addhandler addoutputfilterbytype addtype alias aliasmatch allow allowoverride authbasicprovider authname authtype authuserfile browsermatch browsermatchnocase customlog defaulttype deny directory directoryindex directorymatch documentroot env errordocument errorlog expiresactive expiresbytype expiresdefault fileetag files filesmatch forcetype header ifdefine ifmodule include limit limitrequestbody listen loadmodule location locationmatch loglevel options order php_flag php_value php_admin_value proxypass proxypassreverse redirect redirectmatch redirectpermanent removehandler removetype require requestheader rewritebase rewritecond rewriteengine rewritemap rewriteoptions rewriterule satisfy serveradmin serveralias servername setenv setenvif setenvifnocase sethandler sslcertificatefile sslcertificatekeyfile sslengine virtualhost");
            Add("nginx", "Nginx", "cpp", "nginx", CStyles.Replace("9:p", "9:c"), "#", "", "", null, "gear", "nginx.conf", "access_log add_header alias allow auth_basic auth_basic_user_file autoindex break charset client_max_body_size default default_type deny error_log error_page events expires fastcgi_index fastcgi_param fastcgi_pass fastcgi_split_path_info geo gzip gzip_types http if include index internal keepalive_timeout limit_conn limit_req limit_req_zone listen location log_format map pid proxy_pass proxy_set_header resolver return rewrite root sendfile server server_name server_tokens set ssl_certificate ssl_certificate_key ssl_ciphers ssl_protocols try_files types upstream user worker_connections worker_processes");
            Add("bat", "Batch", "batch", "bat cmd nt", "1:c 2:k 3:h 4:p 5:f 6:v 7:o 8:c", "rem ", "", "", @"^[ \t]*:(?<n>[^:\s]\S*)", "terminal", "", BatKw);
            Add("powershell", "PowerShell", "powershell", "ps1 psm1 psd1", "1,13,16:c 2,3,14,15:s 4:n 5:v 6:o 8:k 9-12:f", "#", "<#", "#>", @"^(?<i>[ \t]*)(?i:function|filter|class)[ \t]+(?<n>[\w-]+)", "terminal", "", PsKw, "add-content add-type clear-host compress-archive convertfrom-json convertto-json copy-item expand-archive foreach-object format-list format-table get-childitem get-command get-content get-date get-item get-itemproperty get-location get-member get-process get-service import-module invoke-expression invoke-restmethod invoke-webrequest join-path measure-object move-item new-item new-itemproperty new-object out-file out-null out-string read-host remove-item rename-item resolve-path select-object select-string set-content set-executionpolicy set-item set-itemproperty set-location sort-object split-path start-process start-service start-sleep stop-process stop-service test-path where-object write-error write-host write-output write-verbose write-warning");
            Add("bash", "Bash / Shell", "bash", "sh bash zsh ksh command", "1:e 2:c 3:n 4:k 5,6,11-13:s 7:o 9,10:v", "#", "", "", @"^(?<i>[ \t]*)(?:function[ \t]+(?<n>[\w-]+)|(?<n>[\w-]+)[ \t]*\(\))", "terminal", ".bashrc .profile .bash_profile .zshrc", BashKw);
            Add("lua", "Lua", "lua", "lua", "1-3:c 4:n 5:k 6-8,12:s 9:p 10:o 13-19:y 20:h", "--", "--[[", "]]", @"^(?<i>[ \t]*)(?:local[ \t]+)?function[ \t]+(?<n>[\w.:]+)", "code", "", LuaKw, "assert collectgarbage dofile error getmetatable ipairs load loadfile next pairs pcall print rawequal rawget rawlen rawset require select self setmetatable tonumber tostring type xpcall io math os string table");
            Add("perl", "Perl", "perl", "pl pm pod t cgi", "1:e 2,3,31:c 4:n 5:k 6,7,19,20,22-30,42:s 9:p 10:o 12-16,43,54-66:v 17,18,44:s 40,41:f", "#", "", "", @"^(?<i>[ \t]*)(?:sub|package)[ \t]+(?<n>[\w:]+)", "code", "", "and bless chomp close cmp continue defined delete die do each else elsif eq eval exists exit for foreach ge given grep gt if join keys last le length local lt map my ne next no not open or our package pop print printf push qw redo ref require return reverse say scalar shift sort splice split sprintf sub substr tie undef unless unshift until use values wantarray warn when while xor");
            Add("ruby", "Ruby", "ruby", "rb rbw gemspec rake", "1:e 2,3:c 4:n 5,29:k 6,7,18,20-28,41-44:s 8,15:y 9:f 10:o 12:s 13,16,17:v 14:a", "#", "", "", @"^(?<i>[ \t]*)(?:def|class|module)[ \t]+(?<n>[\w.:?!=]+)", "code", "Gemfile Rakefile", "BEGIN END alias and attr_accessor attr_reader attr_writer begin break case class def defined? do else elsif end ensure extend false for if in include lambda module next nil not or private proc protected public puts raise redo require require_relative rescue retry return self super then true undef unless until when while yield");
            Add("yaml", "YAML", "yaml", "yml yaml", "1:c 2:v 3:k 4:n 5:a 6:h 7:s 8:e 9:o", "#", "", "", null, "code", "", "true false yes no on off null ~");
            Add("markdown", "Markdown", "markdown", "md markdown mkd", "2,3:k 4,5:f 6-11:h 12:p 13,14:o 15:c 16:c 17:o 18:a 19-21:s", "", "<!--", "-->", @"^(?<i>)#{1,6}[ \t]+(?<n>[^\r\n]+)", "md", "");
            Add("diff", "Diff", "diff", "diff patch", "1:c 2:k 3:h 4:f 5,9,11:- 6,8,10:+ 7:n", "", "", "", null, "code", "");
            Add("make", "Makefile", "makefile", "mak mk", "1:c 2:p 3:v 4:o 5:h 9:e", "#", "", "", @"^(?<i>)(?<n>[\w.\-/%$()]+)[ \t]*:(?!=)", "gear", "Makefile GNUmakefile");
            Add("docker", "Dockerfile", "bash", "dockerfile", "1:e 2:c 3:n 4:k 5,6,11-13:s 7:o 9,10:v", "#", "", "", null, "gear", "Dockerfile", "ADD ARG AS CMD COPY ENTRYPOINT ENV EXPOSE FROM HEALTHCHECK LABEL MAINTAINER ONBUILD RUN SHELL STOPSIGNAL USER VOLUME WORKDIR");
            Add("pascal", "Pascal / Delphi", "pascal", "pas dpr dpk lpr lfm dfm", "2-4:c 5,6:p 7,8:n 9:k 10-12,15:s 13:o 14:p", "//", "{", "}", @"^(?<i>[ \t]*)(?i:class[ \t]+)?(?i:procedure|function|constructor|destructor)[ \t]+(?<n>[\w.]+)", "code", "", "and array as asm begin case class const constructor destructor div do downto else end except exports file finalization finally for function goto if implementation in inherited initialization inline interface is label library mod nil not object of or out packed private procedure program property protected public published raise record repeat resourcestring set shl shr string then threadvar to try type unit until uses var virtual while with xor boolean byte char integer real word");
            Add("vb", "Visual Basic", "vb", "vb bas vbs cls frm", "1,19-22:c 2,8,17,18:n 3:k 4,9:s 5:p 6:o 10-12:y 13:n", "'", "", "", @"^(?<i>[ \t]*)(?:(?i:public|private|friend|protected|shared|static|overrides|overloads)[ \t]+)*(?i:sub|function|property[ \t]+get|property|class|module)[ \t]+(?<n>\w+)", "code", "", "addhandler addressof alias and andalso as boolean byref byte byval call case catch cbool cbyte cdate cdbl char cint class clng const continue cstr ctype date declare default dim directcast do double each else elseif end endif enum erase error event exit explicit false finally for friend function get global goto handles if implements imports in inherits integer interface is isnot let lib like long loop me mod module mustinherit mustoverride mybase myclass namespace new next not nothing object of on option optional or orelse overloads overridable overrides paramarray private property protected public raiseevent readonly redim rem removehandler resume return select set shadows shared short single static step stop string structure sub synclock then throw to true try trycast typeof until using variant wend when while with withevents writeonly xor");
            Add("inno", "Inno Setup", "inno", "iss isl", "1,7:c 2,8,9:k 3:a 4:h 5,6:p 10,11:s", ";", "", "", @"^[ \t]*\[(?<n>[^\]\r\n]+)\]", "gear", "",
                "code components custommessages dirs files icons ini installdelete langoptions languages messages registry run setup types tasks uninstalldelete uninstallrun",
                "allowcancelduringinstall allownoicons appcopyright appid appmutex appname apppublisher apppublisherurl appsupporturl appupdatesurl appvername appversion architecturesallowed architecturesinstallin64bitmode changesassociations closeapplications compression defaultdirname defaultgroupname disabledirpage disableprogramgrouppage licensefile minversion outputbasefilename outputdir privilegesrequired setupiconfile showlanguagedialog solidcompression uninstalldisplayicon uninstalldisplayname versioninfoversion wizardstyle",
                "components description destdir destname filename flags groupdescription iconfilename languages messagesfile name parameters permissions root source statusmsg subkey tasks type valuedata valuename valuetype verb workingdir",
                "append define dim else emit endif endsub error expr file for if ifdef ifexist ifndef ifnexist include insert pragma sub undef",
                "and begin case class const constructor do downto else end except false finally for function if initialization not of or procedure program repeat result then to true try type until uses var while with");
        }
    }
}
