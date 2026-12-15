using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TaskbarFolders.Data.Storage
{
    /// <summary>
    /// Deterministic, 2-space indented UTF-8 JSON writer that preserves readable non-ASCII characters.
    /// </summary>
    internal sealed class SimpleJsonWriter
    {
        private readonly StringBuilder _sb = new StringBuilder();
        private int _indent;

        public string Serialize(object root)
        {
            _sb.Length = 0;
            _indent = 0;
            WriteValue(root);
            _sb.AppendLine();
            return _sb.ToString();
        }

        private void WriteValue(object value)
        {
            if (value == null)
            {
                _sb.Append("null");
                return;
            }

            string str = value as string;
            if (str != null)
            {
                WriteString(str);
                return;
            }

            if (value is bool)
            {
                _sb.Append((bool)value ? "true" : "false");
                return;
            }

            if (value is int)
            {
                _sb.Append(((int)value).ToString(CultureInfo.InvariantCulture));
                return;
            }

            if (value is long)
            {
                _sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }

            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                WriteObject(dict);
                return;
            }

            IList<object> list = value as IList<object>;
            if (list != null)
            {
                WriteArray(list);
                return;
            }

            IList<string> strList = value as IList<string>;
            if (strList != null)
            {
                List<object> boxed = new List<object>(strList.Count);
                for (int i = 0; i < strList.Count; i++)
                {
                    boxed.Add(strList[i]);
                }
                WriteArray(boxed);
                return;
            }

            WriteString(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private void WriteObject(IDictionary<string, object> dict)
        {
            if (dict.Count == 0)
            {
                _sb.Append("{}");
                return;
            }

            _sb.Append('{').AppendLine();
            _indent++;

            int index = 0;
            foreach (KeyValuePair<string, object> kvp in dict)
            {
                if (index > 0)
                {
                    _sb.Append(',').AppendLine();
                }
                WriteIndent();
                WriteString(kvp.Key);
                _sb.Append(": ");
                WriteValue(kvp.Value);
                index++;
            }

            _sb.AppendLine();
            _indent--;
            WriteIndent();
            _sb.Append('}');
        }

        private void WriteArray(IList<object> items)
        {
            if (items.Count == 0)
            {
                _sb.Append("[]");
                return;
            }

            bool allScalar = true;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is IDictionary<string, object> || items[i] is IList<object>)
                {
                    allScalar = false;
                    break;
                }
            }

            if (allScalar && items.Count <= 6)
            {
                _sb.Append('[');
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0)
                    {
                        _sb.Append(", ");
                    }
                    WriteValue(items[i]);
                }
                _sb.Append(']');
                return;
            }

            _sb.Append('[').AppendLine();
            _indent++;
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    _sb.Append(',').AppendLine();
                }
                WriteIndent();
                WriteValue(items[i]);
            }
            _sb.AppendLine();
            _indent--;
            WriteIndent();
            _sb.Append(']');
        }

        private void WriteString(string text)
        {
            _sb.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                switch (ch)
                {
                    case '"':
                        _sb.Append("\\\"");
                        break;
                    case '\\':
                        _sb.Append("\\\\");
                        break;
                    case '\b':
                        _sb.Append("\\b");
                        break;
                    case '\f':
                        _sb.Append("\\f");
                        break;
                    case '\n':
                        _sb.Append("\\n");
                        break;
                    case '\r':
                        _sb.Append("\\r");
                        break;
                    case '\t':
                        _sb.Append("\\t");
                        break;
                    default:
                        if (ch < 0x20)
                        {
                            _sb.Append("\\u");
                            _sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            _sb.Append(ch);
                        }
                        break;
                }
            }
            _sb.Append('"');
        }

        private void WriteIndent()
        {
            for (int i = 0; i < _indent; i++)
            {
                _sb.Append("  ");
            }
        }
    }
}
