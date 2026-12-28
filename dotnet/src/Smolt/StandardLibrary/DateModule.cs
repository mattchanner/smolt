using System.Globalization;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Date")]
[Doc(
    """
    Dates and times. Each function returns a Date, which can be read (date.year, date.dayOfWeek),
    formatted (date.format("yyyy-MM-dd")), moved (date.addDays(1)) and compared (a.secondsUntil(b)).
    Dates are in UTC unless they come from Date.local(), Date.today() or a text with an offset.
    """
)]
public static class DateModule
{
    [Doc("The time now, in UTC.")]
    public static Date Now(IScriptContext script) => new(script.Time.GetUtcNow());

    [Doc("The time now, in this computer's time zone.")]
    public static Date Local(IScriptContext script) => new(script.Time.GetLocalNow());

    [Doc("Midnight at the start of today, in this computer's time zone.")]
    public static Date Today(IScriptContext script)
    {
        DateTimeOffset now = script.Time.GetLocalNow();
        DateTime midnight = now.Date;
        return new(new DateTimeOffset(midnight, script.Time.LocalTimeZone.GetUtcOffset(midnight)));
    }

    [Doc(
        "The date and time given, in UTC or in a time zone such as \"Europe/London\". Months count from 1 (January) and days from 1."
    )]
    public static Date Of(
        int year,
        int month,
        int day,
        int hour = 0,
        int minute = 0,
        int second = 0,
        string? zone = null
    )
    {
        TimeZoneInfo? at = zone == null ? null : Zones.Find(zone);
        try
        {
            DateTime time = new(year, month, day, hour, minute, second);
            return at == null
                ? new Date(new DateTimeOffset(time, TimeSpan.Zero))
                : Zones.At(time, at);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ScriptError(
                $"There is no date {year}-{month}-{day} {hour}:{minute}:{second}."
            );
        }
    }

    [Doc(
        "Reads a date from text, such as \"2026-12-10\", \"2026-12-10T14:30:00Z\" or \"10 Dec 2026 14:30\". Without an offset the time is taken as UTC, or as in the time zone given."
    )]
    public static Date Parse(string text, string? zone = null)
    {
        if (zone == null)
            return new Date(Read(text, DateTimeStyles.AssumeUniversal));

        // An offset in the text says when it is; without one it is a time on the zone's clocks.
        TimeZoneInfo at = Zones.Find(zone);
        DateTime wall = ReadWall(text, out bool hasOffset);
        return hasOffset
            ? new Date(Read(text, DateTimeStyles.AssumeUniversal), at)
            : Zones.At(wall, at);
    }

    /// <summary>The time as written, and whether the text gave an offset with it.</summary>
    private static DateTime ReadWall(string text, out bool hasOffset)
    {
        Read(text, DateTimeStyles.None);
        DateTime read = DateTime.Parse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind
        );
        // Text without an offset is the only kind that reads as no particular zone's time.
        hasOffset = read.Kind != DateTimeKind.Unspecified;
        return read;
    }

    private static DateTimeOffset Read(string text, DateTimeStyles styles) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            styles,
            out DateTimeOffset value
        )
            ? value
            : throw new ScriptError(
                $"\"{text}\" isn't a date that can be read. Try \"2026-12-10\" or \"2026-12-10T14:30:00Z\"."
            );

    [Doc(
        "The date a number of seconds after 1 January 1970 (UTC), as clock() and date.timestamp give."
    )]
    public static Date FromTimestamp(double seconds) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(seconds));
}

/// <summary>Time zones by name, and the moments their clocks show a time.</summary>
internal static class Zones
{
    public static TimeZoneInfo Find(string name)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(name);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ScriptError(
                $"There is no time zone \"{name}\". Use a name such as \"Europe/London\" or \"America/New_York\"."
            );
        }
    }

    /// <summary>
    /// When a zone's clocks show a time. As they go back it is shown twice, and this is the first;
    /// a time they skip as they go forward is as far after the change as it was meant to be.
    /// </summary>
    public static Date At(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        TimeSpan offset = zone.IsAmbiguousTime(wall)
            ? zone.GetAmbiguousTimeOffsets(wall).Max()
            : zone.GetUtcOffset(wall);
        return new Date(new DateTimeOffset(wall, offset), zone);
    }
}

/// <summary>A date and time with its offset from UTC. Never changes: the add methods return a new one.</summary>
/// <remarks>
/// In a time zone (<paramref name="zone"/>), adding days or months keeps the clock's time, and
/// adding hours or less counts real time, with the offset following the zone's clocks.
/// </remarks>
[Doc("A date and time. It never changes: the add methods return a new Date.")]
public sealed class Date(DateTimeOffset value, TimeZoneInfo? zone = null)
{
    internal DateTimeOffset Value { get; } =
        zone == null ? value : TimeZoneInfo.ConvertTime(value, zone);

    /// <summary>This date some real time later, in its zone.</summary>
    internal Date Later(TimeSpan time) => new(Value.Add(time), zone);

    private Date OnClock(DateTimeOffset moved) =>
        zone == null ? new Date(moved) : Zones.At(moved.DateTime, zone);

    [Doc("The time zone inZone put the date in, such as \"Europe/London\", or nil.")]
    public string? Zone => zone?.Id;

    [Doc("The year, such as 2026.")]
    public int Year => Value.Year;

    [Doc("The month, from 1 (January) to 12.")]
    public int Month => Value.Month;

    [Doc("The day of the month, from 1.")]
    public int Day => Value.Day;

    [Doc("The hour, from 0 to 23.")]
    public int Hour => Value.Hour;

    [Doc("The minute, from 0 to 59.")]
    public int Minute => Value.Minute;

    [Doc("The second, from 0 to 59.")]
    public int Second => Value.Second;

    [Doc("The day's name in English, such as \"Monday\".")]
    public string DayOfWeek => Value.DayOfWeek.ToString();

    [Doc("Seconds since 1 January 1970 (UTC), with a fractional part, as clock() gives.")]
    public double Timestamp => (Value - DateTimeOffset.UnixEpoch).TotalSeconds;

    [Doc(
        "The date as text in a .NET format, such as \"yyyy-MM-dd\", \"dd MMM yyyy HH:mm\" or \"dddd\"."
    )]
    public string Format(string pattern)
    {
        try
        {
            return Value.ToString(pattern, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw new ScriptError($"\"{pattern}\" isn't a date format. Try \"yyyy-MM-dd HH:mm\".");
        }
    }

    [Doc(
        "The date as ISO 8601 text, such as \"2026-12-10T14:30:00Z\", which Date.parse reads back."
    )]
    public string Iso() =>
        Value.Offset == TimeSpan.Zero
            ? Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            : Value.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    [Doc("Returns the date that many days later; a negative number goes back.")]
    public Date AddDays(double days) => OnClock(Value.AddDays(days));

    [Doc("Returns the date that many hours later; a negative number goes back.")]
    public Date AddHours(double hours) => new(Value.AddHours(hours), zone);

    [Doc("Returns the date that many minutes later; a negative number goes back.")]
    public Date AddMinutes(double minutes) => new(Value.AddMinutes(minutes), zone);

    [Doc("Returns the date that many seconds later; a negative number goes back.")]
    public Date AddSeconds(double seconds) => new(Value.AddSeconds(seconds), zone);

    [Doc(
        "Returns the date that many months later, on the same day or the last day of a shorter month."
    )]
    public Date AddMonths(int months) => OnClock(Value.AddMonths(months));

    [Doc("The number of seconds from this date to the other: negative when the other is earlier.")]
    public double SecondsUntil(Date other) => (other.Value - Value).TotalSeconds;

    [Doc(
        "The number of days from this date to the other, with a fractional part: negative when the other is earlier."
    )]
    public double DaysUntil(Date other) => (other.Value - Value).TotalDays;

    [Doc("True if this date is earlier than the other.")]
    public bool IsBefore(Date other) => Value < other.Value;

    [Doc("True if this date is later than the other.")]
    public bool IsAfter(Date other) => Value > other.Value;

    [Doc("True if both are the same moment, whatever their time zones.")]
    public bool IsSame(Date other) => Value == other.Value;

    [Doc(
        "The same moment as clocks in a time zone show it: date.inZone(\"America/New_York\"). Days and months added to it keep the clock's time when the clocks change."
    )]
    public Date InZone(string zone) => new(Value, Zones.Find(zone));

    [Doc("The same moment in UTC.")]
    public Date Utc() => new(Value.ToUniversalTime());

    public override string ToString() => Iso();

    /// <summary>The same moment, whatever the time zones, so == on dates is isSame.</summary>
    public override bool Equals(object? obj) => obj is Date other && Value == other.Value;

    public override int GetHashCode() => Value.UtcTicks.GetHashCode();
}
