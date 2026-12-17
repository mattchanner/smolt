namespace Smolt.Tests;

/// <summary>A host's clock (<see cref="SmoltLang.Time"/>) and random seed (<see cref="SmoltLang.Seed"/>).</summary>
public class HostClockTests
{
    private sealed class FixedTime(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private static readonly TimeZoneInfo PlusTwo = TimeZoneInfo.CreateCustomTimeZone(
        "plus-two",
        TimeSpan.FromHours(2),
        "plus two",
        "plus two"
    );

    // A fresh SmoltLang with the given one's clock and seed, so each call is a run of its own.
    private static string[] Output(SmoltLang settings, string source)
    {
        StringWriter output = new();
        StringWriter errors = new();
        SmoltLang smolt = new(output, errors) { Time = settings.Time, Seed = settings.Seed };
        smolt.Run(source);
        Assert.False(smolt.HasError, errors.ToString());
        return output
            .ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r'))
            .ToArray();
    }

    private static SmoltLang At(DateTimeOffset now) =>
        new(TextWriter.Null, TextWriter.Null) { Time = new FixedTime(now, PlusTwo) };

    [Fact]
    public void Dates_come_from_the_hosts_clock()
    {
        SmoltLang smolt = At(new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero));

        Assert.Equal(
            ["2026-03-01T23:30:00Z", "2026-03-02T01:30:00+02:00", "2026-03-02T00:00:00+02:00"],
            Output(
                smolt,
                """
                print(Date.now().iso())
                print(Date.local().iso())
                print(Date.today().iso())
                """
            )
        );
    }

    [Fact]
    public void Clock_comes_from_the_hosts_clock()
    {
        SmoltLang smolt = At(DateTimeOffset.FromUnixTimeSeconds(1000));

        Assert.Equal(["1000"], Output(smolt, "print(Math.round(clock()))"));
    }

    [Fact]
    public void Sleep_waits_on_the_hosts_clock()
    {
        SmoltLang smolt = At(DateTimeOffset.FromUnixTimeSeconds(1000));

        Assert.Equal(["done"], Output(smolt, "sleep(0.01)\nprint(\"done\")"));
    }

    [Fact]
    public void A_seed_repeats_random_numbers_from_run_to_run()
    {
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null) { Seed = 42 };
        string source = "print([Random.next(), Random.between(1, 100)])";

        Assert.Equal(Output(smolt, source), Output(smolt, source));
    }

    [Fact]
    public void Each_run_of_one_SmoltLang_starts_again_from_the_seed()
    {
        StringWriter output = new();
        SmoltLang smolt = new(output, TextWriter.Null) { Seed = 7 };

        smolt.Run("print(Random.between(1, 1000000))");
        smolt.Run("print(Random.between(1, 1000000))");

        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(lines[0], lines[1]);
    }
}
