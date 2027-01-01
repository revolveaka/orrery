using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Orrery.Core
{
    /// <summary>JSON object. A thin dictionary with forgiving typed getters.</summary>
    public sealed class J : Dictionary<string, object>
    {
        public J() : base(StringComparer.Ordinal) { }
        public static J Of(params object[] kv)
        {
            var j = new J();
            for (int i = 0; i + 1 < kv.Length; i += 2) j[(string)kv[i]] = kv[i + 1];
            return j;
        }
        public object Get(string k) { object v; return TryGetValue(k, out v) ? v : null; }
        public string Str(string k, string d = null) { var v = Get(k); return v == null ? d : Convert.ToString(v, CultureInfo.InvariantCulture); }
        public bool Bool(string k, bool d = false) { var v = Get(k); return v is bool ? (bool)v : d; }
        public double Num(string k, double d = 0)
        {
            var v = Get(k);
            if (v == null || v is string || v is bool) return d;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return d; }
        }
        public int Int(string k, int d = 0) { return (int)Num(k, d); }
        public J Obj(string k) { return Get(k) as J; }
        public List<object> Arr(string k) { return Get(k) as List<object> ?? new List<object>(); }
        public IEnumerable<string> Strs(string k) { foreach (var o in Arr(k)) if (o is string) yield return (string)o; }
    }

    public static class Json
    {
        public static string Write(object o) { var sb = new StringBuilder(256); W(sb, o, 0); return sb.ToString(); }

        static void W(StringBuilder sb, object o, int depth)
        {
            if (depth > 64) throw new InvalidOperationException("JSON nesting too deep");
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { S(sb, (string)o); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is double || o is float)
            {
                double d = Convert.ToDouble(o);
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(Math.Round(d, 4).ToString("0.####", CultureInfo.InvariantCulture));
                return;
            }
            if (o is DateTime) { S(sb, ((DateTime)o).ToUniversalTime().ToString("o")); return; }
            if (o is Enum) { S(sb, o.ToString()); return; }
            if (o is IDictionary)
            {
                sb.Append('{'); bool f = true;
                foreach (DictionaryEntry e in (IDictionary)o)
                {
                    if (!f) sb.Append(','); f = false;
                    S(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture)); sb.Append(':'); W(sb, e.Value, depth + 1);
                }
                sb.Append('}'); return;
            }
            if (o is IEnumerable)
            {
                sb.Append('['); bool f = true;
                foreach (var e in (IEnumerable)o) { if (!f) sb.Append(','); f = false; W(sb, e, depth + 1); }
                sb.Append(']'); return;
            }
            if (o is IFormattable) { sb.Append(((IFormattable)o).ToString(null, CultureInfo.InvariantCulture)); return; }
            S(sb, o.ToString());
        }

        static void S(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32 || c == 0x2028 || c == 0x2029 || char.IsSurrogate(c)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            sb.Append('"');
        }

        public static object Parse(string s)
        {
            int i = 0; if (s.Length > 0 && s[0] == '\uFEFF') i = 1;
            var v = P(s, ref i, 0); Ws(s, ref i);
            if (i != s.Length) throw new FormatException("Unexpected data after JSON at " + i);
            return v;
        }
        public static J ParseObj(string s) { var o = Parse(s) as J; if (o == null) throw new FormatException("Expected a JSON object"); return o; }

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++; }
        static object P(string s, ref int i, int depth)
        {
            if (depth > 64) throw new FormatException("JSON nesting too deep");
            Ws(s, ref i); if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{')
            {
                var o = new J(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i); if (i >= s.Length || s[i] != '"') throw new FormatException("Expected a key at " + i);
                    string k = Str(s, ref i); Ws(s, ref i);
                    if (i >= s.Length || s[i++] != ':') throw new FormatException("Expected ':' at " + i);
                    o[k] = P(s, ref i, depth + 1); Ws(s, ref i);
                    if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return o; }
                    throw new FormatException("Expected ',' or '}' at " + i);
                }
            }
            if (c == '[')
            {
                var a = new List<object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(P(s, ref i, depth + 1)); Ws(s, ref i);
                    if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return a; }
                    throw new FormatException("Expected ',' or ']' at " + i);
                }
            }
            if (c == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            string n = s.Substring(st, i - st); long l; double d;
            if (long.TryParse(n, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
            if (double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            throw new FormatException("Unexpected character at " + st);
        }
        static string Str(string s, ref int i)
        {
            var sb = new StringBuilder(); i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                c = s[i++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("Bad escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: sb.Append(c); break;
                }
            }
            throw new FormatException("Unterminated string");
        }
    }
}
