namespace Smolt.Parser;

/// <summary>A '//' comment.</summary>
/// <param name="Text">The comment including its leading '//'.</param>
/// <param name="OwnLine">True when nothing but whitespace comes before it on its line.</param>
public record Comment(int Line, int Column, string Text, bool OwnLine);
