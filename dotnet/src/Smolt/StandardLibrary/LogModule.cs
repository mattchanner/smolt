using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

[SmoltModule("Log")]
[Doc(
    """
    Messages for the log, at four levels, each with an optional map of fields:
    Log.warn("stock is low", { sku: "A1", left: 2 }). The program running the script decides where
    they go; on the command line they are written to standard error as "warn: stock is low sku=A1 left=2".
    """
)]
public static class LogModule
{
    [Doc("Logs detail that helps when looking into a problem.")]
    public static void Debug(
        IScriptContext script,
        object? message,
        IDictionary<string, object?>? fields = null
    ) => Write(script, ScriptLogLevel.Debug, message, fields);

    [Doc("Logs something that happened as it should.")]
    public static void Info(
        IScriptContext script,
        object? message,
        IDictionary<string, object?>? fields = null
    ) => Write(script, ScriptLogLevel.Info, message, fields);

    [Doc("Logs something unexpected that the script could carry on from.")]
    public static void Warn(
        IScriptContext script,
        object? message,
        IDictionary<string, object?>? fields = null
    ) => Write(script, ScriptLogLevel.Warning, message, fields);

    [Doc("Logs a failure.")]
    public static void Error(
        IScriptContext script,
        object? message,
        IDictionary<string, object?>? fields = null
    ) => Write(script, ScriptLogLevel.Error, message, fields);

    private static void Write(
        IScriptContext script,
        ScriptLogLevel level,
        object? message,
        IDictionary<string, object?>? fields
    )
    {
        if (script is not Interpreter { Log: { } log })
            return;

        // A copy, so the entry doesn't change when the script changes its map afterwards.
        Dictionary<string, object?> copied = fields == null ? [] : new(fields);
        log(new ScriptLogEntry(level, FileModule.Printed(message), copied));
    }
}
