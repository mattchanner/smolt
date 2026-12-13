using AvaloniaEdit.Document;
using SmoltEditor.Editor;

namespace SmoltEditor.Tests;

public class EditorCommandsTests
{
    // ---- Toggle comment ----

    [Fact]
    public void Toggle_comment_adds_slashes_at_the_shallowest_indent()
    {
        TextDocument document = new("fun f() {\n  print(1);\n    print(2);\n}");

        EditorCommands.ToggleComment(document, 2, 3);

        Assert.Equal("fun f() {\n  // print(1);\n  //   print(2);\n}", document.Text);
    }

    [Fact]
    public void Toggle_comment_removes_slashes_when_every_line_is_commented()
    {
        TextDocument document = new("  // print(1);\n  //print(2);\n\n  // print(3);");

        EditorCommands.ToggleComment(document, 1, 4);

        Assert.Equal("  print(1);\n  print(2);\n\n  print(3);", document.Text);
    }

    [Fact]
    public void Toggle_comment_leaves_blank_lines_alone_and_comments_if_any_line_is_code()
    {
        TextDocument document = new("// a\n\nb");

        EditorCommands.ToggleComment(document, 1, 3);

        Assert.Equal("// // a\n\n// b", document.Text);
    }

    [Fact]
    public void Toggle_comment_is_one_undo_step()
    {
        TextDocument document = new("a\nb");

        EditorCommands.ToggleComment(document, 1, 2);
        document.UndoStack.Undo();

        Assert.Equal("a\nb", document.Text);
    }

    // ---- Bracket matching ----

    [Theory]
    [InlineData("f(a, [1, 2])|", 1, 11)] // after a closer
    [InlineData("f|(a, [1, 2])", 1, 11)] // before an opener
    [InlineData("f(a, [|1, 2])", 5, 10)] // after an opener
    [InlineData("{ \"}\" // }\n}|", 0, 11)] // skips strings and comments
    [InlineData("{ \"\\\"}\" }|", 0, 8)] // an escaped quote doesn't end the string
    public void Matching_bracket_is_found_next_to_the_caret(string marked, int open, int close)
    {
        int caret = marked.IndexOf('|');
        string text = marked.Remove(caret, 1);

        Assert.Equal(new BracketPair(open, close), EditorCommands.FindMatchingBracket(text, caret));
    }

    [Theory]
    [InlineData("let x = |1;")]
    [InlineData("f(a|")]
    [InlineData("\"(|\"")]
    public void No_match_away_from_brackets_unbalanced_or_in_strings(string marked)
    {
        int caret = marked.IndexOf('|');

        Assert.Null(EditorCommands.FindMatchingBracket(marked.Remove(caret, 1), caret));
    }

    // ---- Auto-closing ----

    [Theory]
    [InlineData("f(|", '(', ")")]
    [InlineData("let a = [|", '[', "]")]
    [InlineData("fun f() {|", '{', "}")]
    [InlineData("print(\"|", '"', "\"")]
    [InlineData("f(|)", '(', ")")] // before a closer
    public void Openers_get_their_closer(string marked, char typed, string closer)
    {
        int caret = marked.IndexOf('|');

        Assert.Equal(closer, EditorCommands.AutoCloseFor(typed, marked.Remove(caret, 1), caret));
    }

    [Theory]
    [InlineData("f(|x", '(')] // before a word: don't
    [InlineData("print(\"abc\"|)", '"')] // closing a string: don't
    [InlineData("print(x\"|", '"')] // right after a name: don't
    [InlineData("// note (|", '(')] // in a comment: don't
    public void Openers_are_not_closed_where_it_would_get_in_the_way(string marked, char typed)
    {
        int caret = marked.IndexOf('|');

        Assert.Null(EditorCommands.AutoCloseFor(typed, marked.Remove(caret, 1), caret));
    }

    [Theory]
    [InlineData("f(a|)", ')', true)]
    [InlineData("[1|]", ']', true)]
    [InlineData("\"hi|\"", '"', true)]
    [InlineData("\"say \\|\"", '"', false)] // after a backslash the quote is escaped, not a closer
    [InlineData("\"a\\\\|\"", '"', true)] // ...but not after an escaped backslash
    [InlineData("f(a|", ')', false)]
    public void Typing_a_closer_steps_over_the_same_closer(string marked, char typed, bool expected)
    {
        int caret = marked.IndexOf('|');

        Assert.Equal(
            expected,
            EditorCommands.ShouldStepOver(typed, marked.Remove(caret, 1), caret)
        );
    }

    [Theory]
    [InlineData("f(|)", true)]
    [InlineData("\"|\"", true)]
    [InlineData("f(|a)", false)]
    public void Backspace_in_an_empty_pair_removes_both(string marked, bool expected)
    {
        int caret = marked.IndexOf('|');

        Assert.Equal(expected, EditorCommands.IsInsideEmptyPair(marked.Remove(caret, 1), caret));
    }

    // ---- Indentation ----

    [Theory]
    [InlineData("fun f() {\n", "  ")]
    [InlineData("  print(1);\n", "  ")]
    [InlineData("  if (x) {\n", "    ")]
    [InlineData("  if (x) {\n    print(1);\n    }", "  }")]
    public void Lines_are_indented_from_the_line_above_and_closing_braces_dedent(
        string text,
        string expectedLastLine
    )
    {
        TextDocument document = new(text);
        DocumentLine last = document.GetLineByNumber(document.LineCount);

        new SmoltIndentationStrategy(2).IndentLine(document, last);

        Assert.Equal(expectedLastLine, document.GetText(last));
    }
}
