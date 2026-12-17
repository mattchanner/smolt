using System.Text;
using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("Csv")]
[Doc(
    """
    Reading and writing CSV: rows of fields separated by commas, a field in double quotes when it
    holds a comma, a quote ("" inside) or a line break. Csv.parse(File.read("orders.csv")) gives
    a map per row, keyed by the first row's names.
    """
)]
public static class CsvModule
{
    private static readonly string[] OptionNames = ["header", "separator", "numbers"];

    [Doc(
        """
        Reads CSV text into a list of rows. By default the first row names the columns and each
        row after it is a map from those names to its fields; with header: false each row is a
        list of its fields. Fields are strings, unless numbers: true, which reads a field that is
        a number as one. separator: ";" (or "\t") reads other separators. A row with more fields
        than the header has is an error; one with fewer leaves the rest nil.
        """
    )]
    public static object Parse(string text, IDictionary<string, object?>? options = null)
    {
        Options settings = Read(options, "Csv.parse");
        List<List<string>> rows = Rows(text, settings.Separator);
        if (!settings.Header)
            return List(rows.Select(row => List(row.Select(f => Field(f, settings.Numbers)))));

        if (rows.Count == 0)
            return List([]);

        List<string> names = rows[0];
        List<SmoltObject> maps = [];
        for (int r = 1; r < rows.Count; r++)
        {
            List<string> row = rows[r];
            if (row.Count > names.Count)
                throw new ScriptError(
                    $"Row {r + 1} has {row.Count} fields, but the header names {names.Count}."
                );

            SmoltMap map = new();
            for (int i = 0; i < names.Count; i++)
                map.Set(
                    new SmoltObject(names[i]),
                    i < row.Count ? Field(row[i], settings.Numbers) : SmoltObject.Nil
                );
            maps.Add(new SmoltObject(map));
        }

        return List(maps);
    }

    [Doc(
        """
        Writes rows as CSV text, a line each. Rows that are maps get a header row of their keys
        (in the order they first appear) unless header: false; rows that are lists are written as
        they are. Fields are written as print shows them, nil as nothing, and quoted when they
        need it. separator: ";" writes another separator.
        """
    )]
    public static string Stringify(
        IList<object?> rows,
        IDictionary<string, object?>? options = null
    )
    {
        Options settings = Read(options, "Csv.stringify");
        StringBuilder text = new();
        string separator = settings.Separator.ToString();

        if (rows.Count > 0 && rows.All(r => r is IDictionary<string, object?>))
        {
            List<string> names = [];
            foreach (IDictionary<string, object?> row in rows.Cast<IDictionary<string, object?>>())
            foreach (string name in row.Keys)
                if (!names.Contains(name))
                    names.Add(name);

            if (settings.Header)
                Line(text, names, settings.Separator, separator);
            foreach (IDictionary<string, object?> row in rows.Cast<IDictionary<string, object?>>())
                Line(
                    text,
                    names.Select(n => Printed(row.TryGetValue(n, out object? v) ? v : null)),
                    settings.Separator,
                    separator
                );
            return text.ToString();
        }

        for (int r = 0; r < rows.Count; r++)
        {
            if (
                rows[r] is not IEnumerable<object?> fields
                || rows[r] is IDictionary<string, object?>
            )
                throw new ScriptError(
                    $"Each row must be a list or a map, but row {r + 1} is {FileModule.Printed(rows[r])}."
                );
            Line(text, fields.Select(Printed), settings.Separator, separator);
        }

        return text.ToString();
    }

    private sealed record Options(bool Header, char Separator, bool Numbers);

    private static Options Read(IDictionary<string, object?>? options, string function)
    {
        if (options == null)
            return new Options(true, ',', false);

        if (options.Keys.FirstOrDefault(k => !OptionNames.Contains(k)) is { } unknown)
            throw new ScriptError(
                $"{function} has no option \"{unknown}\". The options are {string.Join(", ", OptionNames)}."
            );

        bool header = Flag(options, "header", true);
        bool numbers = Flag(options, "numbers", false);
        char separator = options.TryGetValue("separator", out object? given)
            ? given is string { Length: 1 } one && one[0] is not ('"' or '\r' or '\n')
                ? one[0]
                : throw new ScriptError(
                    $"The separator must be one character other than a quote or a line break, not {FileModule.Printed(given)}."
                )
            : ',';
        return new Options(header, separator, numbers);
    }

    private static bool Flag(IDictionary<string, object?> options, string name, bool otherwise) =>
        !options.TryGetValue(name, out object? value) ? otherwise
        : value is bool flag ? flag
        : throw new ScriptError(
            $"The option {name} must be true or false, not {FileModule.Printed(value)}."
        );

    /// <summary>The rows of CSV text, each a list of its fields, quotes undone. Blank lines are skipped.</summary>
    private static List<List<string>> Rows(string text, char separator)
    {
        List<List<string>> rows = [];
        List<string> row = [];
        StringBuilder field = new();
        bool quoted = false,
            fieldStarted = false;
        int line = 1;

        void EndField()
        {
            row.Add(field.ToString());
            field.Clear();
            fieldStarted = false;
        }

        void EndRow()
        {
            // A line with nothing on it isn't a row.
            if (row.Count > 0 || fieldStarted || field.Length > 0)
            {
                EndField();
                rows.Add(row);
                row = [];
            }
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                        quoted = false;
                }
                else
                {
                    if (c == '\n')
                        line++;
                    field.Append(c);
                }
                continue;
            }

            if (c == '"' && field.Length == 0)
            {
                quoted = true;
                fieldStarted = true;
            }
            else if (c == separator)
            {
                fieldStarted = true;
                EndField();
                fieldStarted = true;
            }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                EndRow();
                line++;
            }
            else
                field.Append(c);
        }

        if (quoted)
            throw new ScriptError(
                $"A quoted field starting before line {line} has no closing quote."
            );
        EndRow();
        return rows;
    }

    private static SmoltObject Field(string text, bool numbers) =>
        numbers && text.Length > 0 && SmoltObject.ParseNumber(text.Trim()) is { } number
            ? number
            : new SmoltObject(text);

    private static SmoltObject List(IEnumerable<SmoltObject> items) =>
        new(new SmoltList(items.ToList()));

    private static string Printed(object? value) => value == null ? "" : FileModule.Printed(value);

    private static void Line(
        StringBuilder text,
        IEnumerable<string> fields,
        char separator,
        string separatorText
    )
    {
        text.Append(string.Join(separatorText, fields.Select(f => Quoted(f, separator))));
        text.Append('\n');
    }

    private static string Quoted(string field, char separator) =>
        field.IndexOfAny([separator, '"', '\n', '\r']) >= 0
            ? "\"" + field.Replace("\"", "\"\"") + "\""
            : field;
}
