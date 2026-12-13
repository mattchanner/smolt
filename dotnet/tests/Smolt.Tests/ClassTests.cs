namespace Smolt.Tests;

public class ClassTests
{
    [Fact]
    public void Initializer_sets_fields()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class P { init(x) { self.x = x; } }
            print(P(3).x);
            """
        );

        Assert.Equal(["3"], result.Output);
    }

    [Fact]
    public void Calling_init_directly_returns_the_instance()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class P { init() { self.x = 1; } }
            let p = P();
            print(p.init() == p);
            """
        );

        Assert.Equal(["true"], result.Output);
    }

    [Fact]
    public void Early_return_in_init_returns_the_instance()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class P { init() { self.x = 1; return; } }
            print(P().x);
            """
        );

        Assert.Equal(["1"], result.Output);
    }

    [Fact]
    public void Methods_are_inherited()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class A { hello() { return "A"; } }
            class B < A {}
            print(B().hello());
            """
        );

        Assert.Equal(["A"], result.Output);
    }

    [Fact]
    public void Base_works_through_multiple_levels()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class A { name() { return "A"; } }
            class B < A { name() { return "B" + base.name(); } }
            class C < B { name() { return "C" + base.name(); } }
            print(C().name());
            """
        );

        Assert.Equal(["CBA"], result.Output);
    }

    [Fact]
    public void Base_inside_a_closure_in_a_method()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class A { name() { return "A"; } }
            class B < A {
                getter() { return lambda () { return base.name(); }; }
            }
            print(B().getter()());
            """
        );

        Assert.Equal(["A"], result.Output);
    }

    [Fact]
    public void Classes_declared_inside_functions_work()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun make() {
                class A { v() { return 1; } }
                class B < A { v() { return base.v() + 1; } }
                return B();
            }
            print(make().v());
            """
        );

        Assert.Equal(["2"], result.Output);
        Assert.False(result.HasRuntimeError, result.Errors);
    }

    [Fact]
    public void Bound_methods_remember_their_instance()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Counter {
                init() { self.n = 0; }
                inc() { self.n = self.n + 1; return self.n; }
            }
            let c = Counter();
            let inc = c.inc;
            inc();
            print(inc());
            """
        );

        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Duplicate_method_names_do_not_crash()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class A { m() { return 1; } m() { return 2; } }
            print(A().m());
            """
        );

        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Self_outside_a_class_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("print(self);");

        Assert.True(result.HasError);
        Assert.Contains("Can't use 'self' outside of a class.", result.Errors);
    }

    [Fact]
    public void Base_without_a_superclass_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("class A { m() { base.m(); } }");

        Assert.True(result.HasError);
        Assert.Contains("Can't use 'base' in a class with no superclass.", result.Errors);
    }
}
