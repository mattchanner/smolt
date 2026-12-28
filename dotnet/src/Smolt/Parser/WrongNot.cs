namespace Smolt.Parser;

/// <summary>
/// "not x", "x not in xs" or "x is not T", as Python writes them, where Smolt has '!'. The quick
/// fix deletes the word and puts <see cref="Before"/> at the operand's start and, when the operand
/// needs brackets, a ')' after its end.
/// </summary>
/// <param name="Not">The word 'not'.</param>
/// <param name="First">The first token of what is negated: for "x not in xs", the x.</param>
/// <param name="Last">The last token of it.</param>
/// <param name="Bracketed">Whether it needs brackets, as "a == b" does and "ready" doesn't.</param>
public sealed record WrongNot(Token Not, Token First, Token Last, bool Bracketed)
{
    public string Before => Bracketed ? "!(" : "!";

    /// <summary>What the parser's errors at the word all start with.</summary>
    public const string MessageStart = "'not' isn't an operator";
}
