using System.Globalization;

namespace Smolt.Runtime;

public static partial class Library
{
    public static NativeType Random { get; } = new("Random", "Random numbers. Random.seed(n) makes them repeat from run to run.",
    [
        Method("next", "Returns a random number from 0 up to, but not including, 1.", ResultKind.Number,
            (i, _, _) => new SmoltObject(i.Random.NextDouble()), "next()"),
        Method("between", "Returns a random whole number from min to max, including both.", ResultKind.Number,
            (i, _, a) => new SmoltObject(Between(i, Native.Whole(a[0], "min"), Native.Whole(a[1], "max"))), "between(min, max)"),
        Method("choice", "Returns a random item from a list.", ResultKind.Unknown,
            (i, _, a) => Choice(i, a[0].GetList()), "choice(list)"),
        Method("shuffle", "Shuffles a list in place and returns it.", ResultKind.List,
            (i, _, a) => { Shuffle(i, a[0].GetList()); return a[0]; }, "shuffle(list)"),
        Method("seed", "Restarts the random numbers from a seed, so the same seed gives the same numbers.", ResultKind.Nil,
            (i, _, a) => { i.Random = new System.Random(Native.Whole(a[0], "seed")); return SmoltObject.Nil; }, "seed(n)")
    ]);

    public static NativeType File { get; } = new("File", "Reading and writing text files. Relative paths start from the script's folder.",
    [
        Method("read", "Returns the whole file as a string.", ResultKind.String,
            (i, _, a) => new SmoltObject(Io(i, a[0], "read", System.IO.File.ReadAllText)), "read(path)"),
        Method("lines", "Returns the file's lines as a list of strings.", ResultKind.List,
            (i, _, a) => Strings(Io(i, a[0], "read", System.IO.File.ReadAllLines)), "lines(path)"),
        Method("write", "Writes text to a file, replacing anything already there.", ResultKind.Nil,
            (i, _, a) => Write(i, a, System.IO.File.WriteAllText), "write(path, text)"),
        Method("append", "Adds text to the end of a file, creating it if needed.", ResultKind.Nil,
            (i, _, a) => Write(i, a, System.IO.File.AppendAllText), "append(path, text)"),
        Method("exists", "Returns true if the file exists.", ResultKind.Bool,
            (i, _, a) => Bool(System.IO.File.Exists(i.ResolvePath(a[0].GetString()))), "exists(path)")
    ]);

    private static int Between(Interpreter interpreter, int min, int max)
    {
        if (max < min)
            throw new RuntimeError($"The max {max} is less than the min {min}.");

        return (int)interpreter.Random.NextInt64(min, (long)max + 1);
    }

    private static SmoltObject Choice(Interpreter interpreter, SmoltList list) =>
        list.Items.Count == 0
            ? throw new RuntimeError("Can't choose from an empty list.")
            : list.Items[interpreter.Random.Next(list.Items.Count)];

    private static void Shuffle(Interpreter interpreter, SmoltList list)
    {
        List<SmoltObject> items = list.Items;
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = interpreter.Random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private static T Io<T>(Interpreter interpreter, SmoltObject path, string verb, Func<string, T> action)
    {
        string name = path.GetString();
        try
        {
            return action(interpreter.ResolvePath(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new RuntimeError($"Can't {verb} '{name}': {e.Message}");
        }
    }

    private static SmoltObject Write(Interpreter interpreter, SmoltObject[] arguments, Action<string, string> write)
    {
        string text = arguments[1].ToString();
        Io(interpreter, arguments[0], "write", path => { write(path, text); return 0; });
        return SmoltObject.Nil;
    }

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
