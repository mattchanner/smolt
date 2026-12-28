using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("Json")]
[Doc("Reading and writing JSON. Objects are maps, arrays are lists, and null is nil.")]
public static class JsonModule
{
    [Doc(
        "Reads JSON text into Smolt values: objects become maps, arrays lists, and null nil. Bad JSON is an error giving its line and column."
    )]
    public static object? Parse(string text)
    {
        try
        {
            return new Reading().Read(text);
        }
        catch (JsonException e)
        {
            throw new ScriptError(
                $"JSON error at line {e.LineNumber + 1}, column {e.BytePositionInLine + 1}: {Reason(e)}",
                e
            );
        }
    }

    [Doc(
        "Writes a value as JSON text: maps (with string keys) become objects, lists and sets arrays, and nil null. An instance is written as an object of its fields, without the private ones, and a date as its ISO text. With an indent, each item goes on its own line, indented by that many spaces."
    )]
    public static string Stringify(object? value, int indent = 0)
    {
        if (indent < 0)
            throw new ScriptError($"The indent can't be negative, but it is {indent}.");

        ArrayBufferWriter<byte> buffer = new();
        using (
            Utf8JsonWriter writer = new(
                buffer,
                new JsonWriterOptions
                {
                    Indented = indent > 0,
                    IndentSize = Math.Max(indent, 1),
                    // Text in JSON has its line breaks escaped, so these are the only ones.
                    NewLine = "\n",
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }
            )
        )
        {
            WriteValue(
                writer,
                Interop.FromClr(value),
                new HashSet<object>(ReferenceEqualityComparer.Instance)
            );
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// One parse: reads the text once, straight into Smolt values (the script's own maps and
    /// lists), rather than building a JsonDocument first. Keys, and short strings, repeat in most
    /// JSON, so each is made once per parse and shared, as strings are never changed.
    /// </summary>
    private sealed class Reading
    {
        private const int MostShared = 4096;
        private const int LongestShared = 64;

        private readonly Dictionary<string, SmoltObject> shared = [];
        private readonly Dictionary<string, SmoltObject>.AlternateLookup<
            ReadOnlySpan<char>
        > sharedByText;

        // The entries and items of the maps and lists being read, so each is made at its size.
        private readonly List<KeyValuePair<SmoltObject, SmoltObject>> entries = [];
        private readonly List<SmoltObject> items = [];

        public Reading() => sharedByText = shared.GetAlternateLookup<ReadOnlySpan<char>>();

        public SmoltObject Read(string text)
        {
            Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(text));
            reader.Read(); // throws when the text holds no value
            SmoltObject value = Value(ref reader);
            reader.Read(); // throws if anything but white space follows the value
            return value;
        }

        private SmoltObject Value(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    int firstEntry = entries.Count;
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        SmoltObject key = Text(ref reader, key: true);
                        reader.Read();
                        entries.Add(new(key, Value(ref reader)));
                    }

                    SmoltMap map = new(entries.Count - firstEntry);
                    for (int i = firstEntry; i < entries.Count; i++)
                        map.Set(entries[i].Key, entries[i].Value); // a repeated key: the last wins
                    entries.RemoveRange(firstEntry, entries.Count - firstEntry);
                    return new SmoltObject(map);
                case JsonTokenType.StartArray:
                    int firstItem = items.Count;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                        items.Add(Value(ref reader));

                    List<SmoltObject> list = new(items.Count - firstItem);
                    list.AddRange(CollectionsMarshal.AsSpan(items)[firstItem..]);
                    items.RemoveRange(firstItem, items.Count - firstItem);
                    return new SmoltObject(SmoltList.Owning(list));
                case JsonTokenType.String:
                    return Text(ref reader, key: false);
                case JsonTokenType.Number:
                    return Number(ref reader);
                case JsonTokenType.True:
                    return SmoltObject.True;
                case JsonTokenType.False:
                    return SmoltObject.False;
                default:
                    return SmoltObject.Nil;
            }
        }

        private SmoltObject Text(ref Utf8JsonReader reader, bool key)
        {
            ReadOnlySpan<byte> raw = reader.ValueSpan;
            if (reader.ValueIsEscaped || raw.Length > (key ? 256 : LongestShared))
                return new SmoltObject(reader.GetString()!);

            // The text came from a .NET string, so it is valid UTF-8 and no longer in chars.
            Span<char> chars = stackalloc char[raw.Length];
            chars = chars[..Encoding.UTF8.GetChars(raw, chars)];
            if (sharedByText.TryGetValue(chars, out SmoltObject known))
                return known;

            string text = new(chars);
            SmoltObject value = new(text);
            if (shared.Count < MostShared)
                shared[text] = value;
            return value;
        }

        // Exact where a decimal holds the number, as a number in a script is; most are whole and small.
        private static SmoltObject Number(ref Utf8JsonReader reader)
        {
            ReadOnlySpan<byte> raw = reader.ValueSpan;
            if (raw.IndexOfAny(".eE"u8) < 0 && reader.TryGetInt64(out long whole))
                return new SmoltObject(whole);

            Span<char> text =
                raw.Length <= 128 ? stackalloc char[raw.Length] : new char[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                text[i] = (char)raw[i]; // a JSON number is ASCII
            return SmoltObject.ParseNumber(text) ?? SmoltObject.Nil;
        }
    }

    /// <summary>
    /// Writes a Smolt value as it is, without converting each item for .NET first; anything but
    /// a plain value, list, set or map goes through <see cref="Write"/>, as a module's value would.
    /// </summary>
    /// <param name="open">The lists and maps being written now, to catch one that holds itself.</param>
    private static void WriteValue(Utf8JsonWriter writer, SmoltObject value, HashSet<object> open)
    {
        switch (value.SmoltType)
        {
            case SmoltType.Nil:
                writer.WriteNullValue();
                return;
            case SmoltType.Bool:
                writer.WriteBooleanValue(value.AsBool() == true);
                return;
            case SmoltType.Str:
                writer.WriteStringValue(value.AsString());
                return;
            case SmoltType.Num:
                WriteNumber(writer, value);
                return;
            case SmoltType.List or SmoltType.Set or SmoltType.Map or SmoltType.Instance:
                WriteCollection(writer, value, open);
                return;
            case SmoltType.Native when value.AsNative()!.Value is Date date:
                writer.WriteStringValue(date.Iso());
                return;
            default:
                Write(writer, Interop.ToObject(value), open);
                return;
        }
    }

    /// <summary>How deep <see cref="Utf8JsonWriter"/> writes when its options don't say.</summary>
    private const int JsonWriterDepth = 1000;

    /// <summary>A list, set, map or instance (its fields, but not private ones), a level deeper (<see cref="Nesting"/>).</summary>
    private static void WriteCollection(
        Utf8JsonWriter writer,
        SmoltObject value,
        HashSet<object> open
    )
    {
        using Nesting level = Nesting.Enter("write as JSON");
        // The writer's own limit, 1,000 levels, which a script thread's depth goes past.
        if (writer.CurrentDepth >= JsonWriterDepth)
            throw Nesting.TooDeep("write as JSON");

        switch (value.SmoltType)
        {
            case SmoltType.List:
                SmoltList list = value.AsList()!;
                Open(list, open);
                writer.WriteStartArray();
                foreach (SmoltObject item in list.Items)
                    WriteValue(writer, item, open);
                writer.WriteEndArray();
                open.Remove(list);
                return;
            case SmoltType.Set:
                writer.WriteStartArray();
                foreach (SmoltObject item in value.AsSet()!.Items)
                    WriteValue(writer, item, open);
                writer.WriteEndArray();
                return;
            case SmoltType.Instance:
                SmoltInstance instance = value.AsSmoltInstance()!;
                Open(instance, open, $"An instance of {instance.Class.Name}");
                writer.WriteStartObject();
                foreach ((string name, SmoltObject field) in instance.Fields)
                {
                    if (Interpreter.IsPrivateName(name))
                        continue;
                    writer.WritePropertyName(name);
                    WriteValue(writer, field, open);
                }
                writer.WriteEndObject();
                open.Remove(instance);
                return;
            default:
                SmoltMap map = value.AsMap()!;
                Open(map, open);
                writer.WriteStartObject();
                foreach ((SmoltObject key, SmoltObject item) in map.Entries)
                {
                    writer.WritePropertyName(
                        key.AsString()
                            ?? throw new ScriptError(
                                $"Expected a map with string keys but found the key {key.Repr()}."
                            )
                    );
                    WriteValue(writer, item, open);
                }
                writer.WriteEndObject();
                open.Remove(map);
                return;
        }
    }

    private static void Open(object collection, HashSet<object> open, string what = "A list or map")
    {
        if (!open.Add(collection))
            throw new ScriptError($"{what} that holds itself can't be written as JSON.");
    }

    private static void WriteNumber(Utf8JsonWriter writer, SmoltObject number)
    {
        if (number.AsDecimal() is { } exact)
        {
            // As Smolt prints it: 2.50 is written 2.5.
            while (exact.Scale > 0)
            {
                decimal shorter = decimal.Round(exact, exact.Scale - 1);
                if (shorter != exact)
                    break;
                exact = shorter;
            }

            writer.WriteNumberValue(exact);
        }
        else if (number.AsBigInteger() is { } big)
            writer.WriteRawValue(big.ToString(CultureInfo.InvariantCulture));
        else
        {
            double inexact = number.AsNumber()!.Value;
            if (!double.IsFinite(inexact))
                throw new ScriptError($"JSON has no way to write {inexact}.");
            writer.WriteNumberValue(inexact);
        }
    }

    /// <param name="open">The lists and maps being written now, to catch one that holds itself.</param>
    private static void Write(Utf8JsonWriter writer, object? value, HashSet<object> open)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                return;
            case string text:
                writer.WriteStringValue(text);
                return;
            case bool flag:
                writer.WriteBooleanValue(flag);
                return;
            case double number:
                if (!double.IsFinite(number))
                    throw new ScriptError($"JSON has no way to write {number}.");
                writer.WriteNumberValue(number);
                return;
            case Enum member:
                writer.WriteStringValue(member.ToString());
                return;
            case ScriptValue { Value.SmoltType: SmoltType.Enum } scriptMember:
                writer.WriteStringValue(scriptMember.ToString());
                return;
            case System.Numerics.BigInteger big:
                writer.WriteRawValue(big.ToString(CultureInfo.InvariantCulture));
                return;
            case decimal exact:
                // As Smolt prints it: 2.50 is written 2.5.
                writer.WriteNumberValue(
                    decimal.Parse(
                        exact.ToString("G29", CultureInfo.InvariantCulture),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture
                    )
                );
                return;
        }

        if (value is not (IDictionary<string, object?> or IEnumerable))
        {
            // Inside a .NET collection: a script's instance, or a date.
            SmoltObject held = Interop.FromClr(value);
            if (held.AsSmoltInstance() != null || held.AsNative()?.Value is Date)
            {
                WriteValue(writer, held, open);
                return;
            }

            string what = held.Described;
            throw new ScriptError(
                $"{char.ToUpperInvariant(what[0])}{what[1..]} can't be written as JSON."
            );
        }

        object identity = (object?)Interop.FromClr(value).AsList()
            ?? Interop.FromClr(value).AsMap()
            ?? value;
        if (!open.Add(identity))
            throw new ScriptError("A list or map that holds itself can't be written as JSON.");

        if (value is IDictionary<string, object?> map)
        {
            writer.WriteStartObject();
            foreach ((string key, object? item) in map)
            {
                writer.WritePropertyName(key);
                Write(writer, item, open);
            }
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteStartArray();
            foreach (object? item in (IEnumerable)value)
                Write(writer, item, open);
            writer.WriteEndArray();
        }

        open.Remove(identity);
    }

    /// <summary>The parser's message without the position it appends, which the error gives in Smolt's terms.</summary>
    private static string Reason(JsonException e)
    {
        string message = e.Message;
        int position = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        return (position < 0 ? message : message[..position]).TrimEnd();
    }
}
