namespace Smolt.Tests;

public class ForInTests
{
    [Fact]
    public void Loops_over_lists_sets_map_keys_and_strings()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let x in [1, 2]) print(x);
            for (let x in Set([3, 4])) print(x);
            let m = Map(); m["a"] = 1; m["b"] = 2;
            for (let k in m) print(k);
            for (let c in "hi") print(c);
            """
        );

        Assert.Equal(["1", "2", "3", "4", "a", "b", "h", "i"], result.Output);
        Assert.False(result.HasError, result.Errors);
    }

    [Fact]
    public void Range_counts_up_down_and_by_steps()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            print(range(3));
            print(range(2, 5));
            print(range(0, 10, 3));
            print(range(3, 0, -1));
            print(range(0));
            """
        );

        Assert.Equal(["[0, 1, 2]", "[2, 3, 4]", "[0, 3, 6, 9]", "[3, 2, 1]", "[]"], result.Output);
    }

    [Fact]
    public void A_zero_step_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("print(range(0, 5, 0));");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("step", result.Errors);
    }

    [Fact]
    public void Break_continue_and_return_work_inside()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let i in range(10)) { if (i == 1) continue; if (i == 3) break; print(i); }
            fun firstEven(xs) { for (let x in xs) { if (x % 2 == 0) return x; } return nil; }
            print(firstEven([1, 3, 8, 10]));
            """
        );

        Assert.Equal(["0", "2", "8"], result.Output);
    }

    [Fact]
    public void Each_pass_has_its_own_variable_for_closures()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let fs = [];
            for (let i in range(3)) fs.add(() => i);
            print(fs.map((f) => f()));
            """
        );

        Assert.Equal(["[0, 1, 2]"], result.Output);
    }

    [Fact]
    public void A_closure_made_deeper_in_the_body_still_keeps_its_pass()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let fs = [];
            for (let [k, v] in [["a", 1], ["b", 2]]) {
              if (v > 0) {
                fun show() { return k + v; }
                fs.add(show);
              }
            }
            for (let x in [10, 20]) {
              for (let y in [1, 2]) fs.add(() => x + y);
            }
            print(fs.map((f) => f()));
            """
        );

        Assert.Equal(["[\"a1\", \"b2\", 11, 12, 21, 22]"], result.Output);
    }

    [Fact]
    public void A_loop_with_no_closures_sees_each_item_in_turn()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let seen = [];
            for (let [a, b] in [[1, 2], [3, 4]]) {
              let sum = a + b;
              seen.add(sum);
            }
            for (let { name, ...rest } in [{ name: "x", n: 1 }, { name: "y" }])
              seen.add(name + rest.count);
            print(seen);
            """
        );

        Assert.Equal(["[3, 7, \"x1\", \"y0\"]"], result.Output);
    }

    [Fact]
    public void The_loop_variable_is_scoped_to_the_loop()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            for (let x in [1]) {}
            print(x);
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Undefined variable 'x'", result.Errors);
    }

    [Fact]
    public void Changing_the_list_inside_the_loop_does_not_change_the_passes()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let xs = [1, 2];
            for (let x in xs) xs.add(x * 10);
            print(xs);
            """
        );

        Assert.Equal(["[1, 2, 10, 20]"], result.Output);
    }

    [Fact]
    public void Looping_over_something_else_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("for (let x in 5) print(x);");

        Assert.True(result.HasRuntimeError);
        Assert.Contains(
            "Can only loop over a list, set, map, string, generator or an instance with iterate(), not a number",
            result.Errors
        );
    }

    [Fact]
    public void Works_inside_functions_and_nested_loops()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            fun pairs(n) {
                let out = [];
                for (let a in range(n)) for (let b in range(a)) out.add([a, b]);
                return out;
            }
            print(pairs(3));
            """
        );

        Assert.Equal(["[[1, 0], [2, 0], [2, 1]]"], result.Output);
    }
}
