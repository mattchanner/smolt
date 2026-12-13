using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>enum Name { A, B, C }: enums a script declares, which behave as a host's do.</summary>
public sealed class ScriptEnumTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "script-enum-tests",
        Guid.NewGuid().ToString("N")
    );

    public ScriptEnumTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private const string Status = "enum Status { Pending, Shipped, Delivered }\n";

    private static string[] Output(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.True(result.HasError || result.HasRuntimeError, "Expected an error.");
        return result.Errors;
    }

    [Fact]
    public void A_member_prints_its_name_and_equals_only_itself()
    {
        Assert.Equal(
            ["Shipped", "true", "false", "false", "false", "enum", "class", "Shipped!"],
            Output(
                Status
                    + """
                    enum Other { Shipped }
                    let s = Status.Shipped
                    print(s)
                    print(s == Status.Shipped)
                    print(s == Status.Pending)
                    print(s == Other.Shipped)
                    print(s == "Shipped")
                    print(type(s))
                    print(type(Status))
                    print(str(s) + "!")
                    """
            )
        );
    }

    [Fact]
    public void Values_lists_the_members_in_order_and_parse_finds_one_ignoring_case()
    {
        Assert.Equal(
            ["[Pending, Shipped, Delivered]", "Pending", "nil", "true"],
            Output(
                Status
                    + """
                    print(Status.values())
                    print(Status.parse("pending"))
                    print(Status.parse("lost"))
                    print(Status.parse("SHIPPED") == Status.Shipped)
                    """
            )
        );
    }

    [Fact]
    public void Members_count_on_from_the_one_before_starting_at_zero()
    {
        Assert.Equal(
            ["0 1 10 11 -2 -1", "Low 1"],
            Output(
                """
                enum A { X, Y, Z = 10, W }
                enum B {
                    Cold = -2
                    Cool,
                }
                enum Level { Low = 1, High }
                print(A.X.value, A.Y.value, A.Z.value, A.W.value, B.Cold.value, B.Cool.value)
                print(Level.Low.name, Level.Low.value)
                """
            )
        );
    }

    [Fact]
    public void Members_may_be_separated_by_commas_or_line_breaks_with_a_trailing_comma()
    {
        Assert.Equal(
            ["[A, B, C]", "[D, E]", "[]"],
            Output(
                """
                enum One {
                    A,
                    B
                    C,
                }
                enum Two { D, E, }
                enum Empty {}
                print(One.values())
                print(Two.values())
                print(Empty.values())
                """
            )
        );
    }

    [Fact]
    public void Members_work_as_map_keys_and_in_sets()
    {
        Assert.Equal(
            ["Map {Pending: 1, Shipped: 2}", "Set {Shipped}", "2", "true"],
            Output(
                Status
                    + """
                    let counts = Map()
                    counts[Status.Pending] = 1
                    counts[Status.Shipped] = 2
                    print(counts)
                    print(Set([Status.Shipped, Status.Shipped]))
                    print(counts[Status.Shipped])
                    print(Status.Pending in counts)
                    """
            )
        );
    }

    [Fact]
    public void Json_writes_a_members_name()
    {
        Assert.Equal(
            ["{\"status\":\"Shipped\",\"all\":[\"Pending\",\"Shipped\",\"Delivered\"]}"],
            Output(
                Status
                    + """
                    print(Json.stringify({ status: Status.Shipped, all: Status.values() }))
                    """
            )
        );
    }

    [Fact]
    public void Is_and_class_patterns_test_for_the_enum()
    {
        Assert.Equal(
            ["true", "false", "false", "a Status: Pending"],
            Output(
                Status
                    + """
                    enum Other { A }
                    print(Status.Shipped is Status)
                    print(Other.A is Status)
                    print("Shipped" is Status)
                    match (Status.Pending) {
                        Other o => print("other")
                        Status s => print("a Status: ${s}")
                    }
                    """
            )
        );
    }

    [Fact]
    public void A_dotted_name_in_a_match_is_a_value_pattern()
    {
        Assert.Equal(
            ["waiting", "on its way", "here", "other"],
            Output(
                Status
                    + """
                    fun label(s) {
                        return match (s) {
                            Status.Pending => "waiting",
                            Status.Shipped => "on its way",
                            Status.Delivered => "here",
                            _ => "other"
                        }
                    }
                    for (let s in Status.values()) print(label(s))
                    print(label("Pending"))
                    """
            )
        );
    }

    [Fact]
    public void A_value_pattern_takes_a_guard_and_works_in_a_match_statement()
    {
        Assert.Equal(
            ["late", "fine"],
            Output(
                Status
                    + """
                    fun check(s, days) {
                        match (s) {
                            Status.Shipped if days > 3 => print("late")
                            Status.Shipped => print("fine")
                        }
                    }
                    check(Status.Shipped, 5)
                    check(Status.Shipped, 1)
                    check(Status.Pending, 1)
                    """
            )
        );
    }

    [Fact]
    public void A_hint_naming_the_enum_is_checked_on_entry()
    {
        string errors = Error(
            Status
                + """
                enum Other { A }
                fun ship(s: Status) { return s }
                print(ship(Status.Shipped))
                ship(Other.A)
                """
        );

        Assert.Contains("ship(s: Status) was given an Other.", errors);
    }

    [Fact]
    public void An_enum_can_be_declared_in_a_block_or_function()
    {
        Assert.Equal(
            ["B", "1"],
            Output(
                """
                fun pick() {
                    enum Local { A, B }
                    return Local.B
                }
                print(pick())
                {
                    enum Inner { X, Y }
                    print(Inner.Y.value)
                }
                """
            )
        );
    }

    [Fact]
    public void Enum_is_still_an_ordinary_name()
    {
        Assert.Equal(
            ["3", "called 4", "[1, 2]"],
            Output(
                """
                let enum = 3
                print(enum)
                fun enumerate(x) { return "called ${x}" }
                fun enum2(x) { return x }
                print(enumerate(4))
                let items = { enum: [1, 2] }
                print(items.enum)
                """
            )
        );
        Assert.Equal(
            ["5"],
            Output(
                """
                fun enum(x) { return x }
                print(enum(5))
                """
            )
        );
    }

    [Fact]
    public void Calling_an_enum_or_reading_a_missing_member_is_an_error()
    {
        Assert.Contains(
            "Status is an enum: use one of its members, as Status.Pending.",
            Error(Status + "Status()")
        );
        Assert.Contains("Status has no member 'Lost'.", Error(Status + "print(Status.Lost)"));
    }

    [Fact]
    public void Mistakes_in_a_declaration_are_syntax_errors()
    {
        Assert.Contains("The enum already has a member 'A'.", Error("enum E { A, A }"));
        Assert.Contains(
            "Expect a whole number for the enum member's value.",
            Error("enum E { A = 1.5 }")
        );
        Assert.Contains("Expect ',' or a new line between enum members.", Error("enum E { A B }"));
        Assert.Contains("An enum member can't be called 'values'", Error("enum E { values }"));
        Assert.Contains("Expect a matching '}' for this enum.", Error("enum E { A"));
    }

    [Fact]
    public void Help_and_dir_describe_an_enum_and_its_members()
    {
        string[] output = Output(
            Status
                + """
                help(Status)
                help(Status.Shipped)
                print(dir(Status))
                print(dir(Status.Shipped))
                """
        );

        Assert.Contains("enum Status", output);
        Assert.Contains("    Status.Shipped = 1", output);
        Assert.Contains("A Status member: Shipped (value 1)", output);
        Assert.Contains("[\"Delivered\", \"parse\", \"Pending\", \"Shipped\", \"values\"]", output);
        Assert.Contains("[\"name\", \"value\"]", output);
    }

    [Fact]
    public void An_enum_is_exported_from_a_module_unless_private()
    {
        File.WriteAllText(
            Path.Combine(folder, "orders.smolt"),
            """
            enum Status { Pending, Shipped }
            enum _Secret { A }
            fun ship() { return Status.Shipped }
            """
        );
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;

        RunResult result = runner.Run(
            """
            import "orders.smolt" as orders;
            print(orders.ship() == orders.Status.Shipped)
            print(match (orders.ship()) { orders.Status.Pending => "p", orders.Status.Shipped => "s" })
            print(orders._Secret)
            """
        );

        Assert.Equal(["true", "s"], result.Output);
        Assert.Contains("'_Secret' is private to the module 'orders'", result.Errors);
    }

    [Fact]
    public void A_host_reads_a_member_as_its_name_or_value_or_a_script_value()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.Run(Status + "let s = Status.Delivered");
        Assert.False(smolt.HasError || smolt.HasRuntimeError, string.Join("\n", smolt.Diagnostics));

        Assert.Equal("Delivered", smolt.GetGlobal<string>("s"));
        Assert.Equal(2, smolt.GetGlobal<int>("s"));
        Assert.Equal(2L, smolt.GetGlobal<long>("s"));
        Assert.Equal("Delivered", Assert.IsType<ScriptValue>(smolt.GetGlobal("s")).ToString());
        Assert.Throws<InvalidCastException>(() => smolt.GetGlobal<bool>("s"));
    }

    [Fact]
    public void A_host_function_taking_a_string_is_given_the_name()
    {
        SmoltRunner runner = new();
        runner.Smolt.SetGlobal("shout", (string text) => text.ToUpperInvariant());

        RunResult result = runner.Run(Status + "print(shout(Status.Shipped))");

        Assert.Equal(["SHIPPED"], result.Output);
    }

    [Fact]
    public void A_compiled_script_with_an_enum_runs_in_several_interpreters()
    {
        SmoltScript script = SmoltLang.Compile(Status + "print(Status.Shipped.value)");
        foreach (int _ in Enumerable.Range(0, 2))
        {
            StringWriter output = new();
            new SmoltLang(output, new StringWriter()).Run(script);
            Assert.Equal("1", output.ToString().Trim());
        }
    }
}
