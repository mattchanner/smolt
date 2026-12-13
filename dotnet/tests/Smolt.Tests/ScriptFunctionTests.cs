namespace Smolt.Tests;

/// <summary>SmoltScript.Functions and AnalysisResult.Functions: what a host can check before calling a script.</summary>
public sealed class ScriptFunctionTests
{
    [Fact]
    public void Lists_top_level_functions_with_their_parameters_in_order()
    {
        SmoltScript script = SmoltLang.Compile(
            """
            // Prices an order.
            fun price(order: Order, rate = 5, ...extras): number {
                return 0;
            }
            let half = (x) => x / 2;
            let total = 0;
            class Shop { open() { } }
            """
        );

        Assert.Equal(["price", "half"], script.Functions.Select(f => f.Name));

        ScriptFunction price = script.Functions[0];
        Assert.False(price.IsLambda);
        Assert.Equal((2, 5), (price.Line, price.Column));
        Assert.Equal("Prices an order.", price.Documentation);
        Assert.Equal("number", price.ReturnHint);
        Assert.Equal(
            [
                new ScriptParameter("order", "Order", null, false),
                new ScriptParameter("rate", null, "5", false),
                new ScriptParameter("extras", null, null, true),
            ],
            price.Parameters
        );
        Assert.True(price.HasRest);
        Assert.Equal(1, price.MinArity);
        Assert.Null(price.MaxArity);
        Assert.Equal("price(order: Order, rate = 5, ...extras): number", price.Signature);

        ScriptFunction half = script.Functions[1];
        Assert.True(half.IsLambda);
        Assert.Equal((1, 1, false), (half.MinArity, half.MaxArity, half.HasRest));
    }

    [Fact]
    public void Accepts_says_whether_a_call_fits_as_the_arity_check_does()
    {
        ScriptFunction f = SmoltLang.Compile("fun f(a, b = 2) { }").Functions.Single();

        Assert.False(f.Accepts(0));
        Assert.True(f.Accepts(1));
        Assert.True(f.Accepts(2));
        Assert.False(f.Accepts(3));
    }

    [Fact]
    public void A_name_declared_twice_is_listed_once_as_its_last_declaration()
    {
        SmoltScript script = SmoltLang.Compile(
            """
            fun rule(a) { }
            fun other() { }
            fun rule(a, b) { }
            """
        );

        Assert.Equal(["other", "rule"], script.Functions.Select(f => f.Name));
        Assert.Equal(2, script.Functions[1].Parameters.Count);
        Assert.Equal(3, script.Functions[1].Line);
    }

    [Fact]
    public void Nested_functions_and_methods_are_not_listed()
    {
        SmoltScript script = SmoltLang.Compile(
            """
            fun outer() {
                fun inner() { }
                let lambda = () => 1;
            }
            class Rules { check(order) { } }
            """
        );

        Assert.Equal(["outer"], script.Functions.Select(f => f.Name));
    }

    [Fact]
    public void A_script_compiled_with_a_path_names_the_file()
    {
        string path = Path.GetFullPath("rules.smolt");

        Assert.Equal(path, SmoltLang.Compile("fun rule() { }", path).Functions.Single().File);
        Assert.Null(SmoltLang.Compile("fun rule() { }").Functions.Single().File);
    }

    [Fact]
    public void An_analysis_lists_the_functions_that_parsed_despite_errors()
    {
        AnalysisResult analysis = SmoltLang.Analyze(
            """
            fun discount(order) {
                return order.total *
            }
            fun quote(order, code = nil) { }
            """
        );

        Assert.True(analysis.HasErrors);
        Assert.Equal(["discount", "quote"], analysis.Functions.Select(f => f.Name));
        Assert.Equal(1, analysis.Functions[1].MinArity);
    }
}
