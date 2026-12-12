<p align="center">
  <img src="logo/smolt-mascot-no-tile.svg" alt="Smolt, a young salmon blowing bubbles" height="160">
</p>

<p align="center">
  <a href="https://smolt-lang.org/"><img src="https://img.shields.io/badge/website-smolt--lang.org-1A2633" alt="The website, smolt-lang.org"></a>
  <a href="https://www.nuget.org/packages/Smolt.Cli"><img src="https://img.shields.io/nuget/v/Smolt.Cli?label=smolt%20command" alt="Smolt.Cli on NuGet"></a>
  <a href="https://www.nuget.org/packages/Smolt"><img src="https://img.shields.io/nuget/v/Smolt?label=Smolt%20library" alt="Smolt on NuGet"></a>
  <a href="https://marketplace.visualstudio.com/items?itemName=smolt.smolt"><img src="https://img.shields.io/badge/VS%20Code-Marketplace-007ACC" alt="Smolt in the VS Code Marketplace"></a>
  <a href="https://github.com/mattchanner/smolt/actions/workflows/ci.yml"><img src="https://github.com/mattchanner/smolt/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
</p>

# Smolt

**A small scripting language for .NET.** Write scripts in VS Code with checks, completion and a
debugger. Run them from the command line. Or put Smolt inside your own application, so your
users can write rules and automations, and keep each script inside limits you set.

```js
class Order {
  init(item, qty, price) {
    self.item = item
    self.qty = qty
    self.price = price
  }

  total() { return self.qty * self.price }
}

let orders = [Order("tea", 2, 3.5), Order("cake", 1, 4), Order("tea", 1, 3.5)]

let spend = Map()
orders.forEach((o) => { spend[o.item] = spend.get(o.item, 0) + o.total() })
for (let [item, amount] in spend.entries()) {
  print "${item}: ${amount.fixed(2)}"           // tea: 10.50, then cake: 4.00
}

let { item, qty } = orders[0]
print "first order: ${qty} x ${item}"           // first order: 2 x tea

fun describe(order) {
  return match (order) {
    Order o if o.qty > 1 => "${o.qty} x ${o.item}"
    Order o => "one ${o.item}"
    _ => "not an order"
  }
}

fun cheaperThan(list, limit) { return list.filter((o) => o.total() < limit) }

let cheap = orders |> cheaperThan(5) |> ((list) => list.map(describe))
print Set(cheap)                                // Set {"one cake", "one tea"}
print orders.map(describe).join(", ")           // 2 x tea, one cake, one tea
```

## Why Smolt

- **You can read it already.** The syntax is the familiar C-like kind, with no semicolons to
  type. It has lambdas, classes, `match` with patterns, destructuring, `?.` and `??`, and a
  pipeline operator. Anyone who has written JavaScript, Python or C# can follow a Smolt script.
- **It finds mistakes before they run.** Scope is checked before a script starts, so a mistyped
  name is reported straight away, not halfway through a run. Errors name the line, and the
  parser lists every syntax error at once.
- **It comes with what scripts need.** Files and folders, JSON, dates, HTTP with OAuth sign-in,
  environment variables, a test runner and a formatter are built in, with nothing to install.
- **It is at home in VS Code.** Checks as you type, completion, rename and a real debugger.
- **It fits inside your application.** A few lines of C# run a script with your objects, and
  call the functions it defines.
- **It runs scripts in isolation.** Choose what a script can touch, and stop one that runs too
  long, loops forever or prints without end.

## VS Code

The Smolt extension gives VS Code the same understanding of Smolt as the interpreter itself, so
what the editor reports is what the script will do.

- **As you type:** mistakes underlined, with quick fixes for a mistyped name or a missing
  bracket; completion after `.` that knows what a value holds; hover with the documentation
  from `//` comments; signature help for calls.
- **Getting around:** go to definition, into imported files too; find references; rename across
  files; the outline and folding.
- **Formatting:** Format Document lays every script out in the one Smolt style.
- **Debugging:** breakpoints, F5 to debug the open script with no setup, stepping in, over and
  out, the call stack, variables you can expand, and values on hover.

The extension talks to the `smolt` command through the Language Server and Debug Adapter
Protocols, so other editors that speak them can use the same features.
[Setting up VS Code](docs/tools/vscode.md)

## Embedding

Smolt is a .NET library. Give a script your own objects and functions, run it, and call what it
defines:

```csharp
SmoltLang smolt = new(output, Console.Error);
smolt.SetGlobal("order", order);                       // order.total, order.discounted(10)
smolt.SetGlobal("log", (string text) => logger.Info(text));
smolt.AddModule(typeof(TaxModule));                    // a [SmoltModule] class, as Tax.add(100)
smolt.AddType<Discount>();                             // Discount(10, "SUMMER"), d is Discount

smolt.Run(File.ReadAllText("discounts.smolt"));
double off = smolt.Call<double>("discount", order);
```

Your objects are used through their properties and methods, in camelCase; your lists and
dictionaries are changed in place, your enums are values of their own, and a script function can
handle your events or go wherever you take a delegate. There are async forms of every call for ASP.NET and UI threads, and the
editor tooling is in the library too, so your application can check its users' scripts and offer
completion that knows about its own objects. `samples/host/` is a working example: a shop whose
discount rules are a script. [Embedding Smolt in an application](docs/embedding.md)

## Running scripts in isolation

When the scripts are written by your users, decide what they may use:

```csharp
smolt.UseBuiltins(Builtins.Safe);            // no File, Dir, Env, Http, OAuth or input
smolt.Imports = ImportPolicy.Scripts;        // other scripts, but no .NET assemblies
smolt.Timeout = TimeSpan.FromSeconds(2);     // stop a script that runs too long
smolt.MaxSteps = 1_000_000;                  // or takes too many steps, on any machine
smolt.MaxOutput = 100_000;                   // or writes too much
```

A script that reaches for something it wasn't given is stopped with a clear message, and the
editor tooling reports it before the script runs. Each `SmoltLang` has its own globals and shares
nothing with another, so scripts can't see each other. Limits can't be caught by the script.
Memory isn't limited, so run code you don't trust at all in a separate process.
[What scripts may use](docs/embedding.md#choosing-what-scripts-may-use) and
[Limits](docs/embedding.md#limits)

## Getting started

Smolt is released on NuGet and the VS Code Marketplace. You need the
[.NET 10 SDK](https://dotnet.microsoft.com/download).

| To | Install |
|---|---|
| run scripts, tests and the REPL | `dotnet tool install -g Smolt.Cli` ([Smolt.Cli](https://www.nuget.org/packages/Smolt.Cli)) |
| edit and debug them in VS Code | `code --install-extension smolt.smolt` ([Marketplace](https://marketplace.visualstudio.com/items?itemName=smolt.smolt)) |
| run scripts in your own application | `dotnet add package Smolt` ([Smolt](https://www.nuget.org/packages/Smolt)) |
| write a module for scripts in .NET | `dotnet add package Smolt.Modules` ([Smolt.Modules](https://www.nuget.org/packages/Smolt.Modules)) |

Then follow [Getting started](docs/getting-started.md). [Installation](docs/installation.md)
covers updating, locked-down machines and building from the source, and
[the changelog](CHANGELOG.md) what each release brought.

## Documentation

The documentation is also a website: [smolt-lang.org](https://smolt-lang.org/).

- [Getting started](docs/getting-started.md) and [a tour of the language](docs/tour.md)
- [The language reference](docs/README.md#language-reference)
- [The command line](docs/tools/command-line.md), [VS Code](docs/tools/vscode.md) and
  [formatting](docs/tools/formatting.md)
- [Embedding Smolt in an application](docs/embedding.md)
- [All the documentation](docs/README.md)

## Also included

- **Samples** in [`samples/`](samples/README.md): a spending report from a CSV export, an on-call
  rota planner, a critical path project schedule, a maze maker and solver, a weather forecast and
  an OAuth client over HTTP, and a to-do list.
- **The Smolt editor**, a desktop editor with the same checks, completion and debugger, and a REPL
  panel, for when you want everything in one window. [The Smolt editor](docs/tools/smolt-editor.md)
- **A REPL** for trying things out: run `smolt` on its own.

## Where it came from

Smolt started life as Lox, the language from Robert Nystrom's
[*Crafting Interpreters*](https://craftinginterpreters.com/), and still has the book's shape: a
scanner, a recursive-descent parser, a resolver and a tree-walking interpreter. It has since
grown its own syntax, a standard library and its tools, so it got its own name. A smolt is a
young salmon at the stage where it leaves the river for the sea; lox is smoked salmon.

## Licence

See [LICENSE](LICENSE).
