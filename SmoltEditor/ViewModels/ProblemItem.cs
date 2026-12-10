using Smolt;

namespace SmoltEditor.ViewModels;

/// <summary>A diagnostic as shown in the Problems list.</summary>
public record ProblemItem(Diagnostic Diagnostic)
{
    public string Message => Diagnostic.Message;

    public string Source => Diagnostic.Kind switch
    {
        DiagnosticKind.Syntax => "Syntax",
        DiagnosticKind.Semantic => "Scope",
        _ => "Runtime"
    };

    public string Location
    {
        get
        {
            string position = Diagnostic.Line == 0
                ? ""
                : Diagnostic.Column > 0 ? $"Ln {Diagnostic.Line}, Col {Diagnostic.Column}" : $"Ln {Diagnostic.Line}";
            return Diagnostic.File == null ? position : $"{Path.GetFileName(Diagnostic.File)}, {position}";
        }
    }

    public bool IsRuntime => Diagnostic.Kind == DiagnosticKind.Runtime;
}
