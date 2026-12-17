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

    [Doc("The date and time given, in UTC. Months count from 1 (January) and days from 1.")]
    public static Date Of(
        int year,
        int month,
        int day,
        int hour = 0,
        int minute = 0,
        int second = 0
    )
    {
        try
        {
            return new Date(
                new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero)
            );
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ScriptError(
                $"There is no date {year}-{month}-{day} {hour}:{minute}:{second}."
            );
        }
    }

    [Doc(
        "Reads a date from text, such as \"2026-12-10\", \"2026-12-10T14:30:00Z\" or \"10 Dec 2026 14:30\". Without an offset the time is taken as UTC."
    )]
    public static Date Parse(string text) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out DateTimeOffset value
        )
            ? new Date(value)
            : throw new ScriptError(
                $"\"{text}\" isn't a date that can be read. Try \"2026-12-10\" or \"2026-12-10T14:30:00Z\"."
            );

    [Doc(
        "The date a number of seconds after 1 January 1970 (UTC), as clock() and date.timestamp give."
    )]
    public static Date FromTimestamp(double seconds) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(seconds));
}

/// <summary>A date and time with its offset from UTC. Never changes: the add methods return a new one.</summary>
[Doc("A date and time. It never changes: the add methods return a new Date.")]
public sealed class Date(DateTimeOffset value)
{
    internal DateTimeOffset Value { get; } = value;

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
    public Date AddDays(double days) => new(Value.AddDays(days));

    [Doc("Returns the date that many hours later; a negative number goes back.")]
    public Date AddHours(double hours) => new(Value.AddHours(hours));

    [Doc("Returns the date that many minutes later; a negative number goes back.")]
    public Date AddMinutes(double minutes) => new(Value.AddMinutes(minutes));

    [Doc("Returns the date that many seconds later; a negative number goes back.")]
    public Date AddSeconds(double seconds) => new(Value.AddSeconds(seconds));

    [Doc(
        "Returns the date that many months later, on the same day or the last day of a shorter month."
    )]
    public Date AddMonths(int months) => new(Value.AddMonths(months));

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

    [Doc("The same moment in UTC.")]
    public Date Utc() => new(Value.ToUniversalTime());

    public override string ToString() => Iso();

    /// <summary>The same moment, whatever the time zones, so == on dates is isSame.</summary>
    public override bool Equals(object? obj) => obj is Date other && Value == other.Value;

    public override int GetHashCode() => Value.UtcTicks.GetHashCode();
}
