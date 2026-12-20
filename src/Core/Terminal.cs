using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ArtCore.Notepad.Core
{
    public struct TermCell
    {
        /// <summary>The character (a whole code point); 0 = the right half of a wide one.</summary>
        public int Ch;
        /// <summary>-1 = the default colour, 0-255 = the palette, with bit 24 = 0xRRGGBB.</summary>
        public int Fg, Bg;
        public byte Attr;
        public const byte Bold = 1, Dim = 2, Italic = 4, Underline = 8, Inverse = 16, Strike = 32;
        public bool SameStyle(TermCell c) => Fg == c.Fg && Bg == c.Bg && Attr == c.Attr;
    }

    /// <summary>The screen of a terminal: takes what a console program writes (VT sequences) and keeps the picture. No drawing here.</summary>
    public sealed class TermScreen
    {
        public int Cols { get; private set; }
        public int Rows { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public bool CursorVisible { get; private set; } = true;
        public bool AppKeys { get; private set; }
        public bool BracketedPaste { get; private set; }
        public bool Alt => _saved != null;
        public string Title { get; private set; } = "";
        /// <summary>What the terminal answers to the program's questions.</summary>
        public Action<string>? Reply;

        public const int MaxHistory = 10000;
        readonly List<TermCell[]> _history = new List<TermCell[]>();
        List<TermCell[]> _lines = new List<TermCell[]>();
        List<TermCell[]>? _saved;
        int _top, _bottom, _sx, _sy, _altX, _altY;
        bool _wrapNext;
        TermCell _pen = Blank;
        static readonly TermCell Blank = new TermCell { Ch = ' ', Fg = -1, Bg = -1 };

        enum St { Text, Esc, Csi, Osc, OscEsc, Skip, SkipEsc, Charset }
        St _st;
        readonly StringBuilder _arg = new StringBuilder();
        char _high;

        public TermScreen(int cols, int rows) { Cols = cols; Rows = rows; for (int i = 0; i < rows; i++) _lines.Add(Row(Blank)); _bottom = rows - 1; }

        public int History => _history.Count;
        public int Total => _history.Count + Rows;
        /// <summary>A line of the history and the screen together, from 0.</summary>
        public TermCell[] Line(int i) => i < _history.Count ? _history[i] : _lines[i - _history.Count];

        TermCell[] Row(TermCell c)
        {
            var r = new TermCell[Cols];
            c.Ch = ' ';
            c.Attr = 0;
            for (int i = 0; i < Cols; i++) r[i] = c;
            return r;
        }

        TermCell Erased => new TermCell { Ch = ' ', Fg = -1, Bg = _pen.Bg };

        public string Text(int line)
        {
            var b = new StringBuilder();
            foreach (var c in Line(line)) if (c.Ch != 0) b.Append(char.ConvertFromUtf32(c.Ch));
            return b.ToString().TrimEnd();
        }

        public string ScreenText() => string.Join("\n", Enumerable.Range(_history.Count, Rows).Select(Text)).TrimEnd('\n');

        public void Resize(int cols, int rows)
        {
            cols = Math.Max(2, cols);
            rows = Math.Max(1, rows);
            if (cols == Cols && rows == Rows) return;
            int old = Rows;
            Cols = cols;
            Rows = rows;
            foreach (var set in new[] { _lines, _saved })
            {
                if (set == null) continue;
                // fewer rows: the empty ones below go first, then the upper ones into the history
                while (set.Count > rows)
                {
                    if (set == _lines && Y < set.Count - 1 || set != _lines) set.RemoveAt(set.Count - 1);
                    else { if (!Alt) Keep(set[0]); set.RemoveAt(0); Y = Math.Max(0, Y - 1); }
                }
                while (set.Count < rows) set.Add(Row(Blank));
                for (int i = 0; i < set.Count; i++) set[i] = Fit(set[i]);
            }
            X = Math.Min(X, cols - 1);
            Y = Math.Min(Y, rows - 1);
            _top = 0;
            _bottom = rows - 1;
            _wrapNext = false;
        }

        TermCell[] Fit(TermCell[] r)
        {
            if (r.Length == Cols) return r;
            var n = Row(Blank);
            Array.Copy(r, n, Math.Min(r.Length, Cols));
            return n;
        }

        void Keep(TermCell[] r) { _history.Add(r); if (_history.Count > MaxHistory) _history.RemoveRange(0, 1000); }

        public void Write(string s)
        {
            foreach (var c in s)
                switch (_st)
                {
                    case St.Text: if (c < ' ' || c == 0x7F) Control(c); else Put(c); break;
                    case St.Esc: Escape(c); break;
                    case St.Csi:
                        if (c >= 0x40 && c <= 0x7E) { _st = St.Text; Csi(c, _arg.ToString()); }
                        else if (c == 0x1B) Begin(St.Esc);
                        else if (c < ' ') Control(c);
                        else if (_arg.Length < 256) _arg.Append(c);
                        break;
                    case St.Osc: if (c == 7) { _st = St.Text; Osc(_arg.ToString()); } else if (c == 0x1B) _st = St.OscEsc; else if (_arg.Length < 4096) _arg.Append(c); break;
                    case St.OscEsc: _st = St.Text; Osc(_arg.ToString()); if (c != '\\') Escape(c); break;
                    case St.Skip: if (c == 0x1B) _st = St.SkipEsc; else if (c == 7) _st = St.Text; break;
                    case St.SkipEsc: _st = c == '\\' ? St.Text : St.Skip; break;
                    case St.Charset: _st = St.Text; break;
                }
        }

        void Begin(St s) { _st = s; _arg.Clear(); }

        void Control(char c)
        {
            switch (c)
            {
                case '\r': X = 0; _wrapNext = false; break;
                case '\n': case '\v': case '\f': Down(); break;
                case '\b': if (X > 0) X--; _wrapNext = false; break;
                case '\t': X = Math.Min(Cols - 1, (X / 8 + 1) * 8); break;
                case '\x1B': Begin(St.Esc); break;
            }
        }

        void Down()
        {
            _wrapNext = false;
            if (Y == _bottom) Scroll(_top, _bottom, 1);
            else if (Y < Rows - 1) Y++;
        }

        void Scroll(int top, int bottom, int n)
        {
            for (int k = 0; k < Math.Min(Math.Abs(n), bottom - top + 1); k++)
            {
                if (n > 0)
                {
                    if (top == 0 && !Alt) Keep(_lines[0]);
                    _lines.RemoveAt(top);
                    _lines.Insert(bottom, Row(Erased));
                }
                else { _lines.RemoveAt(bottom); _lines.Insert(top, Row(Erased)); }
            }
        }

        static bool Wide(int c) => c >= 0x1100 && (c <= 0x115F || c >= 0x2E80 && c <= 0xA4CF && c != 0x303F || c >= 0xAC00 && c <= 0xD7A3 || c >= 0xF900 && c <= 0xFAFF || c >= 0xFE30 && c <= 0xFE6F || c >= 0xFF00 && c <= 0xFF60 || c >= 0xFFE0 && c <= 0xFFE6 || c >= 0x1F300 && c <= 0x1F64F || c >= 0x1F680 && c <= 0x1FAFF || c >= 0x20000 && c <= 0x3FFFD);

        void Put(char c)
        {
            int cp = c;
            if (char.IsHighSurrogate(c)) { _high = c; return; }
            if (char.IsLowSurrogate(c)) { if (_high == 0) return; cp = char.ConvertToUtf32(_high, c); }
            _high = '\0';
            if (cp >= 0x300 && cp <= 0x36F || cp == 0x200D || cp >= 0xFE00 && cp <= 0xFE0F || cp == 0x200B) return;       // joins the one before: not shown
            int w = Wide(cp) ? 2 : 1;
            if (_wrapNext || X + w > Cols) { X = 0; Down(); }
            var l = _lines[Y];
            var cell = _pen;
            cell.Ch = cp;
            l[X] = cell;
            if (w == 2) { cell.Ch = 0; l[X + 1] = cell; }
            if (X + w >= Cols) { X = Cols - 1; _wrapNext = true; } else X += w;
        }

        void Escape(char c)
        {
            _st = St.Text;
            switch (c)
            {
                case '[': Begin(St.Csi); break;
                case ']': Begin(St.Osc); break;
                case 'P': case 'X': case '^': case '_': _st = St.Skip; break;
                case '(': case ')': case '*': case '+': case '#': case '%': _st = St.Charset; break;
                case '7': _sx = X; _sy = Y; break;
                case '8': X = Math.Min(_sx, Cols - 1); Y = Math.Min(_sy, Rows - 1); _wrapNext = false; break;
                case 'D': Down(); break;
                case 'E': X = 0; Down(); break;
                case 'M': if (Y == _top) Scroll(_top, _bottom, -1); else if (Y > 0) Y--; break;
                case 'c': _pen = Blank; _history.Clear(); Leave(); for (int i = 0; i < Rows; i++) _lines[i] = Row(Blank); X = Y = _top = 0; _bottom = Rows - 1; CursorVisible = true; AppKeys = BracketedPaste = false; break;
            }
        }

        void Osc(string s)
        {
            int i = s.IndexOf(';');
            if (i > 0 && (s.Substring(0, i) == "0" || s.Substring(0, i) == "2")) Title = new string(s.Substring(i + 1).Where(c => c >= ' ').Take(200).ToArray());
        }

        void Leave() { if (_saved != null) { _lines = _saved; _saved = null; X = Math.Min(_altX, Cols - 1); Y = Math.Min(_altY, Rows - 1); } }

        void Csi(char f, string arg)
        {
            char mark = arg.Length > 0 && "?>=!".IndexOf(arg[0]) >= 0 ? arg[0] : '\0';
            if (mark != '\0') arg = arg.Substring(1);
            char mid = arg.Length > 0 && arg[arg.Length - 1] >= ' ' && arg[arg.Length - 1] <= '/' ? arg[arg.Length - 1] : '\0';
            if (mid != '\0') arg = arg.TrimEnd(mid);
            if (f == 'm' && mark == '\0') { Sgr(arg); return; }
            var p = arg.Split(';').Select(x => int.TryParse(x.Split(':')[0], out var v) ? Math.Min(v, 100000) : 0).ToArray();
            int a = p.Length > 0 ? p[0] : 0, n = Math.Max(1, a), b = p.Length > 1 ? p[1] : 0;
            if (mark == '?')
            {
                if (f == 'h' || f == 'l') foreach (var m in p) Mode(m, f == 'h');
                return;
            }
            if (mark != '\0') { if (f == 'c' && mark == '>') Reply?.Invoke("\x1b[>0;10;1c"); return; }
            if (mid != '\0') return;
            switch (f)
            {
                case 'A': Y = Math.Max(Y >= _top ? _top : 0, Y - n); break;
                case 'B': case 'e': Y = Math.Min(Y <= _bottom ? _bottom : Rows - 1, Y + n); break;
                case 'C': case 'a': X = Math.Min(Cols - 1, X + n); break;
                case 'D': X = Math.Max(0, X - n); break;
                case 'E': X = 0; Y = Math.Min(Rows - 1, Y + n); break;
                case 'F': X = 0; Y = Math.Max(0, Y - n); break;
                case 'G': case '`': X = Math.Min(Cols, n) - 1; break;
                case 'd': Y = Math.Min(Rows, n) - 1; break;
                case 'H': case 'f': Y = Math.Min(Rows, n) - 1; X = Math.Min(Cols, Math.Max(1, b)) - 1; break;
                case 'J':
                    if (a == 3) { _history.Clear(); break; }
                    if (a == 0) { Clear(Y, X, Cols); for (int i = Y + 1; i < Rows; i++) _lines[i] = Row(Erased); }
                    else if (a == 1) { Clear(Y, 0, X + 1); for (int i = 0; i < Y; i++) _lines[i] = Row(Erased); }
                    else for (int i = 0; i < Rows; i++) _lines[i] = Row(Erased);
                    break;
                case 'K': Clear(Y, a == 0 ? X : 0, a == 1 ? X + 1 : Cols); break;
                case 'X': Clear(Y, X, Math.Min(Cols, X + n)); break;
                case 'P': { var l = _lines[Y]; n = Math.Min(n, Cols - X); Array.Copy(l, X + n, l, X, Cols - X - n); Clear(Y, Cols - n, Cols); break; }
                case '@': { var l = _lines[Y]; n = Math.Min(n, Cols - X); Array.Copy(l, X, l, X + n, Cols - X - n); Clear(Y, X, X + n); break; }
                case 'L': if (Y >= _top && Y <= _bottom) Scroll(Y, _bottom, -n); break;
                case 'M': if (Y >= _top && Y <= _bottom) { for (int i = 0; i < Math.Min(n, _bottom - Y + 1); i++) { _lines.RemoveAt(Y); _lines.Insert(_bottom, Row(Erased)); } } break;
                case 'S': Scroll(_top, _bottom, n); break;
                case 'T': Scroll(_top, _bottom, -n); break;
                case 'r': _top = Math.Min(Rows, n) - 1; _bottom = (b == 0 ? Rows : Math.Min(Rows, b)) - 1; if (_bottom <= _top) { _top = 0; _bottom = Rows - 1; } X = Y = 0; break;
                case 's': _sx = X; _sy = Y; break;
                case 'u': X = Math.Min(_sx, Cols - 1); Y = Math.Min(_sy, Rows - 1); break;
                case 'n': if (a == 6) Reply?.Invoke("\x1b[" + (Y + 1) + ";" + (X + 1) + "R"); else if (a == 5) Reply?.Invoke("\x1b[0n"); break;
                case 'c': Reply?.Invoke("\x1b[?1;2c"); break;
            }
            _wrapNext = false;
        }

        void Clear(int y, int a, int b) { var l = _lines[y]; var e = Erased; for (int i = a; i < b; i++) l[i] = e; }

        void Mode(int m, bool on)
        {
            switch (m)
            {
                case 1: AppKeys = on; break;
                case 25: CursorVisible = on; break;
                case 2004: BracketedPaste = on; break;
                case 47: case 1047: case 1049:
                    if (on && _saved == null) { _altX = X; _altY = Y; _saved = _lines; _lines = new List<TermCell[]>(); for (int i = 0; i < Rows; i++) _lines.Add(Row(Blank)); }
                    else if (!on) Leave();
                    _top = 0;
                    _bottom = Rows - 1;
                    break;
            }
        }

        void Sgr(string arg)
        {
            var p = arg.Replace(':', ';').Split(';').Select(x => int.TryParse(x, out var v) ? v : 0).ToArray();
            void on(byte a) => _pen.Attr |= a;
            void off(byte a) => _pen.Attr &= (byte)~a;
            for (int i = 0; i < p.Length; i++)
            {
                int c = p[i];
                if (c == 0) _pen = Blank;
                else if (c == 1) on(TermCell.Bold);
                else if (c == 2) on(TermCell.Dim);
                else if (c == 3) on(TermCell.Italic);
                else if (c == 4) on(TermCell.Underline);
                else if (c == 7) on(TermCell.Inverse);
                else if (c == 9) on(TermCell.Strike);
                else if (c == 22) off(TermCell.Bold | TermCell.Dim);
                else if (c == 23) off(TermCell.Italic);
                else if (c == 24) off(TermCell.Underline);
                else if (c == 27) off(TermCell.Inverse);
                else if (c == 29) off(TermCell.Strike);
                else if (c >= 30 && c <= 37) _pen.Fg = c - 30;
                else if (c >= 90 && c <= 97) _pen.Fg = c - 82;
                else if (c == 39) _pen.Fg = -1;
                else if (c >= 40 && c <= 47) _pen.Bg = c - 40;
                else if (c >= 100 && c <= 107) _pen.Bg = c - 92;
                else if (c == 49) _pen.Bg = -1;
                else if (c == 38 || c == 48)
                {
                    int v = -1;
                    if (i + 2 < p.Length && p[i + 1] == 5) { v = p[i + 2] & 255; i += 2; }
                    else if (i + 4 < p.Length && p[i + 1] == 2) { v = 1 << 24 | (p[i + 2] & 255) << 16 | (p[i + 3] & 255) << 8 | p[i + 4] & 255; i += 4; }
                    else break;
                    if (c == 38) _pen.Fg = v; else _pen.Bg = v;
                }
            }
        }

        /// <summary>0xRRGGBB of a colour of the 256-colour palette (16 and more).</summary>
        public static int Palette(int i)
        {
            if (i >= 232) { int g = 8 + (i - 232) * 10; return g << 16 | g << 8 | g; }
            i -= 16;
            int c(int v) => v == 0 ? 0 : 55 + v * 40;
            return c(i / 36) << 16 | c(i / 6 % 6) << 8 | c(i % 6);
        }
    }
}
