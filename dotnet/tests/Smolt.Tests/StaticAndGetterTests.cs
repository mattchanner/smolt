namespace Smolt.Tests;

public class StaticAndGetterTests
{
    [Fact]
    public void Static_methods_are_called_on_the_class()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Point {
              init(x, y) { self.x = x; self.y = y; }
              static origin() { return Point(0, 0); }
              static add(a, b = 1) { return a + b; }
            }
            let p = Point.origin();
            print(p.x + p.y);
            print(Point.add(2));
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["0", "3"], result.Output);
    }

    [Fact]
    public void Self_in_a_static_method_is_the_class_it_was_called_on()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Shape {
              static create() { return self(); }
              static describe() { return "the class " + self; }
            }
            class Circle < Shape {}
            print(Circle.create());
            print(Circle.describe());
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["Circle instance", "the class <class Circle>"], result.Output);
    }

    [Fact]
    public void Static_methods_are_inherited_and_reach_the_superclass_through_base()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Shape { static label() { return "shape"; } }
            class Circle < Shape { static label() { return "circle, a " + base.label(); } }
            class Ring < Circle {}
            print(Ring.label());
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["circle, a shape"], result.Output);
    }

    [Fact]
    public void Static_and_instance_methods_are_kept_apart()
    {
        RunResult onInstance = SmoltRunner.RunOnce(
            """
            class Point { static origin() { return 0; } }
            print(Point().origin());
            """
        );
        RunResult onClass = SmoltRunner.RunOnce(
            """
            class Point { describe() { return 0; } }
            print(Point.describe());
            """
        );

        Assert.Contains(
            "'origin' is a static method; call it on the class, as Point.origin.",
            onInstance.Errors
        );
        Assert.Contains(
            "'describe' is an instance method; call it on an instance of Point.",
            onClass.Errors
        );
    }

    [Fact]
    public void A_static_initializer_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("class Point { static init() {} }");

        Assert.Contains("Error at 'init': An initializer can't be static.", result.Errors);
    }

    [Fact]
    public void Getters_run_when_read()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Circle {
              init(r) { self.radius = r; }
              area { return 3 * self.radius ** 2; }
              diameter { return self.radius * 2; }
            }
            let c = Circle(2);
            print(c.area);
            c.radius = 3;
            print(c.area + c.diameter);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["12", "33"], result.Output);
    }

    [Fact]
    public void Getters_are_inherited_overridden_and_reached_through_base()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Shape { name { return "shape"; } }
            class Square < Shape { name { return "square, a " + base.name; } }
            class Tile < Square {}
            print(Tile().name);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["square, a shape"], result.Output);
    }

    [Fact]
    public void A_getter_without_a_setter_is_read_only()
    {
        // Before setters, assigning made a field that hid the getter; now it is an error.
        RunResult result = SmoltRunner.RunOnce(
            """
            class Box { size { return 1; } }
            let b = Box();
            print(b.size);
            b.size = 5;
            """
        );

        Assert.Equal(["1"], result.Output);
        Assert.Contains("'size' has a getter but no setter.", result.Errors);
    }

    [Fact]
    public void Compound_assignment_reads_a_getter_and_runs_its_setter()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Counter {
              init() { self._start = 10; }
              start { return self._start; }
              set start(value) { self._start = value; }
            }
            let c = Counter();
            c.start += 5;
            print(c.start);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["15"], result.Output);
    }

    [Fact]
    public void Compound_assignment_to_a_getter_without_a_setter_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Counter { start { return 10; } }
            let c = Counter();
            c.start += 5;
            """
        );

        Assert.Contains("'start' has a getter but no setter.", result.Errors);
    }

    [Fact]
    public void Static_getters_are_read_on_the_class()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Config { static version { return "1.2"; } }
            print(Config.version);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["1.2"], result.Output);
    }

    [Fact]
    public void An_initializer_cannot_be_a_getter()
    {
        RunResult result = SmoltRunner.RunOnce("class Point { init { } }");

        Assert.Contains("Error at 'init': An initializer can't be a getter.", result.Errors);
    }

    [Fact]
    public void A_half_typed_member_keeps_the_class()
    {
        AnalysisResult analysis = SmoltLang.Analyze(
            """
            class Point {
              static
              area
              describe() { return 1; }
            }
            """
        );

        Assert.NotEmpty(analysis.Diagnostics);
        Assert.Contains(analysis.Symbols!.Global.Symbols, s => s.Name == "Point");
    }
}
