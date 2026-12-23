using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>
    /// What a version of PHP does not have any more, what it calls deprecated, and what it does not know yet.
    /// The lists are made from the UPGRADING files and the *.stub.php of PHP itself (7.0 – 8.5).
    /// </summary>
    public static class PhpVersions
    {
        public static readonly string[] All = { "7.4", "8.0", "8.1", "8.2", "8.3", "8.4", "8.5" };

        /// <summary>"name deprecated removed instead"; 0 = not. What was taken out before 7.0 or in it says 7.0.</summary>
        const string Old = @"
mysql_connect,mysql_pconnect,mysql_select_db,mysql_query,mysql_unbuffered_query,mysql_db_query,mysql_fetch_array,mysql_fetch_assoc,mysql_fetch_row,mysql_fetch_object,mysql_fetch_field,mysql_num_rows,mysql_num_fields,mysql_affected_rows,mysql_insert_id,mysql_result,mysql_error,mysql_errno,mysql_close,mysql_real_escape_string,mysql_escape_string,mysql_free_result,mysql_data_seek,mysql_set_charset,mysql_get_server_info,mysql_get_client_info,mysql_list_tables,mysql_list_dbs,mysql_field_name,mysql_ping,mysql_info,mysql_stat 5.5 7.0 mysqli/PDO
ereg,eregi 5.3 7.0 preg_match()
ereg_replace,eregi_replace 5.3 7.0 preg_replace()
split,spliti 5.3 7.0 preg_split()/explode()
sql_regcase 5.3 7.0 -
call_user_method 4.1 7.0 call_user_func()
call_user_method_array 4.1 7.0 call_user_func_array()
set_magic_quotes_runtime,magic_quotes_runtime 5.3 7.0 -
set_socket_blocking 5.4 7.0 stream_set_blocking()
mcrypt_encrypt,mcrypt_decrypt,mcrypt_create_iv,mcrypt_get_iv_size,mcrypt_get_block_size,mcrypt_get_key_size,mcrypt_module_open,mcrypt_module_close,mcrypt_generic,mcrypt_generic_init,mcrypt_generic_deinit,mdecrypt_generic,mcrypt_enc_get_iv_size,mcrypt_list_algorithms,mcrypt_list_modes 7.1 7.2 openssl_encrypt()/random_bytes()
create_function 7.2 8.0 function(){}
each 7.2 8.0 foreach
gmp_random 7.2 8.0 gmp_random_bits()
read_exif_data 7.2 8.0 exif_read_data()
png2wbmp,jpeg2wbmp,image2wbmp 7.2 8.0 imagewbmp()
fgetss 7.3 8.0 strip_tags(fgets())
mbregex_encoding,mbereg,mberegi,mbereg_replace,mberegi_replace,mbsplit,mbereg_match,mbereg_search,mbereg_search_pos,mbereg_search_regs,mbereg_search_init,mbereg_search_getregs,mbereg_search_getpos,mbereg_search_setpos 7.3 8.0 mb_ereg_*()
is_real 7.4 8.0 is_float()
get_magic_quotes_gpc,get_magic_quotes_runtime 7.4 8.0 -
hebrevc 7.4 8.0 nl2br(hebrev())
convert_cyr_string 7.4 8.0 mb_convert_encoding()
money_format 7.4 8.0 NumberFormatter
ezmlm_hash 7.4 8.0 -
restore_include_path 7.4 8.0 ini_restore()
ldap_sort 7.0 8.0 sort()
ldap_control_paged_result,ldap_control_paged_result_response 7.4 8.0 ldap_search()
imap_header 0 8.0 imap_headerinfo()
libxml_disable_entity_loader 8.0 0 -
openssl_x509_free,openssl_pkey_free,openssl_free_key,shmop_close 8.0 0 -
zip_open,zip_close,zip_read,zip_entry_open,zip_entry_close,zip_entry_read,zip_entry_name,zip_entry_compressedsize,zip_entry_filesize,zip_entry_compressionmethod 8.0 0 ZipArchive
strftime,gmstrftime 8.1 0 date()/IntlDateFormatter
strptime 8.1 0 date_parse_from_format()
date_sunrise,date_sunset 8.1 0 date_sun_info()
mhash,mhash_count,mhash_get_block_size,mhash_get_hash_name,mhash_keygen_s2k 8.1 0 hash()
odbc_result_all 8.1 0 -
utf8_encode,utf8_decode 8.2 0 mb_convert_encoding()
assert_options 8.3 0 ini_set()
lcg_value 8.4 0 Random\Randomizer::getFloat()
mysqli_ping 8.4 0 -
mysqli_kill 8.4 0 KILL
mysqli_refresh 8.4 0 FLUSH
xml_set_object 8.4 0 -
intlgregcal_create_instance 8.4 0 IntlGregorianCalendar::createFromDate()
curl_close,curl_share_close,finfo_close,imagedestroy,xml_parser_free 8.5 0 -
mysqli_execute 8.5 0 mysqli_stmt_execute()
socket_set_timeout 8.5 0 stream_set_timeout()
imap_open,imap_close,imap_search,imap_body,imap_fetchbody,imap_fetchstructure,imap_headerinfo,imap_num_msg,imap_delete,imap_expunge,imap_last_error,imap_errors,imap_mail 0 8.4 PECL
pspell_new,pspell_check,pspell_suggest 0 8.4 PECL
oci_connect,oci_parse,oci_execute,oci_fetch_array 0 8.4 PECL";

        const string New = @"
8.0 str_contains,str_starts_with,str_ends_with,get_debug_type,get_resource_id,fdiv,preg_last_error_msg
8.1 array_is_list,enum_exists,fsync,fdatasync,imageavif,imagecreatefromavif,mysqli_fetch_column
8.2 curl_upkeep,ini_parse_quantity,memory_reset_peak_usage,mysqli_execute_query,openssl_cipher_key_length,libxml_get_external_entity_loader
8.3 json_validate,mb_str_pad,str_increment,str_decrement,stream_context_set_options,posix_sysconf,posix_eaccess
8.4 array_find,array_find_key,array_any,array_all,mb_trim,mb_ltrim,mb_rtrim,mb_ucfirst,mb_lcfirst,fpow,request_parse_body,http_get_last_response_headers,http_clear_last_response_headers,grapheme_str_split
8.5 array_first,array_last,get_error_handler,get_exception_handler,curl_multi_get_handles,curl_share_init_persistent,grapheme_levenshtein";

        const string Constants = @"
FILTER_SANITIZE_MAGIC_QUOTES 7.4 8.0 FILTER_SANITIZE_ADD_SLASHES
INTL_IDNA_VARIANT_2003 7.2 8.0 INTL_IDNA_VARIANT_UTS46
FILTER_FLAG_SCHEME_REQUIRED,FILTER_FLAG_HOST_REQUIRED 7.3 8.0 -
MB_OVERLOAD_MAIL,MB_OVERLOAD_STRING,MB_OVERLOAD_REGEX 7.2 8.0 -
ASSERT_QUIET_EVAL 7.2 8.0 -
FILTER_SANITIZE_STRING,FILTER_SANITIZE_STRIPPED 8.1 0 htmlspecialchars()
FILE_BINARY,FILE_TEXT 8.1 0 -
ASSERT_ACTIVE,ASSERT_BAIL,ASSERT_CALLBACK,ASSERT_EXCEPTION,ASSERT_WARNING 8.3 0 -
MT_RAND_PHP 8.3 0 -
E_STRICT 8.4 0 -
SUNFUNCS_RET_TIMESTAMP,SUNFUNCS_RET_STRING,SUNFUNCS_RET_DOUBLE 8.4 0 -
CURLOPT_BINARYTRANSFER 8.4 0 -
SOAP_FUNCTIONS_ALL 8.4 0 -
DATE_RFC7231 8.5 0 -";

        const string Ini = @"
register_globals,magic_quotes_gpc,magic_quotes_runtime,safe_mode,allow_call_time_pass_reference 5.3 5.4 -
asp_tags,always_populate_raw_post_data 5.6 7.0 -
track_errors 7.2 8.0 error_get_last()
mbstring.func_overload 7.2 8.0 -
session.hash_function,session.hash_bits_per_character 0 7.1 session.sid_length
mbstring.http_input,mbstring.http_output,mbstring.internal_encoding 5.6 0 default_charset
allow_url_include 7.4 0 -
auto_detect_line_endings 8.1 0 -
filter.default 8.1 0 -
assert.active,assert.bail,assert.callback,assert.exception,assert.warning 8.3 0 zend.assertions
session.sid_length,session.sid_bits_per_character,session.use_trans_sid,session.use_only_cookies,session.trans_sid_tags,session.trans_sid_hosts,session.referer_check 8.4 0 -
disable_classes 0 8.5 -
report_memleaks 8.5 0 -";

        sealed class Item { public double Dep, Gone; public string Instead = ""; }

        static Dictionary<string, Item> Table(string s, StringComparer cmp)
        {
            var r = new Dictionary<string, Item>(cmp);
            foreach (var l in s.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = l.Split(' ');
                foreach (var n in p[0].Split(',')) r[n] = new Item { Dep = Num(p[1]), Gone = Num(p[2]), Instead = p[3] == "-" ? "" : p[3].Replace("/", " / ") };
            }
            return r;
        }

        static double Num(string v) => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
        static string Txt(double v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        static readonly Dictionary<string, Item> Functions = Table(Old, StringComparer.OrdinalIgnoreCase), Consts = Table(Constants, StringComparer.Ordinal), Settings = Table(Ini, StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, double> Later = New.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')).SelectMany(p => p[1].Split(',').Select(n => (n, v: Num(p[0])))).ToDictionary(x => x.n, x => x.v, StringComparer.OrdinalIgnoreCase);

        /// <summary>The functions that this version does not have any more, and the ones it still has but calls deprecated.</summary>
        public static IEnumerable<string> Removed(string version) => Functions.Where(f => f.Value.Gone > 0 && f.Value.Gone <= Num(version) && f.Value.Instead != "PECL").Select(f => f.Key);
        public static IEnumerable<string> Known(string version) => Functions.Where(f => f.Value.Dep > 0 && f.Value.Dep <= Num(version) && !(f.Value.Gone > 0 && f.Value.Gone <= Num(version))).Select(f => f.Key);

        /// <summary>Functions that php.exe of this version has are known for certain; own ones of the project with the same name are not a mistake.</summary>
        /// <param name="own">Is a function of this name declared in the project?</param>
        public static List<Problem> Check(string s, string version, Func<string, bool> own)
        {
            var r = new List<Problem>();
            double v = Num(version);
            var t = PhpLexer.Cut(s);
            void say(int pos, int len, bool warn, string key, params object[] a) => r.Add(Checks.At(s, pos, len, Loc.T(key, a), warn));
            void old(int pos, int len, string shown, Item x)
            {
                var more = x.Instead.Length > 0 ? x.Instead == "PECL" ? "" : " " + Loc.T("ver.instead", x.Instead) : "";
                if (x.Gone > 0 && v >= x.Gone) say(pos, len, false, x.Instead == "PECL" ? "ver.pecl" : "ver.gone", shown, Txt(Math.Max(5.4, x.Gone)), more);
                else if (x.Dep > 0 && v >= x.Dep) say(pos, len, true, "ver.old", shown, Txt(x.Dep), more);
            }
            void need(int pos, int len, string shown, double from) { if (v < from) say(pos, len, false, "ver.later", shown, Txt(from)); }
            string low(int i) => i >= 0 && i < t.Count ? t[i].Text.ToLowerInvariant() : "";
            bool op(int i, string x) => PhpName.Op(t, i, x);
            // asked about first: if (function_exists('x'))
            var asked = new HashSet<string>(Regex.Matches(s, @"\b(?:function_exists|is_callable|defined)\s*\(\s*['""]([\w\\]+)['""]").Cast<Match>().Select(m => m.Groups[1].Value), StringComparer.OrdinalIgnoreCase);
            var classes = new Stack<(int depth, string name)>();
            int depth = 0;

            for (int i = 0; i < t.Count; i++)
            {
                var x = t[i];
                if (x.Kind == PhpTok.Op)
                {
                    if (x.Text == "{") { depth++; if (op(i - 1, "$") || i > 0 && t[i - 1].Kind == PhpTok.Var && i > 0 && t[i - 1].Start + t[i - 1].Length == x.Start && !op(i - 2, "->") && !op(i - 2, "::") && !Heads(t, i)) { if (!op(i - 1, "$")) { int c = Close(t, i); if (c > i + 1 && c - i < 8 && !Enumerable.Range(i, c - i).Any(k => t[k].Is(";"))) say(x.Start, 1, v < 8.0, v >= 8.0 ? "ver.goneSyntax" : "ver.oldSyntax", "$x{0}", v >= 8.0 ? "8.0" : "7.4", " " + Loc.T("ver.instead", "$x[0]")); } } }
                    else if (x.Text == "}") { depth--; if (classes.Count > 0 && classes.Peek().depth == depth) classes.Pop(); }
                    else if (x.Text == "?->") need(x.Start, 3, "?->", 8.0);
                    else if (x.Text == "??=") need(x.Start, 3, "??=", 7.4);
                    else if (x.Text == "|" && op(i + 1, ">") && t[i + 1].Start == x.Start + 1) need(x.Start, 2, "|>", 8.5);
                    // f(...): a function as a value
                    else if (x.Text == "..." && op(i - 1, "(") && op(i + 1, ")")) need(x.Start, 3, "f(...)", 8.1);
                    // (real), (integer) …
                    else if (x.Text == "(" && op(i + 2, ")") && t[i + 1].Kind == PhpTok.Name && !(i > 0 && (t[i - 1].Kind == PhpTok.Name && !Regex.IsMatch(t[i - 1].Text, "^(return|echo|print|case|and|or|xor)$", RegexOptions.IgnoreCase) || t[i - 1].Kind == PhpTok.Var || op(i - 1, "]") || op(i - 1, ")"))) && i + 3 < t.Count && !op(i + 3, ")") && !op(i + 3, ";") && !op(i + 3, ",") && !op(i + 3, "=>"))
                    {
                        var c = low(i + 1);
                        int len = t[i + 2].Start + 1 - x.Start;
                        if (c == "real") say(x.Start, len, v < 8.0, v >= 8.0 ? "ver.goneSyntax" : "ver.oldSyntax", "(real)", v >= 8.0 ? "8.0" : "7.4", " " + Loc.T("ver.instead", "(float)"));
                        else if (c == "unset") { if (v >= 8.0) say(x.Start, len, false, "ver.goneSyntax", "(unset)", "8.0", " " + Loc.T("ver.instead", "null")); }
                        else if (v >= 8.5 && (c == "integer" || c == "boolean" || c == "double" || c == "binary")) say(x.Start, len, true, "ver.oldSyntax", "(" + c + ")", "8.5", " " + Loc.T("ver.instead", c == "integer" ? "(int)" : c == "boolean" ? "(bool)" : c == "double" ? "(float)" : "(string)"));
                    }
                    continue;
                }
                if (x.Kind == PhpTok.String)
                {
                    if (x.Length < 2) continue;
                    char q = s[x.Start];
                    if (q == '`' && v >= 8.5) say(x.Start, 1, true, "ver.oldSyntax", "`…`", "8.5", " " + Loc.T("ver.instead", "shell_exec()"));
                    if (v >= 8.2 && (q == '"' || q == '<' && s.IndexOf('\'', x.Start, Math.Min(6, x.Length)) < 0)) foreach (Match m in Regex.Matches(s.Substring(x.Start, x.Length), @"(?<!\\)(?:\\\\)*(\$\{\w+)")) say(x.Start + m.Groups[1].Index, m.Groups[1].Length, true, "ver.oldSyntax", "${x}", "8.2", " " + Loc.T("ver.instead", "{$x}"));
                    // preg_replace('/x/e', …)
                    if (op(i - 1, "(") && (low(i - 2) == "preg_replace") && Regex.IsMatch(s.Substring(x.Start, x.Length), @"^['""]([^\w\s\\])(?:.*)\1[a-zA-Z]*e[a-zA-Z]*['""]$", RegexOptions.Singleline)) say(x.Start, x.Length, false, "ver.goneSyntax", "/e", "7.0", " " + Loc.T("ver.instead", "preg_replace_callback()"));
                    if (op(i - 1, "(") && Regex.IsMatch(low(i - 2), "^(ini_set|ini_get|ini_alter)$") && Settings.TryGetValue(s.Substring(x.Start + 1, x.Length - 2), out var st)) old(x.Start, x.Length, s.Substring(x.Start + 1, x.Length - 2), st);
                    continue;
                }
                if (x.Kind == PhpTok.Var)
                {
                    if (v >= 8.0 && x.Text == "$php_errormsg") say(x.Start, x.Length, false, "ver.gone", x.Text, "8.0", " " + Loc.T("ver.instead", "error_get_last()"));
                    else if (x.Text == "$HTTP_RAW_POST_DATA") say(x.Start, x.Length, false, "ver.gone", x.Text, "7.0", " " + Loc.T("ver.instead", "php://input"));
                    else if (Regex.IsMatch(x.Text, @"^\$HTTP_(GET|POST|COOKIE|SERVER|SESSION|ENV)_VARS$|^\$HTTP_POST_FILES$")) say(x.Start, x.Length, false, "ver.gone", x.Text, "5.4", " " + Loc.T("ver.instead", "$_GET, $_POST …"));
                    else if (v >= 8.5 && x.Text == "$http_response_header") say(x.Start, x.Length, true, "ver.old", x.Text, "8.5", " " + Loc.T("ver.instead", "http_get_last_response_headers()"));
                    // (int $a = null)
                    if (v >= 8.4 && op(i + 1, "=") && low(i + 2) == "null" && (op(i + 3, ",") || op(i + 3, ")")) && InHead(t, i) && t[i - 1].Kind == PhpTok.Name && !Regex.IsMatch(low(i - 1), "^(mixed|null|public|private|protected|readonly)$"))
                    {
                        int a = i - 1;
                        while (a > 0 && (op(a - 1, "|") || op(a - 1, "?")) && !op(a - 1, "(")) a -= op(a - 1, "?") ? 1 : 2;
                        if (!op(a, "?") && !Enumerable.Range(a, i - a).Any(k => low(k) == "null" || op(k, "?"))) say(t[a].Start, x.Start + x.Length - t[a].Start, true, "ver.oldSyntax", t[i - 1].Text + " " + x.Text + " = null", "8.4", " " + Loc.T("ver.instead", (op(i - 2, "|") ? t[i - 1].Text + "|null " : "?" + t[i - 1].Text + " ") + x.Text + " = null"));
                    }
                    continue;
                }
                if (x.Kind != PhpTok.Name) continue;
                var w = low(i);
                bool member = i > 0 && (op(i - 1, "->") || op(i - 1, "?->") || op(i - 1, "::")), call = op(i + 1, "("), decl = low(i - 1) == "function" || op(i - 1, "&") && low(i - 2) == "function";
                if (member) continue;
                if ((w == "class" || w == "trait" || w == "interface" || w == "enum") && i + 1 < t.Count && t[i + 1].Kind == PhpTok.Name)
                {
                    if (w == "enum" && (op(i + 2, "{") || op(i + 2, ":") || low(i + 2) == "implements")) need(x.Start, 4, "enum", 8.1); else if (w == "enum") continue;
                    if (low(i - 1) == "readonly" && w == "class") need(t[i - 1].Start, 8, "readonly class", 8.2);
                    classes.Push((depth, w == "class" ? t[i + 1].Text : ""));
                    continue;
                }
                bool inClass = classes.Count > 0 && classes.Peek().depth == depth - 1;
                if (decl)
                {
                    // a method with the name of its class was the constructor
                    if (inClass && classes.Peek().name.Length > 0 && string.Equals(classes.Peek().name, x.Text, StringComparison.OrdinalIgnoreCase) && s.IndexOf("__construct", StringComparison.OrdinalIgnoreCase) < 0 && !Regex.IsMatch(s, @"^\s*namespace\s", RegexOptions.Multiline)) say(x.Start, x.Length, v < 8.0, v >= 8.0 ? "ver.constructor" : "ver.constructorOld", x.Text);
                    if (w == "__autoload" && !inClass) say(x.Start, x.Length, v < 8.0, v >= 8.0 ? "ver.gone" : "ver.old", "__autoload()", v >= 8.0 ? "8.0" : "7.2", " " + Loc.T("ver.instead", "spl_autoload_register()"));
                    continue;
                }
                if (w == "match" && call && !own("match")) { int c = Close(t, i + 1); if (op(c + 1, "{")) need(x.Start, 5, "match", 8.0); continue; }
                if (w == "fn" && call) { need(x.Start, 2, "fn =>", 7.4); continue; }
                if (w == "readonly" && (t[Math.Min(t.Count - 1, i + 1)].Kind != PhpTok.Op || op(i + 1, "?"))) { if (low(i + 1) != "class") need(x.Start, 8, "readonly", 8.1); continue; }
                if ((w == "public" || w == "private" || w == "protected") && InHead(t, i)) { need(x.Start, x.Length, w + " $x (__construct)", 8.0); continue; }
                if ((w == "case") && op(i + 2, ";") && !classes.Any(c => c.depth == depth - 1) && v >= 8.5) { say(t[i + 2].Start, 1, true, "ver.oldSyntax", "case x;", "8.5", " " + Loc.T("ver.instead", "case x:")); continue; }
                if (call && low(i - 1) != "new")
                {
                    var name = x.Text.TrimStart('\\');
                    if (asked.Contains(name) || own(name)) continue;
                    if (Functions.TryGetValue(name, out var f)) old(x.Start, x.Length, name + "()", f);
                    else if (Later.TryGetValue(name, out var from)) need(x.Start, x.Length, name + "()", from);
                    int close = Close(t, i + 1), n = Args(t, i + 1, close);
                    if (v >= 8.4 && (w == "fputcsv" || w == "fgetcsv") && n < 5 && !Named(t, i + 1, close, "escape") || v >= 8.4 && w == "str_getcsv" && n < 4 && !Named(t, i + 1, close, "escape")) say(x.Start, x.Length, true, "ver.escape", w + "()");
                    else if (v >= 8.3 && (w == "get_class" || w == "get_parent_class") && n == 0) say(x.Start, x.Length, true, "ver.oldCall", w + "()", "8.3");
                    else if (v >= 8.0 && w == "define" && n == 3 && low(close - 1) == "true") say(x.Start, x.Length, false, "ver.define");
                    else if (v >= 8.0 && (w == "implode" || w == "join") && n == 2 && t[i + 2].Kind == PhpTok.Var && op(i + 3, ",") && t[i + 4].Kind == PhpTok.String && op(i + 5, ")")) say(x.Start, x.Length, false, "ver.implode", w);
                    else if (v >= 8.0 && (w == "mktime" || w == "gmmktime") && n == 0) say(x.Start, x.Length, false, "ver.mktime", w + "()");
                    else if (v >= 8.0 && (w == "parse_str" || w == "mb_parse_str") && n == 1) say(x.Start, x.Length, false, "ver.parseStr", w + "()");
                    else if (v >= 8.4 && w == "session_set_save_handler" && n > 2) say(x.Start, x.Length, true, "ver.oldCall", w + "(…)", "8.4");
                    else if (v >= 8.4 && w == "trigger_error" && Enumerable.Range(i, close - i).Any(k => t[k].Text == "E_USER_ERROR")) say(x.Start, x.Length, true, "ver.oldCall", "trigger_error(…, E_USER_ERROR)", "8.4");
                    continue;
                }
                if (!call && !op(i + 1, "::") && Consts.TryGetValue(x.Text.TrimStart('\\'), out var k0) && low(i - 1) != "const" && !asked.Contains(x.Text)) old(x.Start, x.Length, x.Text, k0);
            }
            return r.OrderBy(p => p.Start).ToList();
        }

        /// <summary>"function f() use ($x) {", "catch (E $e) {": the bracket opens a block, not an element.</summary>
        static bool Heads(List<PhpToken> t, int i) => i > 1 && (t[i - 2].Word("as") || PhpName.Op(t, i - 2, "=>") || t[i - 2].Kind == PhpTok.String);

        static int Close(List<PhpToken> t, int open)
        {
            int d = 0;
            for (int i = open; i < t.Count; i++) { if (t[i].Is("(") || t[i].Is("[") || t[i].Is("{")) d++; else if ((t[i].Is(")") || t[i].Is("]") || t[i].Is("}")) && --d == 0) return i; }
            return t.Count - 1;
        }

        static int Args(List<PhpToken> t, int open, int close)
        {
            if (close <= open + 1) return 0;
            int n = 1;
            for (int i = open + 1, d = 0; i < close; i++) { if (t[i].Is("(") || t[i].Is("[") || t[i].Is("{")) d++; else if (t[i].Is(")") || t[i].Is("]") || t[i].Is("}")) d--; else if (d == 0 && t[i].Is(",") && i < close - 1) n++; else if (d == 0 && t[i].Is("...")) return 99; }
            return n;
        }

        static bool Named(List<PhpToken> t, int open, int close, string name) { for (int i = open + 1; i < close; i++) if (t[i].Word(name) && PhpName.Op(t, i + 1, ":")) return true; return false; }

        /// <summary>Among the parameters of a function that is declared here.</summary>
        static bool InHead(List<PhpToken> t, int i)
        {
            for (int k = i - 1, d = 0; k > 0 && i - k < 400; k--)
            {
                if (t[k].Is(")") || t[k].Is("]")) d++;
                else if (t[k].Is("(") || t[k].Is("[")) { if (d-- > 0) continue; return t[k].Is("(") && (t[k - 1].Word("function") || t[k - 1].Word("fn") || k > 1 && (t[k - 2].Word("function") || PhpName.Op(t, k - 1, "&") || PhpName.Op(t, k - 2, "&") && k > 2 && t[k - 3].Word("function"))); }
                else if (t[k].Is(";") || t[k].Is("{") || t[k].Is("}")) return false;
            }
            return false;
        }
    }
}
