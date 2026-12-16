using System.Collections;
using System.Globalization;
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
            using JsonDocument document = JsonDocument.Parse(text);
            return ToValue(document.RootElement);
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
        "Writes a value as JSON text: maps (with string keys) become objects, lists and sets arrays, and nil null. With an indent, each item goes on its own line, indented by that many spaces."
    )]
    public static string Stringify(object? value, int indent = 0)
    {
        if (indent < 0)
            throw new ScriptError($"The indent can't be negative, but it is {indent}.");

        using MemoryStream stream = new();
        using (
            Utf8JsonWriter writer = new(
                stream,
                new JsonWriterOptions
                {
                    Indented = indent > 0,
                    IndentSize = Math.Max(indent, 1),
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }
            )
        )
        {
            Write(writer, value, new HashSet<object>(ReferenceEqualityComparer.Instance));
        }

        return Encoding.UTF8.GetString(stream.ToArray()).ReplaceLineEndings("\n");
    }

    // Smolt values made directly, so objects and arrays are the script's own maps and lists.
    private static SmoltObject ToValue(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => new SmoltObject(
                element
                    .EnumerateObject()
                    .Aggregate(new SmoltMap(), (map, p) =>
                    {
                        map.Set(new SmoltObject(p.Name), ToValue(p.Value));
                        return map;
                    })
            ),
            JsonValueKind.Array => new SmoltObject(
                element.EnumerateArray().Select(ToValue).ToList()
            ),
            JsonValueKind.String => new SmoltObject(element.GetString()!),
            // Exact where a decimal holds the number, as a number in a script is.
            JsonValueKind.Number => SmoltObject.ParseNumber(element.GetRawText())
                ?? SmoltObject.Nil,
            JsonValueKind.True => SmoltObject.True,
            JsonValueKind.False => SmoltObject.False,
            _ => SmoltObject.Nil,
        };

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
            throw new ScriptError($"A {Interop.FromClr(value).TypeName} can't be written as JSON.");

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
