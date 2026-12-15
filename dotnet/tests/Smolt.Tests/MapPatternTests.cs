using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>"let { name, email } = user": destructuring maps and instances.</summary>
public class MapPatternTests
{
    private static string[] Run(string source)
    {
        RunResult result = SmoltRunner.RunOnce(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void Let_takes_values_from_a_map_by_key()
    {
        Assert.Equal(
            ["Ada ada@example.com", "nil"],
            Run(
                """
                let user = { name: "Ada", email: "ada@example.com" }
                let { name, email } = user
                print("${name} ${email}")
                let { phone } = user
                print(phone)
                """
            )
        );
    }

    [Fact]
    public void A_key_can_be_bound_to_another_name_and_quoted()
    {
        Assert.Equal(
            ["Ada 36"],
            Run(
                """
                let row = { name: "Ada", "age in years": 36 }
                let { name: who, "age in years": age } = row
                print("${who} ${age}")
                """
            )
        );
    }

    [Fact]
    public void Patterns_nest()
    {
        Assert.Equal(
            ["London 1"],
            Run(
                """
                let { address: { city }, tags: [first, _] } = { address: { city: "London" }, tags: [1, 2] }
                print("${city} ${first}")
                """
            )
        );
    }

    [Fact]
    public void An_instance_gives_its_fields()
    {
        Assert.Equal(
            ["3 4"],
            Run(
                """
                class Point { init(x, y) { self.x = x; self.y = y; } }
                let { x, y } = Point(3, 4)
                print("${x} ${y}")
                """
            )
        );
    }

    [Fact]
    public void For_in_unpacks_each_map()
    {
        Assert.Equal(
            ["1 Ada", "2 Alan"],
            Run(
                """
                let users = [{ id: 1, name: "Ada" }, { id: 2, name: "Alan" }]
                for (let { id, name } in users) print("${id} ${name}")
                """
            )
        );
    }

    [Fact]
    public void Match_tests_a_map_pattern()
    {
        Assert.Equal(
            ["admin Ada", "user Alan", "not a user"],
            Run(
                """
                fun describe(u) {
                  return match (u) {
                    { role: "admin", name } => "admin ${name}",
                    { name } => "user ${name}",
                    _ => "not a user"
                  }
                }
                print(describe({ role: "admin", name: "Ada" }))
                print(describe({ name: "Alan" }))
                print(describe(5))
                """
            )
        );
    }

    [Fact]
    public void Unpacking_something_else_is_an_error()
    {
        RunResult result = SmoltRunner.RunOnce("let { a } = 5;");

        Assert.True(result.HasRuntimeError);
        Assert.Contains("Expected a map or an instance to unpack but got a number.", result.Errors);
    }

    [Fact]
    public void The_editor_doesnt_report_a_renamed_key_as_undeclared()
    {
        LanguageService service = LanguageService.Create(
            "let { name: who } = { name: \"Ada\" }\nprint(who)"
        );

        Assert.Empty(service.GetNameDiagnostics());
    }
}
