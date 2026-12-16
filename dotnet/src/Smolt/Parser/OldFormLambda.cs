namespace Smolt.Parser;

/// <summary>
/// A function written the old way, "lambda (x) { ... }", before arrows were the only way: the
/// word, the '(' after it and the body's '{', which the quick fix turns into "(x) => { ... }".
/// </summary>
public sealed record OldFormLambda(Token Lambda, Token Open, Token Brace)
{
    /// <summary>The error the parser reports at the word.</summary>
    public const string Message = "'lambda' is gone: write an arrow function, (x) => { ... }.";
}
