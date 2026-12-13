namespace Smolt.Runtime;

public static partial class Library
{
    // ---- Global functions ----

    public static NativeMethod Str { get; } =
        Method(
            "str",
            "Returns a value's printed form as a string.",
            ResultKind.String,
            (_, _, a) => a[0].IsStr ? a[0] : new SmoltObject(a[0].ToString()),
            "str(value)"
        );

    public static NativeMethod Num { get; } =
        Method(
            "num",
            "Converts a string to a number, or returns nil if it isn't one. Numbers are returned as they are.",
            ResultKind.Number,
            (_, _, a) => ToNumber(a[0]),
            "num(value)"
        );

    public static NativeMethod Type { get; } =
        Method(
            "type",
            "Returns the kind of value as a string: \"number\", \"string\", \"boolean\", \"nil\", \"list\", \"set\", \"map\", \"function\", \"class\", \"instance\", \"module\", \"object\" (a .NET object the host gave) or \"enum\" (a value of a .NET enum).",
            ResultKind.String,
            (_, _, a) => new SmoltObject(a[0].TypeName),
            "type(value)"
        );

    public static NativeMethod Print { get; } =
        Method(
            "print",
            "Prints its values on one line, separated by spaces, then starts a new line. With no values, prints an empty line.",
            ResultKind.Nil,
            (i, _, a) => PrintLine(i, a),
            "print(...values)"
        );

    public static NativeMethod Input { get; } =
        Method(
            "input",
            "Reads a line typed by the user, after showing the prompt. Returns nil if there is no more input.",
            ResultKind.String,
            (i, _, a) => i.ReadLine(a.Length > 0 ? a[0].ToString() : null),
            "input()",
            "input(prompt)"
        );

    public static NativeMethod NewSet { get; } =
        Method(
            "Set",
            "Makes a set: empty, or with the values of a list or set.",
            ResultKind.Set,
            (_, _, a) =>
                new SmoltObject(
                    a.Length == 0 ? new SmoltSet() : new SmoltSet(Native.Items(a[0], "Set"))
                ),
            "Set()",
            "Set(values)"
        );

    public static NativeMethod NewMap { get; } =
        Method(
            "Map",
            "Makes a map: empty, or from a list of [key, value] pairs.",
            ResultKind.Map,
            (_, _, a) =>
                new SmoltObject(a.Length == 0 ? new SmoltMap() : MapFromPairs(a[0].GetList())),
            "Map()",
            "Map(pairs)"
        );

    public static NativeMethod Range { get; } =
        Method(
            "range",
            "Returns a list of whole numbers from start (0 if not given) up to, but not including, end, counting by step (1 if not given). A negative step counts down.",
            ResultKind.List,
            (i, _, a) => NumberRange(i, a),
            "range(end)",
            "range(start, end)",
            "range(start, end, step)"
        );

    public static NativeMethod Help { get; } =
        Method(
            "help",
            "Prints what a value is and what it has: a module's functions and values, a class's methods, an instance's fields, a function's parameters, each with its documentation. With no value, lists the built-in modules and functions.",
            ResultKind.Nil,
            (i, _, a) =>
                WriteLines(
                    i,
                    a.Length == 0
                        ? HelpText.Overview(i.Natives)
                        : HelpText.Describe(a[0], i.Natives)
                ),
            "help()",
            "help(value)"
        );

    public static NativeMethod Dir { get; } =
        Method(
            "dir",
            "Returns the names you can write after 'value.', in order: a module's functions and values, an instance's fields and methods, a class's static methods, a string's or list's methods. With no value, returns the names of the global variables.",
            ResultKind.List,
            (i, _, a) =>
                new SmoltObject(
                    (
                        a.Length == 0
                            ? i
                                .CurrentGlobals.Names.Order(StringComparer.OrdinalIgnoreCase)
                                .ToList()
                            : HelpText.Names(a[0])
                    )
                        .Select(name => new SmoltObject(name))
                        .ToList()
                ),
            "dir()",
            "dir(value)"
        );

    public static NativeMethod Assert { get; } =
        Method(
            "assert",
            "Stops with the error \"Assertion failed\" when the condition is false or nil, followed by the message if one is given. Does nothing otherwise.",
            ResultKind.Nil,
            (_, _, a) =>
                a[0].IsTruthy()
                    ? SmoltObject.Nil
                    : throw new RuntimeError(
                        a.Length > 1
                            ? $"Assertion failed: {(a[1].IsStr ? a[1].GetString() : a[1].ToString())}"
                            : "Assertion failed."
                    ),
            "assert(condition)",
            "assert(condition, message)"
        );

    private static SmoltObject PrintLine(Interpreter interpreter, SmoltObject[] values)
    {
        // As the print statement wrote it: each value's printed form, strings without quotes.
        interpreter.Output.WriteLine(
            values.Length == 1
                ? values[0].ToString()
                : string.Join(" ", values.Select(v => v.ToString()))
        );
        return SmoltObject.Nil;
    }

    private static SmoltObject WriteLines(Interpreter interpreter, IEnumerable<string> lines)
    {
        foreach (string line in lines)
            interpreter.Output.WriteLine(line);

        return SmoltObject.Nil;
    }

    private static SmoltObject NumberRange(Interpreter interpreter, SmoltObject[] arguments)
    {
        SmoltObject start = arguments.Length > 1 ? NumberArgument(arguments[0]) : Zero;
        SmoltObject end = NumberArgument(arguments[arguments.Length > 1 ? 1 : 0]);
        SmoltObject step = arguments.Length > 2 ? NumberArgument(arguments[2]) : One;
        if (step == Zero)
            throw new RuntimeError("The step of a range can't be 0.");

        bool up = step > Zero;
        if (interpreter.MaxMemory != null)
        {
            double count = Math.Ceiling((end.GetNumber() - start.GetNumber()) / step.GetNumber());
            if (count > 0)
                interpreter.Reserve((long)Math.Min(count * Interpreter.BytesPerItem, 1L << 60));
        }

        List<SmoltObject> numbers = [];
        for (SmoltObject n = start; up ? n < end : n > end; n = SmoltObject.Add(n, step))
            numbers.Add(n);

        return new SmoltObject(new SmoltList(numbers));
    }

    private static readonly SmoltObject Zero = new(0);
    private static readonly SmoltObject One = new(1);

    private static SmoltObject NumberArgument(SmoltObject value) =>
        value.IsNumber
            ? value
            : throw new RuntimeError($"Expected a number but got {value.SmoltType}.");

    private static SmoltObject ToNumber(SmoltObject value)
    {
        if (value.IsNumber)
            return value;

        return value.AsString() is { } text && SmoltObject.ParseNumber(text.Trim()) is { } number
            ? number
            : SmoltObject.Nil;
    }

    private static SmoltMap MapFromPairs(SmoltList pairs)
    {
        SmoltMap map = new();
        foreach (SmoltObject pair in pairs.Items)
        {
            if (pair.AsList() is not { Items.Count: 2 } items)
                throw new RuntimeError(
                    $"Map(pairs) expects [key, value] pairs but got {pair.Repr()}."
                );

            map.Set(items.Items[0], items.Items[1]);
        }

        return map;
    }
}
