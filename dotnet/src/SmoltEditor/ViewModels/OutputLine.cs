namespace SmoltEditor.ViewModels;

public enum OutputKind
{
    /// <summary>Printed by the script.</summary>
    Program,

    /// <summary>An error message.</summary>
    Error,

    /// <summary>A note from the editor, such as "Running hello.smolt".</summary>
    Info,

    /// <summary>What was typed into the REPL, after its prompt.</summary>
    Entry,
}

public partial record OutputLine(string Text, OutputKind Kind)
{
    public bool IsError => Kind == OutputKind.Error;
    public bool IsInfo => Kind == OutputKind.Info;
    public bool IsEntry => Kind == OutputKind.Entry;

    /// <summary>For an error that starts with "[line N]", the line N; otherwise null.</summary>
    public int? SourceLine { get; } =
        Kind == OutputKind.Error && LinePrefix().Match(Text) is { Success: true } m
            ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : null;

    public bool HasSourceLine => SourceLine != null;

    [System.Text.RegularExpressions.GeneratedRegex(@"^\[line (\d+)\]")]
    private static partial System.Text.RegularExpressions.Regex LinePrefix();
}
