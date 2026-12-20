using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ArtCore.Notepad.Core
{
    public enum Eol { CrLf, Lf, Cr }

    /// <summary>One way to store a text: an encoding with or without the byte order mark.</summary>
    public sealed class TextEnc
    {
        public string Id { get; }
        public string Title { get; }
        public int CodePage { get; }
        public bool Bom { get; }
        /// <summary>Cyrillic / Western / ... — the submenu (a Loc key); "" = top of the menu.</summary>
        public string Group { get; }

        TextEnc(string id, string title, int cp, bool bom, string group) { Id = id; Title = title; CodePage = cp; Bom = bom; Group = group; }

        public static readonly TextEnc[] All =
        {
            new TextEnc("utf-8", "UTF-8", 65001, false, ""),
            new TextEnc("utf-8-bom", "UTF-8 BOM", 65001, true, ""),
            new TextEnc("utf-16le", "UTF-16 LE BOM", 1200, true, ""),
            new TextEnc("utf-16be", "UTF-16 BE BOM", 1201, true, ""),
            new TextEnc("windows-1251", "Windows-1251", 1251, false, "enc.cyrillic"),
            new TextEnc("koi8-r", "KOI8-R", 20866, false, "enc.cyrillic"),
            new TextEnc("koi8-u", "KOI8-U", 21866, false, "enc.cyrillic"),
            new TextEnc("cp866", "OEM 866 (DOS)", 866, false, "enc.cyrillic"),
            new TextEnc("iso-8859-5", "ISO 8859-5", 28595, false, "enc.cyrillic"),
            new TextEnc("windows-1252", "Windows-1252", 1252, false, "enc.western"),
            new TextEnc("iso-8859-1", "ISO 8859-1", 28591, false, "enc.western"),
            new TextEnc("cp437", "OEM 437 (DOS)", 437, false, "enc.western"),
            new TextEnc("windows-1250", "Windows-1250", 1250, false, "enc.central"),
            new TextEnc("iso-8859-2", "ISO 8859-2", 28592, false, "enc.central"),
            new TextEnc("windows-1253", "Windows-1253", 1253, false, "enc.other"),
            new TextEnc("windows-1254", "Windows-1254", 1254, false, "enc.other"),
            new TextEnc("windows-1255", "Windows-1255", 1255, false, "enc.other"),
            new TextEnc("windows-1256", "Windows-1256", 1256, false, "enc.other"),
            new TextEnc("shift-jis", "Shift-JIS", 932, false, "enc.other"),
            new TextEnc("gb18030", "GB18030", 54936, false, "enc.other"),
            new TextEnc("big5", "Big5", 950, false, "enc.other"),
            new TextEnc("euc-kr", "EUC-KR", 949, false, "enc.other"),
        };

        public static TextEnc Get(string? id) => All.FirstOrDefault(e => e.Id == id) ?? All[0];

        static TextEnc()
        {
#if NET
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
        }

        Encoding Net(bool strict)
        {
            if (CodePage == 65001) return new UTF8Encoding(false, strict);
            if (CodePage == 1200 || CodePage == 1201) return new UnicodeEncoding(CodePage == 1201, false, strict);
            return strict ? Encoding.GetEncoding(CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)
                          : Encoding.GetEncoding(CodePage, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        }

        byte[] Mark => !Bom ? new byte[0] : CodePage == 65001 ? new byte[] { 0xEF, 0xBB, 0xBF } : CodePage == 1200 ? new byte[] { 0xFF, 0xFE } : new byte[] { 0xFE, 0xFF };

        public string Decode(byte[] data)
        {
            var m = Bom || CodePage == 65001 ? (CodePage == 65001 ? new byte[] { 0xEF, 0xBB, 0xBF } : Mark) : new byte[0];
            int skip = m.Length > 0 && data.Length >= m.Length && m.SequenceEqual(data.Take(m.Length)) ? m.Length : 0;
            return Net(false).GetString(data, skip, data.Length - skip);
        }

        public byte[] Encode(string text)
        {
            var body = Net(false).GetBytes(text);
            var m = Mark;
            if (m.Length == 0) return body;
            var r = new byte[m.Length + body.Length];
            Buffer.BlockCopy(m, 0, r, 0, m.Length);
            Buffer.BlockCopy(body, 0, r, m.Length, body.Length);
            return r;
        }

        /// <summary>False when some characters of the text do not exist in this encoding (they would become '?').</summary>
        public bool CanEncode(string text)
        {
            try { Net(true).GetByteCount(text); return true; }
            catch (EncoderFallbackException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }

    public sealed class LoadedText
    {
        public string Text = "";
        public TextEnc Encoding = TextEnc.All[0];
        public Eol Eol = Eol.CrLf;
        /// <summary>The bytes do not survive this encoding (a binary file, a broken text): saving would change them.</summary>
        public bool Lossy;
    }

    public static class TextFile
    {
        public static LoadedText Load(string path, TextEnc? forced = null, Eol defaultEol = Eol.CrLf) => FromBytes(ReadShared(path), forced, defaultEol);

        /// <summary>Reads a file that another program may have open (a log being written).</summary>
        public static byte[] ReadShared(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var m = new MemoryStream((int)Math.Min(f.Length, int.MaxValue - 64)))
            {
                f.CopyTo(m);
                return m.ToArray();
            }
        }

        public static LoadedText FromBytes(byte[] data, TextEnc? forced = null, Eol defaultEol = Eol.CrLf)
        {
            var enc = forced ?? Detect(data);
            var text = enc.Decode(data);
            return new LoadedText { Text = text, Encoding = enc, Eol = DetectEol(text, defaultEol), Lossy = !enc.Encode(text).SequenceEqual(data) };
        }

        /// <summary>Byte order mark → valid UTF-8 → UTF-16 without a mark → the Cyrillic code page that looks most like a text → Windows-1252.</summary>
        public static TextEnc Detect(byte[] d)
        {
            if (d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF) return TextEnc.Get("utf-8-bom");
            if (d.Length >= 2 && d[0] == 0xFF && d[1] == 0xFE) return TextEnc.Get("utf-16le");
            if (d.Length >= 2 && d[0] == 0xFE && d[1] == 0xFF) return TextEnc.Get("utf-16be");
            if (IsUtf8(d)) return TextEnc.Get("utf-8");
            return DetectCyrillic(d);
        }

        public static bool IsUtf8(byte[] d)
        {
            int i = 0;
            while (i < d.Length)
            {
                byte b = d[i];
                if (b < 0x80) { i++; continue; }
                int n; int min;
                if (b >= 0xC2 && b <= 0xDF) { n = 1; min = 0x80; }
                else if (b >= 0xE0 && b <= 0xEF) { n = 2; min = 0x800; }
                else if (b >= 0xF0 && b <= 0xF4) { n = 3; min = 0x10000; }
                else return false;
                if (i + n >= d.Length) return false;
                int cp = b & (0x3F >> n);
                for (int k = 1; k <= n; k++)
                {
                    if ((d[i + k] & 0xC0) != 0x80) return false;
                    cp = cp << 6 | d[i + k] & 0x3F;
                }
                if (cp < min || cp > 0x10FFFF || cp >= 0xD800 && cp <= 0xDFFF) return false;
                i += n + 1;
            }
            return true;
        }

        static TextEnc DetectCyrillic(byte[] d)
        {
            // only the first 256 KB: enough to tell the code pages apart
            var part = d.Length > 262144 ? d.Take(262144).ToArray() : d;
            TextEnc best = TextEnc.Get("windows-1252");
            double top = 0;
            foreach (var id in new[] { "windows-1251", "cp866", "koi8-r" })
            {
                var e = TextEnc.Get(id);
                double s = Score(e.Decode(part));
                if (s > top) { top = s; best = e; }
            }
            return best;
        }

        // how usual a letter is in Russian, Bulgarian and Ukrainian texts
        const string Common = "оеаинтсрвл", Usual = "кмдпуяыьгзбчйхжшюцщэфъёії";

        /// <summary>Positive for a Cyrillic text in the right code page, negative for one read in a wrong code page.</summary>
        static double Score(string t)
        {
            double s = 0;
            int high = 0;
            char prev = ' ';
            foreach (var c in t)
            {
                if (c >= 0x80)
                {
                    high++;
                    char l = char.ToLowerInvariant(c);
                    if (Common.IndexOf(l) >= 0) s += 2;
                    else if (Usual.IndexOf(l) >= 0) s += 0.7;
                    else if (char.IsLetter(c)) s -= 1.5;
                    else if ("«»—–…№“”„‘’•©®°\u00A0".IndexOf(c) < 0) s -= 2;      // box drawing, control characters
                    // a capital letter in the middle of a word: the case is turned over (KOI8 read as 1251 and back)
                    if (char.IsUpper(c) && char.IsLower(prev)) s -= 3;
                    // a lone "Cyrillic" letter inside a Latin word is é, ü or ñ of a Western text
                    if (prev < 0x80 && char.IsLetter(prev)) s -= 4;
                }
                else if (char.IsLetter(c) && prev >= 0x80 && char.IsLetter(prev)) s -= 4;
                prev = c;
            }
            return high == 0 ? 0 : s / high;
        }

        public static Eol DetectEol(string text, Eol def)
        {
            int crlf = 0, lf = 0, cr = 0;
            int end = Math.Min(text.Length, 1 << 20);
            for (int i = 0; i < end; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                    else cr++;
                }
                else if (text[i] == '\n') lf++;
            }
            if (crlf + lf + cr == 0) return def;
            return crlf >= lf && crlf >= cr ? Eol.CrLf : lf >= cr ? Eol.Lf : Eol.Cr;
        }

        public static string EolString(Eol e) => e == Eol.CrLf ? "\r\n" : e == Eol.Lf ? "\n" : "\r";
        public static string EolTitle(Eol e) => e == Eol.CrLf ? "Windows (CR LF)" : e == Eol.Lf ? "Unix (LF)" : "Macintosh (CR)";

        /// <summary>NUL bytes near the start of something that is not UTF-16: a picture, an archive, a program.</summary>
        public static bool LooksBinary(byte[] d)
        {
            if (d.Length >= 2 && (d[0] == 0xFF && d[1] == 0xFE || d[0] == 0xFE && d[1] == 0xFF)) return false;
            int n = Math.Min(d.Length, 8192);
            for (int i = 0; i < n; i++) if (d[i] == 0) return true;
            return false;
        }

        /// <summary>Saves in place (the file keeps its attributes, rights and links). The bytes are ready before the file is touched.</summary>
        public static void Save(string path, string text, TextEnc enc)
        {
            var data = enc.Encode(text);
            using (var f = new FileStream(path, File.Exists(path) ? FileMode.Open : FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                f.Write(data, 0, data.Length);
                f.SetLength(data.Length);
                f.Flush(true);
            }
        }
    }
}
