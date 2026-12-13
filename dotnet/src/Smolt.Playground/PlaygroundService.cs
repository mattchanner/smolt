using System.Text.Json;
using System.Text.Json.Serialization;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Playground;

/// <summary>
/// What the playground page asks of Smolt, answered as JSON: problems, completion, hover, signature
/// help, formatting and runs. <see cref="Exports"/> hands the browser's calls to it; it knows
/// nothing of the browser itself, so tests call it on the desktop. Lines and columns count from 1,
/// columns in UTF-16 units, as in JavaScript strings.
/// </summary>
public sealed class PlaygroundService
{
    /// <summary>The most loop passes and calls a run may make.</summary>
    public const long MaxSteps = 50_000_000;

    /// <summary>The most characters a run may print.</summary>
    public const long MaxOutput = 1_000_000;

    /// <summary>The most bytes a run may allocate.</summary>
    public const long MaxMemory = 256L * 1024 * 1024;

    // The help for the text the page asked about last: completion, hover and signature help come
    // one after another for the same text as someone types.
    private string? helpSource;
    private LanguageService? help;

    /// <summary>
    /// The problems an editor shows for the script, as the language server publishes them: syntax
    /// and scope errors, refused imports and names that aren't declared or available.
    /// </summary>
    public string Check(string source)
    {
        LanguageService service = HelpFor(source);
        IEnumerable<Diagnostic> found = service
            .Analysis.Diagnostics.Concat(service.GetImportDiagnostics())
            .Concat(service.GetNameDiagnostics());
        return Json(new CheckResult([.. found.Select(Problem.Of)]), Context.CheckResult);
    }

    /// <summary>What may be typed at the caret, and the column the word it replaces starts at.</summary>
    public string Complete(string source, int line, int column)
    {
        CompletionResult found = HelpFor(source).GetCompletions(line, column);
        return Json(
            new CompleteResult(found.ReplaceStartColumn, found.Items),
            Context.CompleteResult
        );
    }

    /// <summary>What the name at the caret is, or "null".</summary>
    public string Hover(string source, int line, int column) =>
        Json(HelpFor(source).GetHover(line, column), Context.HoverInfo);

    /// <summary>The call the caret is in and which argument, or "null".</summary>
    public string Signature(string source, int line, int column) =>
        Json(HelpFor(source).GetSignatureHelp(line, column), Context.SignatureHelp);

    /// <summary>The script laid out as <c>smolt fmt</c> would; unchanged when it has syntax errors.</summary>
    public string Format(string source) =>
        Json(new FormatResult(Formatter.Format(source)), Context.FormatResult);

    /// <summary>
    /// Runs the script in a fresh <see cref="SmoltLang"/> with the safe built-ins, no imports, no
    /// input and the playground's limits, handing each line it prints to <paramref name="output"/>
    /// (true for the error writer) as it goes.
    /// </summary>
    public string Run(string source, Action<string, bool> output)
    {
        using LineWriter printed = new(line => output(line, false));
        using LineWriter errors = new(line => output(line, true));
        SmoltLang smolt = Create(printed, errors);
        smolt.Run(source);
        printed.Flush();
        errors.Flush();

        bool ok = !smolt.HasError && !smolt.HasRuntimeError;
        Diagnostic? failure = smolt.Diagnostics.FirstOrDefault(d =>
            d.Kind == DiagnosticKind.Runtime
        );
        return Json(
            new RunResult(
                ok,
                [.. smolt.Diagnostics.Select(Problem.Of)],
                [.. (failure?.StackTrace ?? []).Select(Frame.Of)]
            ),
            Context.RunResult
        );
    }

    /// <summary>A SmoltLang set up as the playground runs scripts, which its help describes too.</summary>
    private static SmoltLang Create(TextWriter output, TextWriter errors)
    {
        SmoltLang smolt = new(output, errors, TextReader.Null)
        {
            Imports = ImportPolicy.None,
            MaxSteps = MaxSteps,
            MaxOutput = MaxOutput,
            MaxMemory = MaxMemory,
        };
        smolt.UseBuiltins(Builtins.Safe);
        return smolt;
    }

    private LanguageService HelpFor(string source)
    {
        if (help == null || helpSource != source)
        {
            help = Create(TextWriter.Null, TextWriter.Null).LanguageServiceFor(source);
            helpSource = source;
        }

        return help;
    }

    private static string Json<T>(
        T? value,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type
    ) => value == null ? "null" : JsonSerializer.Serialize(value, type);

    private static PlaygroundJson Context => PlaygroundJson.Default;
}

/// <param name="Line">1-based, or 0 when the problem isn't at one place.</param>
/// <param name="Severity">"error" or "warning".</param>
public sealed record Problem(int Line, int Column, int Length, string Message, string Severity)
{
    public static Problem Of(Diagnostic d) =>
        new(d.Line, d.Column, d.Length, d.Message, d.IsWarning ? "warning" : "error");
}

public sealed record CheckResult(IReadOnlyList<Problem> Problems);

/// <param name="From">The 1-based column the word being completed starts at.</param>
public sealed record CompleteResult(int From, IReadOnlyList<CompletionItem> Items);

public sealed record FormatResult(string Source);

/// <summary>One call of a runtime error's stack trace, innermost first.</summary>
public sealed record Frame(string Function, int Line, int Column)
{
    public static Frame Of(ScriptStackFrame frame) => new(frame.Function, frame.Line, frame.Column);
}

/// <param name="Ok">False when the script had errors or hit a limit.</param>
/// <param name="StackTrace">The runtime error's calls, innermost first; empty without one.</param>
public sealed record RunResult(
    bool Ok,
    IReadOnlyList<Problem> Problems,
    IReadOnlyList<Frame> StackTrace
);

// Generated, as the browser's trimmed runtime can't serialize by reflection. Names are camelCase
// and enums their names, as the shop sample's endpoints give them.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(CheckResult))]
[JsonSerializable(typeof(CompleteResult))]
[JsonSerializable(typeof(HoverInfo))]
[JsonSerializable(typeof(SignatureHelp))]
[JsonSerializable(typeof(FormatResult))]
[JsonSerializable(typeof(RunResult))]
internal sealed partial class PlaygroundJson : JsonSerializerContext;
