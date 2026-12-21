using System;
using System.Collections.Generic;
using System.Linq;

namespace ArtCore.Notepad.Core
{
    /// <summary>"Ctrl+Shift+F" ↔ the number of the key and its companions.</summary>
    public static class Hotkey
    {
        public const int Ctrl = 1, Shift = 2, Alt = 4;

        static readonly Dictionary<string, int> Names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27, ["Space"] = 0x20, ["Tab"] = 0x09, ["Del"] = 0x2E, ["Ins"] = 0x2D, ["Home"] = 0x24, ["End"] = 0x23, ["PgUp"] = 0x21, ["PgDn"] = 0x22,
            ["Enter"] = 0x0D, ["Backspace"] = 0x08, ["Pause"] = 0x13,
            [","] = 0xBC, ["."] = 0xBE, ["-"] = 0xBD, ["="] = 0xBB, [";"] = 0xBA, ["/"] = 0xBF, ["`"] = 0xC0, ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE,
            ["Num*"] = 0x6A, ["Num/"] = 0x6F, ["Num."] = 0x6E,
        };

        public static (int vk, int mods) Parse(string keys)
        {
            int vk = 0, mods = 0;
            foreach (var p in keys.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
                if (p == "Ctrl") mods |= Ctrl;
                else if (p == "Shift") mods |= Shift;
                else if (p == "Alt") mods |= Alt;
                else if (p == "Num" || p.StartsWith("Num ", StringComparison.Ordinal)) return (0, 0);          // shown only: the editor does it itself
                else if (Names.TryGetValue(p, out var n)) vk = n;
                else if (p.Length == 4 && p.StartsWith("Num", StringComparison.Ordinal) && char.IsDigit(p[3])) vk = 0x60 + p[3] - '0';
                else if (p[0] == 'F' && p.Length > 1 && int.TryParse(p.Substring(1), out var f) && f > 0 && f < 25) vk = 0x6F + f;
                else if (p.Length == 1 && (p[0] >= 'A' && p[0] <= 'Z' || p[0] >= '0' && p[0] <= '9')) vk = p[0];
                else return (0, 0);
            return (vk, mods);
        }

        /// <summary>"Ctrl+K Z": first one, then the other. Zeros = not such keys.</summary>
        public static ((int vk, int mods) first, (int vk, int mods) second) Chord(string keys)
        {
            var p = keys.Split(' ');
            if (p.Length != 2) return default;
            var r = (Parse(p[0]), Parse(p[1]));
            return r.Item1.vk != 0 && r.Item2.vk != 0 ? r : default;
        }

        /// <summary>"" = not a key that can be a shortcut.</summary>
        public static string Text(int vk, int mods)
        {
            var k = Names.FirstOrDefault(x => x.Value == vk).Key
                 ?? (vk >= 0x70 && vk < 0x88 ? "F" + (vk - 0x6F) : vk >= 0x60 && vk <= 0x69 ? "Num" + (vk - 0x60) : vk >= 'A' && vk <= 'Z' || vk >= '0' && vk <= '9' ? ((char)vk).ToString() : "");
            return k.Length == 0 ? "" : ((mods & Ctrl) != 0 ? "Ctrl+" : "") + ((mods & Alt) != 0 ? "Alt+" : "") + ((mods & Shift) != 0 ? "Shift+" : "") + k;
        }

        public static bool Same(string a, string b) { var x = Parse(a); return x.vk != 0 && x == Parse(b); }

        /// <summary>Why these keys cannot be taken: a key of a text reason, "" = they can.</summary>
        public static string Refuse(int vk, int mods)
        {
            bool f = vk >= 0x70 && vk < 0x88;
            if (Text(vk, mods).Length == 0) return "keys.notKey";
            // without Ctrl or Alt only the F keys: the others type letters or move the cursor
            if (!f && (mods & (Ctrl | Alt)) == 0) return "keys.needCtrl";
            if (mods == Alt && vk == 0x73) return "keys.windows";                                                // Alt+F4
            if (vk == 0x09 || mods == Alt && vk == 0x20 || (mods & (Ctrl | Alt)) == (Ctrl | Alt) && vk == 0x2E) return "keys.windows";
            if (mods == Ctrl && vk >= '1' && vk <= '9') return "keys.tabs";
            // what every text field does: copying, undo, the end of the text
            if (mods == Ctrl && (vk == 'C' || vk == 'V' || vk == 'X' || vk == 'Z' || vk == 'Y' || vk == 'A') || (mods & Ctrl) != 0 && (mods & Alt) == 0 && (vk >= 0x23 && vk <= 0x28 && !(mods == (Ctrl | Shift) && (vk == 0x26 || vk == 0x28)) || vk == 0x08 || vk == 0x2E)) return "keys.text";
            return "";
        }
    }
}
