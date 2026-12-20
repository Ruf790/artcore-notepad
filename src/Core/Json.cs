using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ArtCore.Notepad.Core
{
    /// <summary>A small JSON reader and writer (no extra dll files next to the exe, quick start).
    /// Objects are JObj, arrays List&lt;object?&gt;, numbers double, plus string, bool and null.</summary>
    public sealed class JObj : Dictionary<string, object?>
    {
        public JObj() : base(StringComparer.Ordinal) { }
        public string Str(string k, string def = "") => TryGetValue(k, out var v) && v is string s ? s : def;
        public bool Bool(string k, bool def = false) => TryGetValue(k, out var v) && v is bool b ? b : def;
        public double Num(string k, double def = 0) => TryGetValue(k, out var v) && v is double d ? d : def;
        public int Int(string k, int def = 0)
        {
            var d = Num(k, def);
            return d >= int.MinValue && d <= int.MaxValue ? (int)d : def;
        }
        public long Long(string k, long def = 0) => TryGetValue(k, out var v) && v is double d ? (long)d : def;
        public JObj Obj(string k) => TryGetValue(k, out var v) && v is JObj o ? o : new JObj();
        public List<object?> Arr(string k) => TryGetValue(k, out var v) && v is List<object?> a ? a : new List<object?>();
        public List<string> Strings(string k)
        {
            var r = new List<string>();
            foreach (var x in Arr(k)) if (x is string s) r.Add(s);
            return r;
        }
    }

    public sealed class JsonException : FormatException
    {
        public readonly int Position;
        public readonly string What;
        public JsonException(int line, int position, string what) : base("JSON, " + Loc.T("check.line", line) + ": " + what) { Position = position; What = what; }
    }

    public static class Json
    {
        public static object? Parse(string text)
        {
            var p = new Parser(text);
            return p.Document();
        }

        public static JObj ParseObject(string text) => Parse(text) as JObj ?? throw new FormatException("a JSON object was expected");

        public static string Write(object? value, bool indent = true)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        /// <summary>Pretty-prints a JSON text (Tools menu) keeping numbers exactly as they were written.</summary>
        public static string Format(string text)
        {
            var p = new Parser(text) { RawNumbers = true };
            return Write(p.Document());
        }

        static void WriteValue(StringBuilder sb, object? v, bool indent, int level)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string s: WriteString(sb, s); break;
                case RawNumber r: sb.Append(r.Text); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IDictionary o:
                    WriteList(sb, o.Count, indent, level, '{', '}', o.GetEnumerator(), e =>
                    {
                        var de = (DictionaryEntry)e!;
                        WriteString(sb, (string)de.Key);
                        sb.Append(indent ? ": " : ":");
                        WriteValue(sb, de.Value, indent, level + 1);
                    });
                    break;
                case IList a:
                    WriteList(sb, a.Count, indent, level, '[', ']', a.GetEnumerator(), e => WriteValue(sb, e, indent, level + 1));
                    break;
                case IFormattable n: sb.Append(n.ToString(null, CultureInfo.InvariantCulture)); break;
                default: throw new ArgumentException("cannot write " + v.GetType());
            }
        }

        static void WriteList(StringBuilder sb, int count, bool indent, int level, char open, char close, IEnumerator items, Action<object?> write)
        {
            sb.Append(open);
            bool first = true;
            while (items.MoveNext())
            {
                if (!first) sb.Append(',');
                first = false;
                if (indent) sb.Append('\n').Append(' ', (level + 1) * 2);
                write(items is IDictionaryEnumerator de ? de.Entry : items.Current);
            }
            if (indent && count > 0) sb.Append('\n').Append(' ', level * 2);
            sb.Append(close);
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ' || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            sb.Append('"');
        }

        sealed class RawNumber
        {
            public string Text = "";
        }

        sealed class Parser
        {
            readonly string _s;
            int _i, _depth;
            public bool RawNumbers;

            public Parser(string s) { _s = s; if (s.Length > 0 && s[0] == '\uFEFF') _i = 1; }

            public object? Document()
            {
                var v = Value();
                Space();
                if (_i < _s.Length) throw Error("extra");
                return v;
            }

            JsonException Error(string what)
            {
                int line = 1;
                for (int k = 0; k < _i && k < _s.Length; k++) if (_s[k] == '\n') line++;
                return new JsonException(line, _i, Loc.T("json." + what));
            }

            void Space()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\r' || _s[_i] == '\n')) _i++;
            }

            object? Value()
            {
                Space();
                if (_i >= _s.Length) throw Error("end");
                if (++_depth > 200) throw Error("deep");
                try
                {
                    char c = _s[_i];
                    if (c == '{') return Object();
                    if (c == '[') return Array();
                    if (c == '"') return String();
                    if (Word("true")) return true;
                    if (Word("false")) return false;
                    if (Word("null")) return null;
                    return Number();
                }
                finally { _depth--; }
            }

            bool Word(string w)
            {
                if (string.CompareOrdinal(_s, _i, w, 0, w.Length) != 0) return false;
                _i += w.Length;
                return true;
            }

            object Number()
            {
                int a = _i;
                while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
                var t = _s.Substring(a, _i - a);
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { _i = a; throw Error("char"); }
                return RawNumbers ? (object)new RawNumber { Text = t } : d;
            }

            JObj Object()
            {
                var o = new JObj();
                _i++;
                Space();
                if (_i < _s.Length && _s[_i] == '}') { _i++; return o; }
                while (true)
                {
                    Space();
                    if (_i >= _s.Length || _s[_i] != '"') throw Error("name");
                    var k = String();
                    Space();
                    if (_i >= _s.Length || _s[_i] != ':') throw Error("colon");
                    _i++;
                    o[k] = Value();
                    Space();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == '}') { _i++; return o; }
                    throw Error("commaBrace");
                }
            }

            List<object?> Array()
            {
                var a = new List<object?>();
                _i++;
                Space();
                if (_i < _s.Length && _s[_i] == ']') { _i++; return a; }
                while (true)
                {
                    a.Add(Value());
                    Space();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == ']') { _i++; return a; }
                    throw Error("commaBracket");
                }
            }

            string String()
            {
                var sb = new StringBuilder();
                int from = _i++;
                while (true)
                {
                    if (_i >= _s.Length) { _i = from; throw Error("string"); };
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c == '\n' || c == '\r') { _i = from; throw Error("string"); }
                    if (c != '\\') { sb.Append(c); continue; }
                    if (_i >= _s.Length) { _i = from; throw Error("string"); };
                    c = _s[_i++];
                    switch (c)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case '"': case '\\': case '/': sb.Append(c); break;
                        case 'u':
                            if (_i + 4 > _s.Length || !int.TryParse(_s.Substring(_i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var u))
                                throw Error("escape");
                            sb.Append((char)u);
                            _i += 4;
                            break;
                        default: throw Error("escape");
                    }
                }
            }
        }
    }
}
