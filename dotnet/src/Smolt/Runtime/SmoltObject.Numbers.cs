using System.Globalization;
using System.Numerics;

namespace Smolt.Runtime;

/// <summary>
/// Numbers. A number is exact (a decimal) unless something inexact made it, such as Math.sqrt,
/// a double from .NET, or a result outside a decimal's range; then it is a double. Arithmetic on
/// two exact numbers stays exact; anything involving a double is done in doubles.
/// </summary>
/// <remarks>
/// Four forms, told apart by <c>reference</c>: null for an exact whole number below 2^53, held
/// in <c>number</c> (so loops and counters run on double arithmetic, which is exact for them);
/// a boxed decimal for any other exact number a decimal holds; a boxed <see cref="BigInteger"/>
/// for an exact whole number too big for a decimal; <see cref="DoubleForm"/> for a double in
/// <c>number</c>. Each exact number has one form: a whole number below 2^53 is always in the
/// first (never -0), and a BigInteger is always beyond a decimal's range.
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

    private static readonly BigInteger DecimalLimit = new(decimal.MaxValue);

    /// <summary>
    /// The most bits a whole power may have: past it '**' is an error rather than a wait of
    /// minutes. About 1.26 million digits.
    /// </summary>
    internal const long MaxPowerBits = 1 << 22;

    private static readonly SmoltObject One = new(1);

    [ThreadStatic]
    private static bool doublesOnly;

    /// <summary>
    /// Set while a SmoltLang with <see cref="NumberMode.Double"/> runs script code on this thread:
    /// arithmetic on exact numbers is done in doubles. Read only once operands are known to be
    /// exact, so double arithmetic never pays for it.
    /// </summary>
    internal static bool DoublesOnly
    {
        get => doublesOnly;
        set => doublesOnly = value;
    }

    /// <summary>The number as a double; itself if it is one already, or isn't a number.</summary>
    internal SmoltObject AsDoubleForm() => IsExact ? new SmoltObject(DoubleValue) : this;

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

    /// <summary>An exact whole number of any size.</summary>
    public SmoltObject(BigInteger value)
    {
        SmoltType = SmoltType.Num;
        if (value > -WholeLimitBig && value < WholeLimitBig)
            number = (long)value;
        else if (BigInteger.Abs(value) <= DecimalLimit)
            reference = (decimal)value;
        else
            reference = value;
    }

    private static readonly BigInteger WholeLimitBig = new(WholeLimit);

    /// <summary>An exact whole number.</summary>
    public SmoltObject(int value)
        : this(SmoltType.Num, value, null) { }

    /// <summary>An exact whole number from a double known to be whole and below 2^53.</summary>
    private static SmoltObject Whole(double value) => new(SmoltType.Num, value + 0.0, null);

    /// <summary>True for a number that is exact, false for a double (and anything that isn't a number).</summary>
    public bool IsExact => IsNumber && reference != DoubleForm;

    internal bool IsSmallWhole => reference == null;

    /// <summary>An exact whole number too big for a decimal.</summary>
    private bool IsBig => reference is BigInteger;

    /// <summary>The number as a double, rounding an exact one if it must (a huge one to an infinity).</summary>
    private double DoubleValue =>
        reference switch
        {
            decimal value => (double)value,
            BigInteger big => (double)big,
            _ => number,
        };

    /// <summary>An exact number's value; an OverflowException for one too big for a decimal.</summary>
    /// <remarks>Whole numbers go through long: a double converts to decimal with only 15 significant digits.</remarks>
    private decimal ExactValue =>
        reference switch
        {
            decimal value => value,
            BigInteger => throw new OverflowException(),
            _ => (long)number,
        };

    /// <summary>An exact whole number's value (a decimal is truncated).</summary>
    private BigInteger BigValue =>
        reference switch
        {
            BigInteger big => big,
            decimal value => new BigInteger(value),
            _ => new BigInteger((long)number),
        };

    /// <summary>Whether both are exact whole numbers, which arithmetic can do as BigIntegers.</summary>
    private static bool BothWhole(SmoltObject left, SmoltObject right) =>
        left.IsExact && right.IsExact && left.IsWhole && right.IsWhole;

    /// <summary>The number as a double (an exact one rounded if it must be), or null if it isn't a number.</summary>
    public double? AsNumber() => IsNumber ? DoubleValue : null;

    /// <summary>The number as a double, rounding an exact one if it must.</summary>
    public double GetNumber() => IsNumber ? DoubleValue : throw TypeError("a number");

    /// <summary>An exact number's value, or null for a double or anything that isn't a number.</summary>
    public decimal? AsDecimal() => IsExact && !IsBig ? ExactValue : null;

    /// <summary>An exact whole number's value, of any size; null for anything else.</summary>
    public BigInteger? AsBigInteger() => IsExact && IsWhole ? BigValue : null;

    /// <summary>
    /// A number from text such as "19.99" or "1e3": exact when a decimal holds it as well as a
    /// double would, otherwise a double. Digits alone, with an optional sign, are always exact,
    /// however many. Null if the text isn't a number.
    /// </summary>
    public static SmoltObject? ParseNumber(ReadOnlySpan<char> text)
    {
        SmoltObject? parsed = ParseExactNumber(text);
        return DoublesOnly ? parsed?.AsDoubleForm() : parsed;
    }

    /// <summary>
    /// <see cref="ParseNumber"/> whatever the number mode: the scanner reads literals with it, so a
    /// compiled script (cached for imports) doesn't depend on the mode of the run that parsed it.
    /// </summary>
    internal static SmoltObject? ParseExactNumber(ReadOnlySpan<char> text)
    {
        if (IsWholeText(text))
            return text.Length <= 18
                // At most 18 digits always fits a long, which is far quicker than a BigInteger.
                ? new SmoltObject(
                    long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                )
                : new SmoltObject(
                    BigInteger.Parse(
                        text,
                        NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture
                    )
                );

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

    private static bool IsWholeText(ReadOnlySpan<char> text)
    {
        if (text is ['-' or '+', .. var rest])
            text = rest;
        if (text.IsEmpty)
            return false;
        foreach (char c in text)
            if (c is < '0' or > '9')
                return false;
        return true;
    }

    private string NumberText() =>
        reference switch
        {
            null => ((long)number).ToString(CultureInfo.InvariantCulture),
            decimal value => value.ToString("G29", CultureInfo.InvariantCulture),
            BigInteger big => big.ToString(CultureInfo.InvariantCulture),
            _ => number.ToString(CultureInfo.InvariantCulture),
        };

    // Arithmetic. Each takes two numbers.

    internal static SmoltObject Add(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole && !DoublesOnly)
        {
            double sum = left.number + right.number;
            return sum is > -WholeLimit and < WholeLimit
                ? Whole(sum)
                : new SmoltObject((decimal)(long)left.number + (long)right.number);
        }

        if (left.IsExact && right.IsExact && !DoublesOnly)
        {
            try
            {
                return new SmoltObject(left.ExactValue + right.ExactValue);
            }
            catch (OverflowException) { }

            if (left.IsWhole && right.IsWhole)
                return new SmoltObject(left.BigValue + right.BigValue);
        }

        return new SmoltObject(left.DoubleValue + right.DoubleValue);
    }

    internal static SmoltObject Subtract(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole && !DoublesOnly)
        {
            double difference = left.number - right.number;
            return difference is > -WholeLimit and < WholeLimit
                ? Whole(difference)
                : new SmoltObject((decimal)(long)left.number - (long)right.number);
        }

        if (left.IsExact && right.IsExact && !DoublesOnly)
        {
            try
            {
                return new SmoltObject(left.ExactValue - right.ExactValue);
            }
            catch (OverflowException) { }

            if (left.IsWhole && right.IsWhole)
                return new SmoltObject(left.BigValue - right.BigValue);
        }

        return new SmoltObject(left.DoubleValue - right.DoubleValue);
    }

    internal static SmoltObject Multiply(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole && !DoublesOnly)
        {
            // Below 2^53 the double product is the exact one.
            double product = left.number * right.number;
            if (product is > -WholeLimit and < WholeLimit)
                return Whole(product);
        }

        if (left.IsExact && right.IsExact && !DoublesOnly)
        {
            try
            {
                decimal a = left.ExactValue,
                    b = right.ExactValue;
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

            if (BothWhole(left, right))
                return new SmoltObject(left.BigValue * right.BigValue);
        }

        return new SmoltObject(left.DoubleValue * right.DoubleValue);
    }

    internal static SmoltObject Divide(SmoltObject left, SmoltObject right)
    {
        if (
            left.IsExact
            && right.IsExact
            && !DoublesOnly
            && !(right.IsSmallWhole && right.number == 0)
        )
        {
            if (left.IsSmallWhole && right.IsSmallWhole && left.number % right.number == 0)
                return Whole(left.number / right.number);

            try
            {
                decimal a = left.ExactValue,
                    b = right.ExactValue;
                decimal quotient = a / b;
                if (Math.Abs(quotient) >= Tiny || a == 0 || quotient * b == a)
                    return new SmoltObject(quotient);
            }
            catch (OverflowException) { }

            if (BothWhole(left, right))
            {
                BigInteger whole = BigInteger.DivRem(
                    left.BigValue,
                    right.BigValue,
                    out BigInteger remainder
                );
                if (remainder.IsZero)
                    return new SmoltObject(whole);
            }
        }

        // Including division by zero, which gives an infinity or NaN as it always has.
        return new SmoltObject(left.DoubleValue / right.DoubleValue);
    }

    internal static SmoltObject Remainder(SmoltObject left, SmoltObject right)
    {
        if (left.IsSmallWhole && right.IsSmallWhole && right.number != 0 && !DoublesOnly)
            return Whole(left.number % right.number);

        if (
            left.IsExact
            && right.IsExact
            && !DoublesOnly
            && !(right.IsSmallWhole && right.number == 0)
        )
        {
            try
            {
                return new SmoltObject(left.ExactValue % right.ExactValue);
            }
            catch (OverflowException) { }

            if (BothWhole(left, right))
                return new SmoltObject(BigInteger.Remainder(left.BigValue, right.BigValue));
        }

        return new SmoltObject(left.DoubleValue % right.DoubleValue);
    }

    /// <summary>
    /// An exact number to a whole power stays exact: a whole one however big it gets (up to
    /// <see cref="MaxPowerBits"/>), any other as long as a decimal holds it.
    /// </summary>
    internal static SmoltObject Pow(SmoltObject @base, SmoltObject exponent)
    {
        if (
            @base.IsExact
            && @base.IsWhole
            && exponent.IsExact
            && exponent.IsWhole
            && !DoublesOnly
            && BigInteger.Abs(@base.BigValue) is { IsZero: false, IsOne: false } magnitude
            && (
                exponent.IsBig
                || (double)magnitude.GetBitLength() * Math.Abs(exponent.DoubleValue) > MaxPowerBits
            )
        )
        {
            // A tiny result is near enough as a double; a huge one would take too long to work out.
            if (exponent.Order(Zero) < 0)
                return new SmoltObject(Math.Pow(@base.DoubleValue, exponent.DoubleValue));
            throw new RuntimeError(
                $"The result of the power would be too big: more than {MaxPowerBits} bits."
            );
        }

        if (
            @base.IsExact
            && exponent.IsSmallWhole
            && !DoublesOnly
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

    private static readonly SmoltObject Zero = new(0);

    private int? Order(SmoltObject other) => Order(this, other);

    internal static SmoltObject Negate(SmoltObject value) =>
        value.reference switch
        {
            null => DoublesOnly ? new SmoltObject(-value.number) : Whole(-value.number),
            decimal exact => DoublesOnly
                ? new SmoltObject(-(double)exact)
                : new SmoltObject(-exact),
            BigInteger big => DoublesOnly ? new SmoltObject(-(double)big) : new SmoltObject(-big),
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
        {
            // A BigInteger is further from 0 than any decimal.
            if (left.reference is BigInteger big)
                return right.reference is BigInteger other ? big.CompareTo(other) : big.Sign;
            if (right.reference is BigInteger rightBig)
                return -rightBig.Sign;
            return left.ExactValue.CompareTo(right.ExactValue);
        }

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

        if (!left.IsExact || !right.IsExact)
            return left.DoubleValue == right.DoubleValue;

        // Each exact number has one form, so a BigInteger only equals a BigInteger.
        if (left.IsBig || right.IsBig)
            return left.reference is BigInteger x && right.reference is BigInteger y && x == y;

        return left.IsExact && right.IsExact
            ? left.ExactValue == right.ExactValue
            : left.DoubleValue == right.DoubleValue;
    }

    // The number methods (fixed, round, floor...), for both forms.

    /// <summary>Rounded to that many decimal places, halves away from zero.</summary>
    internal SmoltObject Round(int digits)
    {
        if (IsBig)
            return this;
        if (IsExact)
            return new SmoltObject(Math.Round(ExactValue, digits, MidpointRounding.AwayFromZero));

        return new SmoltObject(Math.Round(number, digits, MidpointRounding.AwayFromZero));
    }

    /// <summary>The number with exactly that many decimal places, as text.</summary>
    internal string Fixed(int digits) =>
        reference is BigInteger big
            ? big.ToString(CultureInfo.InvariantCulture)
                + (digits > 0 ? "." + new string('0', digits) : "")
        : IsExact
            ? Math.Round(ExactValue, digits, MidpointRounding.AwayFromZero)
                .ToString("F" + digits, CultureInfo.InvariantCulture)
        : Math.Round(number, digits, MidpointRounding.AwayFromZero)
            .ToString("F" + digits, CultureInfo.InvariantCulture);

    internal SmoltObject Floor() =>
        reference switch
        {
            null => this,
            decimal exact => new SmoltObject(decimal.Floor(exact)),
            BigInteger => this,
            _ => new SmoltObject(Math.Floor(number)),
        };

    internal SmoltObject Ceiling() =>
        reference switch
        {
            null => this,
            decimal exact => new SmoltObject(decimal.Ceiling(exact)),
            BigInteger => this,
            _ => new SmoltObject(Math.Ceiling(number)),
        };

    internal SmoltObject Truncate() =>
        reference switch
        {
            null => this,
            decimal exact => new SmoltObject(decimal.Truncate(exact)),
            BigInteger => this,
            _ => new SmoltObject(Math.Truncate(number)),
        };

    internal SmoltObject Abs() =>
        reference switch
        {
            null => number < 0 ? Whole(-number) : this,
            decimal exact => new SmoltObject(Math.Abs(exact)),
            BigInteger big => new SmoltObject(BigInteger.Abs(big)),
            _ => new SmoltObject(Math.Abs(number)),
        };

    internal bool IsWhole =>
        reference switch
        {
            null => true,
            decimal exact => exact == decimal.Truncate(exact),
            BigInteger => true,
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
        else if (IsBig) { }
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
