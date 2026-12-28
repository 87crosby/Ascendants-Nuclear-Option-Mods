// HC74Json: a small strict JSON reader (RFC 8259) for the runtime data config. No Unity or game types, so the config loader
// compiles and is tested outside the game (rounds/R2/runtime/config-test). Objects -> Dictionary<string, object> (ordinal keys,
// duplicate key = error), arrays -> List<object>, numbers -> double, true/false -> bool, null -> null.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HC74Runtime
{
    public sealed class HC74JsonException : Exception
    {
        public HC74JsonException(string message) : base(message) { }
    }

    public static class HC74Json
    {
        public static object Parse(string text)
        {
            if (text == null) throw new HC74JsonException("no text");
            var r = new Reader(text);
            r.SkipWs();
            var v = r.Value(0);
            r.SkipWs();
            if (!r.End) throw r.Error("trailing characters");
            return v;
        }

        sealed class Reader
        {
            readonly string s;
            int i;
            public Reader(string text) { s = text; if (s.Length > 0 && s[0] == '﻿') i = 1; }
            public bool End => i >= s.Length;

            public HC74JsonException Error(string what)
            {
                int line = 1, col = 1;
                for (int k = 0; k < i && k < s.Length; k++) { if (s[k] == '\n') { line++; col = 1; } else col++; }
                return new HC74JsonException($"JSON {what} at line {line} column {col}");
            }

            public void SkipWs()
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
            }

            public object Value(int depth)
            {
                if (depth > 64) throw Error("nesting deeper than 64");
                if (End) throw Error("unexpected end");
                char c = s[i];
                switch (c)
                {
                    case '{': return Obj(depth);
                    case '[': return Arr(depth);
                    case '"': return Str();
                    case 't': Word("true"); return true;
                    case 'f': Word("false"); return false;
                    case 'n': Word("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return Num();
                        throw Error("unexpected character '" + c + "'");
                }
            }

            void Word(string w)
            {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) throw Error("bad literal");
                i += w.Length;
            }

            Dictionary<string, object> Obj(int depth)
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                i++; SkipWs();
                if (!End && s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs();
                    if (End || s[i] != '"') throw Error("expected a key");
                    string k = Str();
                    SkipWs();
                    if (End || s[i] != ':') throw Error("expected ':'");
                    i++; SkipWs();
                    if (d.ContainsKey(k)) throw Error("duplicate key '" + k + "'");
                    d[k] = Value(depth + 1);
                    SkipWs();
                    if (End) throw Error("unterminated object");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw Error("expected ',' or '}'");
                }
            }

            List<object> Arr(int depth)
            {
                var l = new List<object>();
                i++; SkipWs();
                if (!End && s[i] == ']') { i++; return l; }
                while (true)
                {
                    SkipWs();
                    l.Add(Value(depth + 1));
                    SkipWs();
                    if (End) throw Error("unterminated array");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw Error("expected ',' or ']'");
                }
            }

            string Str()
            {
                i++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw Error("unterminated string");
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c < ' ') throw Error("control character in string");
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw Error("bad escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw Error("bad \\u escape");
                            if (!int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp)) throw Error("bad \\u escape");
                            sb.Append((char)cp); i += 4; break;
                        default: throw Error("bad escape");
                    }
                }
            }

            double Num()
            {
                int start = i;
                if (s[i] == '-') i++;
                if (End) throw Error("bad number");
                if (s[i] == '0') i++;
                else if (s[i] >= '1' && s[i] <= '9') { while (!End && char.IsDigit(s[i])) i++; }
                else throw Error("bad number");
                if (!End && s[i] == '.')
                {
                    i++;
                    if (End || !char.IsDigit(s[i])) throw Error("bad fraction");
                    while (!End && char.IsDigit(s[i])) i++;
                }
                if (!End && (s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                    if (!End && (s[i] == '+' || s[i] == '-')) i++;
                    if (End || !char.IsDigit(s[i])) throw Error("bad exponent");
                    while (!End && char.IsDigit(s[i])) i++;
                }
                return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }

        // ---- typed access over the parsed tree ------------------------------------------------------------------------

        /// <summary>Value at a dotted path ("doors.rear_ramp.open_s"), or null.</summary>
        public static object At(object root, string path)
        {
            object cur = root;
            foreach (var part in path.Split('.'))
            {
                if (!(cur is Dictionary<string, object> d) || !d.TryGetValue(part, out cur)) return null;
            }
            return cur;
        }

        public static Dictionary<string, object> Obj(object root, string path) => At(root, path) as Dictionary<string, object>;
        public static string Str(object root, string path) => At(root, path) as string;
        public static bool Bool(object root, string path, bool fallback) => At(root, path) is bool b ? b : fallback;
        public static float Float(object root, string path, float fallback) => At(root, path) is double d ? (float)d : fallback;

        public static string[] Strings(object root, string path)
        {
            if (!(At(root, path) is List<object> l)) return null;
            var a = new string[l.Count];
            for (int k = 0; k < l.Count; k++) a[k] = l[k] as string;
            return a;
        }
    }
}
