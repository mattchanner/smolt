namespace Smolt.Runtime;

public static partial class Library
{
    private static SmoltObject Value(SmoltObject self) =>
        self.IsNumber
            ? self
            : throw new RuntimeError($"Expected a number but got {self.Described}.")
            {
                Kind = ErrorKinds.Type,
            };

    public static NativeType Number { get; } =
        new(
            "Number",
            "A number. Methods return new values: a number never changes.",
            [
                Method(
                    "fixed",
                    "Returns the number as a string with exactly that many decimal places, rounding the last: 3.14159.fixed(2) is \"3.14\".",
                    ResultKind.String,
                    (_, n, a) => new SmoltObject(Value(n).Fixed(Digits(a[0]))),
                    "fixed(digits)"
                ),
                Method(
                    "round",
                    "Returns the number rounded to a whole number, or to that many decimal places. Halves round away from zero.",
                    ResultKind.Number,
                    (_, n, a) => Value(n).Round(a.Length == 0 ? 0 : Digits(a[0])),
                    "round()",
                    "round(digits)"
                ),
                Method(
                    "floor",
                    "Returns the largest whole number not above it.",
                    ResultKind.Number,
                    (_, n, _) => Value(n).Floor(),
                    "floor()"
                ),
                Method(
                    "ceiling",
                    "Returns the smallest whole number not below it.",
                    ResultKind.Number,
                    (_, n, _) => Value(n).Ceiling(),
                    "ceiling()"
                ),
                Method(
                    "abs",
                    "Returns the number without its sign.",
                    ResultKind.Number,
                    (_, n, _) => Value(n).Abs(),
                    "abs()"
                ),
                Method(
                    "isWhole",
                    "Returns true if the number has no fractional part.",
                    ResultKind.Bool,
                    (_, n, _) => Bool(Value(n).IsWhole),
                    "isWhole()"
                ),
                Method(
                    "isExact",
                    "Returns true if the number is held exactly, as a decimal; false once something inexact, such as Math.sqrt, has made it a double.",
                    ResultKind.Bool,
                    (_, n, _) => Bool(Value(n).IsExact),
                    "isExact()"
                ),
            ]
        );

    /// <summary>A count of decimal places, from 0 to 15.</summary>
    private static int Digits(SmoltObject value)
    {
        int digits = Native.Whole(value, "number of digits");
        return digits is < 0 or > 15
            ? throw new RuntimeError($"The number of digits must be from 0 to 15, not {digits}.")
            : digits;
    }
}
