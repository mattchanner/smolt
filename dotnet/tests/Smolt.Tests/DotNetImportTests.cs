using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>'import dotnet "System.Text" as text;': a .NET namespace's types, when the host allows them.</summary>
public class DotNetImportTests
{
    private static SmoltRunner Allowed()
    {
        SmoltRunner runner = new();
        runner.Smolt.Imports = ImportPolicy.DotNet;
        return runner;
    }

    private static string[] Output(string source)
    {
        RunResult result = Allowed().Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Error(string source, ImportPolicy policy = ImportPolicy.DotNet)
    {
        SmoltRunner runner = new();
        runner.Smolt.Imports = policy;
        RunResult result = runner.Run(source);
        Assert.True(result.HasRuntimeError, string.Join("\n", result.Output));
        return result.Errors;
    }

    [Fact]
    public void A_types_own_overloads_keep_objects_method_of_the_same_name()
    {
        // StringBuilder has ToString() (object's, overridden) and ToString(int, int) of its own.
        Assert.Equal(
            ["Hello", "He"],
            Output(
                """
                import dotnet "System.Text" as text
                let sb = text.StringBuilder("Hello")
                print(sb.toString())
                print(sb.toString(0, 2))
                """
            )
        );
        // A type with only object's methods still doesn't offer them.
        Assert.Contains(
            "toString",
            Error(
                """
                import dotnet "System" as sys
                sys.Random().toString()
                """
            )
        );
    }

    // ---- The policy ----

    [Fact]
    public void A_host_doesnt_allow_dotnet_imports_unless_it_opts_in()
    {
        Assert.Equal(ImportPolicy.All, new SmoltLang().Imports);
        Assert.Contains(
            "This script can't import .NET namespaces such as 'System.Text': its host doesn't allow it.",
            Error("import dotnet \"System.Text\" as text", ImportPolicy.All)
        );
    }

    [Theory]
    [InlineData(ImportPolicy.Scripts)]
    [InlineData(ImportPolicy.None)]
    public void Stricter_policies_deny_them_too(ImportPolicy policy)
    {
        Assert.Contains(
            "can't import .NET namespaces",
            Error("import dotnet \"System.Text\" as text", policy)
        );
    }

    [Fact]
    public void The_dotnet_policy_still_allows_scripts_and_everything_else()
    {
        Assert.Equal(
            ["Hello"],
            Output(
                """
                import dotnet "System.Text" as text
                let sb = text.StringBuilder("Hel")
                sb.append("lo")
                print(str(sb))
                """
            )
        );
    }

    [Fact]
    public void Dotnet_isnt_a_reserved_word()
    {
        Assert.Equal(["1"], Output("let dotnet = 1\nprint(dotnet)"));
    }

    // ---- Using a namespace's types ----

    [Fact]
    public void A_type_is_constructed_by_calling_it_picking_the_constructor_by_its_arguments()
    {
        Assert.Equal(
            ["abcabc", "16", "true", "<class StringBuilder>"],
            Output(
                """
                import dotnet "System.Text" as text
                let sb = text.StringBuilder("abc", 16)
                sb.append("abc")
                print(str(sb))
                print(sb.capacity)
                print(sb is text.StringBuilder)
                print(text.StringBuilder)
                """
            )
        );
    }

    [Fact]
    public void Statics_are_read_through_the_type()
    {
        Assert.Equal(
            ["7", "01:30:00", "00000000-0000-0000-0000-000000000000"],
            Output(
                """
                import dotnet "System" as sys
                print(sys.Math.max(3, 7))
                print(sys.TimeSpan.fromMinutes(90))
                print(sys.Guid.empty)
                """
            )
        );
    }

    [Fact]
    public void Enums_are_values_and_convert_for_parameters()
    {
        Assert.Equal(
            ["Friday", "true", "0", "enum"],
            Output(
                """
                import dotnet "System" as sys
                let day = sys.DayOfWeek.Friday
                print(day)
                print(day == sys.DayOfWeek.parse("Friday"))
                print(sys.String.compare("a", "A", sys.StringComparison.OrdinalIgnoreCase))
                print(type(day))
                """
            )
        );
    }

    [Fact]
    public void A_script_handles_an_event_with_on()
    {
        Assert.Equal(
            ["disposed"],
            Output(
                """
                import dotnet "System.ComponentModel" as model
                let component = model.Component()
                component.on("disposed", (e) => print("disposed"))
                component.dispose()
                """
            )
        );
    }

    [Fact]
    public void A_match_pattern_and_a_hint_can_name_a_namespaces_type()
    {
        Assert.Equal(
            ["builder of 3"],
            Output(
                """
                import dotnet "System.Text" as text
                fun size(b: text.StringBuilder) { return b.length }
                let sb = text.StringBuilder("abc")
                match (sb) {
                    text.StringBuilder b => print("builder of ${size(b)}")
                    _ => print("something else")
                }
                """
            )
        );
    }

    [Fact]
    public void A_hinted_parameter_is_checked_against_the_type()
    {
        Assert.Contains(
            "size(b: text.StringBuilder) was given a string.",
            Error(
                """
                import dotnet "System.Text" as text
                fun size(b: text.StringBuilder) { return b.length }
                size("abc")
                """
            )
        );
    }

    [Fact]
    public void A_collection_type_is_used_as_a_list()
    {
        Assert.Equal(
            ["2", "[\"Ada\", \"Grace\"]"],
            Output(
                """
                import dotnet "System.Collections.Specialized" as specialized
                let names = specialized.StringCollection()
                names.add("Ada")
                names.add("Grace")
                print(names.count())
                print(names)
                """
            )
        );
    }

    // ---- What isn't there ----

    [Fact]
    public void A_namespace_that_doesnt_exist_is_an_error()
    {
        Assert.Contains(
            "There's no .NET namespace 'System.Nope'.",
            Error("import dotnet \"System.Nope\" as nope")
        );
    }

    [Fact]
    public void A_type_named_as_a_namespace_says_how_to_import_it()
    {
        Assert.Contains(
            "'System.Text.StringBuilder' is a .NET type, not a namespace: import \"System.Text\" and use its StringBuilder.",
            Error("import dotnet \"System.Text.StringBuilder\" as sb")
        );
    }

    [Fact]
    public void Generic_type_definitions_are_left_out_and_the_error_says_why()
    {
        Assert.Contains(
            "System.Collections.Generic.List is generic, and scripts can't give type arguments",
            Error("import dotnet \"System.Collections.Generic\" as generic\nprint(generic.List)")
        );

        NativeType module = DotNetNamespaces.Find("System.Collections.Generic")!;
        Assert.NotNull(module.FindProperty("KeyNotFoundException"));
        Assert.Null(module.FindProperty("List"));
        Assert.Null(module.FindProperty("Dictionary"));
    }

    [Fact]
    public void A_host_reaches_a_generic_type_by_adding_it_closed()
    {
        SmoltRunner runner = Allowed();
        runner.Smolt.AddType<List<int>>("Numbers");
        RunResult result = runner.Run(
            """
            let xs = Numbers()
            xs.add(2)
            print(xs.count())
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["1"], result.Output);
    }

    [Fact]
    public void A_missing_type_is_reported_by_the_namespace()
    {
        Assert.Contains(
            "System.Text has no 'Nope'.",
            Error("import dotnet \"System.Text\" as text\ntext.Nope()")
        );
    }

    [Fact]
    public void Ref_structs_and_members_that_take_them_are_left_out()
    {
        NativeType module = DotNetNamespaces.Find("System")!;
        Assert.Null(module.FindProperty("Span"));
        Assert.Null(module.FindProperty("TypedReference"));
        Assert.NotNull(module.FindProperty("String"));
    }

    // ---- Caching ----

    [Fact]
    public void A_namespace_is_built_once_and_each_type_reflected_once()
    {
        NativeType first = DotNetNamespaces.Find("System.Text")!;
        Assert.Same(first, DotNetNamespaces.Find("System.Text"));
        Assert.Same(
            DotNetNamespaces.HostTypeOf(typeof(System.Text.StringBuilder)),
            first.FindProperty("StringBuilder")!.HostType!.Value
        );
    }

    [Fact]
    public void Every_type_in_a_large_namespace_can_be_made_ready_for_scripts()
    {
        foreach (
            string name in new[] { "System", "System.Text", "System.IO", "System.Collections" }
        )
        {
            foreach (NativeProperty property in DotNetNamespaces.Find(name)!.Properties)
            {
                HostType type = property.HostType!.Value;
                Assert.NotNull(type.Statics);
                _ = type.Instances;
            }
        }
    }

    // ---- The command line opts in ----

    [Fact]
    public void The_command_line_runs_scripts_and_tests_that_import_dotnet()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-dotnet-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        string script = Path.Combine(folder, "builder.smolt");
        File.WriteAllText(
            script,
            """
            import dotnet "System.Text" as text

            fun testBuilds() {
                let sb = text.StringBuilder("a")
                sb.append("b")
                assert(str(sb) == "ab")
            }
            """
        );

        TextWriter output = Console.Out,
            errors = Console.Error;
        StringWriter capturedErrors = new();
        Console.SetOut(new StringWriter());
        Console.SetError(capturedErrors);
        try
        {
            Assert.Equal(0, Program.Main([script]));
            Assert.Equal(0, Program.Main(["test", script]));
            Assert.Equal("", capturedErrors.ToString());
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(errors);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_test_runner_keeps_the_hosts_default_unless_told()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-dotnet-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        string script = Path.Combine(folder, "builder.smolt");
        File.WriteAllText(script, "import dotnet \"System.Text\" as text\nfun testIt() { }\n");
        try
        {
            Assert.Equal(1, TestRunner.Run(script, new StringWriter(), new StringWriter()));
            Assert.Equal(
                0,
                TestRunner.Run(
                    script,
                    new StringWriter(),
                    new StringWriter(),
                    new TestOptions { Imports = ImportPolicy.DotNet }
                )
            );
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
