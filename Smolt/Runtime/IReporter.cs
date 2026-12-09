namespace Smolt.Runtime;

/// <summary>Receives diagnostics from the scanner, parser and resolver.</summary>
public interface IReporter
{
    void Report(Diagnostic diagnostic);
}
