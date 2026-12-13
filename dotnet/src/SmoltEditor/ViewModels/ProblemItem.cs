using Smolt;
using Smolt.Tooling;

namespace SmoltEditor.ViewModels;

/// <summary>A diagnostic as shown in the Problems list, with the fixes the editor can make for it.</summary>
public record ProblemItem(Diagnostic Diagnostic, IReadOnlyList<CodeFix>? Fixes = null)
{
    public IReadOnlyList<CodeFix> AvailableFixes => Fixes ?? [];

    public bool HasFixes => AvailableFixes.Count > 0;

    public string Message => Diagnostic.Message;

    public string Source =>
        Diagnostic.IsWarning
            ? "Warning"
            : Diagnostic.Kind switch
            {
                DiagnosticKind.Syntax => "Syntax",
                DiagnosticKind.Semantic => "Scope",
                _ => "Runtime",
            };

    public string Location
    {
        get
        {
            string position =
                Diagnostic.Line == 0 ? ""
                : Diagnostic.Column > 0 ? $"Ln {Diagnostic.Line}, Col {Diagnostic.Column}"
                : $"Ln {Diagnostic.Line}";
            return Diagnostic.File == null
                ? position
                : $"{Path.GetFileName(Diagnostic.File)}, {position}";
        }
    }

    public bool IsRuntime => Diagnostic.Kind == DiagnosticKind.Runtime;

    /// <summary>A warning: the script runs, but probably not as meant. Shown in the warning colour.</summary>
    public bool IsWarning => Diagnostic.IsWarning;
}
