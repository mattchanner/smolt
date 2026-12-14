using Smolt.Tooling;

namespace Smolt.Tests;

public class FormatterTests
{
    private static string Format(string source) => Formatter.Format(source.Replace("\r\n", "\n"));

    private static void Formats(string before, string after) =>
        Assert.Equal(after.Replace("\r\n", "\n"), Format(before));

    [Fact]
    public void Indents_each_block_four_spaces()
    {
        Formats(
            """
            fun f(x) {
              if (x) {
            print(x)
                    }
            }
            """,
            """
            fun f(x) {
                if (x) {
                    print(x)
                }
            }

            """
        );
    }

    [Fact]
    public void Puts_one_space_around_operators_and_after_commas()
    {
        Formats(
            "let x=a+b*c-  d\nprint(f( 1 ,2,  [3,4] ))\n",
            "let x = a + b * c - d\nprint(f(1, 2, [3, 4]))\n"
        );
    }

    [Fact]
    public void Keeps_prefix_and_postfix_operators_on_their_operand()
    {
        Formats(
            "let a = - x\nlet b = ! done\ni ++\n-- j\nprint(a - -b)\nreturn -1\n",
            "let a = -x\nlet b = !done\ni++\n--j\nprint(a - -b)\nreturn -1\n"
        );
    }

    [Fact]
    public void Separates_keywords_from_their_brackets_but_not_calls()
    {
        Formats(
            "if(x){print(f (1))}\nwhile(go) step()\nlet y = xs [0]\n",
            "if (x) { print(f(1)) }\nwhile (go) step()\nlet y = xs[0]\n"
        );
    }

    [Fact]
    public void Spaces_a_ternarys_colon_but_not_a_map_keys_or_a_hints()
    {
        Formats(
            "let m = {a:1, b : x?1:2}\nfun f(n : number) : string { return n>0?\"+\":\"-\" }\n",
            "let m = { a: 1, b: x ? 1 : 2 }\nfun f(n: number): string { return n > 0 ? \"+\" : \"-\" }\n"
        );
    }

    [Fact]
    public void Leaves_empty_braces_and_brackets_closed()
    {
        Formats("let m = { }\nlet xs = [ ]\nf( )\n", "let m = {}\nlet xs = []\nf()\n");
    }

    [Fact]
    public void Indents_a_statement_under_if_or_else_without_braces()
    {
        Formats(
            """
            if (x)
            print(1)
            else
            print(2)
            for (let i in xs)
            if (i)
            print(i)
            print("done")
            """,
            """
            if (x)
                print(1)
            else
                print(2)
            for (let i in xs)
                if (i)
                    print(i)
            print("done")

            """
        );
    }

    [Fact]
    public void Indents_lines_that_continue_an_expression()
    {
        Formats(
            """
            let total = a +
            b +
            c
            let names = people
            .filter((p) => p.active)
            |> sorted
            print(total)
            """,
            """
            let total = a +
                b +
                c
            let names = people
                .filter((p) => p.active)
                |> sorted
            print(total)

            """
        );
    }

    [Fact]
    public void Indents_a_ternarys_branches_on_lines_of_their_own()
    {
        Formats(
            """
            let settings = File.exists(path)
            ? Json.parse(File.read(path))
            : {}
            fun sign(n) {
            return n > 0
            ? "+"
            : "-"
            }
            let m = {
            a: 1,
            b: done
            ? 1
            : 2
            }
            """,
            """
            let settings = File.exists(path)
                ? Json.parse(File.read(path))
                : {}
            fun sign(n) {
                return n > 0
                    ? "+"
                    : "-"
            }
            let m = {
                a: 1,
                b: done
                    ? 1
                    : 2
            }

            """
        );
    }

    [Fact]
    public void Indents_brackets_opened_on_one_line_once()
    {
        Formats(
            """
            run({
            name: "a",
            items: [
            1, 2
            ]
            })
            """,
            """
            run({
                name: "a",
                items: [
                    1, 2
                ]
            })

            """
        );
    }

    [Fact]
    public void Keeps_strings_and_interpolations_as_written()
    {
        Formats(
            "print(\"a  b ${ x+1 } c\"+\"${f( \"y\" )}\")\n",
            "print(\"a  b ${ x+1 } c\" + \"${f( \"y\" )}\")\n"
        );
    }

    [Fact]
    public void Keeps_a_string_that_spans_lines()
    {
        Formats("if (x) {\nprint(\"one\n  two\")\n}\n", "if (x) {\n    print(\"one\n  two\")\n}\n");
    }

    [Fact]
    public void Keeps_comments_and_the_columns_they_line_up_in()
    {
        Formats(
            """
            // Totals.
              let a = 1      // one
            let bb = 22    // two
            fun f() {
            // inside
            }
            """,
            """
            // Totals.
            let a = 1      // one
            let bb = 22    // two
            fun f() {
                // inside
            }

            """
        );
    }

    [Fact]
    public void Keeps_items_lined_up_after_commas()
    {
        Formats(
            "let rows = [\n    [\"a\",   1],\n    [\"bbb\", 22]\n]\n",
            "let rows = [\n    [\"a\",   1],\n    [\"bbb\", 22]\n]\n"
        );
    }

    [Fact]
    public void Keeps_one_blank_line_at_most_and_none_inside_the_ends_of_a_block()
    {
        Formats(
            "\n\nlet a = 1\n\n\n\nlet b = 2\nfun f() {\n\n    print(a)\n\n}\n\n\n",
            "let a = 1\n\nlet b = 2\nfun f() {\n    print(a)\n}\n"
        );
    }

    [Fact]
    public void Ends_with_one_line_break_and_no_trailing_spaces()
    {
        Formats("print(1)   \nprint(2)", "print(1)\nprint(2)\n");
    }

    [Fact]
    public void Keeps_the_files_line_endings()
    {
        Assert.Equal(
            "if (x) {\r\n    print(1)\r\n}\r\n",
            Formatter.Format("if (x) {\r\nprint(1)\r\n}")
        );
    }

    [Fact]
    public void Lays_out_setters_as_methods()
    {
        Formats(
            """
            class Circle {
              area { return self._area }
                set   area( value ){
                  self._area = value
                }
              static   set  count(n){ print(n) }
              set(k,v){ return k }
            }
            """,
            """
            class Circle {
                area { return self._area }
                set area(value) {
                    self._area = value
                }
                static set count(n) { print(n) }
                set(k, v) { return k }
            }

            """
        );
    }

    [Fact]
    public void Lays_out_an_enum_on_one_line_as_written()
    {
        Formats(
            "enum Status {Pending,Shipped ,  Delivered}\nenum   E{}\n",
            "enum Status { Pending, Shipped, Delivered }\nenum E {}\n"
        );
    }

    [Fact]
    public void Lays_out_an_enum_one_member_a_line_as_written()
    {
        Formats(
            "enum Level {\n  Low=1\n      Mid,\n  High = -3,\n}\n",
            "enum Level {\n    Low = 1\n    Mid,\n    High = -3,\n}\n"
        );
    }

    [Fact]
    public void Indents_value_patterns_like_other_arms()
    {
        Formats(
            "let x = match (s) {\nStatus.Pending => 1,\n    _ => 2\n}\n",
            "let x = match (s) {\n    Status.Pending => 1,\n    _ => 2\n}\n"
        );
    }

    [Fact]
    public void Leaves_a_script_with_syntax_errors_alone()
    {
        string broken = "fun f( {\n  print(1)\n";
        Assert.Equal(broken, Formatter.Format(broken));
    }

    [Fact]
    public void Formatting_twice_changes_nothing_more()
    {
        string once = Format(
            "class A < B {\ninit(x){base.init(x)\nself.items=[...x]}\nstatic make(){return A(1)}\n}\n"
        );

        Assert.Equal(once, Formatter.Format(once));
        Assert.True(Formatter.IsFormatted(once));
    }

    public static TheoryData<string> Scripts()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "samples")))
            root = Path.GetDirectoryName(root)!;

        return new(
            Directory
                .GetFiles(Path.Combine(root, "samples"), "*.smolt", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(Path.Combine(root, "benchmarks"), "*.smolt"))
                .Append(
                    Path.Combine(root, "dotnet", "src", "SmoltEditor", "Assets", "welcome.smolt")
                )
                .Where(path => !path.Split(Path.DirectorySeparatorChar).Contains("bin"))
                .Select(path => Path.GetRelativePath(root, path))
                .Order()
        );
    }

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Every_sample_formats_without_changing_its_tokens_and_stays_formatted(string path)
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "samples")))
            root = Path.GetDirectoryName(root)!;
        string source = File.ReadAllText(Path.Combine(root, path));

        string once = Formatter.LayOut(source, SmoltLang.Analyze(source));

        Assert.True(Formatter.SameTokens(source, once), $"{path} lost or changed a token.");
        Assert.Equal(once, Formatter.LayOut(once, SmoltLang.Analyze(once)));
    }

    [Fact]
    public void Spaces_bitwise_operators_and_holds_a_prefix_tilde_to_its_operand()
    {
        Formats(
            "let a=~x&0xff|y<<2\nb>>=1\nc|=d~e\nlet n = -~x\n",
            "let a = ~x & 0xff | y << 2\nb >>= 1\nc |= d ~ e\nlet n = -~x\n"
        );
    }

    [Fact]
    public void A_line_ending_in_a_bitwise_operator_continues_on_the_next()
    {
        Formats("let mask = a |\nb |\nc\n", "let mask = a |\n    b |\n    c\n");
    }
}
