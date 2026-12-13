using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Which names a paused debugger can show the value of, for hovering in the editor.</summary>
public class ValueReferenceTests
{
    private const string Source = """
        let total = 0
        class Point {
          init(x) { self.x = x }
          show() { return self.x }
        }
        fun add(n) {
          let p = Point(n)
          total = total + p.x
          return p.show()
        }
        print(add(2))
        """;

    private static ValueReference? At(string marked)
    {
        string text = Source.Replace("\r\n", "\n");
        int index = text.IndexOf(marked.Replace("|", ""), StringComparison.Ordinal);
        Assert.True(index >= 0, $"'{marked}' not in the source");
        int caret = index + marked.IndexOf('|');
        string before = text[..caret];
        int line = before.Count(c => c == '\n') + 1;
        int column = caret - (before.LastIndexOf('\n') + 1) + 1;
        return LanguageService.Create(text).ValueReferenceAt(line, column);
    }

    [Fact]
    public void A_global_variable_is_a_global_reference()
    {
        ValueReference reference = At("total = to|tal + p.x")!;

        Assert.Equal(["total"], reference.Path);
        Assert.True(reference.IsGlobal);
        Assert.NotNull(reference.Function);
    }

    [Fact]
    public void A_parameter_and_a_local_are_in_their_function()
    {
        ValueReference parameter = At("Point(|n)")!;
        ValueReference local = At("return |p.show")!;

        Assert.Equal(["n"], parameter.Path);
        Assert.False(parameter.IsGlobal);
        Assert.Equal(["p"], local.Path);
        Assert.Equal(parameter.Function!.Span, local.Function!.Span);
    }

    [Fact]
    public void A_field_brings_the_variable_it_is_read_from()
    {
        Assert.Equal("p.x", At("p.|x\n")!.Text);
        Assert.Equal("self.x", At("return self.|x")!.Text);
        Assert.Equal("self", At("return se|lf.x")!.Text);
    }

    [Fact]
    public void Functions_classes_and_calls_have_no_value_to_show()
    {
        Assert.Null(At("print(a|dd(2))"));
        Assert.Null(At("Po|int(n)"));
        Assert.Null(At("le|t total"));
        Assert.Null(At("print(add(|2))"));
    }

    [Fact]
    public void The_top_level_is_in_no_function()
    {
        ValueReference reference = At("let to|tal")!;

        Assert.True(reference.IsGlobal);
        Assert.Null(reference.Function);
    }
}
