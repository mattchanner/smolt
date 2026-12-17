namespace Smolt.Tests;

/// <summary>help(value) prints what a value is and has; dir(value) lists the names after 'value.'.</summary>
public class HelpTests
{
    private const string Shapes = """
        // Something with an area.
        class Shape {
            // A name to print.
            describe() { return "a shape"; }
        }

        // A circle of a given radius.
        class Circle < Shape {
            init(r) { self.r = r; }
            // The area, worked out each time it is read.
            area { return 3.14159 * self.r * self.r; }
            // Makes a circle of radius 1.
            static unit() { return Circle(1); }
        }

        // Adds two numbers,
        // the second 1 if not given.
        fun add(a, b = 1) { return a + b; }

        // Doubles a number.
        let twice = x => x * 2;

        let count = 3;

        """;

    // The runner drops blank lines, so the expected help below has none.
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    private static string Help(string expression) =>
        string.Join("\n", Run(Shapes + $"help({expression});"));

    [Fact]
    public void Help_with_no_value_lists_the_built_ins()
    {
        string help = string.Join("\n", Run("help();"));

        Assert.Contains(
            "Date, Dir, Env, Error, File, Hash, Http, Json, Log, Math, OAuth, Path, Random",
            help
        );
        Assert.Contains("clock, dir, help, input,", help);
    }

    [Fact]
    public void Help_on_a_built_in_module_shows_each_function_with_its_documentation()
    {
        string help = Help("Http");

        Assert.StartsWith("Module Http\n    HTTP requests.", help);
        Assert.Contains(
            "    Http.get(url)\n    Http.get(url, options)\n        Sends a GET request and returns the response.\n        Returns a HttpResponse.",
            help
        );
    }

    [Fact]
    public void Help_on_a_module_value_lists_it_under_values()
    {
        Assert.Contains(
            "Values\n    Math.E = 2.718281828459045\n        The base of natural logarithms, 2.71828…\n    Math.PI = 3.14159",
            Help("Math")
        );
    }

    [Fact]
    public void Help_on_a_built_in_function_shows_its_forms()
    {
        Assert.Equal(
            "input()\ninput(prompt)\n    Reads a line typed by the user, after showing the prompt. Returns nil if there is no more input.",
            Help("input")
        );
    }

    [Fact]
    public void Help_on_a_module_function_names_the_module()
    {
        Assert.StartsWith("Math.abs(x)\n", Help("Math.abs"));
    }

    [Fact]
    public void Help_on_a_method_of_a_value_names_its_type_and_says_what_it_returns()
    {
        Assert.Equal(
            "list.join()\nlist.join(separator)\n    Joins the items' printed forms into one string, with the separator between them.\n    Returns a string.",
            Help("[1].join")
        );
    }

    [Fact]
    public void Help_on_a_string_lists_the_string_methods()
    {
        string help = Help("\"hi\"");

        Assert.StartsWith("A string: \"hi\"\n", help);
        Assert.Contains("Methods\n", help);
        Assert.Contains("    string.upper()\n", help);
    }

    [Fact]
    public void Help_on_a_function_shows_its_parameters_and_the_comments_above_it()
    {
        Assert.Equal(
            "add(a, b = 1)\n    Adds two numbers,\n    the second 1 if not given.",
            Help("add")
        );
    }

    [Fact]
    public void Help_on_a_lambda_shows_the_comments_above_its_let()
    {
        Assert.Equal("(x) => ...\n    Doubles a number.", Help("twice"));
    }

    [Fact]
    public void Help_on_a_class_lists_its_methods_with_inherited_ones_marked()
    {
        Assert.Equal(
            """
            class Circle < Shape
                A circle of a given radius.
            Methods
                area (getter)
                    The area, worked out each time it is read.
                describe()  (from Shape)
                    A name to print.
                init(r)
            Static methods
                Circle.unit()
                    Makes a circle of radius 1.
            """.ReplaceLineEndings("\n"),
            Help("Circle")
        );
    }

    [Fact]
    public void Help_on_an_instance_shows_its_fields()
    {
        string help = Help("Circle(2)");

        Assert.StartsWith("An instance of class Circle < Shape\n", help);
        Assert.Contains("Fields\n    r = 2\n", help);
        Assert.Contains("Methods\n", help);
    }

    [Fact]
    public void Help_on_an_imported_script_lists_its_classes_functions_and_values()
    {
        string folder = Directory.CreateTempSubdirectory("smolt-help").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "shapes.smolt"), Shapes);
            SmoltRunner runner = new();
            runner.Smolt.BaseDirectory = folder;
            RunResult result = runner.Run("import \"shapes.smolt\" as shapes;\nhelp(shapes);");
            Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
            string help = string.Join("\n", result.Output);

            Assert.StartsWith(
                "Module shapes\n    From " + Path.Combine(folder, "shapes.smolt"),
                help
            );
            Assert.Contains(
                "Classes\n    class Circle < Shape\n        A circle of a given radius.\n    class Shape\n",
                help
            );
            Assert.Contains("Functions\n    add(a, b = 1)\n", help);
            Assert.Contains("    twice = (x) => ...\n        Doubles a number.", help);
            Assert.EndsWith("Values\n    count = 3", help);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("5", "A number: 5")]
    [InlineData("true", "A boolean: true")]
    [InlineData("nil", "nil: no value.")]
    public void Help_on_a_simple_value_says_what_it_is(string value, string first)
    {
        Assert.StartsWith(first, Help(value));
    }

    [Fact]
    public void Help_returns_nil_so_the_repl_shows_nothing_more()
    {
        Assert.Equal("nil", Run("print(help(5) ?? \"nil\");")[^1]);
    }

    [Theory]
    [InlineData(
        "Http",
        "[\"all\", \"delete\", \"get\", \"patch\", \"post\", \"put\", \"request\"]"
    )]
    [InlineData("Circle(2)", "[\"area\", \"describe\", \"init\", \"r\"]")]
    [InlineData("Circle", "[\"unit\"]")]
    [InlineData("\"x\".trim", "[]")]
    [InlineData("true", "[]")]
    [InlineData(
        "5",
        "[\"abs\", \"ceiling\", \"fixed\", \"floor\", \"isExact\", \"isWhole\", \"round\"]"
    )]
    [InlineData("add", "[]")]
    public void Dir_lists_the_names_that_can_follow_a_dot(string value, string names)
    {
        Assert.Equal(names, Run(Shapes + $"print(dir({value}));")[^1]);
    }

    [Fact]
    public void Dir_on_a_module_value_includes_it()
    {
        Assert.Contains("\"PI\"", Run($"print(dir(Math));")[^1]);
    }

    [Fact]
    public void Dir_with_no_value_lists_the_globals_including_the_built_ins()
    {
        string names = Run("let mine = 1;\nprint(dir());")[^1];

        Assert.Contains("\"mine\"", names);
        Assert.Contains("\"Http\"", names);
        Assert.Contains("\"help\"", names);
    }

    [Fact]
    public void A_blank_line_between_a_comment_and_a_function_means_it_isnt_documentation()
    {
        Assert.Equal(["f()"], Run("// Not about f.\n\nfun f() {}\nhelp(f);"));
    }
}
