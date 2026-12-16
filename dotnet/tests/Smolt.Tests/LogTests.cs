using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>The Log module, and <see cref="SmoltLang.Log"/> handing its messages to the host.</summary>
public class LogTests
{
    [Fact]
    public void Messages_go_to_the_host_with_their_level_and_fields()
    {
        List<ScriptLogEntry> entries = [];
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null) { Log = entries.Add };

        smolt.Run(
            """
            Log.debug("starting")
            Log.info("placed", { order: "A1", total: 12.5 })
            Log.warn(42)
            Log.error("failed", { lines: [1, 2] })
            """
        );

        Assert.False(smolt.HasError);
        Assert.Equal(
            [
                ScriptLogLevel.Debug,
                ScriptLogLevel.Info,
                ScriptLogLevel.Warning,
                ScriptLogLevel.Error,
            ],
            entries.Select(e => e.Level)
        );
        Assert.Equal(["starting", "placed", "42", "failed"], entries.Select(e => e.Message));
        Assert.Equal("A1", entries[1].Fields["order"]);
        Assert.Equal(12.5m, entries[1].Fields["total"]);
        Assert.Equal([1m, 2m], (IEnumerable<object?>)entries[3].Fields["lines"]!);
    }

    [Fact]
    public void Fields_are_copied_when_logged()
    {
        List<ScriptLogEntry> entries = [];
        SmoltLang smolt = new(TextWriter.Null, TextWriter.Null) { Log = entries.Add };

        smolt.Run(
            """
            let fields = { n: 1 }
            Log.info("x", fields)
            fields.n = 2
            """
        );

        Assert.Equal(1m, entries[0].Fields["n"]);
    }

    [Fact]
    public void Without_a_host_logger_messages_go_to_the_error_writer()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(TextWriter.Null, errors);

        smolt.Run("Log.warn(\"stock is low\", { sku: \"A1\", left: 2 })");

        Assert.Equal("warn: stock is low sku=A1 left=2", errors.ToString().Trim());
    }

    [Fact]
    public void A_null_logger_drops_messages()
    {
        StringWriter errors = new();
        SmoltLang smolt = new(TextWriter.Null, errors) { Log = null };

        smolt.Run("Log.error(\"gone\")");

        Assert.Equal("", errors.ToString());
    }

    [Fact]
    public void Log_is_safe_for_untrusted_scripts()
    {
        Assert.Contains("Log", Builtins.Safe);
    }
}
