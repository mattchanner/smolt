namespace Smolt.Tests;

/// <summary>Setters, 'set name(value) { ... }', paired with getters.</summary>
public class SetterTests
{
    private const string Circle = """
        class Circle {
          init(radius) { self.radius = radius; }
          area { return 3 * self.radius ** 2; }
          set area(value) { self.radius = (value / 3) ** 0.5; }
        }

        """;

    [Fact]
    public void Assigning_a_property_runs_its_setter()
    {
        RunResult result = SmoltRunner.RunOnce(
            Circle
                + """
                let c = Circle(1);
                print(c.area = 12);
                print(c.radius);
                print(c.area);
                """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["12", "2", "12"], result.Output);
    }

    [Fact]
    public void Compound_assignment_and_increments_read_the_getter_then_run_the_setter()
    {
        RunResult result = SmoltRunner.RunOnce(
            Circle
                + """
                let c = Circle(1);
                c.area += 9;
                print(c.radius);
                print(c.area++);
                print(c.area);
                print(--c.area);
                """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["2", "12", "13", "12"], result.Output);
    }

    [Fact]
    public void A_setter_has_no_field_of_its_own()
    {
        RunResult result = SmoltRunner.RunOnce(
            Circle
                + """
                let c = Circle(1);
                c.area = 27;
                let { ...fields } = c;
                print(fields);
                """
        );

        // Only the field the setter wrote; 'area' never becomes a field.
        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["Map {\"radius\": 3}"], result.Output);
    }

    [Fact]
    public void Setters_are_inherited_and_overridden_and_base_reaches_the_superclass_setter()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Named {
              name { return self._name; }
              set name(value) { self._name = value; }
            }
            class Shouty < Named {
              set name(value) { base.name = value.upper(); }
              grow() { base.name += "!"; }
            }
            class Child < Named {}
            let c = Child();
            c.name = "ada";
            print(c.name);
            let s = Shouty();
            s.name = "bob";
            print(s.name);
            s.grow();
            print(s.name);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["ada", "BOB", "BOB!"], result.Output);
    }

    [Fact]
    public void Base_increments_run_the_superclass_getter_and_setter()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Counter {
              init() { self._n = 0; }
              n { return self._n; }
              set n(value) { self._n = value; }
            }
            class Twice < Counter {
              bump() { base.n++; return ++base.n; }
            }
            print(Twice().bump());
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["2"], result.Output);
    }

    [Fact]
    public void Base_assignment_without_a_superclass_setter_is_an_error()
    {
        RunResult noSetter = SmoltRunner.RunOnce(
            """
            class A { size { return 1; } }
            class B < A { grow() { base.size = 2; } }
            B().grow();
            """
        );
        RunResult nothing = SmoltRunner.RunOnce(
            """
            class A {}
            class B < A { grow() { base.size = 2; } }
            B().grow();
            """
        );

        Assert.Contains("'size' has a getter but no setter.", noSetter.Errors);
        Assert.Contains("The superclass has no setter 'size'.", nothing.Errors);
    }

    [Fact]
    public void A_setter_without_a_getter_is_write_only()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Log {
              init() { self.lines = []; }
              set line(text) { self.lines.add(text); }
            }
            let log = Log();
            log.line = "one";
            log.line = "two";
            print(log.lines);
            print(log.line);
            """
        );

        Assert.Equal(["[\"one\", \"two\"]"], result.Output);
        Assert.Contains("'line' has a setter but no getter.", result.Errors);
    }

    [Fact]
    public void A_getter_without_a_setter_is_read_only_through_self_too()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Box {
              init() { self.size = 3; }
              size { return 1; }
            }
            Box();
            """
        );

        Assert.Contains("'size' has a getter but no setter.", result.Errors);
    }

    [Fact]
    public void Static_setters_run_on_the_class_and_are_inherited()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let level = "info";
            class Logger {
              static level { return level; }
              static set level(value) { level = value.lower(); }
            }
            class FileLogger < Logger {}
            Logger.level = "DEBUG";
            print(Logger.level);
            FileLogger.level += "!";
            print(level);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["debug", "debug!"], result.Output);
    }

    [Fact]
    public void Static_and_instance_setters_are_kept_apart()
    {
        RunResult onInstance = SmoltRunner.RunOnce(
            """
            class A { static set x(v) { } }
            A().x = 1;
            """
        );
        RunResult onClass = SmoltRunner.RunOnce(
            """
            class A { set x(v) { } }
            A.x = 1;
            """
        );
        RunResult staticGetter = SmoltRunner.RunOnce(
            """
            class A { static x { return 1; } }
            A.x = 1;
            """
        );

        // An instance setter doesn't apply to the class, nor a static one to an instance.
        Assert.False(onInstance.HasError, onInstance.Errors);
        Assert.Contains("only instances and maps have fields.", onClass.Errors);
        Assert.Contains("'x' has a getter but no setter.", staticGetter.Errors);
    }

    [Fact]
    public void A_method_named_set_and_the_Set_built_in_keep_working()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Store {
              init() { self.items = Map(); }
              set(key, value) { self.items[key] = value; return self; }
              get(key) { return self.items[key]; }
            }
            let s = Store();
            s.set("a", 1).set("b", 2);
            print(s.get("b"));
            let set = Set([1, 2]);
            print(set);
            """
        );

        Assert.False(result.HasError, result.Errors);
        Assert.Equal(["2", "Set {1, 2}"], result.Output);
    }

    [Fact]
    public void A_setter_takes_exactly_one_plain_parameter()
    {
        Assert.Contains(
            "Error at 'x': A setter takes exactly one parameter, the value assigned.",
            SmoltRunner.RunOnce("class A { set x() { } }").Errors
        );
        Assert.Contains(
            "Error at 'x': A setter takes exactly one parameter, the value assigned.",
            SmoltRunner.RunOnce("class A { set x(a, b) { } }").Errors
        );
        Assert.Contains(
            "Error at 'a': A setter's parameter can't have a default or be '...rest'.",
            SmoltRunner.RunOnce("class A { set x(a = 1) { } }").Errors
        );
        Assert.Contains(
            "Error at 'a': A setter's parameter can't have a default or be '...rest'.",
            SmoltRunner.RunOnce("class A { set x(...a) { } }").Errors
        );
    }

    [Fact]
    public void An_initializer_cannot_be_a_setter()
    {
        Assert.Contains(
            "Error at 'init': An initializer can't be a setter.",
            SmoltRunner.RunOnce("class A { set init(v) { } }").Errors
        );
    }

    [Fact]
    public void A_setter_assigning_its_own_property_recurses_until_the_stack_runs_out()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Loop {
              set x(v) { self.x = v; }
            }
            Loop().x = 1;
            """
        );

        Assert.Contains("Stack overflow.", result.Errors);
    }

    [Fact]
    public void Help_lists_a_property_once_and_dir_includes_setters()
    {
        RunResult result = SmoltRunner.RunOnce(
            Circle
                + """
                class Log {
                  set line(text) { }
                  static set level(value) { }
                }
                help(Circle);
                print(dir(Log()));
                print(dir(Log));
                """
        );

        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        Assert.Equal(
            [
                "class Circle",
                "Methods",
                "    area (getter and setter)",
                "    init(radius)",
                "[\"line\"]",
                "[\"level\"]",
            ],
            result.Output
        );
    }

    [Fact]
    public void Help_marks_a_setter_without_a_getter()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Log { set line(text) { } }
            help(Log);
            """
        );

        Assert.Equal(["class Log", "Methods", "    line (setter)"], result.Output);
    }
}
