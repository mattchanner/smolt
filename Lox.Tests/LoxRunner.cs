[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Lox.Tests;

/// <summary>Runs Lox source and captures program output, error text and diagnostics.</summary>
public sealed class LoxRunner
{
    private readonly StringWriter output = new();
    private readonly StringWriter errors = new();

    public LoxRunner(string? input = null)
    {
        Lox = new LoxLang(output, errors, new StringReader(input ?? ""));
    }

    public LoxLang Lox { get; }

    public RunResult Run(string source) => Run(source, CancellationToken.None);

    public RunResult Run(string source, CancellationToken cancellationToken)
    {
        output.GetStringBuilder().Clear();
        errors.GetStringBuilder().Clear();

        Lox.Run(source, cancellationToken);

        return new RunResult(
            Lines(output.ToString()),
            errors.ToString(),
            Lox.HasError,
            Lox.HasRuntimeError);
    }

    public static RunResult RunOnce(string source, string? input = null) => new LoxRunner(input).Run(source);

    private static string[] Lines(string text) =>
        text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
}

public record RunResult(string[] Output, string Errors, bool HasError, bool HasRuntimeError);
