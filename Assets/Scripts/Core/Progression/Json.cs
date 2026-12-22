using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NoHesi.Core
{
    public enum JsonKind { Null, Bool, Number, String, Array, Object }

    /// <summary>Thrown by <see cref="JsonParser.Parse"/> on malformed text. Carries the character offset.</summary>
    public sealed class JsonParseException : Exception
    {
        public readonly int Position;
        public JsonParseException(string message, int position) : base(message + " at character " + position) { Position = position; }
    }

    /// <summary>
    /// Generic JSON tree node. Numbers keep both a double and (when the text was an integer) an exact
    /// long so money survives untouched. Objects keep insertion order. The typed accessors
    /// (<see cref="AsInt"/>, <see cref="AsFloat"/>, …) return the supplied default for a missing key or a
    /// wrong kind, which is what makes the save reader tolerant.
    /// </summary>
    public sealed class JsonNode
    {
        public JsonKind Kind;
        public bool Bool;
        public double Number;
        public long Integer;
        public bool IsInteger;
        public string String;
        public List<JsonNode> Items;
        public List<string> Keys;
        public List<JsonNode> Values;

        public static JsonNode Null() => new JsonNode { Kind = JsonKind.Null };
        public static JsonNode Of(bool v) => new JsonNode { Kind = JsonKind.Bool, Bool = v };
        public static JsonNode Of(long v) => new JsonNode { Kind = JsonKind.Number, Number = v, Integer = v, IsInteger = true };
        public static JsonNode Of(int v) => Of((long)v);
        public static JsonNode Of(double v) => new JsonNode { Kind = JsonKind.Number, Number = v, Integer = Math.Abs(v) < 9.0e15 ? (long)v : 0, IsInteger = Math.Floor(v) == v && Math.Abs(v) < 9.0e15 };
        public static JsonNode Of(float v) => Of((double)v);
        public static JsonNode Of(string v) => v == null ? Null() : new JsonNode { Kind = JsonKind.String, String = v };
        public static JsonNode NewArray() => new JsonNode { Kind = JsonKind.Array, Items = new List<JsonNode>() };
        public static JsonNode NewObject() => new JsonNode { Kind = JsonKind.Object, Keys = new List<string>(), Values = new List<JsonNode>() };

        public bool IsNull => Kind == JsonKind.Null;
        public bool IsObject => Kind == JsonKind.Object;
        public bool IsArray => Kind == JsonKind.Array;

        /// <summary>Element count of an array or member count of an object (0 otherwise).</summary>
        public int Count => Kind == JsonKind.Array ? Items.Count : (Kind == JsonKind.Object ? Keys.Count : 0);

        /// <summary>Member by key (null when missing or not an object). Case-sensitive.</summary>
        public JsonNode Get(string key)
        {
            if (Kind != JsonKind.Object || key == null) return null;
            for (int i = 0; i < Keys.Count; i++) if (Keys[i] == key) return Values[i];
            return null;
        }

        /// <summary>First present member among several candidate keys (lets the reader accept renamed fields).</summary>
        public JsonNode GetAny(string a, string b) => Get(a) ?? Get(b);
        public JsonNode GetAny(string a, string b, string c) => Get(a) ?? Get(b) ?? Get(c);

        public bool Has(string key) => Get(key) != null;

        public JsonNode this[string key] => Get(key);
        public JsonNode this[int index] => Kind == JsonKind.Array && index >= 0 && index < Items.Count ? Items[index] : null;

        /// <summary>Adds or replaces a member on an object. Returns this for chaining.</summary>
        public JsonNode Set(string key, JsonNode value)
        {
            if (Kind != JsonKind.Object) throw new InvalidOperationException("Set on a non-object node");
            value = value ?? Null();
            for (int i = 0; i < Keys.Count; i++) if (Keys[i] == key) { Values[i] = value; return this; }
            Keys.Add(key); Values.Add(value);
            return this;
        }

        public JsonNode Set(string key, string v) => Set(key, Of(v));
        public JsonNode Set(string key, long v) => Set(key, Of(v));
        public JsonNode Set(string key, int v) => Set(key, Of(v));
        public JsonNode Set(string key, float v) => Set(key, Of(v));
        public JsonNode Set(string key, bool v) => Set(key, Of(v));

        public JsonNode Add(JsonNode item)
        {
            if (Kind != JsonKind.Array) throw new InvalidOperationException("Add on a non-array node");
            Items.Add(item ?? Null());
            return this;
        }

        public JsonNode Add(string v) => Add(Of(v));
        public JsonNode Add(float v) => Add(Of(v));

        // ---- tolerant typed accessors ----

        public long AsLong(long def = 0)
        {
            switch (Kind)
            {
                case JsonKind.Number: return IsInteger ? Integer : ToLong(Number, def);
                case JsonKind.Bool: return Bool ? 1 : 0;
                case JsonKind.String: return long.TryParse(String, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : def;
                default: return def;
            }
        }

        public int AsInt(int def = 0)
        {
            long l = AsLong(def);
            return l > int.MaxValue ? int.MaxValue : (l < int.MinValue ? int.MinValue : (int)l);
        }

        public float AsFloat(float def = 0f)
        {
            switch (Kind)
            {
                case JsonKind.Number: return Finite((float)Number, def);      // a double beyond the float range turns infinite here
                case JsonKind.Bool: return Bool ? 1f : 0f;
                case JsonKind.String: return float.TryParse(String, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? Finite(f, def) : def;
                default: return def;
            }
        }

        static float Finite(float v, float def) => float.IsNaN(v) || float.IsInfinity(v) ? def : v;

        /// <summary>Rounds, saturating at the ends of the long range (the plain cast wraps to a negative number there).</summary>
        static long ToLong(double v, long def)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return def;
            if (v >= 9.2e18) return long.MaxValue;
            if (v <= -9.2e18) return long.MinValue;
            return (long)Math.Round(v);
        }

        public double AsDouble(double def = 0) => Kind == JsonKind.Number ? Number : (Kind == JsonKind.String && double.TryParse(String, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def);

        public bool AsBool(bool def = false)
        {
            switch (Kind)
            {
                case JsonKind.Bool: return Bool;
                case JsonKind.Number: return Number != 0;
                case JsonKind.String:
                    if (string.Equals(String, "true", StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(String, "false", StringComparison.OrdinalIgnoreCase)) return false;
                    return def;
                default: return def;
            }
        }

        public string AsString(string def = "")
        {
            switch (Kind)
            {
                case JsonKind.String: return String;
                case JsonKind.Number: return IsInteger ? Integer.ToString(CultureInfo.InvariantCulture) : Number.ToString("R", CultureInfo.InvariantCulture);
                case JsonKind.Bool: return Bool ? "true" : "false";
                default: return def;
            }
        }

        // ---- convenience: member accessors with defaults ----

        public long GetLong(string key, long def = 0) { var n = Get(key); return n == null ? def : n.AsLong(def); }
        public int GetInt(string key, int def = 0) { var n = Get(key); return n == null ? def : n.AsInt(def); }
        public float GetFloat(string key, float def = 0f) { var n = Get(key); return n == null ? def : n.AsFloat(def); }
        public bool GetBool(string key, bool def = false) { var n = Get(key); return n == null ? def : n.AsBool(def); }
        public string GetString(string key, string def = "") { var n = Get(key); return n == null ? def : n.AsString(def); }
    }

    /// <summary>Strict recursive-descent JSON parser (RFC 8259) producing <see cref="JsonNode"/> trees. No reflection, no allocations beyond the tree.</summary>
    public static class JsonParser
    {
        public const int MaxDepth = 64;

        /// <summary>Parses the text or throws <see cref="JsonParseException"/>.</summary>
        public static JsonNode Parse(string text)
        {
            if (text == null) throw new JsonParseException("null text", 0);
            var p = new State { s = text, i = 0 };
            if (text.Length > 0 && text[0] == '﻿') p.i = 1; // BOM
            SkipWs(ref p);
            var node = ParseValue(ref p, 0);
            SkipWs(ref p);
            if (p.i != p.s.Length) throw new JsonParseException("Trailing characters", p.i);
            return node;
        }

        /// <summary>Parses without throwing; false (and null) on malformed text.</summary>
        public static bool TryParse(string text, out JsonNode node)
        {
            try { node = Parse(text); return true; }
            catch (JsonParseException) { node = null; return false; }
        }

        struct State { public string s; public int i; }

        static void SkipWs(ref State p)
        {
            while (p.i < p.s.Length)
            {
                char c = p.s[p.i];
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r') p.i++; else break;
            }
        }

        static JsonNode ParseValue(ref State p, int depth)
        {
            if (depth > MaxDepth) throw new JsonParseException("Nesting too deep", p.i);
            if (p.i >= p.s.Length) throw new JsonParseException("Unexpected end of text", p.i);
            char c = p.s[p.i];
            switch (c)
            {
                case '{': return ParseObject(ref p, depth);
                case '[': return ParseArray(ref p, depth);
                case '"': return JsonNode.Of(ParseString(ref p));
                case 't': ExpectWord(ref p, "true"); return JsonNode.Of(true);
                case 'f': ExpectWord(ref p, "false"); return JsonNode.Of(false);
                case 'n': ExpectWord(ref p, "null"); return JsonNode.Null();
                default:
                    if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(ref p);
                    throw new JsonParseException("Unexpected character '" + c + "'", p.i);
            }
        }

        static void ExpectWord(ref State p, string word)
        {
            if (string.CompareOrdinal(p.s, p.i, word, 0, word.Length) != 0) throw new JsonParseException("Expected " + word, p.i);
            p.i += word.Length;
        }

        static JsonNode ParseObject(ref State p, int depth)
        {
            var obj = JsonNode.NewObject();
            p.i++; // {
            SkipWs(ref p);
            if (p.i < p.s.Length && p.s[p.i] == '}') { p.i++; return obj; }
            while (true)
            {
                SkipWs(ref p);
                if (p.i >= p.s.Length || p.s[p.i] != '"') throw new JsonParseException("Expected string key", p.i);
                string key = ParseString(ref p);
                SkipWs(ref p);
                if (p.i >= p.s.Length || p.s[p.i] != ':') throw new JsonParseException("Expected ':'", p.i);
                p.i++;
                SkipWs(ref p);
                var value = ParseValue(ref p, depth + 1);
                obj.Set(key, value);
                SkipWs(ref p);
                if (p.i >= p.s.Length) throw new JsonParseException("Unterminated object", p.i);
                char c = p.s[p.i];
                if (c == ',') { p.i++; continue; }
                if (c == '}') { p.i++; return obj; }
                throw new JsonParseException("Expected ',' or '}'", p.i);
            }
        }

        static JsonNode ParseArray(ref State p, int depth)
        {
            var arr = JsonNode.NewArray();
            p.i++; // [
            SkipWs(ref p);
            if (p.i < p.s.Length && p.s[p.i] == ']') { p.i++; return arr; }
            while (true)
            {
                SkipWs(ref p);
                arr.Add(ParseValue(ref p, depth + 1));
                SkipWs(ref p);
                if (p.i >= p.s.Length) throw new JsonParseException("Unterminated array", p.i);
                char c = p.s[p.i];
                if (c == ',') { p.i++; continue; }
                if (c == ']') { p.i++; return arr; }
                throw new JsonParseException("Expected ',' or ']'", p.i);
            }
        }

        static string ParseString(ref State p)
        {
            p.i++; // opening quote
            int start = p.i;
            // Fast path: no escapes.
            while (p.i < p.s.Length)
            {
                char c = p.s[p.i];
                if (c == '"') { string plain = p.s.Substring(start, p.i - start); p.i++; return plain; }
                if (c == '\\') break;
                if (c < 0x20) throw new JsonParseException("Control character in string", p.i);
                p.i++;
            }
            var sb = new StringBuilder();
            sb.Append(p.s, start, p.i - start);
            while (p.i < p.s.Length)
            {
                char c = p.s[p.i];
                if (c == '"') { p.i++; return sb.ToString(); }
                if (c < 0x20) throw new JsonParseException("Control character in string", p.i);
                if (c == '\\')
                {
                    p.i++;
                    if (p.i >= p.s.Length) throw new JsonParseException("Unterminated escape", p.i);
                    char e = p.s[p.i];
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
                            if (p.i + 4 >= p.s.Length) throw new JsonParseException("Short \\u escape", p.i);
                            int code = 0;
                            for (int k = 1; k <= 4; k++)
                            {
                                int h = HexValue(p.s[p.i + k]);
                                if (h < 0) throw new JsonParseException("Bad \\u escape", p.i);
                                code = (code << 4) | h;
                            }
                            sb.Append((char)code);
                            p.i += 4;
                            break;
                        default: throw new JsonParseException("Bad escape '\\" + e + "'", p.i);
                    }
                    p.i++;
                }
                else { sb.Append(c); p.i++; }
            }
            throw new JsonParseException("Unterminated string", p.i);
        }

        static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        static JsonNode ParseNumber(ref State p)
        {
            int start = p.i;
            bool isInt = true;
            if (p.s[p.i] == '-') p.i++;
            if (p.i >= p.s.Length || !char.IsDigit(p.s[p.i])) throw new JsonParseException("Bad number", p.i);
            while (p.i < p.s.Length && char.IsDigit(p.s[p.i])) p.i++;
            if (p.i < p.s.Length && p.s[p.i] == '.')
            {
                isInt = false; p.i++;
                if (p.i >= p.s.Length || !char.IsDigit(p.s[p.i])) throw new JsonParseException("Bad fraction", p.i);
                while (p.i < p.s.Length && char.IsDigit(p.s[p.i])) p.i++;
            }
            if (p.i < p.s.Length && (p.s[p.i] == 'e' || p.s[p.i] == 'E'))
            {
                isInt = false; p.i++;
                if (p.i < p.s.Length && (p.s[p.i] == '+' || p.s[p.i] == '-')) p.i++;
                if (p.i >= p.s.Length || !char.IsDigit(p.s[p.i])) throw new JsonParseException("Bad exponent", p.i);
                while (p.i < p.s.Length && char.IsDigit(p.s[p.i])) p.i++;
            }
            string text = p.s.Substring(start, p.i - start);
            if (isInt && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return JsonNode.Of(l);
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || double.IsInfinity(d) || double.IsNaN(d))
                throw new JsonParseException("Number out of range", start);
            var n = JsonNode.Of(d);
            n.IsInteger = false;
            return n;
        }
    }

    /// <summary>Serialises a <see cref="JsonNode"/> tree with culture-invariant number formatting. Floats use the shortest round-trip form.</summary>
    public static class JsonWriter
    {
        public static string Write(JsonNode node, bool pretty = true)
        {
            var sb = new StringBuilder(1024);
            WriteNode(sb, node, pretty, 0);
            if (pretty) sb.Append('\n');
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, int depth) { for (int i = 0; i < depth; i++) sb.Append("  "); }

        static void WriteNode(StringBuilder sb, JsonNode n, bool pretty, int depth)
        {
            if (n == null) { sb.Append("null"); return; }
            switch (n.Kind)
            {
                case JsonKind.Null: sb.Append("null"); break;
                case JsonKind.Bool: sb.Append(n.Bool ? "true" : "false"); break;
                case JsonKind.Number: WriteNumber(sb, n); break;
                case JsonKind.String: WriteString(sb, n.String); break;
                case JsonKind.Array:
                    if (n.Items.Count == 0) { sb.Append("[]"); break; }
                    sb.Append('[');
                    for (int i = 0; i < n.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        if (pretty) { sb.Append('\n'); Indent(sb, depth + 1); }
                        WriteNode(sb, n.Items[i], pretty, depth + 1);
                    }
                    if (pretty) { sb.Append('\n'); Indent(sb, depth); }
                    sb.Append(']');
                    break;
                case JsonKind.Object:
                    if (n.Keys.Count == 0) { sb.Append("{}"); break; }
                    sb.Append('{');
                    for (int i = 0; i < n.Keys.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        if (pretty) { sb.Append('\n'); Indent(sb, depth + 1); }
                        WriteString(sb, n.Keys[i]);
                        sb.Append(pretty ? ": " : ":");
                        WriteNode(sb, n.Values[i], pretty, depth + 1);
                    }
                    if (pretty) { sb.Append('\n'); Indent(sb, depth); }
                    sb.Append('}');
                    break;
            }
        }

        static void WriteNumber(StringBuilder sb, JsonNode n)
        {
            if (n.IsInteger) { sb.Append(n.Integer.ToString(CultureInfo.InvariantCulture)); return; }
            double d = n.Number;
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append('0'); return; }
            // Floats were stored as doubles; emit the shortest text that round-trips to the same float.
            float f = (float)d;
            string text = (double)f == d ? f.ToString("R", CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture);
            sb.Append(text);
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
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
                            if (c < 0x20) { sb.Append("\\u"); sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); }
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }
}
