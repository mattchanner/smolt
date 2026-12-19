[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Smolt.Tests;

/// <summary>Runs Smolt source and captures program output, error text and diagnostics.</summary>
public sealed class SmoltRunner
{
    private readonly StringWriter output = new();
    private readonly StringWriter errors = new();

    public SmoltRunner(string? input = null)
    {
        // Imports look only beside the script, whatever modules this machine has.
        Smolt = new SmoltLang(output, errors, new StringReader(input ?? ""))
        {
            Locator = new Runtime.ModuleLocator(null, []),
            // Tests send requests to local servers; HttpPolicyTests checks what a policy refuses.
            Http = ScriptHttp.Unrestricted,
        };
    }

    public SmoltLang Smolt { get; }

    public RunResult Run(string source) => Run(source, CancellationToken.None);

    public RunResult Run(string source, CancellationToken cancellationToken)
    {
        output.GetStringBuilder().Clear();
        errors.GetStringBuilder().Clear();

        Smolt.Run(source, cancellationToken);

        return new RunResult(
            Lines(output.ToString()),
            errors.ToString(),
            Smolt.HasError,
            Smolt.HasRuntimeError
        );
    }

    public static RunResult RunOnce(string source, string? input = null) =>
        new SmoltRunner(input).Run(source);

    private static string[] Lines(string text) =>
        text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
}

public record RunResult(string[] Output, string Errors, bool HasError, bool HasRuntimeError);
