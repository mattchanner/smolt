using System.Globalization;

namespace Smolt.Runtime;

/// <summary>
/// Numbers. A number is exact (a decimal) unless something inexact made it, such as Math.sqrt,
/// a double from .NET, or a result outside a decimal's range; then it is a double. Arithmetic on
/// two exact numbers stays exact; anything involving a double is done in doubles.
/// </summary>
/// <remarks>
/// Three forms, told apart by <c>reference</c>: null for an exact whole number below 2^53, held
/// in <c>number</c> (so loops and counters run on double arithmetic, which is exact for them);
/// a boxed decimal for any other exact number; <see cref="DoubleForm"/> for a double in
/// <c>number</c>. An exact whole number below 2^53 is always in the first form, never a decimal,
/// and never -0.
/// </remarks>
public readonly partial struct SmoltObject
{
    /// <summary>Marks a number that is a double rather than exact.</summary>
    private static readonly object DoubleForm = new();

    /// <summary>2^53: whole numbers below it are exact as doubles.</summary>
    private const double WholeLimit = 9007199254740992;

    /// <summary>Results smaller than this from a rounded decimal operation are redone as doubles.</summary>
    private const decimal Tiny = 0.000000000001m;

    private const decimal WholeLimitDecimal = 9007199254740992m;

    private static readonly SmoltObject One = new(1);

    /// <summary>A double: inexact, as .NET doubles are.</summary>
    public SmoltObject(double num)
        : this(SmoltType.Num, num, DoubleForm) { }

    /// <summary>An exact number.</summary>
    public SmoltObject(decimal value)
    {
        SmoltType = SmoltType.Num;
        if (
            value == decimal.Truncate(value)
            && value > -WholeLimitDecimal
            && value < WholeLimitDecimal
        )
            number = (long)value;
        else
            reference = value;
    }

    /// <summary>An exact whole number.</summary>
    public SmoltObject(long value)
    {
        SmoltType = SmoltType.Num;
        if (value > -WholeLimit && value < WholeLimit)
            number = value;
        else
            reference = (decimal)value;
    }

    /// <summary>An exact whole number.</summary>
    public SmoltObject(int value)
        : this(SmoltType.Num, value, null) { }

    /// <summary>An exact whole number from a double known to be whole and below 2^53.</summary>
    private static SmoltObject Whole(double value) => new(SmoltType.Num, value + 0.0, null);

    /// <summary>True for a number that is exact, false for a double (and anything that isn't a number).</summary>
    public bool IsExact => IsNumber && reference != DoubleForm;

    private bool IsSmallWhole => reference == null;

    /// <summary>The number as a double, rounding an exact one if it must.</summary>
    private double DoubleValue => reference is decimal value ? (double)value : number;

    /// <summary>An exact number's value.</summary>
    /// <remarks>Whole numbers go through long: a double converts to decimal with only 15 significant digits.</remarks>
    private decimal ExactValue => reference is decimal value ? value : (long)number;

    /// <summary>The number as a double (an exact one rounded if it must be), or null if it isn't a number.</summary>
    public double? AsNumber() => IsNumber ? DoubleValue : null;

    /// <summary>The number as a double, rounding an exact one if it must.</summary>
    public double GetNumber() => IsNumber ? DoubleValue : throw TypeError("a number");

    /// <summary>An exact number's value, or null for a double or anything that isn't a number.</summary>
    public decimal? AsDecimal() => IsExact ? ExactValue : null;

    /// <summary>
    /// A number from text such as "19.99" or "1e3": exact when a decimal holds it as well as a
    /// double would, otherwise a double. Null if the text isn't a number.
    /// </summary>
    public static SmoltObject? ParseNumber(ReadOnlySpan<char> text)
    {
        if (
            !double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double asDouble
            )
        )
            return null;

        return
            decimal.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out decimal exact
            )
            && (double)exact == asDouble
            ? new SmoltObject(exact)
            : new SmoltObject(asDouble);
    }

    private string NumberText() =>
        reference switch
        {
            null => ((long)number).ToString(CultureInfo.InvariantCulture),
            decimal value => value.ToString("G29", CultureInfo.InvariantCulture),
            _ => number.ToString(CultureInfo.InvariantCulture),
        };

    // Arithmetic. Each takes two numbers.

    internal static SmoltObject Add(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole)
        {
            double sum = left.number + right.number;
            return sum is > -WholeLimit and < WholeLimit
                ? Whole(sum)
                : new SmoltObject((decimal)(long)left.number + (long)right.number);
        }

        if (left.IsExact && right.IsExact)
        {
            try
            {
                return new SmoltObject(left.ExactValue + right.ExactValue);
            }
            catch (OverflowException) { }
        }

        return new SmoltObject(left.DoubleValue + right.DoubleValue);
    }

    internal static SmoltObject Subtract(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole)
        {
            double difference = left.number - right.number;
            return difference is > -WholeLimit and < WholeLimit
                ? Whole(difference)
                : new SmoltObject((decimal)(long)left.number - (long)right.number);
        }

        if (left.IsExact && right.IsExact)
        {
            try
            {
                return new SmoltObject(left.ExactValue - right.ExactValue);
            }
            catch (OverflowException) { }
        }

        return new SmoltObject(left.DoubleValue - right.DoubleValue);
    }

    internal static SmoltObject Multiply(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole)
        {
            // Below 2^53 the double product is the exact one.
            double product = left.number * right.number;
            if (product is > -WholeLimit and < WholeLimit)
                return Whole(product);
        }

        if (left.IsExact && right.IsExact)
        {
            decimal a = left.ExactValue,
                b = right.ExactValue;
            try
            {
                decimal product = a * b;
                // A decimal keeps 28 decimal places: a product of numbers with more between them is
                // rounded, which loses most of its digits when it is tiny.
                bool rounded = a.Scale + b.Scale > 28;
                if (
                    !rounded
                    || product == 0 && a == 0
                    || product == 0 && b == 0
                    || Math.Abs(product) >= Tiny
                )
                    return new SmoltObject(product);
            }
            catch (OverflowException) { }
        }

        return new SmoltObject(left.DoubleValue * right.DoubleValue);
    }

    internal static SmoltObject Divide(SmoltObject left, SmoltObject right)
    {
        if (left.IsExact && right.IsExact && !(right.IsSmallWhole && right.number == 0))
        {
            if (left.IsSmallWhole && right.IsSmallWhole && left.number % right.number == 0)
                return Whole(left.number / right.number);

            decimal a = left.ExactValue,
                b = right.ExactValue;
            try
            {
                decimal quotient = a / b;
                if (Math.Abs(quotient) >= Tiny || a == 0 || quotient * b == a)
                    return new SmoltObject(quotient);
            }
            catch (OverflowException) { }
        }

        // Including division by zero, which gives an infinity or NaN as it always has.
        return new SmoltObject(left.DoubleValue / right.DoubleValue);
    }

    internal static SmoltObject Remainder(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole && right.number != 0)
            return Whole(left.number % right.number);

        if (left.IsExact && right.IsExact && !(right.IsSmallWhole && right.number == 0))
        {
            try
            {
                return new SmoltObject(left.ExactValue % right.ExactValue);
            }
            catch (OverflowException) { }
        }

        return new SmoltObject(left.DoubleValue % right.DoubleValue);
    }

    /// <summary>An exact number to a whole power stays exact, as long as a decimal holds it.</summary>
    internal static SmoltObject Pow(SmoltObject @base, SmoltObject exponent)
    {
        if (
            @base.IsExact
            && exponent.IsSmallWhole
            && Math.Abs(exponent.number) <= int.MaxValue
            && !(@base.IsSmallWhole && @base.number == 0 && exponent.number < 0)
        )
        {
            long remaining = (long)Math.Abs(exponent.number);
            SmoltObject result = One,
                square = @base;
            while (remaining > 0 && result.IsExact && square.IsExact)
            {
                if ((remaining & 1) == 1)
                    result = Multiply(result, square);
                remaining >>= 1;
                if (remaining > 0)
                    square = Multiply(square, square);
            }

            if (result.IsExact && square.IsExact)
            {
                if (exponent.number >= 0)
                    return result;

                SmoltObject inverse = Divide(One, result);
                if (inverse.IsExact)
                    return inverse;
            }
        }

        return new SmoltObject(Math.Pow(@base.DoubleValue, exponent.DoubleValue));
    }

    internal static SmoltObject Negate(SmoltObject value) =>
        value.reference switch
        {
            null => Whole(-value.number),
            decimal exact => new SmoltObject(-exact),
            _ => new SmoltObject(-value.number),
        };

    /// <summary>
    /// The order of two numbers: negative, 0 or positive, or null if either is NaN. Exact numbers are
    /// compared exactly; a double and an exact number are compared as doubles.
    /// </summary>
    internal static int? Order(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole)
            return left.number.CompareTo(right.number);

        if (left.IsExact && right.IsExact)
            return left.ExactValue.CompareTo(right.ExactValue);

        double a = left.DoubleValue,
            b = right.DoubleValue;
        return double.IsNaN(a) || double.IsNaN(b) ? null : a.CompareTo(b);
    }

    /// <summary>A total order for sorting, which puts NaN first.</summary>
    private static int CompareNumbers(SmoltObject left, SmoltObject right) =>
        Order(left, right) ?? left.DoubleValue.CompareTo(right.DoubleValue);

    private static bool NumbersEqual(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole)
            return left.number == right.number;

        return left.IsExact && right.IsExact
            ? left.ExactValue == right.ExactValue
            : left.DoubleValue == right.DoubleValue;
    }

    // The number methods (fixed, round, floor...), for both forms.

    /// <summary>Rounded to that many decimal places, halves away from zero.</summary>
    internal SmoltObject Round(int digits)
    {
        if (IsExact)
            return new SmoltObject(Math.Round(ExactValue, digits, MidpointRounding.AwayFromZero));

        return new SmoltObject(Math.Round(number, digits, MidpointRounding.AwayFromZero));
    }

    /// <summary>The number with exactly that many decimal places, as text.</summary>
    internal string Fixed(int digits) =>
        IsExact
            ? Math.Round(ExactValue, digits, MidpointRounding.AwayFromZero)
                .ToString("F" + digits, CultureInfo.InvariantCulture)
            : Math.Round(number, digits, MidpointRounding.AwayFromZero)
                .ToString("F" + digits, CultureInfo.InvariantCulture);

    internal SmoltObject Floor() =>
        reference switch
        {
            null => this,
            decimal exact => new SmoltObject(decimal.Floor(exact)),
            _ => new SmoltObject(Math.Floor(number)),
        };

    internal SmoltObject Ceiling() =>
        reference switch
        {
            null => this,
            decimal exact => new SmoltObject(decimal.Ceiling(exact)),
            _ => new SmoltObject(Math.Ceiling(number)),
        };

    internal SmoltObject Truncate() =>
        reference switch
        {
            null => this,
            decimal exact => new SmoltObject(decimal.Truncate(exact)),
            _ => new SmoltObject(Math.Truncate(number)),
        };

    internal SmoltObject Abs() =>
        reference switch
        {
            null => number < 0 ? Whole(-number) : this,
            decimal exact => new SmoltObject(Math.Abs(exact)),
            _ => new SmoltObject(Math.Abs(number)),
        };

    internal bool IsWhole =>
        reference switch
        {
            null => true,
            decimal exact => exact == decimal.Truncate(exact),
            _ => number == Math.Floor(number) && double.IsFinite(number),
        };

    // The bitwise operators, on whole numbers as 64-bit two's complement integers. Results
    // are exact.

    /// <summary>
    /// The number as a 64-bit integer for a bitwise operator, or an error naming the operator.
    /// A number from 2^63 up to 2^64 - 1, such as 0xFFFFFFFFFFFFFFFF, gives its bits as an
    /// unsigned number would.
    /// </summary>
    internal long Bits(string op)
    {
        if (!IsNumber)
            throw new RuntimeError($"'{op}' needs whole numbers, not {Described}.");
        if (IsSmallWhole)
            return (long)number;
        if (reference is decimal exact)
        {
            if (
                exact == decimal.Truncate(exact)
                && exact >= long.MinValue
                && exact <= long.MaxValue
            )
                return (long)exact;
            if (exact == decimal.Truncate(exact) && exact > 0 && exact <= ulong.MaxValue)
                return unchecked((long)(ulong)exact);
        }
        // 2^63 is exactly a double, so this keeps every whole double that fits.
        else if (IsWhole && number >= -9223372036854775808.0 && number < 9223372036854775808.0)
            return (long)number;

        throw new RuntimeError(
            IsWhole
                ? $"'{op}' needs whole numbers that fit in 64 bits, not {NumberText()}."
                : $"'{op}' needs whole numbers, not {NumberText()}."
        );
    }

    internal static SmoltObject BitAnd(SmoltObject left, SmoltObject right) =>
        new(left.Bits("&") & right.Bits("&"));

    internal static SmoltObject BitOr(SmoltObject left, SmoltObject right) =>
        new(left.Bits("|") | right.Bits("|"));

    internal static SmoltObject BitXor(SmoltObject left, SmoltObject right) =>
        new(left.Bits("~") ^ right.Bits("~"));

    internal static SmoltObject BitNot(SmoltObject value) => new(~value.Bits("~"));

    /// <summary>x &lt;&lt; n: x times 2^n, an error when that doesn't fit in 64 bits.</summary>
    internal static SmoltObject ShiftLeft(SmoltObject value, SmoltObject count)
    {
        long x = value.Bits("<<"),
            n = ShiftCount(count, "<<");
        if (x == 0)
            return new SmoltObject(0);
        if (n >= 64 || (x << (int)n) >> (int)n != x)
            throw new RuntimeError("The result of '<<' doesn't fit in 64 bits.");
        return new SmoltObject(x << (int)n);
    }

    /// <summary>x >> n: x divided by 2^n, rounding down (so the sign is kept).</summary>
    internal static SmoltObject ShiftRight(SmoltObject value, SmoltObject count)
    {
        long x = value.Bits(">>"),
            n = ShiftCount(count, ">>");
        return new SmoltObject(n >= 64 ? (x < 0 ? -1 : 0) : x >> (int)n);
    }

    private static long ShiftCount(SmoltObject count, string op)
    {
        long n = count.Bits(op);
        return n >= 0 ? n : throw new RuntimeError($"'{op}' can't shift by a negative count, {n}.");
    }
}
