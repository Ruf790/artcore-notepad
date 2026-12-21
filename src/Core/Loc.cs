using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArtCore.Notepad.Core
{
    /// <summary>All interface text in Russian and English: Loc.T("key").</summary>
    public static partial class Loc
    {
        public static string Lang { get; private set; } = "ru";
        public static CultureInfo Culture { get; private set; } = new CultureInfo("ru-RU");

        public static void SetLanguage(string lang)
        {
            Lang = lang == "en" ? "en" : "ru";
            Culture = new CultureInfo(Lang == "en" ? "en-US" : "ru-RU");
        }

        public static string T(string key) => S.TryGetValue(key, out var v) ? v[Lang == "en" ? 1 : 0] : key;

        public static string T(string key, params object[] args)
        {
            try { return string.Format(Culture, T(key), args); }
            catch (FormatException) { return T(key); }
        }

        /// <summary>"{0} строка|{0} строки|{0} строк" / "{0} line|{0} lines": the form for this number.</summary>
        public static string Plural(string key, int n)
        {
            var f = T(key).Split('|');
            int a = Math.Abs(n) % 100, b = a % 10;
            int i = Lang == "en" ? (n == 1 ? 0 : 1) : a > 10 && a < 20 ? 2 : b == 1 ? 0 : b >= 2 && b <= 4 ? 1 : 2;
            return string.Format(Culture, f[Math.Min(i, f.Length - 1)], n.ToString("N0", Culture));
        }

        /// <summary>The text in both languages, for a search.</summary>
        public static string[] Both(string key) => S.TryGetValue(key, out var v) ? v : new[] { key };

        public static IEnumerable<KeyValuePair<string, string[]>> All() => S;

        static readonly Dictionary<string, string[]> S = new Dictionary<string, string[]>(StringComparer.Ordinal);

        static void Add(string key, string ru, string en)
        {
            if (S.ContainsKey(key)) throw new InvalidOperationException("duplicate key " + key);
            S[key] = new[] { ru, en };
        }

        static Loc() => Strings();
    }
}
