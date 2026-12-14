using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>Members whose names start with '_' belong to their class.</summary>
public class PrivateMemberTests
{
    private const string Account = """
        class Account {
            init(owner) {
                self.owner = owner
                self._balance = 0
            }
            balance { return self._balance }
            set balance(amount) {
                if (amount < 0) throw "No overdrafts"
                self._balance = amount
            }
            _audit() { return "audited ${self.owner}" }
            audit() { return self._audit() }
            same(other) { return self._balance == other._balance }
        }

        """;

    private static RunResult Run(string source) => SmoltRunner.RunOnce(Account + source);

    [Fact]
    public void The_class_uses_its_private_members()
    {
        RunResult result = Run(
            """
            let a = Account("Ada")
            a.balance = 10
            print(a.balance, a.audit(), a.same(Account("Bo")))
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["10 audited Ada false"], result.Output);
    }

    [Theory]
    [InlineData("print(a._balance)")]
    [InlineData("a._balance = -5")]
    [InlineData("a._balance += 1")]
    [InlineData("a._balance++")]
    [InlineData("print(a._audit())")]
    [InlineData("let f = a._audit")]
    [InlineData("print(a?._balance)")]
    public void Code_outside_the_class_cant(string line)
    {
        RunResult result = Run("let a = Account(\"Ada\")\n" + line);

        Assert.True(result.HasRuntimeError);
        Assert.Contains(
            $"'_{(line.Contains("audit") ? "audit" : "balance")}' is private to Account.",
            result.Errors
        );
    }

    [Fact]
    public void A_subclass_may_use_them_on_its_own_instances()
    {
        RunResult result = Run(
            """
            class Savings < Account {
                addInterest() {
                    self._balance = self._balance + 1
                    return self._audit()
                }
            }
            let s = Savings("Cy")
            print(s.addInterest(), s.balance)
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["audited Cy 1"], result.Output);
    }

    [Fact]
    public void Another_class_cant_even_with_the_same_member_names()
    {
        RunResult result = Run(
            """
            class Spy {
                init() { self._balance = 0 }
                peek(account) { return account._balance }
            }
            print(Spy().peek(Account("Ada")))
            """
        );

        Assert.True(result.HasRuntimeError);
        Assert.Contains("'_balance' is private to Account.", result.Errors);
    }

    [Fact]
    public void Functions_and_lambdas_inside_a_method_count_as_inside()
    {
        RunResult result = Run(
            """
            class Ledger < Account {
                total(accounts) {
                    return accounts.map(a => a._balance).reduce((x, y) => x + y, 0)
                }
            }
            print(Ledger("L").total([Ledger("a"), Ledger("b")]))
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["0"], result.Output);
    }

    [Fact]
    public void Private_static_methods_are_for_the_class_too()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            class Ids {
                static next() { return Ids._format(7) }
                static _format(n) { return "#${n}" }
            }
            print(Ids.next())
            print(Ids._format(1))
            """
        );

        Assert.Equal(["#7"], result.Output);
        Assert.Contains("'_format' is private to Ids.", result.Errors);
    }

    [Fact]
    public void Maps_and_a_lone_underscore_are_not_affected()
    {
        RunResult result = SmoltRunner.RunOnce(
            """
            let m = { _id: 1 }
            m._id += 1
            print(m._id)
            class Box { init() { self._ = 3 } }
            print(Box()._)
            """
        );

        Assert.False(result.HasRuntimeError, result.Errors);
        Assert.Equal(["2", "3"], result.Output);
    }

    private static string[] Messages(string source)
    {
        LanguageService service = LanguageService.Create(Account + source);
        return service
            .Analysis.Diagnostics.Concat(service.GetNameDiagnostics())
            .Select(d => $"{d.Line - 14}:{d.Column} {d.Message}")
            .ToArray();
    }

    [Fact]
    public void The_editor_reports_use_from_outside_where_the_class_is_known()
    {
        Assert.Equal(
            ["2:9 '_balance' is private to Account.", "3:3 '_audit' is private to Account."],
            Messages(
                """
                let a = Account("Ada")
                print(a._balance)
                a._audit()
                fun unknown(x) { return x._balance }
                """
            )
        );
    }

    [Fact]
    public void The_editor_allows_use_inside_the_class_and_subclasses()
    {
        Assert.Empty(
            Messages(
                """
                class Savings < Account {
                    bump() { self._balance += 1 }
                }
                """
            )
        );
    }

    private static string[] Completions(string source)
    {
        string full = Account + source;
        int index = full.IndexOf('|');
        string before = full[..index];
        LanguageService service = LanguageService.Create(full.Remove(index, 1));
        return service
            .GetCompletions(
                before.Count(c => c == '\n') + 1,
                index - (before.LastIndexOf('\n') + 1) + 1
            )
            .Items.Select(i => i.Label)
            .ToArray();
    }

    [Fact]
    public void Completion_offers_them_only_inside_the_class()
    {
        Assert.DoesNotContain("_balance", Completions("let a = Account(\"Ada\")\na.|"));
        Assert.DoesNotContain("_audit", Completions("let a = Account(\"Ada\")\na.|"));
        Assert.Contains(
            "_audit",
            Completions("class Savings < Account {\n    bump() { self.| }\n}")
        );
    }

    [Fact]
    public void Dir_and_help_leave_them_out()
    {
        RunResult result = Run(
            """
            let a = Account("Ada")
            print(dir(a))
            help(a)
            """
        );

        Assert.DoesNotContain("_", string.Join("\n", result.Output));
    }
}
