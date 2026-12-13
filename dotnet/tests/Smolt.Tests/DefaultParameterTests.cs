namespace Smolt.Tests;

public class DefaultParameterTests
{
    [Fact]
    public void Left_out_parameters_take_their_defaults()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun greet(name, greeting = "Hello", mark = "!") { return greeting + ", " + name + mark; }
            print(greet("Ada"));
            print(greet("Ada", "Hi"));
            print(greet("Ada", "Hi", "?"));
            """
        );

        Assert.Equal(["Hello, Ada!", "Hi, Ada!", "Hi, Ada?"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Defaults_are_evaluated_each_call_and_can_use_earlier_parameters()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun push(x, list = []) { list.add(x); return list; }
            print(push(1)); print(push(2));
            fun area(w, h = w) => w * h;
            """.Replace("fun area(w, h = w) => w * h;", "fun area(w, h = w) { return w * h; }")
                + """

                print(area(3)); print(area(3, 4));
                """
        );

        Assert.Equal(["[1]", "[2]", "9", "12"], result.Output);
    }

    [Fact]
    public void Too_few_or_too_many_arguments_name_the_range()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun f(a, b = 1) { return a + b; }
            f();
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Expected 1 to 2 arguments but got 0", result.Errors);
    }

    [Fact]
    public void Lambdas_arrows_methods_and_initializers_have_defaults()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let inc = (x, by = 1) => x + by;
            let twice = lambda (x, times = 2) { return x * times; };
            class Point { init(x = 0, y = 0) { self.x = x; self.y = y; } moved(dx = 1) { return self.x + dx; } }
            print(inc(1)); print(inc(1, 10)); print(twice(4));
            let p = Point(); print(p.x); print(Point(5).moved()); print(Point(5, 6).y);
            print([1, 2].map(inc));
            """
        );

        Assert.Equal(["2", "11", "8", "0", "6", "6", "[2, 3]"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void A_required_parameter_after_a_default_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("fun f(a = 1, b) {}");

        Assert.True(result.HasError);
        Assert.Contains("can't follow one with a default", result.Errors);
    }

    [Fact]
    public void A_default_cannot_use_its_own_parameter()
    {
        RunResult result = SmoltRunner.RunOnce("fun f() { let g = lambda (a = a) { return a; }; }");

        Assert.True(result.HasError);
        Assert.Contains("own initializer", result.Errors);
    }
}
