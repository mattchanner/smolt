namespace Smolt.Runtime;

/// <summary>
/// The standard library's method tables, shared by the interpreter and the editor's tooling.
/// Adding a method here is all it takes: completion, hover and signature help pick it up.
/// </summary>
public static partial class Library
{
    private static NativeMethod Method(
        string name,
        string documentation,
        ResultKind returns,
        NativeBody body,
        params string[] signatures
    ) => new(name, documentation, returns, body, signatures);

    private static SmoltObject Bool(bool value) => SmoltObject.FromBool(value);

    private static string Text(SmoltObject self) => self.GetString();

    public static NativeType String { get; } =
        new(
            "String",
            "Text. Strings can't be changed: methods return new strings.",
            [
                Method(
                    "upper",
                    "Returns the string in upper case.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Text(s).ToUpperInvariant()),
                    "upper()"
                ),
                Method(
                    "lower",
                    "Returns the string in lower case.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Text(s).ToLowerInvariant()),
                    "lower()"
                ),
                Method(
                    "trim",
                    "Returns the string without spaces, tabs and newlines at either end.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Text(s).Trim()),
                    "trim()"
                ),
                Method(
                    "trimStart",
                    "Returns the string without spaces, tabs and newlines at the start.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Text(s).TrimStart()),
                    "trimStart()"
                ),
                Method(
                    "trimEnd",
                    "Returns the string without spaces, tabs and newlines at the end.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Text(s).TrimEnd()),
                    "trimEnd()"
                ),
                Method(
                    "isEmpty",
                    "Returns true if the string has no characters; \" \".isEmpty() is false, so trim() first to count spaces as empty.",
                    ResultKind.Bool,
                    (_, s, _) => Bool(Text(s).Length == 0),
                    "isEmpty()"
                ),
                Method(
                    "at",
                    "Returns the character at a zero-based index as a one-character string, like string[index]; a negative index counts from the end.",
                    ResultKind.String,
                    (_, s, a) => CharAt(Text(s), new SmoltObject(Native.Whole(a[0], "index"))),
                    "at(index)"
                ),
                Method(
                    "lines",
                    "Returns the lines as a list of strings, split at a line break (\\n or \\r\\n); a break at the very end doesn't start another, empty, line.",
                    ResultKind.List,
                    (_, s, _) => Strings(Lines(Text(s))),
                    "lines()"
                ),
                Method(
                    "dedent",
                    "Returns the string with the indent its lines share taken off each, a first line that is only a line break dropped, and a last line of only indent emptied, so text written indented in a script comes out flush.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Dedent(Text(s))),
                    "dedent()"
                ),
                Method(
                    "contains",
                    "Returns true if the text appears in the string.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(Text(s).Contains(a[0].GetString(), StringComparison.Ordinal)),
                    "contains(text)"
                ),
                Method(
                    "startsWith",
                    "Returns true if the string starts with the text.",
                    ResultKind.Bool,
                    (_, s, a) =>
                        Bool(Text(s).StartsWith(a[0].GetString(), StringComparison.Ordinal)),
                    "startsWith(text)"
                ),
                Method(
                    "endsWith",
                    "Returns true if the string ends with the text.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(Text(s).EndsWith(a[0].GetString(), StringComparison.Ordinal)),
                    "endsWith(text)"
                ),
                Method(
                    "matches",
                    "Returns true if the regular expression matches anywhere in the string, as Regex.test does, with the same flags: \"2024-01-31\".matches(\"^\\\\d{4}-\") is true.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(Matches(Text(s), a)),
                    "matches(pattern)",
                    "matches(pattern, flags)"
                ),
                Method(
                    "indexOf",
                    "Returns the position where the text first appears, or -1.",
                    ResultKind.Number,
                    (_, s, a) =>
                        new SmoltObject(
                            Text(s).IndexOf(a[0].GetString(), StringComparison.Ordinal)
                        ),
                    "indexOf(text)"
                ),
                Method(
                    "lastIndexOf",
                    "Returns the position where the text last appears, or -1.",
                    ResultKind.Number,
                    (_, s, a) =>
                        new SmoltObject(
                            Text(s).LastIndexOf(a[0].GetString(), StringComparison.Ordinal)
                        ),
                    "lastIndexOf(text)"
                ),
                Method(
                    "substring",
                    "Returns the characters from start up to, but not including, end (or to the end of the string). A negative position counts from the end, and positions past either end stop there: \"hello\".substring(-3) is \"llo\".",
                    ResultKind.String,
                    (_, s, a) => new SmoltObject(Substring(Text(s), a)),
                    "substring(start)",
                    "substring(start, end)"
                ),
                Method(
                    "slice",
                    "The same as substring: the characters from start up to, but not including, end (or to the end), or all of them. A negative position counts from the end: \"hello\".slice(-3) is \"llo\".",
                    ResultKind.String,
                    (_, s, a) => new SmoltObject(Substring(Text(s), a)),
                    "slice()",
                    "slice(start)",
                    "slice(start, end)"
                ),
                Method(
                    "format",
                    "Fills in each {} with the next value, {0} with the first, {name} with a key of a map given as the only value, and {{ and }} with a brace. After a colon, a .NET format applies to a number or date: \"{0:N2} of {1}\".format(1234.5, \"x\") is \"1,234.50 of x\". A width after a comma pads it: {0,6} on the left, {0,-6} on the right.",
                    ResultKind.String,
                    (_, s, a) => new SmoltObject(Format(Text(s), a)),
                    "format(...values)"
                ),
                Method(
                    "split",
                    "Splits the string at each separator and returns the pieces as a list.",
                    ResultKind.List,
                    (_, s, a) => Strings(Split(Text(s), a[0].GetString())),
                    "split(separator)"
                ),
                Method(
                    "chars",
                    "Returns the characters as a list of one-character strings. A character outside the basic plane, such as an emoji, stays whole, though length counts it as two.",
                    ResultKind.List,
                    (_, s, _) => Strings(Characters(Text(s))),
                    "chars()"
                ),
                Method(
                    "code",
                    "Returns the Unicode code point of the first character, or of the character at index (negative counts from the end): \"A\".code() is 65. The opposite of char(code).",
                    ResultKind.Number,
                    (_, s, a) => new SmoltObject(CodeAt(Text(s), a)),
                    "code()",
                    "code(index)"
                ),
                Method(
                    "reverse",
                    "Returns the string with its characters in reverse order.",
                    ResultKind.String,
                    (_, s, _) => new SmoltObject(Reversed(Text(s))),
                    "reverse()"
                ),
                Method(
                    "replace",
                    "Returns the string with every occurrence of old replaced by new.",
                    ResultKind.String,
                    (_, s, a) =>
                        new SmoltObject(Replace(Text(s), a[0].GetString(), a[1].GetString())),
                    "replace(old, new)"
                ),
                Method(
                    "repeat",
                    "Returns the string repeated count times.",
                    ResultKind.String,
                    (i, s, a) => new SmoltObject(Repeat(i, Text(s), Native.Whole(a[0], "count"))),
                    "repeat(count)"
                ),
                Method(
                    "padStart",
                    "Returns the string made up to at least width characters by adding fill (a space if not given) at the start: \"7\".padStart(3, \"0\") is \"007\".",
                    ResultKind.String,
                    (i, s, a) => new SmoltObject(Pad(i, Text(s), a, atStart: true)),
                    "padStart(width)",
                    "padStart(width, fill)"
                ),
                Method(
                    "padEnd",
                    "Returns the string made up to at least width characters by adding fill (a space if not given) at the end.",
                    ResultKind.String,
                    (i, s, a) => new SmoltObject(Pad(i, Text(s), a, atStart: false)),
                    "padEnd(width)",
                    "padEnd(width, fill)"
                ),
            ],
            [
                new NativeProperty(
                    "length",
                    "length",
                    "The number of characters: \"hello\".length is 5.",
                    ResultKind.Number,
                    (_, s) => new SmoltObject(Text(s).Length)
                ),
            ]
        );

    private static bool Matches(string text, SmoltObject[] arguments)
    {
        try
        {
            return StandardLibrary.RegexModule.Test(
                arguments[0].GetString(),
                text,
                arguments.Length > 1 ? arguments[1].GetString() : null
            );
        }
        catch (Modules.ScriptError e)
        {
            throw new RuntimeError(e.Message);
        }
    }

    private static string Pad(
        Interpreter interpreter,
        string text,
        SmoltObject[] arguments,
        bool atStart
    )
    {
        int width = Native.Whole(arguments[0], "width");
        string fill = arguments.Length > 1 ? arguments[1].GetString() : " ";
        if (fill.Length == 0)
            throw new RuntimeError("The fill can't be empty.");
        if (text.Length >= width)
            return text;

        // The padding, then the result.
        interpreter.Reserve(2L * sizeof(char) * width);

        // A fill longer than one character is repeated and cut to fit, as in JavaScript.
        string padding = string.Concat(
            Enumerable.Repeat(fill, (width - text.Length) / fill.Length + 1)
        )[..(width - text.Length)];
        return atStart ? padding + text : text + padding;
    }

    /// <summary>The lines of a text, split at "\n" or "\r\n", without an empty one after a final break.</summary>
    private static IEnumerable<string> Lines(string text)
    {
        if (text.Length == 0)
            return [];
        string[] lines = text.Split('\n');
        int count = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        return lines.Take(count).Select(line => line.EndsWith('\r') ? line[..^1] : line);
    }

    /// <summary>
    /// The text without the spaces and tabs every line that isn't blank starts with, without a
    /// first line that is empty, and with a last line of only indent emptied.
    /// </summary>
    private static string Dedent(string text)
    {
        List<string> lines = [.. text.Replace("\r\n", "\n").Split('\n')];
        if (lines.Count > 1 && lines[0].Length == 0)
            lines.RemoveAt(0);
        if (lines.Count > 1 && string.IsNullOrWhiteSpace(lines[^1]))
            lines[^1] = "";

        int indent = lines
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Length - line.TrimStart(' ', '\t').Length)
            .DefaultIfEmpty(0)
            .Min();
        return string.Join(
            "\n",
            lines.Select(line => line.Length >= indent ? line[indent..] : line.TrimStart(' ', '\t'))
        );
    }

    /// <summary>The character at an index, as a one-character string: "abc"[1] is "b", and "abc"[-1] is "c".</summary>
    public static SmoltObject CharAt(string text, SmoltObject index)
    {
        double value = index.GetNumber();
        double from = value < 0 ? value + text.Length : value;
        if (from < 0 || from >= text.Length || !index.IsWhole)
            throw new RuntimeError($"String index {index} is out of range (length {text.Length}).")
            {
                Kind = ErrorKinds.Index,
            };

        return new SmoltObject(text[(int)from].ToString());
    }

    /// <summary>"{} and {0:N2} and {name}".format(...): see the method's documentation.</summary>
    private static string Format(string text, SmoltObject[] values)
    {
        System.Text.StringBuilder result = new();
        int next = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '}')
            {
                if (i + 1 < text.Length && text[i + 1] == '}')
                    i++;
                else
                    throw FormatError("A '}' must close a '{', or be doubled as '}}' for a brace.");
                result.Append('}');
                continue;
            }

            if (c != '{')
            {
                result.Append(c);
                continue;
            }

            if (i + 1 < text.Length && text[i + 1] == '{')
            {
                result.Append('{');
                i++;
                continue;
            }

            int close = text.IndexOf('}', i + 1);
            if (close < 0)
                throw FormatError("A '{' has no '}' to close it; write '{{' for a brace.");
            string field = text[(i + 1)..close];
            i = close;

            string? format = null;
            int colon = field.IndexOf(':');
            if (colon >= 0)
            {
                format = field[(colon + 1)..];
                field = field[..colon];
            }

            int? width = null;
            int comma = field.IndexOf(',');
            if (comma >= 0)
            {
                width = int.TryParse(
                    field[(comma + 1)..].Trim(),
                    System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out int w
                )
                    ? w
                    : throw FormatError(
                        $"'{field[(comma + 1)..]}' isn't a width: give a whole number."
                    );
                field = field[..comma];
            }

            field = field.Trim();
            SmoltObject value = FieldValue(field, values, ref next);
            string written = FormatValue(value, format);
            if (width is int pad)
                written = pad < 0 ? written.PadRight(-pad) : written.PadLeft(pad);
            result.Append(written);
        }

        return result.ToString();
    }

    private static SmoltObject FieldValue(string field, SmoltObject[] values, ref int next)
    {
        int index;
        if (field.Length == 0)
            index = next++;
        else if (int.TryParse(field, System.Globalization.NumberStyles.None, null, out int given))
            index = given;
        else
        {
            if (values is not [{ IsMap: true } map])
                throw FormatError(
                    $"{{{field}}} names a key, so give one map to format: \"{{{field}}}\".format({{ {field}: value }})."
                );
            return map.GetMap().Get(new SmoltObject(field));
        }

        return index < values.Length
            ? values[index]
            : throw new RuntimeError(
                values.Length == 0
                    ? $"The format asks for value {index}, but no values were given."
                    : $"The format asks for value {index}, but only {values.Length} {(values.Length == 1 ? "was" : "were")} given (0 to {values.Length - 1})."
            )
            {
                Kind = ErrorKinds.Index,
            };
    }

    private static string FormatValue(SmoltObject value, string? format)
    {
        if (format == null)
            return value.ToString();

        System.Globalization.CultureInfo invariant = System
            .Globalization
            .CultureInfo
            .InvariantCulture;
        try
        {
            // Hexadecimal and binary are formats of whole numbers only, which decimal doesn't have.
            // A whole number within 64 bits as a long, so a negative one shows its two's complement.
            if (value.IsNumber && format is ['X' or 'x' or 'B' or 'b', ..] && value.IsWhole)
                return
                    value.AsBigInteger() is { } whole
                    && (whole < long.MinValue || whole > long.MaxValue)
                    ? whole.ToString(format, invariant)
                    : (
                        value.AsBigInteger() is { } small ? (long)small : (long)value.GetNumber()
                    ).ToString(format, invariant);
            // One too big for a decimal.
            if (value.AsBigInteger() is { } big && value.AsDecimal() == null)
                return big.ToString(format, invariant);
            if (value.IsNumber)
                return value.IsExact
                    ? value.AsDecimal()!.Value.ToString(format, invariant)
                    : value.GetNumber().ToString(format, invariant);
            if (value.AsNative()?.Value is StandardLibrary.Date date)
                return date.Value.ToString(format, invariant);
            if (value.AsNative()?.Value is IFormattable formattable)
                return formattable.ToString(format, invariant);
        }
        catch (FormatException)
        {
            throw FormatError($"'{format}' isn't a format .NET knows for {value.Described}.");
        }

        throw FormatError(
            $"The format ':{format}' needs a number or a date, not {value.Described}."
        );
    }

    private static RuntimeError FormatError(string message) =>
        new(message) { Kind = ErrorKinds.Error };

    private static string Substring(string text, SmoltObject[] arguments)
    {
        (int start, int end) = Native.Range(arguments, text.Length);
        return text[start..end];
    }

    private static IEnumerable<string> Split(string text, string separator) =>
        separator.Length == 0 ? Characters(text) : text.Split(separator);

    /// <summary>
    /// The text's characters, a pair of surrogates (an emoji, say) as one, which is what a for
    /// loop, chars() and split("") go through.
    /// </summary>
    internal static IEnumerable<string> Characters(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && char.IsSurrogatePair(text, i))
                yield return text.Substring(i++, 2);
            else
                yield return text[i].ToString();
        }
    }

    /// <summary>The code point at an index, a pair of surrogates read as one.</summary>
    private static int CodeAt(string text, SmoltObject[] arguments)
    {
        int index = arguments.Length > 0 ? Native.Whole(arguments[0], "index") : 0;
        if (index < 0)
            index += text.Length;
        if (index < 0 || index >= text.Length)
            throw new RuntimeError(
                text.Length == 0
                    ? "code() needs a character, but the string is empty."
                    : $"The index {index} is out of range (0 to {text.Length - 1})."
            )
            {
                Kind = ErrorKinds.Index,
            };

        return char.IsSurrogatePair(text, index) ? char.ConvertToUtf32(text, index) : text[index];
    }

    /// <summary>The text backwards, keeping each surrogate pair in order.</summary>
    private static string Reversed(string text)
    {
        System.Text.StringBuilder reversed = new(text.Length);
        System.Globalization.StringInfo info = new(text);
        for (int i = info.LengthInTextElements - 1; i >= 0; i--)
            reversed.Append(info.SubstringByTextElements(i, 1));
        return reversed.ToString();
    }

    private static string Replace(string text, string old, string replacement) =>
        old.Length == 0
            ? throw new RuntimeError("The text to replace can't be empty.")
            : text.Replace(old, replacement, StringComparison.Ordinal);

    private static string Repeat(Interpreter interpreter, string text, int count)
    {
        if (count < 0)
            throw new RuntimeError("The count can't be negative.");

        interpreter.Reserve(sizeof(char) * (long)text.Length * count);
        return string.Concat(Enumerable.Repeat(text, count));
    }

    private static SmoltObject Strings(IEnumerable<string> values) =>
        new(new SmoltList(values.Select(v => new SmoltObject(v))));
}
