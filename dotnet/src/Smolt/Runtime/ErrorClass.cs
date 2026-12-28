using Smolt.Ast;
using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>
/// What "class Timeout &lt; Error" inherits from. Error itself is a .NET type
/// (<see cref="ErrorValue"/>), which no script class can extend, so a class naming it as its
/// superclass gets this one, written in Smolt, with the same members. It is made once per process
/// and shared by every run: its code uses no globals and nothing changes it.
/// </summary>
internal static class ErrorClass
{
    /// <summary>The path its tokens carry, which tells them from the script's own.</summary>
    public const string File = "<Error>";

    public const string Source = """
        // An error of the script's own. A class that inherits from it can be thrown and caught as an Error.
        class Error {
            // What went wrong.
            message = nil
            // What sort of error it is, "error" unless the class or its maker says otherwise.
            kind = "error"
            // The error that led to this one, or nil.
            cause = nil
            // The line it was first thrown on, or nil.
            line = nil
            // The column it was first thrown at, or nil.
            column = nil
            // The full path of the imported file it was thrown in, or nil for the script being run.
            file = nil
            // The calls the error passed out of on its way to the catch, innermost first.
            stack = []

            init(message = nil, kind = nil, cause = nil) {
                self.message = message
                if (kind != nil) self.kind = kind
                self.cause = cause
            }
        }
        """;

    private static readonly Lazy<SmoltClass> made = new(Make);

    public static SmoltClass Class => made.Value;

    /// <summary>The class a value names as a superclass: a script's class, or for Error, this one.</summary>
    public static SmoltClass? SuperclassOf(SmoltObject value) =>
        value.AsClass() ?? (value.AsHostType()?.ClrType == typeof(ErrorValue) ? made.Value : null);

    public static bool IsError(SmoltInstance instance) =>
        made.IsValueCreated && instance.Class.IsOrInherits(made.Value);

    /// <summary>
    /// How an error prints when its class has no toString(): its message, as an Error does, or
    /// the class's name without one.
    /// </summary>
    public static string TextOf(SmoltInstance instance)
    {
        SmoltObject message = instance.Field("message");
        return message.IsNil ? instance.Class.Name
            : message.IsStr ? message.GetString()
            : message.Repr();
    }

    /// <summary>Gives an error the place of the 'throw' that first throws it.</summary>
    public static void ThrownAt(SmoltInstance error, Parser.Token keyword)
    {
        if (!error.Field("line").IsNil)
            return;
        error.SetField("line", new SmoltObject(keyword.Line));
        error.SetField("column", new SmoltObject(keyword.Column));
        if (keyword.File != null)
            error.SetField("file", new SmoltObject(keyword.File));
    }

    /// <summary>The first catch an error reaches gives it the calls it passed out of.</summary>
    public static void Caught(SmoltInstance error, RuntimeError thrown)
    {
        if (error.Field("stack").AsList() is { Items.Count: 0 } && thrown.FramesLeft.Count > 0)
            error.SetField(
                "stack",
                new SmoltObject(
                    new SmoltList(
                        thrown.FramesLeft.Select(frame => new SmoltObject(frame.ToString()))
                    )
                )
            );
    }

    private static SmoltClass Make()
    {
        ClassStmt declaration = SmoltLang
            .AnalyzeForRun(Source, File)
            .Statements.OfType<ClassStmt>()
            .Single();
        // The debugger passes over statements with no line, so stepping never lands in here.
        foreach (
            Stmt stmt in declaration
                .Methods.Append(declaration.FieldInitializer!)
                .SelectMany(m => m.Body)
        )
            Unplace(stmt);

        GlobalBinding binding = new(new Globals(), 0);
        return new SmoltClass(
            "Error",
            null,
            declaration.Methods.ToDictionary(
                m => m.Name.Lexeme,
                m => new SmoltFunction(m, null, m.Name.Lexeme == "init", binding)
            ),
            fieldInitializer: new SmoltFunction(declaration.FieldInitializer!, null, false, binding)
        )
        {
            Documentation = declaration.Documentation,
        };
    }

    private static void Unplace(Stmt stmt)
    {
        stmt.Line = 0;
        if (stmt is IfStmt choice)
            Unplace(choice.ThenBranch);
    }
}
