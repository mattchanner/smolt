using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"outer: for (...)" with "break outer" and "continue outer".</summary>
public class LabelledLoopTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.Equal("", result.Errors);
        return result.Output;
    }

    [Fact]
    public void Break_with_a_label_leaves_that_loop()
    {
        string[] output = Run(
            """
            search: for (let row in [[1, 2], [3, -4], [5, 6]]) {
                for (let cell in row) {
                    if (cell < 0) break search
                    print(cell)
                }
            }
            print("done")
            """
        );

        Assert.Equal(["1", "2", "3", "done"], output);
    }

    [Fact]
    public void Continue_with_a_label_goes_on_with_that_loop()
    {
        string[] output = Run(
            """
            rows: for (let r = 0; r < 3; r++) {
                for (let c = 0; c < 3; c++) {
                    if (c > r) continue rows
                    print("${r}${c}")
                }
            }
            """
        );

        Assert.Equal(["00", "10", "11", "20", "21", "22"], output);
    }

    [Fact]
    public void While_loops_take_labels_and_a_plain_break_is_still_the_innermost()
    {
        string[] output = Run(
            """
            let n = 0
            outer: while (n < 3) {
                n++
                while (true) {
                    if (n == 2) continue outer
                    break
                }
                print(n)
            }
            """
        );

        Assert.Equal(["1", "3"], output);
    }

    [Fact]
    public void Labels_work_in_generators()
    {
        string[] output = Run(
            """
            fun pairs() {
                each: for (let a in [1, 2, 3]) {
                    for (let b in [1, 2]) {
                        if (a == 2) continue each
                        if (a == 3) break each
                        yield [a, b]
                    }
                }
                yield "end"
            }
            print(pairs().toList())
            """
        );

        Assert.Equal(["[[1, 1], [1, 2], \"end\"]"], output);
    }

    [Fact]
    public void A_label_no_loop_around_has_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("while (true) {\n    break nowhere\n}");

        Assert.Contains("There's no loop labelled 'nowhere' around this break.", result.Errors);
    }

    [Fact]
    public void A_function_cant_break_a_loop_outside_it()
    {
        RunResult result = SmoltRunner.RunOnce(
            "outer: for (let x in [1]) {\n    let f = () => {\n        for (let y in [2]) continue outer\n    }\n}"
        );

        Assert.Contains("There's no loop labelled 'outer' around this continue.", result.Errors);
    }

    [Fact]
    public void A_label_used_twice_around_one_loop_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce(
            "a: for (let x in [1]) {\n    a: for (let y in [2]) {\n        break a\n    }\n}"
        );

        Assert.Contains("'a' already labels a loop around this one.", result.Errors);
    }

    [Fact]
    public void The_editor_doesnt_report_labels_as_undeclared()
    {
        LanguageService service = LanguageService.Create(
            "outer: for (let x in [1, 2]) {\n    for (let y in [3]) {\n        if (y > x) break outer\n        continue outer\n    }\n}"
        );

        Assert.Empty(service.Analysis.Diagnostics);
        Assert.Empty(service.GetNameDiagnostics());
    }
}
