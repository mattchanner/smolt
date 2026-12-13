# Smolt

Smolt is the scripting language for your .NET application. This package runs Smolt scripts inside your
application: give scripts your own objects and functions, call the functions they define, choose
what they may touch, and stop one that runs too long.

```csharp
using Smolt;
using Smolt.Runtime;

SmoltLang smolt = new(
    Console.Out, Console.Error);
smolt.SetGlobal("taxRate", 0.2m);
smolt.Run("""
    fun withTax(amount) {
        return amount * (1 + taxRate)
    }
    """);

decimal total = smolt.Call<decimal>(
    "withTax", 100);   // 120
```

Scripts can use files, the network and environment variables unless you say otherwise. For
scripts you don't trust, keep them to the safe built-ins and set limits:

```csharp
smolt.UseBuiltins(Builtins.Safe);
smolt.Imports = ImportPolicy.None;
smolt.Timeout = TimeSpan.FromSeconds(1);
```

A script run often can be compiled once and shared by any number of `SmoltLang`s, on any threads:

```csharp
SmoltScript rules =
    SmoltLang.Compile(source);
smolt.Run(rules);
```

See [Embedding Smolt in an application](https://smolt-lang.org/docs/embedding.html)
for the whole hosting API, and the [language reference](https://smolt-lang.org/docs/)
for the language itself. The `smolt` command (scripts, tests, the REPL, the formatter and the
editor tooling) is the `Smolt.Cli` .NET tool.
