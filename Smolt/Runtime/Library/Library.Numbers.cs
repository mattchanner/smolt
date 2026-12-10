using System.Globalization;

namespace Smolt.Runtime;

public static partial class Library
{
    private static double Value(SmoltObject self) => self.GetNumber();

    public static NativeType Number { get; } = new("Number", "A number. Methods return new values: a number never changes.",
    [
        Method("fixed", "Returns the number as a string with exactly that many decimal places, rounding the last: 3.14159.fixed(2) is \"3.14\".", ResultKind.String,
            (_, n, a) => new SmoltObject(Fixed(Value(n), Digits(a[0]))), "fixed(digits)"),
        Method("round", "Returns the number rounded to a whole number, or to that many decimal places. Halves round away from zero.", ResultKind.Number,
            (_, n, a) => new SmoltObject(Math.Round(Value(n), a.Length == 0 ? 0 : Digits(a[0]), MidpointRounding.AwayFromZero)),
            "round()", "round(digits)"),
        Method("floor", "Returns the largest whole number not above it.", ResultKind.Number,
            (_, n, _) => new SmoltObject(Math.Floor(Value(n))), "floor()"),
        Method("ceiling", "Returns the smallest whole number not below it.", ResultKind.Number,
            (_, n, _) => new SmoltObject(Math.Ceiling(Value(n))), "ceiling()"),
        Method("abs", "Returns the number without its sign.", ResultKind.Number,
            (_, n, _) => new SmoltObject(Math.Abs(Value(n))), "abs()"),
        Method("isWhole", "Returns true if the number has no fractional part.", ResultKind.Bool,
            (_, n, _) => Bool(Value(n) == Math.Floor(Value(n)) && double.IsFinite(Value(n))), "isWhole()")
    ]);

    // Rounded first, so halves go away from zero as round() does, not to the nearest even digit.
    private static string Fixed(double value, int digits) =>
        Math.Round(value, digits, MidpointRounding.AwayFromZero).ToString("F" + digits, CultureInfo.InvariantCulture);

    /// <summary>A count of decimal places, from 0 to 15.</summary>
    private static int Digits(SmoltObject value)
    {
        int digits = Native.Whole(value, "number of digits");
        return digits is < 0 or > 15 ? throw new RuntimeError($"The number of digits must be from 0 to 15, not {digits}.") : digits;
    }
}
