namespace Smolt.Runtime;

public static partial class Library
{
    // ---- Global functions ----

    public static NativeMethod Str { get; } =
        Method(
            "str",
            "Returns a value's printed form as a string. Given a base from 2 to 36, writes a whole number in it: str(255, 16) is \"ff\" and str(5, 2) is \"101\".",
            ResultKind.String,
            (_, _, a) =>
                a.Length > 1 ? new SmoltObject(InBase(a[0], a[1]))
                : a[0].IsStr ? a[0]
                : new SmoltObject(a[0].ToString()),
            "str(value)",
            "str(number, base)"
        );

    public static NativeMethod Num { get; } =
        Method(
            "num",
            "Converts a string to a number, or returns nil if it isn't one. Numbers are returned as they are. Given a base from 2 to 36, reads a whole number written in it: num(\"ff\", 16) is 255 and num(\"101\", 2) is 5 (a 0x or 0b prefix matching the base is allowed).",
            ResultKind.Number,
            (_, _, a) => a.Length > 1 ? FromBase(a[0], a[1]) : ToNumber(a[0]),
            "num(value)",
            "num(text, base)"
        );

    public static NativeMethod Char { get; } =
        Method(
            "char",
            "Returns the one-character string for a Unicode code point: char(65) is \"A\". The opposite of a string's code().",
            ResultKind.String,
            (_, _, a) => new SmoltObject(CharOf(a[0])),
            "char(code)"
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
                        ? HelpText.OverviewLines(i.Natives)
                        : HelpText.DescribeLines(a[0], i.Natives)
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

    public static NativeMethod Sleep { get; } =
        Method(
            "sleep",
            "Waits that many seconds (0.5 is half a second) before going on. Stopping the script, or its time limit, ends the wait.",
            ResultKind.Nil,
            (i, _, a) =>
            {
                i.Sleep(a[0]);
                return SmoltObject.Nil;
            },
            "sleep(seconds)"
        );

    public static NativeMethod Assert { get; } =
        Method(
            "assert",
            "Stops with the error \"Assertion failed\" when the condition is false or nil, followed by the message if one is given, or for a comparison such as a == b, both values. Does nothing otherwise.",
            ResultKind.Nil,
            (_, _, a) =>
                a[0].IsTruthy()
                    ? SmoltObject.Nil
                    : throw new RuntimeError(
                        a.Length > 1
                            ? $"Assertion failed: {(a[1].IsStr ? a[1].GetString() : a[1].ToString())}"
                            : "Assertion failed."
                    )
                    {
                        Kind = ErrorKinds.Assertion,
                    },
            "assert(condition)",
            "assert(condition, message)"
        );

    public static NativeMethod AssertThrows { get; } =
        Method(
            "assertThrows",
            "Calls a function, which must throw, and returns what it threw, as a catch would receive it: assertThrows(() => parse(\"x\")).message. Stops with the error \"Assertion failed\" (and the message, if one is given) when it throws nothing.",
            ResultKind.Unknown,
            (i, _, a) =>
            {
                if (a[0].AsCallable() is not { MinArity: 0 })
                    throw new RuntimeError(
                        $"assertThrows() needs a function with no parameters, as in assertThrows(() => f(1)), not {a[0].Described}."
                    )
                    {
                        Kind = ErrorKinds.Type,
                    };

                return i.ThrownBy(a[0])
                    ?? throw new RuntimeError(
                        $"Assertion failed: {(a.Length > 1 ? a[1].ToString() : "nothing was thrown.")}"
                    )
                    {
                        Kind = ErrorKinds.Assertion,
                    };
            },
            "assertThrows(function)",
            "assertThrows(function, message)"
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

    private static SmoltObject WriteLines(Interpreter interpreter, IEnumerable<HelpLine> lines)
    {
        foreach (HelpLine line in lines)
            interpreter.Output.WriteLine(
                interpreter.FormatHelp == null ? line.Text : interpreter.FormatHelp(line)
            );

        return SmoltObject.Nil;
    }

    /// <summary>
    /// What a for loop over range(...) goes through: the same numbers range gives, counted as
    /// the loop asks for them when they are ordinary whole numbers, so a long range costs no memory.
    /// </summary>
    internal static IReadOnlyList<SmoltObject> CountedRange(
        Interpreter interpreter,
        SmoltObject[] arguments
    )
    {
        if (!SmoltObject.DoublesOnly && arguments.All(a => a.IsNumber && a.IsSmallWhole))
        {
            long start = arguments.Length > 1 ? (long)arguments[0].GetNumber() : 0;
            long end = (long)arguments[arguments.Length > 1 ? 1 : 0].GetNumber();
            long step = arguments.Length > 2 ? (long)arguments[2].GetNumber() : 1;
            if (step != 0)
            {
                // Rounded up: the last step may stop short of the end.
                long count = (end - start + step - Math.Sign(step)) / step;
                if (count <= int.MaxValue)
                    return new Counting(start, step, (int)Math.Max(count, 0));
            }
        }

        return NumberRange(interpreter, arguments).GetList().Items.ToList();
    }

    private sealed class Counting(long start, long step, int count) : IReadOnlyList<SmoltObject>
    {
        public int Count => count;

        public SmoltObject this[int index] => new(start + index * step);

        public IEnumerator<SmoltObject> GetEnumerator()
        {
            for (int i = 0; i < count; i++)
                yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            GetEnumerator();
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
            : throw new RuntimeError($"Expected a number but got {value.Described}.")
            {
                Kind = ErrorKinds.Type,
            };

    private static SmoltObject ToNumber(SmoltObject value)
    {
        if (value.IsNumber)
            return value;

        return value.AsString() is { } text && SmoltObject.ParseNumber(text.Trim()) is { } number
            ? number
            : SmoltObject.Nil;
    }

    private const string Digits36 = "0123456789abcdefghijklmnopqrstuvwxyz";

    private static int Base(SmoltObject value)
    {
        int radix = Native.Whole(value, "base");
        return radix is >= 2 and <= 36
            ? radix
            : throw new RuntimeError($"The base must be from 2 to 36, not {radix}.");
    }

    /// <summary>str(number, base): a whole number's digits in that base, with a '-' when negative.</summary>
    private static string InBase(SmoltObject value, SmoltObject @base)
    {
        int radix = Base(@base);
        if (!value.IsNumber)
            throw new RuntimeError(
                $"str(number, base) needs a whole number, not {value.Described}."
            );
        if (!value.IsWhole)
            throw new RuntimeError($"str(number, base) needs a whole number, not {value}.");

        System.Numerics.BigInteger n = value.AsBigInteger()
            ?? new System.Numerics.BigInteger(value.GetNumber());
        if (n.IsZero)
            return "0";

        bool negative = n.Sign < 0;
        n = System.Numerics.BigInteger.Abs(n);
        System.Text.StringBuilder digits = new();
        while (!n.IsZero)
        {
            digits.Insert(0, Digits36[(int)(n % radix)]);
            n /= radix;
        }

        return negative ? "-" + digits : digits.ToString();
    }

    /// <summary>num(text, base): the whole number the text writes in that base, or nil.</summary>
    private static SmoltObject FromBase(SmoltObject value, SmoltObject @base)
    {
        int radix = Base(@base);
        if (value.AsString() is not { } written)
            throw new RuntimeError($"num(text, base) needs a string, not {value.Described}.");

        ReadOnlySpan<char> text = written.AsSpan().Trim();
        bool negative = text.StartsWith("-");
        if (negative || text.StartsWith("+"))
            text = text[1..];
        if (
            text.Length > 2
            && text[0] == '0'
            && (radix == 16 && text[1] is 'x' or 'X' || radix == 2 && text[1] is 'b' or 'B')
        )
            text = text[2..];
        if (text.IsEmpty)
            return SmoltObject.Nil;

        System.Numerics.BigInteger n = System.Numerics.BigInteger.Zero;
        foreach (char c in text)
        {
            int digit = Digits36.IndexOf(char.ToLowerInvariant(c));
            if (digit < 0 || digit >= radix)
                return SmoltObject.Nil;
            n = n * radix + digit;
        }

        if (negative)
            n = -n;
        return new SmoltObject(n);
    }

    private static string CharOf(SmoltObject value)
    {
        int code = Native.Whole(value, "code");
        return System.Text.Rune.IsValid(code)
            ? char.ConvertFromUtf32(code)
            : throw new RuntimeError($"{code} isn't a Unicode code point.");
    }

    private static SmoltMap MapFromPairs(SmoltList pairs)
    {
        SmoltMap map = new();
        foreach (SmoltObject pair in pairs.Items)
        {
            if (pair.AsList() is not { Items.Count: 2 } items)
                throw new RuntimeError(
                    $"Map(pairs) expects [key, value] pairs but got {pair.Repr()}."
                )
                {
                    Kind = ErrorKinds.Type,
                };

            map.Set(items.Items[0], items.Items[1]);
        }

        return map;
    }
}
