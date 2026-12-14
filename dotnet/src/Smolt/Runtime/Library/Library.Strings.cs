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
                    "length",
                    "Returns the number of characters.",
                    ResultKind.Number,
                    (_, s, _) => new SmoltObject(Text(s).Length),
                    "length()"
                ),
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
                    "substring",
                    "Returns the characters from start up to, but not including, end (or to the end of the string). A negative position counts from the end, and positions past either end stop there: \"hello\".substring(-3) is \"llo\".",
                    ResultKind.String,
                    (_, s, a) => new SmoltObject(Substring(Text(s), a)),
                    "substring(start)",
                    "substring(start, end)"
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
                    "Returns the characters as a list of one-character strings.",
                    ResultKind.List,
                    (_, s, _) => Strings(Text(s).Select(c => c.ToString())),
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

    /// <summary>The character at an index, as a one-character string: "abc"[1] is "b", and "abc"[-1] is "c".</summary>
    public static SmoltObject CharAt(string text, SmoltObject index)
    {
        double value = index.GetNumber();
        double from = value < 0 ? value + text.Length : value;
        if (from < 0 || from >= text.Length || !index.IsWhole)
            throw new RuntimeError($"String index {index} is out of range (length {text.Length}).");

        return new SmoltObject(text[(int)from].ToString());
    }

    private static string Substring(string text, SmoltObject[] arguments)
    {
        (int start, int end) = Native.Range(arguments, text.Length);
        return text[start..end];
    }

    private static IEnumerable<string> Split(string text, string separator) =>
        separator.Length == 0 ? text.Select(c => c.ToString()) : text.Split(separator);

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
            );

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
