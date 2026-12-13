using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Completion, hover, navigation, the outline, problems and fixes for enums a script declares.</summary>
public class ScriptEnumToolingTests
{
    private const string Status = """
        // Where an order is.
        enum Status { Pending, Shipped = 5, Delivered }

        """;

    private static (LanguageService Service, int Line, int Column) At(string marked)
    {
        marked = marked.Replace("\r\n", "\n");
        int index = marked.IndexOf('|');
        string before = marked[..index];
        int line = before.Count(c => c == '\n') + 1;
        int column = index - (before.LastIndexOf('\n') + 1) + 1;
        return (LanguageService.Create(marked.Remove(index, 1)), line, column);
    }

    private static CompletionItem[] Members(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionResult result = service.GetCompletions(line, column);
        Assert.True(result.IsMemberCompletion);
        return result.Items.ToArray();
    }

    private static LanguageService Service(string source) =>
        LanguageService.Create(source.Replace("\r\n", "\n"));

    private static IReadOnlyList<Diagnostic> Problems(string source)
    {
        LanguageService service = Service(source);
        return [.. service.Analysis.Diagnostics, .. service.GetNameDiagnostics()];
    }

    [Theory]
    [InlineData("|")]
    [InlineData("en|")]
    [InlineData("fun f() {\n  en|\n}")]
    public void Enum_is_offered_as_a_keyword(string marked)
    {
        var (service, line, column) = At(marked);
        CompletionItem item = service
            .GetCompletions(line, column)
            .Items.Single(i => i.Label == "enum");

        Assert.Equal(CompletionKind.Keyword, item.Kind);
        Assert.Equal(KeywordDocs.For("enum"), item.Documentation);
    }

    [Fact]
    public void Completion_after_the_enum_lists_its_members_then_values_and_parse()
    {
        CompletionItem[] items = Members(Status + "Status.|");

        Assert.Equal(
            ["Pending", "Shipped", "Delivered", "parse", "values"],
            items.Select(i => i.Label)
        );
        Assert.Equal(
            ("Status.Shipped = 5", CompletionKind.Constant),
            (items[1].Detail, items[1].Kind)
        );
    }

    [Fact]
    public void Completion_after_a_member_lists_name_and_value()
    {
        Assert.Equal(
            ["name", "value"],
            Members(Status + "let s = Status.Shipped\ns.|").Select(i => i.Label)
        );
    }

    [Fact]
    public void Hover_on_a_member_shows_its_value()
    {
        var (service, line, column) = At(Status + "print(Status.Ship|ped)");
        Assert.Equal("Status.Shipped = 5", service.GetHover(line, column)?.Title);

        (service, line, column) = At(Status + "print(Status.Deliv|ered)");
        Assert.Equal("Status.Delivered = 6", service.GetHover(line, column)?.Title);

        (service, line, column) = At(Status.Replace("Pending,", "Pen|ding,"));
        Assert.Equal("Status.Pending = 0", service.GetHover(line, column)?.Title);
    }

    [Fact]
    public void Hover_on_the_enum_and_its_keyword()
    {
        var (service, line, column) = At(Status + "print(Sta|tus)");
        HoverInfo? hover = service.GetHover(line, column);
        Assert.Equal("enum Status", hover?.Title);
        Assert.Contains("Where an order is.", hover?.Documentation);

        (service, line, column) = At(Status.Replace("enum Status", "en|um Status"));
        hover = service.GetHover(line, column);
        Assert.Equal("enum", hover?.Title);
        Assert.Contains("Declares an enum", hover?.Documentation);
    }

    [Fact]
    public void A_variable_holding_a_member_is_typed_by_its_enum()
    {
        var (service, line, column) = At(Status + "let s = Status.Shipped\nprint(|s)");
        Assert.Equal("let s: Status", service.GetHover(line, column)?.Title);

        (service, line, column) = At(Status + "let s = Status.parse(\"x\")\nprint(|s)");
        Assert.Equal("let s: Status", service.GetHover(line, column)?.Title);

        (service, line, column) = At(Status + "fun f(s: Status) { return s.|name }");
        Assert.Contains("value", service.GetCompletions(line, column).Items.Select(i => i.Label));
    }

    [Fact]
    public void Go_to_definition_finds_members_and_the_enum()
    {
        var (service, line, column) = At(Status + "print(Status.Deliv|ered)");
        Assert.Equal(new SourceLocation(2, 37, 9), service.GetDefinition(line, column));

        (service, line, column) = At(Status + "print(Sta|tus.Delivered)");
        Assert.Equal(new SourceLocation(2, 6, 6), service.GetDefinition(line, column));
    }

    [Fact]
    public void References_and_rename_cover_a_member_everywhere_it_is_used()
    {
        string source =
            Status
            + """
                let s = Status.Shipped
                let label = match (s) {
                    Status.Shipped => "on its way",
                    _ => "not yet"
                }
                """;
        var (service, line, column) = At(
            source.Replace("let s = Status.Shipped", "let s = Status.Ship|ped")
        );

        Assert.Equal([2, 3, 5], service.FindReferences(line, column).Select(l => l.Line));
        RenameResult rename = service.Rename(line, column, "Sent");
        Assert.Null(rename.Error);
        Assert.Equal(3, rename.Locations.Count);
    }

    [Fact]
    public void Rename_refuses_a_name_the_enum_already_has()
    {
        var (service, line, column) = At(Status + "print(Status.Ship|ped)");

        Assert.Equal(
            "'Pending' is already declared in enum Status.",
            service.Rename(line, column, "Pending").Error
        );
        Assert.Contains("already declared", service.Rename(line, column, "values").Error);
    }

    [Fact]
    public void Rename_of_the_enum_changes_every_use()
    {
        var (service, line, column) = At(Status + "let s: Status = Sta|tus.Shipped");

        RenameResult rename = service.Rename(line, column, "State");

        Assert.Null(rename.Error);
        Assert.Equal([2, 3, 3], rename.Locations.Select(l => l.Line));
    }

    [Fact]
    public void The_outline_shows_the_enum_with_its_members()
    {
        OutlineItem item = Assert.Single(
            Service(
                    """
                    enum Level {
                        Low = 1
                        High
                    }
                    """
                )
                .GetOutline()
        );

        Assert.Equal(
            ("Level", OutlineKind.Enum, 1, 4),
            (item.Name, item.Kind, item.StartLine, item.EndLine)
        );
        Assert.Equal(["Low = 1", "High = 2"], item.Children.Select(c => $"{c.Name} {c.Detail}"));
        Assert.All(item.Children, c => Assert.Equal(OutlineKind.EnumMember, c.Kind));
    }

    [Fact]
    public void A_member_the_enum_does_not_have_is_a_problem_with_a_fix()
    {
        LanguageService service = Service(Status + "print(Status.Shiped)");
        Diagnostic problem = Assert.Single(service.GetNameDiagnostics());

        Assert.Equal("Status has no member 'Shiped'.", problem.Message);
        Assert.False(problem.IsWarning);
        Assert.Equal(["Change to 'Shipped'"], service.GetFixes(problem).Select(f => f.Title));
    }

    [Fact]
    public void The_enum_keyword_values_parse_and_members_are_not_problems()
    {
        Assert.Empty(
            Problems(
                Status
                    + """
                    print(Status.values(), Status.parse("x"), Status.Pending.name, Status.Pending.value)
                    let enum = 1
                    print(enum)
                    """
            )
        );
    }

    [Fact]
    public void A_match_expression_that_leaves_a_member_out_is_a_warning()
    {
        Diagnostic warning = Assert.Single(
            Problems(
                Status
                    + """
                    fun label(s: Status) {
                        return match (s) {
                            Status.Pending => "waiting",
                            Status.Shipped if true => "shipped"
                        }
                    }
                    """
            )
        );

        Assert.True(warning.IsWarning);
        Assert.Equal(
            "This match doesn't cover Status.Shipped, Status.Delivered: add arms for them, or '_'.",
            warning.Message
        );
        Assert.Equal((4, 12), (warning.Line, warning.Column));
    }

    [Fact]
    public void A_match_that_covers_every_member_or_has_a_catch_all_is_not_a_warning()
    {
        Assert.Empty(
            Problems(
                Status
                    + """
                    let s = Status.Shipped
                    let a = match (s) { Status.Pending => 1, Status.Shipped => 2, Status.Delivered => 3 }
                    let b = match (s) { Status.Pending => 1, _ => 2 }
                    let c = match (s) { Status.Pending => 1, other => 2 }
                    let d = match (s) { Status x => 1 }
                    let e = match (x()) { Status.Pending => 1 }
                    fun x() { return nil }
                    match (s) { Status.Pending => print(1) }
                    """
            )
        );
    }

    [Fact]
    public void A_hint_naming_the_enum_is_checked_by_the_editor()
    {
        Diagnostic warning = Assert.Single(
            Problems(
                Status
                    + """
                    enum Other { A }
                    fun ship(s: Status) { }
                    ship(Status.Shipped)
                    ship(Other.A)
                    """
            )
        );

        Assert.True(warning.IsWarning);
        Assert.Equal("ship(s: Status) is given an Other.", warning.Message);
    }

    [Fact]
    public void Members_of_an_imported_enum_are_completed_and_checked()
    {
        string folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "smolt-enum-tooling"));
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(folder, "orders.smolt")] = "enum Status { Pending, Shipped }\n",
        };
        ImportedFiles imports = new(path =>
            files.GetValueOrDefault(path.Replace('/', Path.DirectorySeparatorChar))
        );
        string main = Path.Combine(folder, "main.smolt");

        LanguageService service = LanguageService.Create(
            "import \"orders.smolt\" as orders;\norders.Status.\n",
            main,
            imports
        );
        Assert.Equal(
            ["Pending", "Shipped", "parse", "values"],
            service.GetCompletions(2, 15).Items.Select(i => i.Label)
        );

        service = LanguageService.Create(
            "import \"orders.smolt\" as orders;\nprint(orders.Status.Shiped)\n",
            main,
            imports
        );
        Assert.Equal(
            ["Status has no member 'Shiped'."],
            service.GetNameDiagnostics().Select(d => d.Message)
        );
    }

    [Fact]
    public void Signature_help_shows_parse()
    {
        var (service, line, column) = At(Status + "Status.parse(|");

        Assert.Equal("parse(name)", service.GetSignatureHelp(line, column)?.Signatures[0].Label);
    }
}
