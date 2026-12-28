using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>
/// Arithmetic and order on dates: <c>later - earlier</c> is the seconds between them,
/// <c>date + seconds</c> and <c>date - seconds</c> are another date, and dates compare with
/// <c>&lt;</c> and the rest.
/// </summary>
public readonly partial struct SmoltObject
{
    /// <summary>The <see cref="Date"/> this value holds, or null.</summary>
    internal Date? AsDate() => (reference as NativeObject)?.Value as Date;

    /// <summary>The result of + or - when a date is on the left, or null when there isn't one.</summary>
    private static SmoltObject? DateArithmetic(SmoltObject left, SmoltObject right, bool add)
    {
        if (left.AsDate() is not { } date)
            return null;

        if (right.IsNumber)
        {
            double seconds = add ? right.GetNumber() : -right.GetNumber();
            try
            {
                return Interop.FromClr(date.Later(TimeSpan.FromTicks(Ticks(seconds))));
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new RuntimeError(
                    $"The date {date} {(add ? "+" : "-")} {right} is outside the dates a Date can hold."
                );
            }
        }

        if (!add && right.AsDate() is { } other)
            return new SmoltObject(
                (decimal)(date.Value - other.Value).Ticks / TimeSpan.TicksPerSecond
            );

        return null;
    }

    private static long Ticks(double seconds)
    {
        double ticks = Math.Round(seconds * TimeSpan.TicksPerSecond);
        return double.IsFinite(ticks) && Math.Abs(ticks) < long.MaxValue
            ? (long)ticks
            : throw new ArgumentOutOfRangeException(nameof(seconds));
    }

    /// <summary>The order of two dates, or null when either isn't one.</summary>
    private static int? DateOrder(SmoltObject left, SmoltObject right) =>
        left.AsDate() is { } first && right.AsDate() is { } second
            ? first.Value.CompareTo(second.Value)
            : null;
}
