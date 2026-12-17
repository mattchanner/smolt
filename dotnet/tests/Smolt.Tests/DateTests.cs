using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>The Date module and the Date values it returns.</summary>
public class DateTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Print(string expression) =>
        Assert.Single(Run($"let d = Date.of(2026, 12, 10, 14, 30, 5)\nprint({expression})"));

    [Theory]
    [InlineData("d", "2026-12-10T14:30:05Z")]
    [InlineData("d.year", "2026")]
    [InlineData("d.month", "12")]
    [InlineData("d.day", "10")]
    [InlineData("d.hour", "14")]
    [InlineData("d.minute", "30")]
    [InlineData("d.second", "5")]
    [InlineData("d.dayOfWeek", "Thursday")]
    [InlineData("d.format(\"dd MMM yyyy HH:mm\")", "10 Dec 2026 14:30")]
    [InlineData("d.iso()", "2026-12-10T14:30:05Z")]
    [InlineData("d.addDays(30).iso()", "2027-01-09T14:30:05Z")]
    [InlineData("d.addDays(-10).day", "30")]
    [InlineData("d.addHours(10).day", "11")]
    [InlineData("d.addMinutes(30).hour", "15")]
    [InlineData("d.addSeconds(55).minute", "31")]
    [InlineData("Date.of(2026, 1, 31).addMonths(1).day", "28")]
    [InlineData("d.secondsUntil(d.addHours(1))", "3600")]
    [InlineData("d.addDays(1).daysUntil(d)", "-1")]
    [InlineData("d.isBefore(d.addSeconds(1))", "true")]
    [InlineData("d.isAfter(d.addSeconds(1))", "false")]
    [InlineData("Date.parse(\"2026-12-10T15:30:05+01:00\").isSame(d)", "true")]
    [InlineData("Date.parse(\"2026-12-10T15:30:05+01:00\").iso()", "2026-12-10T15:30:05+01:00")]
    [InlineData("Date.parse(\"2026-12-10T15:30:05+01:00\").utc().hour", "14")]
    [InlineData("Date.parse(\"2026-12-25\").iso()", "2026-12-25T00:00:00Z")]
    [InlineData("Date.parse(d.iso()).isSame(d)", "true")]
    [InlineData("Date.fromTimestamp(0)", "1970-01-01T00:00:00Z")]
    [InlineData("Date.fromTimestamp(d.timestamp).isSame(d)", "true")]
    [InlineData("type(d)", "object")]
    public void Dates_can_be_read_formatted_moved_and_compared(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void Now_is_close_to_the_clock()
    {
        Assert.Equal(
            "true",
            Assert.Single(Run("print(Math.abs(Date.now().timestamp - clock()) < 5)"))
        );
    }

    [Fact]
    public void Today_is_midnight()
    {
        Assert.Equal(
            "0 0 0",
            Assert.Single(Run("let t = Date.today()\nprint(\"${t.hour} ${t.minute} ${t.second}\")"))
        );
    }

    [Theory]
    [InlineData("Date.parse(\"not a date\")", "\"not a date\" isn't a date that can be read.")]
    [InlineData("Date.of(2026, 2, 30)", "There is no date 2026-2-30")]
    public void Bad_dates_are_errors(string expression, string message)
    {
        RunResult result = SmoltRunner.RunOnce($"print({expression})");
        Assert.True(result.HasRuntimeError);
        Assert.Contains(message, result.Errors);
    }

    [Fact]
    public void The_editor_completes_the_members_of_a_date()
    {
        LanguageService service = LanguageService.Create("let d = Date.now()\nd.");
        CompletionResult result = service.GetCompletions(2, 3);

        Assert.Contains(result.Items, i => i.Label == "addDays");
        Assert.Contains(result.Items, i => i.Label == "dayOfWeek");
    }

    [Theory]
    [InlineData("d.addHours(2) - d", "7200")]
    [InlineData("d - d.addDays(1)", "-86400")]
    [InlineData("d.addSeconds(1.5) - d", "1.5")]
    [InlineData("(d.addDays(3) - d) / 86400", "3")]
    [InlineData("d + 3600", "2026-12-10T15:30:05Z")]
    [InlineData("d - 60", "2026-12-10T14:29:05Z")]
    [InlineData("d + 0.25 - d", "0.25")]
    [InlineData("d < d.addSeconds(1)", "true")]
    [InlineData("d >= d.addSeconds(1)", "false")]
    [InlineData("d == Date.of(2026, 12, 10, 14, 30, 5)", "true")]
    [InlineData("d == Date.parse(\"2026-12-10T15:30:05+01:00\")", "true")]
    [InlineData("d == d + 1", "false")]
    [InlineData("Set([d, Date.of(2026, 12, 10, 14, 30, 5)]).count", "1")]
    [InlineData("[d + 5, d, d - 5].sort()[0] == d - 5", "true")]
    [InlineData("[d + 5, d].max() == d + 5", "true")]
    public void Dates_subtract_add_seconds_and_compare(string expression, string expected)
    {
        Assert.Equal(expected, Print(expression));
    }

    [Fact]
    public void Compound_assignment_moves_a_date()
    {
        Assert.Equal(
            ["2026-12-10T14:31:05Z"],
            Run(
                """
                let d = Date.of(2026, 12, 10, 14, 30, 5)
                d += 60
                print(d)
                """
            )
        );
    }

    [Theory]
    [InlineData("d + d", "Cannot apply operator '+'")]
    [InlineData("5 - d", "Cannot apply operator '-'")]
    [InlineData("d < 5", "Cannot apply operator '<'")]
    [InlineData("d + 1e300", "is outside the dates a Date can hold")]
    public void Other_date_arithmetic_is_an_error(string expression, string message)
    {
        RunResult result = SmoltRunner.RunOnce(
            $"let d = Date.of(2026, 12, 10)\nprint({expression})"
        );
        Assert.True(result.HasRuntimeError);
        Assert.Contains(message, result.Errors);
    }

    [Fact]
    public void The_editor_knows_what_date_arithmetic_gives()
    {
        LanguageService service = LanguageService.Create(
            "let d = Date.now()\nlet later = d + 60\nlater.\nlet gap = later - d\ngap."
        );

        Assert.Contains(service.GetCompletions(3, 7).Items, i => i.Label == "addDays");
        Assert.DoesNotContain(service.GetCompletions(5, 5).Items, i => i.Label == "addDays");
    }
}
