using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Dove
{
    /// <summary>JSON number kept as text so the file is written back exactly as it was.</summary>
    public sealed class JNum
    {
        public readonly string Raw;
        public JNum(string raw) { Raw = raw; }
        public double Value { get { double d; double.TryParse(Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d); return d; } }
        public override string ToString() { return Raw; }
    }

    /// <summary>JSON object that keeps key order, so the collection goes back to Postman unchanged.</summary>
    public sealed class JObj
    {
        public readonly List<string> Keys = new List<string>();
        readonly Dictionary<string, object> map = new Dictionary<string, object>();

        public object this[string k]
        {
            get { object v; return map.TryGetValue(k, out v) ? v : null; }
            set { if (!map.ContainsKey(k)) Keys.Add(k); map[k] = value; }
        }

        public bool Has(string k) { return map.ContainsKey(k); }
        public void Remove(string k) { if (map.Remove(k)) Keys.Remove(k); }
        public string Str(string k) { return Json.AsString(this[k]); }
        public JObj Obj(string k) { return this[k] as JObj; }
        public List<object> Arr(string k) { return this[k] as List<object>; }
        public bool Bool(string k) { object v = this[k]; return v is bool && (bool)v; }
    }

    public static class Json
    {
        public static object Parse(string s)
        {
            var p = new Parser(s);
            p.Ws();
            object v = p.Value();
            p.Ws();
            if (p.I < s.Length) throw new FormatException("Unexpected content at position " + p.I);
            return v;
        }

        public static bool TryParse(string s, out object v)
        {
            try { v = Parse(s); return true; }
            catch { v = null; return false; }
        }

        public static string AsString(object v)
        {
            if (v == null) return null;
            if (v is string) return (string)v;
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is JNum) return ((JNum)v).Raw;
            return Write(v, null);
        }

        public static object Clone(object v)
        {
            var o = v as JObj;
            if (o != null)
            {
                var c = new JObj();
                foreach (var k in o.Keys) c[k] = Clone(o[k]);
                return c;
            }
            var a = v as List<object>;
            if (a != null)
            {
                var c = new List<object>(a.Count);
                foreach (var x in a) c.Add(Clone(x));
                return c;
            }
            return v;
        }

        public static string Write(object v, string indent)
        {
            var sb = new StringBuilder();
            W(sb, v, indent, 0);
            return sb.ToString();
        }

        static void NewLine(StringBuilder sb, string indent, int level)
        {
            sb.Append('\n');
            for (int i = 0; i < level; i++) sb.Append(indent);
        }

        static void W(StringBuilder sb, object v, string indent, int level)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { Quote(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is JNum) { sb.Append(((JNum)v).Raw); return; }
            if (v is int || v is long || v is double)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            var o = v as JObj;
            if (o != null)
            {
                if (o.Keys.Count == 0) { sb.Append("{}"); return; }
                sb.Append('{');
                for (int i = 0; i < o.Keys.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (indent != null) NewLine(sb, indent, level + 1);
                    Quote(sb, o.Keys[i]);
                    sb.Append(indent != null ? ": " : ":");
                    W(sb, o[o.Keys[i]], indent, level + 1);
                }
                if (indent != null) NewLine(sb, indent, level);
                sb.Append('}');
                return;
            }
            var a = v as List<object>;
            if (a != null)
            {
                if (a.Count == 0) { sb.Append("[]"); return; }
                sb.Append('[');
                for (int i = 0; i < a.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (indent != null) NewLine(sb, indent, level + 1);
                    W(sb, a[i], indent, level + 1);
                }
                if (indent != null) NewLine(sb, indent, level);
                sb.Append(']');
                return;
            }
            Quote(sb, v.ToString());
        }

        public static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static string QuoteString(string s)
        {
            var sb = new StringBuilder();
            Quote(sb, s);
            return sb.ToString();
        }

        sealed class Parser
        {
            readonly string s;
            public int I;
            int depth;
            const int MaxDepth = 512;

            public Parser(string text)
            {
                s = text ?? "";
                if (s.Length > 0 && s[0] == '﻿') I = 1;
            }

            public void Ws()
            {
                while (I < s.Length && (s[I] == ' ' || s[I] == '\t' || s[I] == '\n' || s[I] == '\r')) I++;
            }

            Exception Err(string what) { return new FormatException(what + " (position " + I + ")"); }

            public object Value()
            {
                if (I >= s.Length) throw Err("Unexpected end of JSON");
                char c = s[I];
                if (c == '{') return Obj();
                if (c == '[') return Arr();
                if (c == '"') return Str();
                if (c == 't' && Match("true")) return true;
                if (c == 'f' && Match("false")) return false;
                if (c == 'n' && Match("null")) return null;
                if (c == '-' || (c >= '0' && c <= '9')) return Num();
                throw Err("Unexpected character '" + c + "'");
            }

            bool Match(string w)
            {
                if (string.CompareOrdinal(s, I, w, 0, w.Length) == 0) { I += w.Length; return true; }
                return false;
            }

            JObj Obj()
            {
                if (++depth > MaxDepth) throw Err("JSON nested more than 512 levels");
                var o = new JObj();
                I++;
                Ws();
                if (I < s.Length && s[I] == '}') { I++; depth--; return o; }
                while (true)
                {
                    Ws();
                    if (I >= s.Length || s[I] != '"') throw Err("Expected a property name");
                    string k = Str();
                    Ws();
                    if (I >= s.Length || s[I] != ':') throw Err("Expected ':'");
                    I++;
                    Ws();
                    o[k] = Value();
                    Ws();
                    if (I < s.Length && s[I] == ',') { I++; continue; }
                    if (I < s.Length && s[I] == '}') { I++; depth--; return o; }
                    throw Err("Expected ',' or '}'");
                }
            }

            List<object> Arr()
            {
                if (++depth > MaxDepth) throw Err("JSON nested more than 512 levels");
                var a = new List<object>();
                I++;
                Ws();
                if (I < s.Length && s[I] == ']') { I++; depth--; return a; }
                while (true)
                {
                    Ws();
                    a.Add(Value());
                    Ws();
                    if (I < s.Length && s[I] == ',') { I++; continue; }
                    if (I < s.Length && s[I] == ']') { I++; depth--; return a; }
                    throw Err("Expected ',' or ']'");
                }
            }

            string Str()
            {
                I++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (I >= s.Length) throw Err("Unterminated string");
                    char c = s[I++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (I >= s.Length) throw Err("Incomplete escape");
                    char e = s[I++];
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
                            if (I + 4 > s.Length) throw Err("Incomplete \\u escape");
                            sb.Append((char)Convert.ToInt32(s.Substring(I, 4), 16));
                            I += 4;
                            break;
                        default: throw Err("Invalid escape");
                    }
                }
            }

            JNum Num()
            {
                int st = I;
                if (s[I] == '-') I++;
                while (I < s.Length && "0123456789.eE+-".IndexOf(s[I]) >= 0) I++;
                return new JNum(s.Substring(st, I - st));
            }
        }
    }
}
