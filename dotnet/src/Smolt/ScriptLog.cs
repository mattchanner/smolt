using Smolt.Runtime;

namespace Smolt;

/// <summary>How serious a message a script logged is.</summary>
public enum ScriptLogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

/// <summary>
/// A message a script logged with <c>Log.info(message, fields)</c> and the like, which
/// <see cref="SmoltLang.Log"/> hands to the host.
/// </summary>
/// <param name="Level">The level, from the function called.</param>
/// <param name="Message">The message as print would show it.</param>
/// <param name="Fields">The fields, converted as a module function's map argument is: numbers as decimal or double, lists and maps as .NET collections.</param>
public sealed record ScriptLogEntry(
    ScriptLogLevel Level,
    string Message,
    IReadOnlyDictionary<string, object?> Fields
)
{
    /// <summary>"warn: stock is low sku=A1 left=2", as the command line writes it.</summary>
    public override string ToString()
    {
        string level = Level switch
        {
            ScriptLogLevel.Debug => "debug",
            ScriptLogLevel.Info => "info",
            ScriptLogLevel.Warning => "warn",
            _ => "error",
        };
        IEnumerable<string> fields = Fields.Select(f => $"{f.Key}={Interop.FromClr(f.Value)}");
        return string.Join(" ", [$"{level}: {Message}", .. fields]);
    }
}
