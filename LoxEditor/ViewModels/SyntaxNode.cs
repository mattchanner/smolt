namespace LoxEditor.ViewModels;

/// <summary>A node in the Structure panel's syntax tree.</summary>
/// <param name="Kind">Short node kind, e.g. "class" or "call".</param>
/// <param name="Text">Name or summary, e.g. the function name or operator.</param>
/// <param name="Line">1-based source line, or 0 if unknown.</param>
public record SyntaxNode(string Kind, string Text, int Line, int Column, IReadOnlyList<SyntaxNode> Children)
{
    public bool HasText => Text.Length > 0;
}
