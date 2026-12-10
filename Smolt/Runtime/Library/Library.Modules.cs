using System.Globalization;

namespace Smolt.Runtime;

public static partial class Library
{
    // ---- Global functions ----

    public static NativeMethod Str { get; } = Method("str", "Returns a value's printed form as a string.", ResultKind.String,
        (_, _, a) => a[0].IsStr ? a[0] : new SmoltObject(a[0].ToString()), "str(value)");

    public static NativeMethod Num { get; } = Method("num", "Converts a string to a number, or returns nil if it isn't one. Numbers are returned as they are.", ResultKind.Number,
        (_, _, a) => ToNumber(a[0]), "num(value)");

    public static NativeMethod Type { get; } = Method("type",
        "Returns the kind of value as a string: \"number\", \"string\", \"boolean\", \"nil\", \"list\", \"set\", \"map\", \"function\", \"class\", \"instance\" or \"module\".",
        ResultKind.String, (_, _, a) => new SmoltObject(a[0].TypeName), "type(value)");

    public static NativeMethod Input { get; } = Method("input", "Reads a line typed by the user, after showing the prompt. Returns nil if there is no more input.", ResultKind.String,
        (i, _, a) => i.ReadLine(a.Length > 0 ? a[0].ToString() : null), "input()", "input(prompt)");

    public static NativeMethod NewSet { get; } = Method("Set", "Makes a set: empty, or with the values of a list or set.", ResultKind.Set,
        (_, _, a) => new SmoltObject(a.Length == 0 ? new SmoltSet() : new SmoltSet(Native.Items(a[0], "Set"))), "Set()", "Set(values)");

    public static NativeMethod NewMap { get; } = Method("Map", "Makes a map: empty, or from a list of [key, value] pairs.", ResultKind.Map,
        (_, _, a) => new SmoltObject(a.Length == 0 ? new SmoltMap() : MapFromPairs(a[0].GetList())), "Map()", "Map(pairs)");

    public static NativeMethod Range { get; } = Method("range",
        "Returns a list of whole numbers from start (0 if not given) up to, but not including, end, counting by step (1 if not given). A negative step counts down.",
        ResultKind.List, (_, _, a) => NumberRange(a), "range(end)", "range(start, end)", "range(start, end, step)");

    private static SmoltObject NumberRange(SmoltObject[] arguments)
    {
        double start = arguments.Length > 1 ? arguments[0].GetNumber() : 0;
        double end = arguments[arguments.Length > 1 ? 1 : 0].GetNumber();
        double step = arguments.Length > 2 ? arguments[2].GetNumber() : 1;
        if (step == 0)
            throw new RuntimeError("The step of a range can't be 0.");

        List<SmoltObject> numbers = [];
        for (double n = start; step > 0 ? n < end : n > end; n += step)
            numbers.Add(new SmoltObject(n));

        return new SmoltObject(new SmoltList(numbers));
    }

    private static SmoltObject ToNumber(SmoltObject value)
    {
        if (value.IsNumber)
            return value;

        return value.AsString() is { } text
               && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? new SmoltObject(number)
            : SmoltObject.Nil;
    }

    private static SmoltMap MapFromPairs(SmoltList pairs)
    {
        SmoltMap map = new();
        foreach (SmoltObject pair in pairs.Items)
        {
            if (pair.AsList() is not { Items.Count: 2 } items)
                throw new RuntimeError($"Map(pairs) expects [key, value] pairs but got {pair.Repr()}.");

            map.Set(items.Items[0], items.Items[1]);
        }

        return map;
    }
}
