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
}
