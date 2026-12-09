namespace Smolt.Tooling;

/// <summary>Short descriptions of keywords, for hover and completion.</summary>
public static class KeywordDocs
{
    private static readonly Dictionary<string, string> Docs = new()
    {
        ["and"] = "Logical and: evaluates the right side only if the left is truthy.",
        ["or"] = "Logical or: evaluates the right side only if the left is falsy.",
        ["class"] = "Declares a class: class Name < Base { method() { ... } }",
        ["fun"] = "Declares a function: fun name(a, b) { ... }",
        ["lambda"] = "An anonymous function: lambda (a, b) { return a + b; }. The shorter arrow form is (a, b) => a + b, or (a, b) => { ... } for several statements.",
        ["let"] = "Declares a variable: let name = value;",
        ["if"] = "Runs a statement when a condition is truthy: if (cond) ... else ...",
        ["else"] = "The branch an if statement takes when its condition is falsy.",
        ["for"] = "A loop: for (let i = 0; i < n; i++) { ... }",
        ["while"] = "Repeats a statement while a condition is truthy.",
        ["break"] = "Leaves the innermost for or while loop.",
        ["continue"] = "Skips to the next iteration of the innermost loop.",
        ["return"] = "Returns from a function, optionally with a value.",
        ["print"] = "Prints a value followed by a new line.",
        ["true"] = "The boolean true.",
        ["false"] = "The boolean false. Only false and nil are falsy.",
        ["nil"] = "The absence of a value. Only false and nil are falsy.",
        ["self"] = "The instance a method was called on.",
        ["base"] = "Calls the superclass's version of a method: base.name(...)"
    };

    public static string? For(string keyword) => Docs.GetValueOrDefault(keyword);
}
