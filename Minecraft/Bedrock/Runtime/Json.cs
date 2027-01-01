using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JerryCraft.Bedrock.Gdk
{
    /// <summary>
    /// 极简 JSON 解析器（.NET Framework 4.5 没有 System.Text.Json，也不希望为此引入 NuGet 依赖）。
    ///
    /// 产出类型：Dictionary&lt;string,object&gt; / List&lt;object&gt; / string / double / bool / null。
    /// 只做"读"，不支持注释（MCAPPX 的 bedrock.json 是标准 JSON）。
    /// </summary>
    internal static class Json
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            var cursor = new Cursor(text);
            cursor.SkipWhitespace();
            object value = ParseValue(cursor);
            cursor.SkipWhitespace();
            if (!cursor.AtEnd) throw cursor.Error("JSON 结束后仍有多余字符");
            return value;
        }

        private static object ParseValue(Cursor c)
        {
            if (c.AtEnd) throw c.Error("意外的输入结束");
            char ch = c.Peek();
            switch (ch)
            {
                case '{': return ParseObject(c);
                case '[': return ParseArray(c);
                case '"': return ParseString(c);
                case 't': Expect(c, "true"); return true;
                case 'f': Expect(c, "false"); return false;
                case 'n': Expect(c, "null"); return null;
                default:
                    if (ch == '-' || (ch >= '0' && ch <= '9')) return ParseNumber(c);
                    throw c.Error("无法识别的字符 '" + ch + "'");
            }
        }

        private static Dictionary<string, object> ParseObject(Cursor c)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            c.Expect('{');
            c.SkipWhitespace();
            if (c.PeekOrZero() == '}') { c.Advance(); return result; }

            while (true)
            {
                c.SkipWhitespace();
                string key = ParseString(c);
                c.SkipWhitespace();
                c.Expect(':');
                c.SkipWhitespace();
                result[key] = ParseValue(c);
                c.SkipWhitespace();
                char next = c.Peek();
                if (next == ',') { c.Advance(); continue; }
                if (next == '}') { c.Advance(); return result; }
                throw c.Error("对象成员之间缺少 ',' 或 '}'");
            }
        }

        private static List<object> ParseArray(Cursor c)
        {
            var result = new List<object>();
            c.Expect('[');
            c.SkipWhitespace();
            if (c.PeekOrZero() == ']') { c.Advance(); return result; }

            while (true)
            {
                c.SkipWhitespace();
                result.Add(ParseValue(c));
                c.SkipWhitespace();
                char next = c.Peek();
                if (next == ',') { c.Advance(); continue; }
                if (next == ']') { c.Advance(); return result; }
                throw c.Error("数组元素之间缺少 ',' 或 ']'");
            }
        }

        private static string ParseString(Cursor c)
        {
            c.Expect('"');
            var builder = new StringBuilder(32);
            while (true)
            {
                if (c.AtEnd) throw c.Error("字符串未闭合");
                char ch = c.Advance();
                if (ch == '"') return builder.ToString();
                if (ch != '\\') { builder.Append(ch); continue; }

                char esc = c.Advance();
                switch (esc)
                {
                    case '"': builder.Append('"'); break;
                    case '\\': builder.Append('\\'); break;
                    case '/': builder.Append('/'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case 'u':
                        if (c.Remaining < 4) throw c.Error("\\u 转义不完整");
                        int code = 0;
                        for (int i = 0; i < 4; i++)
                        {
                            int digit = HexValue(c.Advance());
                            if (digit < 0) throw c.Error("\\u 转义含非法十六进制字符");
                            code = (code << 4) | digit;
                        }
                        builder.Append((char)code);
                        break;
                    default:
                        throw c.Error("不支持的转义 '\\" + esc + "'");
                }
            }
        }

        private static double ParseNumber(Cursor c)
        {
            int start = c.Position;
            if (c.Peek() == '-') c.Advance();
            while (!c.AtEnd)
            {
                char ch = c.Peek();
                if ((ch >= '0' && ch <= '9') || ch == '.' || ch == 'e' || ch == 'E' || ch == '+' || ch == '-') c.Advance();
                else break;
            }

            string raw = c.Substring(start, c.Position - start);
            double value;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw c.Error("非法数字 '" + raw + "'");
            return value;
        }

        private static void Expect(Cursor c, string literal)
        {
            for (int i = 0; i < literal.Length; i++)
            {
                if (c.AtEnd || c.Advance() != literal[i]) throw c.Error("期望字面量 '" + literal + "'");
            }
        }

        private static int HexValue(char ch)
        {
            if (ch >= '0' && ch <= '9') return ch - '0';
            if (ch >= 'a' && ch <= 'f') return ch - 'a' + 10;
            if (ch >= 'A' && ch <= 'F') return ch - 'A' + 10;
            return -1;
        }

        private sealed class Cursor
        {
            private readonly string _text;
            private int _index;

            public Cursor(string text) { _text = text; }

            public int Position { get { return _index; } }
            public bool AtEnd { get { return _index >= _text.Length; } }
            public int Remaining { get { return _text.Length - _index; } }

            public char Peek() { return _text[_index]; }
            public char PeekOrZero() { return _index < _text.Length ? _text[_index] : '\0'; }
            public char Advance() { return _text[_index++]; }

            public void Expect(char ch)
            {
                if (AtEnd || _text[_index] != ch) throw Error("期望 '" + ch + "'");
                _index++;
            }

            public void SkipWhitespace()
            {
                while (!AtEnd)
                {
                    char ch = _text[_index];
                    if (ch != ' ' && ch != '\t' && ch != '\r' && ch != '\n') break;
                    _index++;
                }
            }

            public string Substring(int start, int length) { return _text.Substring(start, length); }

            public FormatException Error(string message)
            {
                int line = 1, column = 1;
                for (int i = 0; i < _index && i < _text.Length; i++)
                {
                    if (_text[i] == '\n') { line++; column = 1; }
                    else column++;
                }
                return new FormatException("JSON 解析失败（第 " + line + " 行第 " + column + " 列）：" + message);
            }
        }
    }
}
