using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtCore.Notepad.Core
{
    /// <summary>Reads dictionaries of Hunspell (.aff + .dic) and checks words: what the English and the Russian one need.</summary>
    public sealed class SpellDictionary
    {
        sealed class Rule { public char Flag; public string Strip = "", Add = ""; public Regex? When; public bool Prefix, Cross; }

        readonly Dictionary<string, string> _words = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, List<Rule>> _suffix = new Dictionary<string, List<Rule>>(StringComparer.Ordinal);
        readonly List<Rule> _prefix = new List<Rule>();
        string _try = "";
        char _noSuggest = '\0', _onlyCompound = '\0';
        int _longest;
        public int Count => _words.Count;
        /// <summary>Which letters are its own.</summary>
        public bool Cyrillic { get; private set; }

        public static SpellDictionary Load(string aff, string dic)
        {
            var d = new SpellDictionary();
            var cross = new Dictionary<string, bool>();
            foreach (var raw in aff.Split('\n'))
            {
                var p = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2) continue;
                if (p[0] == "TRY") d._try = p[1];
                else if (p[0] == "NOSUGGEST") d._noSuggest = p[1][0];
                else if (p[0] == "ONLYINCOMPOUND") d._onlyCompound = p[1][0];
                else if (p[0] == "SFX" || p[0] == "PFX")
                {
                    if (p.Length == 4 && (p[2] == "Y" || p[2] == "N") && int.TryParse(p[3], out _)) { cross[p[0] + p[1]] = p[2] == "Y"; continue; }
                    if (p.Length < 4) continue;
                    var add = p[3].Split('/')[0];
                    var r = new Rule { Flag = p[1][0], Strip = p[2] == "0" ? "" : p[2], Add = add == "0" ? "" : add, Prefix = p[0] == "PFX", Cross = cross.TryGetValue(p[0] + p[1], out var c) && c };
                    var when = p.Length > 4 ? p[4] : ".";
                    if (when != "." && when != r.Strip) r.When = new Regex(r.Prefix ? "^(?:" + when + ")" : "(?:" + when + ")$", RegexOptions.CultureInvariant);
                    if (r.Prefix) d._prefix.Add(r);
                    else
                    {
                        if (!d._suffix.TryGetValue(r.Add, out var l)) d._suffix[r.Add] = l = new List<Rule>();
                        l.Add(r);
                        d._longest = Math.Max(d._longest, r.Add.Length);
                    }
                }
            }
            foreach (var raw in dic.Split('\n').Skip(1))
            {
                var l = raw.TrimEnd('\r');
                int t = l.IndexOf('\t');
                if (t >= 0) l = l.Substring(0, t);
                if (l.Length == 0) continue;
                int s = l.IndexOf('/', 1);
                var w = s < 0 ? l : l.Substring(0, s);
                var f = s < 0 ? "" : l.Substring(s + 1);
                d._words[w] = d._words.TryGetValue(w, out var old) ? old + f : f;
            }
            d.Cyrillic = d._try.Any(c => c >= 'а' && c <= 'я');
            return d;
        }

        bool Stem(string w, char flag) => _words.TryGetValue(w, out var f) && f.IndexOf(flag) >= 0;

        bool Form(string w)
        {
            if (_words.TryGetValue(w, out var f) && (_onlyCompound == 0 || f.IndexOf(_onlyCompound) < 0)) return true;
            if (Suffixed(w, '\0')) return true;
            foreach (var p in _prefix)
            {
                if (w.Length <= p.Add.Length || !w.StartsWith(p.Add, StringComparison.Ordinal)) continue;
                var s = p.Strip + w.Substring(p.Add.Length);
                if (p.When != null && !p.When.IsMatch(s)) continue;
                if (Stem(s, p.Flag) || p.Cross && Suffixed(s, p.Flag)) return true;
            }
            return false;
        }

        bool Suffixed(string w, char prefix)
        {
            for (int n = 0; n <= Math.Min(_longest, w.Length - 1); n++)
            {
                if (!_suffix.TryGetValue(w.Substring(w.Length - n), out var l)) continue;
                var root = w.Substring(0, w.Length - n);
                foreach (var r in l)
                {
                    if (prefix != '\0' && !r.Cross) continue;
                    var s = root + r.Strip;
                    if (!_words.TryGetValue(s, out var f) || f.IndexOf(r.Flag) < 0 || prefix != '\0' && f.IndexOf(prefix) < 0) continue;
                    if (r.When == null || r.When.IsMatch(s)) return true;
                }
            }
            return false;
        }

        public bool Check(string w)
        {
            w = w.Replace('’', '\'');
            if (Form(w)) return true;
            var low = w.ToLowerInvariant();
            if (low == w) return Cyrillic && Yo(w);
            // Слово at the beginning of a sentence, СЛОВО in a title
            if (low.Length > 1 && w.Substring(1) == low.Substring(1) || w == w.ToUpperInvariant())
                return Form(low) || Form(char.ToUpperInvariant(low[0]) + low.Substring(1)) || Cyrillic && (Yo(low) || Yo(char.ToUpperInvariant(low[0]) + low.Substring(1)));
            return false;
        }

        /// <summary>"елка" for "ёлка": most people write it so.</summary>
        bool Yo(string w)
        {
            for (int i = w.IndexOf('е'); i >= 0; i = w.IndexOf('е', i + 1)) if (Form(w.Substring(0, i) + "ё" + w.Substring(i + 1))) return true;
            return false;
        }

        public List<string> Suggest(string word, int max = 7)
        {
            bool upper = word.Length > 1 && word == word.ToUpperInvariant(), first = char.IsUpper(word[0]);
            var w = word.ToLowerInvariant();
            var r = new List<string>();
            bool ok(string x) => (Form(x) || Form(char.ToUpperInvariant(x[0]) + x.Substring(1))) && !(_noSuggest != 0 && _words.TryGetValue(x, out var f) && f.IndexOf(_noSuggest) >= 0);
            void add(string x)
            {
                if (r.Count >= max || x.Length == 0 || x == w) return;
                if (!(x.Contains(" ") ? x.Split(' ').All(p => p.Length > 1 && ok(p)) : ok(x))) return;
                if (!x.Contains(" ") && !Form(x)) x = char.ToUpperInvariant(x[0]) + x.Substring(1);
                x = upper ? x.ToUpperInvariant() : first ? char.ToUpperInvariant(x[0]) + x.Substring(1) : x;
                if (!r.Contains(x)) r.Add(x);
            }
            var letters = _try.ToLowerInvariant().Distinct().ToArray();
            for (int i = 0; i + 1 < w.Length; i++) add(w.Substring(0, i) + w[i + 1] + w[i] + w.Substring(i + 2));
            for (int i = 0; i < w.Length; i++) foreach (var c in letters) if (c != w[i]) add(w.Substring(0, i) + c + w.Substring(i + 1));
            for (int i = 0; i < w.Length; i++) add(w.Remove(i, 1));
            for (int i = 0; i <= w.Length; i++) foreach (var c in letters) add(w.Insert(i, c.ToString()));
            for (int i = 2; i + 2 <= w.Length; i++) add(w.Insert(i, " "));
            return r;
        }
    }

    public static class Spelling
    {
        static List<SpellDictionary>? _dics;
        public static readonly HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Words that every programmer writes and no dictionary has.</summary>
        static readonly HashSet<string> Jargon = new HashSet<string>((
            "accessors affordance ajax ajaxurl announce api arg args ascii async attr attrs auth autocomplete autofill autoload autoloaded autoloader autosave autosaves await backend backtrace basename bbcode behaviour " +
            "bencode bitrate bitwise blockquote blogname bool booleans cancelling captcha cdn changelog changeset charset charsets checkboxes chmod classname classnames cmd codebase codec combobox compat composer config configs " +
            "const cors cron csrf css csv customizer datetime debounce debounced deps desc describedby destructor destructured dev dialogs dir dirs dns dom dropdown duotone elseif embeddable embeddings " +
            "encodings endian enqueuing enum env esc eslint fallbacks falsey falsy favicon fetchpriority fid fieldset figcaption filepath filesize filesystem filesystems fixme focusable foreach frontend ftp fulltext func " +
            "getter getters gif git github globals goto gravatar guid gzip hardcoded haspopup hostname hostnames href html http https iconv iframe iframes imap img indexable infohash init " +
            "initialise inlined inserter instanceof instantiation int ints iso iterable javascript jpeg jpg jquery jshint json jsx jwt keydown keypress keyup lang laravel leecher leechers len lifecycle " +
            "localhost login logout longhands lookups loopback lowercased mailto mariadb mbstring memcache memcached menuitem metadata middleware minified minify mousedown mouseenter mouseleave mousemove mouseout mouseover mouseup multibyte multiline " +
            "multisite mutator mysql mysqli namespace namespaced namespaces natively nav newline newlines nginx nonces noncharacters noop npm num oauth onclick opcache optgroup orderby param params pdf permalink " +
            "permalinks php phpass pid pingback pingbacks plaintext pluggable plugin plugins plupload png pointerdown pointerup polyfill polyfills popup pos postmeta pre preact preconnect prefetched preg preload preloaded " +
            "preloading preloads prepended prepends prev programmatically queryable rawquery readme readonly reassociated recurse redis refactor regex regexes renderer repo rerender resizable rss rtl runtime sanitization schemas scrollable " +
            "seeder seeders selectable sftp sha shortcode shortcodes sid signup siteurl smilie smilies smtp sortable sprintf sql src ssh ssl str stringable struct stylesheet stylesheets subclasses subdirectory " +
            "submenu submenus substring subtree subtype subtypes successfulness svg symfony tabbable tabindex textarea textareas textbox textdomain thickbox throwable tid timestamp timestamps timezones tinymce todo tooltip torrent torrents " +
            "trackback trackbacks tracker truthy typeable typeahead typeof uid unassociated uncomment undef unescape unescaped unhighlighted unicode unix unlink unmount unmounts unregister unregisters unserialization unserialize unserialized unsets unsetting " +
            "unslashed untrapped untrusted upgrader uploader uri url urls useragent usergroup usergroups usermeta username usernames utf utils uuid validator viewport wakeup webpack webservers whitespace whitespaces wildcard wpdb " +
            "www xdebug xhr xhtml xml xmlns xss yaml zlib " +
            "админка админки аватар бэкап бэкапы баг баги багов бекап бан банить бэкенд фронтенд вёрстка верстка дебаг деплой дефолтный диапазон заглушка инклуд кастомный кеш кэш кеша кэша кешировать кэшировать кодировка коммит коммиты конфиг конфига конфиги конфигурация курл логин логина логи лог лога маппинг модератор никнейм обработчик онлайн офлайн парсер парсинг пагинация пароль пинг пир пиры плагин плагина плагины пост постер постраничный провайдер прокси пуш рейтинг релиз репозиторий раздающий раздающие рендер сабмит сид сиды сидер сидеры сервер скрипт скрипты скриншот скриншоты сниппет спойлер тег теги токен торрент торрента торренты торрентов трекер трекера трекере трекеры ток туду тултип тумба тумбы утилита файл фикс фиксы форум хеш хэш хеша хэша хостинг чекбокс чат шаблонизатор шаблон юзер юзера юзеры"
            ).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        static string OwnFile => AppPaths.DataFile("words.txt");

        static string Gz(string f)
        {
            using (var z = new GZipStream(File.OpenRead(f), CompressionMode.Decompress))
            using (var r = new StreamReader(z, new UTF8Encoding(false))) return r.ReadToEnd();
        }

        /// <summary>A second or so: call it in the background.</summary>
        public static void Load(string dir)
        {
            if (_dics != null) return;
            var l = new List<SpellDictionary>();
            foreach (var f in Directory.Exists(dir) ? Directory.GetFiles(dir, "*.dic.gz") : new string[0]) l.Add(SpellDictionary.Load(Gz(f.Substring(0, f.Length - 7) + ".aff.gz"), Gz(f)));
            try { if (File.Exists(OwnFile)) foreach (var w in File.ReadAllLines(OwnFile, Encoding.UTF8)) if (w.Trim().Length > 0) Own.Add(w.Trim()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            _dics = l;
        }

        public static bool Ready => _dics != null;
        public static void Learn(string w) { if (Own.Add(w)) File.AppendAllText(OwnFile, w + "\n", new UTF8Encoding(false)); }

        static readonly Regex Word = new Regex(@"(?<![\p{L}\p{N}_$@\\/.#&-])\p{L}[\p{L}'’]*(?:-\p{L}[\p{L}'’]*)*(?![\p{L}\p{N}_(\\@]|[./]\p{L}|::?/|::|->|=)", RegexOptions.CultureInvariant);

        /// <summary>The words of a piece of text that are in no dictionary: (start, length). Names of code, addresses and abbreviations are passed over.</summary>
        public static List<(int start, int len)> Find(string t, int a, int b)
        {
            var r = new List<(int, int)>();
            if (_dics == null) return r;
            for (var m = Word.Match(t, a, b - a); m.Success; m = m.NextMatch())
            {
                int at = m.Index;
                foreach (var part in m.Value.Split('-'))
                {
                    var w = part.TrimEnd('\'', '’');
                    if (w.Length > 2 && !Good(w) && !Good(m.Value)) r.Add((at, w.Length));
                    at += part.Length + 1;
                }
            }
            return r;
        }

        public static bool Good(string w)
        {
            if (_dics == null || Own.Contains(w) || Jargon.Contains(w)) return true;
            bool cyr = w.Any(c => c >= 0x400 && c < 0x530), lat = w.Any(c => c < 0x250 && char.IsLetter(c));
            if (cyr && lat) return false;                                      // a Latin "c" in a Russian word: a mistake worth seeing
            if (w.Skip(1).Any(char.IsUpper) && !w.All(c => !char.IsLower(c))) return true;         // camelCase
            if (!cyr && w.All(c => !char.IsLower(c))) return true;                                 // HTTP, SQL
            var d = _dics.Where(x => x.Cyrillic == cyr).ToList();
            return d.Count == 0 || d.Any(x => x.Check(w) || w.EndsWith("'s") && x.Check(w.Substring(0, w.Length - 2)));
        }

        public static List<string> Suggest(string w) => _dics == null ? new List<string>() : _dics.Where(x => x.Cyrillic == w.Any(c => c >= 0x400 && c < 0x530)).SelectMany(x => x.Suggest(w)).Take(7).ToList();
    }
}
