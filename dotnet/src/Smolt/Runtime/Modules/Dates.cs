using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>
/// The host's dates as a script's <see cref="Date"/> and back. A DateOnly is midnight UTC on that
/// day, as Date.of(year, month, day) is; a DateTime is UTC unless its Kind is Local, as text
/// without an offset is for Date.parse; a DateTimeOffset keeps its offset. Going back, a DateOnly
/// is the day the Date shows (in its own offset) and a DateTime the same moment in UTC.
/// </summary>
internal static class Dates
{
    /// <summary>Whether a type is one of the .NET date types that convert to Date.</summary>
    public static bool Is(Type type) =>
        type == typeof(DateOnly) || type == typeof(DateTime) || type == typeof(DateTimeOffset);

    /// <summary>A DateOnly, DateTime or DateTimeOffset as a Date.</summary>
    public static Date From(object value) =>
        new(
            value switch
            {
                DateTimeOffset moment => moment,
                DateTime { Kind: DateTimeKind.Local } local => new DateTimeOffset(local),
                DateTime time => new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)),
                DateOnly day => new DateTimeOffset(
                    day.ToDateTime(TimeOnly.MinValue),
                    TimeSpan.Zero
                ),
                _ => throw new ArgumentException(
                    $"{value.GetType().Name} isn't a date.",
                    nameof(value)
                ),
            }
        );

    /// <summary>A Date as the date type asked for, or null when the type isn't one.</summary>
    public static object? To(Date date, Type type) =>
        type == typeof(DateTimeOffset) ? date.Value
        : type == typeof(DateTime) ? date.Value.UtcDateTime
        : type == typeof(DateOnly) ? DateOnly.FromDateTime(date.Value.DateTime)
        : null;
}
