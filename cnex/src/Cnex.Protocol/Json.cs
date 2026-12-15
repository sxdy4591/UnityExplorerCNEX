using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UnityExplorer.Cnex.Protocol
{
    /// <summary>Ordered JSON object used by the CNEX wire protocol and tool DTOs.</summary>
    public sealed class JsonObject : Dictionary<string, object>
    {
        public JsonObject Set(string key, object value)
        {
            this[key] = value;
            return this;
        }
    }

    /// <summary>JSON array used by the CNEX wire protocol and tool DTOs.</summary>
    public sealed class JsonArray : List<object>
    {
        public JsonArray AddValue(object value)
        {
            Add(value);
            return this;
        }
    }

    /// <summary>
    /// Small dependency-free JSON codec for the .NET 3.5 game runtime (and shared tests).
    /// It intentionally supports only JSON data: no arbitrary type binding, no code execution.
    /// </summary>
    public static class Json
    {
        public const int DefaultMaxDepth = 64;

        public static JsonObject Obj(params object[] keyValues)
        {
            if (keyValues == null || (keyValues.Length & 1) != 0)
                throw new ArgumentException("Json.Obj requires key/value pairs.", "keyValues");

            var obj = new JsonObject();
            for (int i = 0; i < keyValues.Length; i += 2)
                obj[(string)keyValues[i]] = keyValues[i + 1];
            return obj;
        }

        public static JsonArray Arr(params object[] items)
        {
            var arr = new JsonArray();
            if (items != null)
                arr.AddRange(items);
            return arr;
        }

        public static JsonObject GetObject(JsonObject obj, string key, bool required)
        {
            object value;
            if (!TryGet(obj, key, out value) || value == null)
            {
                if (required) throw new FormatException("缺少必需的对象字段 '" + key + "'。");
                return null;
            }
            var result = value as JsonObject;
            if (result == null) throw new FormatException("字段 '" + key + "' 必须是 JSON 对象。");
            return result;
        }

        public static JsonArray GetArray(JsonObject obj, string key, bool required)
        {
            object value;
            if (!TryGet(obj, key, out value) || value == null)
            {
                if (required) throw new FormatException("缺少必需的数组字段 '" + key + "'。");
                return null;
            }
            var result = value as JsonArray;
            if (result == null) throw new FormatException("字段 '" + key + "' 必须是 JSON 数组。");
            return result;
        }

        public static object Parse(string text)
        {
            return Parse(text, DefaultMaxDepth);
        }

        public static object Parse(string text, int maxDepth)
        {
            if (text == null)
                throw new ArgumentNullException("text");
            if (maxDepth < 1)
                throw new ArgumentOutOfRangeException("maxDepth");
            var parser = new Parser(text, maxDepth);
            return parser.ParseDocument();
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        public static bool TryGet(JsonObject obj, string key, out object value)
        {
            if (obj == null)
            {
                value = null;
                return false;
            }
            return obj.TryGetValue(key, out value);
        }

        public static string GetString(JsonObject obj, string key, string fallback)
        {
            object value;
            if (!TryGet(obj, key, out value) || value == null)
                return fallback;
            var s = value as string;
            if (s == null)
                throw new FormatException("字段 '" + key + "' 必须是字符串。");
            return s;
        }

        public static bool GetBool(JsonObject obj, string key, bool fallback)
        {
            object value;
            if (!TryGet(obj, key, out value) || value == null)
                return fallback;
            if (!(value is bool))
                throw new FormatException("字段 '" + key + "' 必须是布尔值。");
            return (bool)value;
        }

        public static int GetInt(JsonObject obj, string key, int fallback)
        {
            object value;
            if (!TryGet(obj, key, out value) || value == null)
                return fallback;
            if (value is long)
            {
                long l = (long)value;
                if (l < int.MinValue || l > int.MaxValue)
                    throw new FormatException("字段 '" + key + "' 超出 Int32 范围。");
                return (int)l;
            }
            if (value is int)
                return (int)value;
            if (value is double)
            {
                double d = (double)value;
                if (d < int.MinValue || d > int.MaxValue || Math.Floor(d) != d)
                    throw new FormatException("字段 '" + key + "' 必须是整数。");
                return (int)d;
            }
            throw new FormatException("字段 '" + key + "' 必须是整数。");
        }

        private static void WriteValue(StringBuilder sb, object value, int depth)
        {
            if (depth > DefaultMaxDepth)
                throw new InvalidOperationException("JSON 序列化超过最大嵌套深度。");
            if (value == null)
            {
                sb.Append("null");
                return;
            }

            var s = value as string;
            if (s != null)
            {
                WriteString(sb, s);
                return;
            }
            if (value is bool)
            {
                sb.Append((bool)value ? "true" : "false");
                return;
            }
            if (value is char)
            {
                WriteString(sb, value.ToString());
                return;
            }
            if (value is byte || value is sbyte || value is short || value is ushort ||
                value is int || value is uint || value is long || value is ulong)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is float)
            {
                float f = (float)value;
                if (float.IsNaN(f) || float.IsInfinity(f))
                    WriteString(sb, f.ToString(CultureInfo.InvariantCulture));
                else
                    sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d))
                    WriteString(sb, d.ToString(CultureInfo.InvariantCulture));
                else
                    sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is decimal)
            {
                sb.Append(((decimal)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is Enum)
            {
                WriteString(sb, value.ToString());
                return;
            }
            if (value is DateTime)
            {
                WriteString(sb, ((DateTime)value).ToString("o", CultureInfo.InvariantCulture));
                return;
            }

            var dict = value as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in dict)
                {
                    var key = entry.Key as string;
                    if (key == null)
                        throw new InvalidOperationException("JSON 对象的键必须是字符串。");
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, key);
                    sb.Append(':');
                    WriteValue(sb, entry.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }

            var enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in enumerable)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item, depth + 1);
                }
                sb.Append(']');
                return;
            }

            throw new InvalidOperationException("不支持的 JSON 值类型：" + value.GetType().FullName);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                        {
                            AppendUnicodeEscape(sb, c);
                        }
                        else if (char.IsHighSurrogate(c))
                        {
                            if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                            {
                                sb.Append(c);
                                sb.Append(s[++i]);
                            }
                            else
                            {
                                AppendUnicodeEscape(sb, c);
                            }
                        }
                        else if (char.IsLowSurrogate(c))
                        {
                            AppendUnicodeEscape(sb, c);
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private static void AppendUnicodeEscape(StringBuilder sb, char c)
        {
            sb.Append("\\u");
            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
        }

        private sealed class Parser
        {
            private readonly string text;
            private readonly int maxDepth;
            private int pos;

            public Parser(string text, int maxDepth)
            {
                this.text = text;
                this.maxDepth = maxDepth;
                pos = 0;
            }

            public object ParseDocument()
            {
                SkipWhitespace();
                object value = ParseValue(0);
                SkipWhitespace();
                if (pos != text.Length)
                    Fail("JSON 根值之后存在多余内容");
                return value;
            }

            private object ParseValue(int depth)
            {
                if (depth > maxDepth)
                    Fail("JSON 嵌套超过最大深度 " + maxDepth);
                SkipWhitespace();
                if (pos >= text.Length)
                    Fail("JSON 意外结束");
                char c = text[pos];
                switch (c)
                {
                    case '{': return ParseObject(depth);
                    case '[': return ParseArray(depth);
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                            return ParseNumber();
                        Fail("无法识别的 JSON 值");
                        return null;
                }
            }

            private JsonObject ParseObject(int depth)
            {
                pos++; // {
                var obj = new JsonObject();
                SkipWhitespace();
                if (Peek('}'))
                {
                    pos++;
                    return obj;
                }
                while (true)
                {
                    SkipWhitespace();
                    if (!Peek('"'))
                        Fail("JSON 对象的键必须是字符串");
                    string key = ParseString();
                    if (obj.ContainsKey(key))
                        Fail("JSON 对象包含重复键: " + key);
                    SkipWhitespace();
                    if (!Peek(':'))
                        Fail("JSON 对象键后缺少 ':'");
                    pos++;
                    obj[key] = ParseValue(depth + 1);
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        pos++;
                        continue;
                    }
                    if (Peek('}'))
                    {
                        pos++;
                        return obj;
                    }
                    Fail("JSON 对象缺少 ',' 或 '}'");
                }
            }

            private JsonArray ParseArray(int depth)
            {
                pos++; // [
                var arr = new JsonArray();
                SkipWhitespace();
                if (Peek(']'))
                {
                    pos++;
                    return arr;
                }
                while (true)
                {
                    arr.Add(ParseValue(depth + 1));
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        pos++;
                        continue;
                    }
                    if (Peek(']'))
                    {
                        pos++;
                        return arr;
                    }
                    Fail("JSON 数组缺少 ',' 或 ']'");
                }
            }

            private string ParseString()
            {
                if (!Peek('"'))
                    Fail("JSON 字符串缺少起始引号");
                pos++;
                var sb = new StringBuilder();
                while (pos < text.Length)
                {
                    char c = text[pos++];
                    if (c == '"')
                        return sb.ToString();
                    if (c < 0x20)
                        Fail("JSON 字符串包含未转义的控制字符");
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    if (pos >= text.Length)
                        Fail("JSON 字符串转义不完整");
                    char esc = text[pos++];
                    switch (esc)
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
                            if (pos + 4 > text.Length)
                                Fail("JSON Unicode 转义不完整");
                            int code = 0;
                            for (int i = 0; i < 4; i++)
                            {
                                int digit = HexValue(text[pos + i]);
                                if (digit < 0)
                                    Fail("JSON Unicode 转义包含非法十六进制字符");
                                code = (code << 4) | digit;
                            }
                            pos += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            Fail("JSON 字符串包含非法转义");
                            break;
                    }
                }
                Fail("JSON 字符串未闭合");
                return null;
            }

            private object ParseNumber()
            {
                int start = pos;
                if (Peek('-')) pos++;
                if (pos >= text.Length)
                    Fail("JSON 数字不完整");
                if (text[pos] == '0')
                {
                    pos++;
                    if (pos < text.Length && text[pos] >= '0' && text[pos] <= '9')
                        Fail("JSON 数字不能有前导零");
                }
                else if (text[pos] >= '1' && text[pos] <= '9')
                {
                    while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
                }
                else
                {
                    Fail("JSON 数字格式错误");
                }

                bool isFloat = false;
                if (peekChar('.'))
                {
                    isFloat = true;
                    pos++;
                    if (pos >= text.Length || text[pos] < '0' || text[pos] > '9')
                        Fail("JSON 数字小数部分不完整");
                    while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
                }
                if (pos < text.Length && (text[pos] == 'e' || text[pos] == 'E'))
                {
                    isFloat = true;
                    pos++;
                    if (pos < text.Length && (text[pos] == '+' || text[pos] == '-')) pos++;
                    if (pos >= text.Length || text[pos] < '0' || text[pos] > '9')
                        Fail("JSON 数字指数部分不完整");
                    while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
                }

                string token = text.Substring(start, pos - start);
                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l))
                        return l;
                }
                double d;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsInfinity(d) && !double.IsNaN(d))
                    return d;
                Fail("JSON 数字超出可表示范围");
                return null;
            }

            private void Expect(string literal)
            {
                if (pos + literal.Length > text.Length ||
                    string.CompareOrdinal(text, pos, literal, 0, literal.Length) != 0)
                    Fail("JSON 字面量无效");
                pos += literal.Length;
            }

            private void SkipWhitespace()
            {
                while (pos < text.Length)
                {
                    char c = text[pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
                    else break;
                }
            }

            private bool Peek(char c)
            {
                return pos < text.Length && text[pos] == c;
            }

            // Alias kept local to avoid name collisions with Peek above during refactors.
            private bool peekChar(char c)
            {
                return Peek(c);
            }

            private int HexValue(char c)
            {
                if (c >= '0' && c <= '9') return c - '0';
                if (c >= 'a' && c <= 'f') return c - 'a' + 10;
                if (c >= 'A' && c <= 'F') return c - 'A' + 10;
                return -1;
            }

            private void Fail(string message)
            {
                throw new FormatException("JSON 格式错误（位置 " + pos + "）：" + message);
            }
        }
    }
}
