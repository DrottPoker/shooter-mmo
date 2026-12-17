using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Mmorpg.Client.Editor
{
    internal enum UndergroundRoomJsonKind
    {
        Object,
        Array,
        String,
        Number,
        True,
        False,
        Null
    }

    // A value of a JSON text as a tree that keeps what JsonUtility loses: every key of an object
    // in its order, so a room map's unknown keys can be found, and the text of every string and
    // number as written, so a file written again keeps the values nobody changed exactly. The
    // room maps' key check and the sync of world.json read files with it.
    internal sealed class UndergroundRoomJson
    {
        private readonly List<KeyValuePair<string, UndergroundRoomJson>> members;
        private readonly List<UndergroundRoomJson> items;

        private UndergroundRoomJson(UndergroundRoomJsonKind kind, string text)
        {
            Kind = kind;
            Text = text;
            if (kind == UndergroundRoomJsonKind.Object)
            {
                members = new List<KeyValuePair<string, UndergroundRoomJson>>();
            }
            else if (kind == UndergroundRoomJsonKind.Array)
            {
                items = new List<UndergroundRoomJson>();
            }
        }

        public UndergroundRoomJsonKind Kind { get; }

        // A string's or a number's text as written, a string with its quotes and escapes.
        public string Text { get; }
        public int StringStart { get; private set; }

        // An object's keys and values in their order.
        public IReadOnlyList<KeyValuePair<string, UndergroundRoomJson>> Members
        {
            get { return members ?? (IReadOnlyList<KeyValuePair<string, UndergroundRoomJson>>)Array.Empty<KeyValuePair<string, UndergroundRoomJson>>(); }
        }

        // An array's values in their order.
        public IReadOnlyList<UndergroundRoomJson> Items
        {
            get { return items ?? (IReadOnlyList<UndergroundRoomJson>)Array.Empty<UndergroundRoomJson>(); }
        }

        // A string's value without its quotes and escapes.
        public string StringValue
        {
            get
            {
                if (Kind != UndergroundRoomJsonKind.String)
                {
                    throw new InvalidOperationException("The value is no string.");
                }

                var reader = new Reader(Text);
                return reader.ReadStringValue();
            }
        }

        public static UndergroundRoomJson NewObject()
        {
            return new UndergroundRoomJson(UndergroundRoomJsonKind.Object, null);
        }

        public static UndergroundRoomJson NewArray()
        {
            return new UndergroundRoomJson(UndergroundRoomJsonKind.Array, null);
        }

        public static UndergroundRoomJson FromString(string value)
        {
            return new UndergroundRoomJson(UndergroundRoomJsonKind.String, Quote(value));
        }

        // A number with at most four decimals, and .0 when it is whole, as world.json writes
        // every number.
        public static UndergroundRoomJson Number(double value)
        {
            return new UndergroundRoomJson(UndergroundRoomJsonKind.Number, FormatNumber(value));
        }

        public static UndergroundRoomJson Boolean(bool value)
        {
            return new UndergroundRoomJson(value ? UndergroundRoomJsonKind.True : UndergroundRoomJsonKind.False, null);
        }

        // The text of a number as world.json writes it: rounded to four decimals, with .0 when it
        // is whole, and never -0.0.
        public static string FormatNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A number of world.json is finite.");
            }

            var rounded = Math.Round(value, 4, MidpointRounding.AwayFromZero);
            if (rounded == 0d)
            {
                rounded = 0d;
            }

            return rounded.ToString("0.0###", CultureInfo.InvariantCulture);
        }

        // Reads a JSON text, which must hold exactly one value.
        public static UndergroundRoomJson Parse(string text)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            var reader = new Reader(text);
            reader.SkipSpace();
            var value = reader.ReadValue();
            reader.SkipSpace();
            if (!reader.AtEnd)
            {
                throw reader.Fail("text after the value");
            }

            return value;
        }

        // The value of the key, or null when the object has none.
        public UndergroundRoomJson Get(string key)
        {
            foreach (var member in Members)
            {
                if (string.Equals(member.Key, key, StringComparison.Ordinal))
                {
                    return member.Value;
                }
            }

            return null;
        }

        public bool Has(string key)
        {
            return Get(key) != null;
        }

        // Sets the key's value: in its place when the object has the key, else at the end.
        public void Set(string key, UndergroundRoomJson value)
        {
            RequireObject();
            for (var index = 0; index < members.Count; index++)
            {
                if (string.Equals(members[index].Key, key, StringComparison.Ordinal))
                {
                    members[index] = new KeyValuePair<string, UndergroundRoomJson>(key, value);
                    return;
                }
            }

            members.Add(new KeyValuePair<string, UndergroundRoomJson>(key, value));
        }

        public void Add(UndergroundRoomJson value)
        {
            if (items == null)
            {
                throw new InvalidOperationException("The value is no array.");
            }

            items.Add(value);
        }

        public void ReplaceString(int index, string value)
        {
            items[index] = FromString(value);
        }

        public void Clear()
        {
            if (items == null)
            {
                throw new InvalidOperationException("The value is no array.");
            }

            items.Clear();
        }

        // The text in world.json's form: two spaces of indentation per level, every object and
        // every array that holds a value on lines of their own, an empty array as [], and lines
        // ending in a line feed without one after the last.
        public string Write()
        {
            var builder = new StringBuilder();
            Write(builder, 0);
            return builder.ToString();
        }

        private void Write(StringBuilder builder, int depth)
        {
            switch (Kind)
            {
                case UndergroundRoomJsonKind.Object:
                    if (members.Count == 0)
                    {
                        builder.Append("{}");
                        return;
                    }

                    builder.Append("{\n");
                    for (var index = 0; index < members.Count; index++)
                    {
                        Indent(builder, depth + 1);
                        builder.Append(Quote(members[index].Key)).Append(": ");
                        members[index].Value.Write(builder, depth + 1);
                        builder.Append(index + 1 < members.Count ? ",\n" : "\n");
                    }

                    Indent(builder, depth);
                    builder.Append('}');
                    return;
                case UndergroundRoomJsonKind.Array:
                    if (items.Count == 0)
                    {
                        builder.Append("[]");
                        return;
                    }

                    builder.Append("[\n");
                    for (var index = 0; index < items.Count; index++)
                    {
                        Indent(builder, depth + 1);
                        items[index].Write(builder, depth + 1);
                        builder.Append(index + 1 < items.Count ? ",\n" : "\n");
                    }

                    Indent(builder, depth);
                    builder.Append(']');
                    return;
                case UndergroundRoomJsonKind.True:
                    builder.Append("true");
                    return;
                case UndergroundRoomJsonKind.False:
                    builder.Append("false");
                    return;
                case UndergroundRoomJsonKind.Null:
                    builder.Append("null");
                    return;
                default:
                    builder.Append(Text);
                    return;
            }
        }

        private static void Indent(StringBuilder builder, int depth)
        {
            builder.Append(' ', depth * 2);
        }

        private void RequireObject()
        {
            if (members == null)
            {
                throw new InvalidOperationException("The value is no object.");
            }
        }

        private static string Quote(string value)
        {
            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (character < ' ')
                        {
                            builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(character);
                        }

                        break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        // A reader of JSON text after RFC 8259, which fails with the line and the column.
        private sealed class Reader
        {
            private readonly string text;
            private int position;

            public Reader(string text)
            {
                this.text = text;
            }

            public bool AtEnd
            {
                get { return position >= text.Length; }
            }

            public void SkipSpace()
            {
                while (position < text.Length && (text[position] == ' ' || text[position] == '\t' || text[position] == '\n' || text[position] == '\r'))
                {
                    position++;
                }
            }

            public UndergroundRoomJson ReadValue()
            {
                if (AtEnd)
                {
                    throw Fail("the end of the text where a value belongs");
                }

                var character = text[position];
                switch (character)
                {
                    case '{':
                        return ReadObject();
                    case '[':
                        return ReadArray();
                    case '"':
                        var start = position;
                        ReadStringValue();
                        return new UndergroundRoomJson(UndergroundRoomJsonKind.String, text.Substring(start, position - start))
                        {
                            StringStart = start
                        };
                    case 't':
                        ReadWord("true");
                        return new UndergroundRoomJson(UndergroundRoomJsonKind.True, null);
                    case 'f':
                        ReadWord("false");
                        return new UndergroundRoomJson(UndergroundRoomJsonKind.False, null);
                    case 'n':
                        ReadWord("null");
                        return new UndergroundRoomJson(UndergroundRoomJsonKind.Null, null);
                    default:
                        if (character == '-' || (character >= '0' && character <= '9'))
                        {
                            return ReadNumber();
                        }

                        throw Fail("the character '" + character + "'");
                }
            }

            public string ReadStringValue()
            {
                Expect('"');
                var builder = new StringBuilder();
                while (true)
                {
                    if (AtEnd)
                    {
                        throw Fail("a string without its end");
                    }

                    var character = text[position++];
                    if (character == '"')
                    {
                        return builder.ToString();
                    }

                    if (character < ' ')
                    {
                        throw Fail("a control character in a string");
                    }

                    if (character != '\\')
                    {
                        builder.Append(character);
                        continue;
                    }

                    if (AtEnd)
                    {
                        throw Fail("a string without its end");
                    }

                    var escape = text[position++];
                    switch (escape)
                    {
                        case '"':
                        case '\\':
                        case '/':
                            builder.Append(escape);
                            break;
                        case 'b':
                            builder.Append('\b');
                            break;
                        case 'f':
                            builder.Append('\f');
                            break;
                        case 'n':
                            builder.Append('\n');
                            break;
                        case 'r':
                            builder.Append('\r');
                            break;
                        case 't':
                            builder.Append('\t');
                            break;
                        case 'u':
                            if (position + 4 > text.Length
                                || !int.TryParse(text.Substring(position, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                            {
                                throw Fail("an escape \\u without four hexadecimal digits");
                            }

                            builder.Append((char)code);
                            position += 4;
                            break;
                        default:
                            throw Fail("the escape \\" + escape);
                    }
                }
            }

            public FormatException Fail(string found)
            {
                var line = 1;
                var column = 1;
                for (var index = 0; index < position && index < text.Length; index++)
                {
                    if (text[index] == '\n')
                    {
                        line++;
                        column = 1;
                    }
                    else
                    {
                        column++;
                    }
                }

                return new FormatException("Invalid JSON at line " + line.ToString(CultureInfo.InvariantCulture)
                    + ", column " + column.ToString(CultureInfo.InvariantCulture) + ": found " + found + ".");
            }

            private UndergroundRoomJson ReadObject()
            {
                Expect('{');
                var value = new UndergroundRoomJson(UndergroundRoomJsonKind.Object, null);
                SkipSpace();
                if (Peek('}'))
                {
                    position++;
                    return value;
                }

                while (true)
                {
                    SkipSpace();
                    if (!Peek('"'))
                    {
                        throw Fail(AtEnd ? "the end of the text where a key belongs" : "the character '" + text[position] + "' where a key belongs");
                    }

                    var key = ReadStringValue();
                    if (value.Has(key))
                    {
                        throw Fail("the key '" + key + "' a second time");
                    }

                    SkipSpace();
                    Expect(':');
                    SkipSpace();
                    value.members.Add(new KeyValuePair<string, UndergroundRoomJson>(key, ReadValue()));
                    SkipSpace();
                    if (Peek(','))
                    {
                        position++;
                        continue;
                    }

                    Expect('}');
                    return value;
                }
            }

            private UndergroundRoomJson ReadArray()
            {
                Expect('[');
                var value = new UndergroundRoomJson(UndergroundRoomJsonKind.Array, null);
                SkipSpace();
                if (Peek(']'))
                {
                    position++;
                    return value;
                }

                while (true)
                {
                    SkipSpace();
                    value.items.Add(ReadValue());
                    SkipSpace();
                    if (Peek(','))
                    {
                        position++;
                        continue;
                    }

                    Expect(']');
                    return value;
                }
            }

            private UndergroundRoomJson ReadNumber()
            {
                var start = position;
                if (Peek('-'))
                {
                    position++;
                }

                if (Peek('0'))
                {
                    position++;
                }
                else
                {
                    ReadDigits();
                }

                if (Peek('.'))
                {
                    position++;
                    ReadDigits();
                }

                if (Peek('e') || Peek('E'))
                {
                    position++;
                    if (Peek('+') || Peek('-'))
                    {
                        position++;
                    }

                    ReadDigits();
                }

                return new UndergroundRoomJson(UndergroundRoomJsonKind.Number, text.Substring(start, position - start));
            }

            private void ReadDigits()
            {
                var start = position;
                while (position < text.Length && text[position] >= '0' && text[position] <= '9')
                {
                    position++;
                }

                if (position == start)
                {
                    throw Fail(AtEnd ? "the end of the text where a digit belongs" : "the character '" + text[position] + "' where a digit belongs");
                }
            }

            private void ReadWord(string word)
            {
                if (string.CompareOrdinal(text, position, word, 0, word.Length) != 0)
                {
                    throw Fail("the character '" + text[position] + "'");
                }

                position += word.Length;
            }

            private bool Peek(char character)
            {
                return position < text.Length && text[position] == character;
            }

            private void Expect(char character)
            {
                if (!Peek(character))
                {
                    throw Fail(AtEnd ? "the end of the text where '" + character + "' belongs" : "the character '" + text[position] + "' where '" + character + "' belongs");
                }

                position++;
            }
        }
    }
}
