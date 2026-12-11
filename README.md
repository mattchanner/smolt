<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="logo/smolt-logo-dark.svg">
    <img src="logo/smolt-logo-light.svg" alt="Smolt" height="96">
  </picture>
</p>

# Smolt

Smolt is a small, dynamically typed scripting language with a desktop editor, written in C# on .NET 10.

It started life as Lox, the language from Robert Nystrom's [*Crafting Interpreters*](https://craftinginterpreters.com/), and still has the book's shape: a scanner, a recursive-descent parser, a resolver and a tree-walking interpreter. Since then it has grown its own syntax, a standard library and an editor, so it got its own name. A smolt is a young salmon at the stage where it leaves the river for the sea; lox is smoked salmon. The logo is a smolt mid-change: turning silver towards the head, with the stripes it had as a young fish (parr marks) fading away. The artwork is in `logo/`: `smolt-mark.svg` is the master, and `python logo/build-icons.py` (Edge and Pillow) renders it into `smolt.ico` (the icon of the editor window and of both executables) and `smolt-256.png`.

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
print spend                                     // Map {"tea": 10.5, "cake": 4}

fun cheaperThan(list, limit) { return list.filter((o) => o.total() < limit) }

let cheap = orders |> cheaperThan(5) |> ((list) => list.map((o) => o.item))
print Set(cheap)                                // Set {"cake", "tea"}
print "items: " + orders.map((o) => o.item).join(", ")
```

## Getting started

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project dotnet/src/SmoltEditor                     # the editor, which opens a tour of the language
dotnet run --project dotnet/src/Smolt.Cli -- script.smolt       # run a script
dotnet run --project dotnet/src/Smolt.Cli -- script.smolt a b   # run it with arguments, which it reads as Env.args
dotnet run --project dotnet/src/Smolt.Cli -- test script.smolt  # run the script's tests
dotnet run --project dotnet/src/Smolt.Cli -- fmt samples        # format scripts, or every script in a folder
dotnet run --project dotnet/src/Smolt.Cli -- lsp                # the language server, for other editors
dotnet run --project dotnet/src/Smolt.Cli -- dap                # the debug adapter, for other editors
dotnet run --project dotnet/src/Smolt.Cli                       # a REPL
dotnet test dotnet/Smolt.sln                                    # the tests
```

Scripts use the `.smolt` extension. `.lox` files from before the rename still open and run.

The REPL starts with a small fish and how to quit. Each entry runs as soon as it is complete, so `1 + 2` runs at the first Enter. An entry left open, such as `fun double(n) {`, a list still waiting for its `]` or a line ending in `+`, carries on at a `...` prompt until it is complete. An empty line runs whatever has been typed. Because a line ending in `}` is complete, an `else` goes on the same line as the `}` before it. An expression typed on its own shows its value, as in Python or Node: `1 + 2` shows `3`, `names.count()` the count, and a string shows in quotes. Declarations and `print` work as in a script, and a value of `nil` shows nothing, so a call that gives nothing stays quiet.

The command-line runner exits with `65` for a syntax or scope error and `70` for a runtime error, so scripts can be used from build tools.

`smolt test script.smolt` runs the script's tests: each function whose name starts with `test` and that takes no arguments, in the order they are written. The script runs again before each test, so every test starts from fresh globals. A test passes when it ends without an error, so `assert` is the usual way to check something. A failed test shows its error and what it printed, and the exit code is `1` when any test failed.

```js
fun add(a, b) { return a + b }

fun testAdds() { assert(add(1, 2) == 3) }
fun testAddsNegatives() { assert(add(1, -1) == 0, "1 + -1 should be 0") }
```

## The language

### Statements and semicolons

A statement ends at the end of its line, so `;` is optional. It is only needed to put two statements on one line:

```
let price = 12
let tax = price * 0.2; print tax
```

A statement carries on to the next line when:

- the line is inside `( )` or `[ ]`, as in a call whose arguments are spread over several lines;
- the line ends with an operator, `,` or `=`;
- the next line starts with an operator that can't start a statement, such as `.`, `|>`, `+`, `*`, `??`, `?`, `:`, `and` or `or`.

A line that starts with `(`, `[`, `-`, `++` or `--` starts a new statement, because each of those can also start one. So `total` followed by a line `(a + b) |> show` is two statements, not a call, and `let a = b` followed by `-c` is not a subtraction. Write the operator at the end of the first line to carry on: `let a = b -` then `c`.

A `return` takes a value only if it starts on the same line, so `return` on a line of its own returns `nil`.

### Values and types

| Type | Examples | Notes |
|---|---|---|
| number | `42`, `3.75` | All numbers are 64-bit floating point. |
| string | `"text"`, `"total: ${n}"` | Escapes: `\n \t \r \" \\ \$`. Strings can't be changed. |
| boolean | `true`, `false` | |
| nil | `nil` | The absence of a value. |
| list | `[1, "two", nil]` | Ordered, indexed from 0. |
| set | `Set([1, 2])` | Unique values. |
| map | `{ name: "Ada", "content-type": "json" }` | Keys to values. |
| function | `fun f() {}`, `(x) => x * 2` | Functions are values. |
| class, instance | `class Shape {}`, `Shape()` | |

`type(value)` names a value's type as a string.

**Truthiness.** Only `nil` and `false` are false. `0`, `""` and `[]` are all true. `and` and `or` stop early and return one of their operands, so `name or "anonymous"` gives a default.

**Equality.** `==` compares numbers, strings, booleans and `nil` by value, and lists, sets and maps by their contents (`[1, [2]] == [1, [2]]` is true). Instances, functions and classes are equal only to themselves. Numbers compare exactly, so `0.1 + 0.2 == 0.3` is false, as in most languages.

**Text and `+`.** `+` adds numbers. If either side is a string, the other side is converted to its printed form, so `"total: " + 3` is `"total: 3"`. With a list on the left, `+` joins two lists or appends an item. With two sets, it's their union.

### Variables and scope

```js
let count = 0            // 'let' declares; a variable without a value starts as nil
count = count + 1
count++                  // ++ and -- work on variables and on list and map items
count += 10              // also -=, *=, /= and %=

let [x, y] = [3, 4]      // unpacks a list into variables
let { name, email: address } = user   // takes values from a map, or an instance's fields, by key

{
  let count = "inner"    // a block makes a new scope
}
```

Unpacking a list needs exactly that many items. Unpacking a map gives `nil` for a key it doesn't have, and `{ name: who }` keeps the value under another name; a key that isn't a name is quoted, `{ "full name": who }`. Both kinds nest, and work in `for` loops (`for (let { id, name } in users)`) and as `match` patterns, where `{ role: "admin", name }` fits a map whose role is "admin".

Scope is lexical, and the resolver checks it before anything runs. Using a local variable in its own initializer, or declaring the same name twice in one scope, is an error found before the script starts.

### Operators

From loosest to tightest:

| Operators | |
|---|---|
| `=` `+=` `-=` `*=` `/=` `%=` | assignment (right to left) |
| `? :` | `cond ? a : b`, right to left |
| `??` | `a ?? b` is `b` only when `a` is `nil` |
| `\|>` | pipeline (left to right) |
| `or`, `and` | logical, stopping early |
| `==` `!=` `in` | equality; `x in xs` is true when a list or set holds `x`, a map has the key `x`, or a string contains the text `x` |
| `<` `<=` `>` `>=` | comparison of numbers, or of strings |
| `+` `-` | |
| `*` `/` `%` | `%` is the remainder |
| `-x` `!x` `++x` `--x` | prefix |
| `^` | power, right to left: `2 ^ 3 ^ 2` is `2 ^ 9` |
| `x++` `x--` | postfix |
| `f()` `a.b` `a[i]` `a?.b` `a?.[i]` | calls, properties, indexing; `?.` gives `nil` when `a` is `nil`, skipping the rest of the chain |

`^` binds tighter than a minus sign in front of it, so `-2 ^ 2` is `-4`, as in maths.

`??` differs from `or` in treating `false`, `0` and `""` as values: `settings["volume"] ?? 5` keeps a volume of `0`. `?.` goes with it for values that may be missing: `response.json()?.["user"]?.["name"] ?? "anonymous"` gives the name, or "anonymous" if the user or the name is missing. When the value left of a `?.` is `nil`, nothing more of the chain runs, not even the arguments of a call in it. A compound assignment works out its target once, so `counts[next()] += 1` calls `next` once.

### Control flow

```js
if (score > 90) print "great"; else print "ok"

while (n < 100) n = n * 2

for (let i = 0; i < 10; i++) {
  if (i % 2 == 0) continue
  if (i > 7) break
  print i
}

for (let name in ["ada", "grace"]) print name    // lists, sets, strings, and a map's keys
for (let i in range(3)) print i                  // 0, 1, 2; also range(start, end, step)
for (let [key, value] in ages.entries()) print key + ": " + value

match (shape) {
  0 => print "zero"
  [a, b] => print "a pair"                       // a list of exactly two items
  Circle c if c.radius > 10 => print "a big circle"
  Circle c => print "a circle"                   // an instance of Circle or a subclass
  _ => print "something else"
}

let size = match (n) {                           // where a value is expected, match gives one
  0 => "none"
  1 => "one"
  _ => "many"
}
let sign = match (n) { 0 => "zero", _ if n < 0 => "negative", _ => "positive" }
```

A `for ... in` loop walks a copy of the collection, so changing it inside the loop doesn't change the passes. A `match` at the start of a statement runs the first arm that fits, and nothing if none do. Anywhere else, such as after `=` or `return` or as an argument, it is an expression: each arm gives a value, and the match is the value of the first arm that fits. Arms end at the end of their line or at a `,`. When no arm fits a match expression it is an error, so end with `_ =>` to give a default. A pattern is a literal, `_` (anything), a name (anything, kept under that name), `[p, q]` or `ClassName name` (`shapes.Circle c` for a class from an imported module), and patterns nest: `[Circle c, _]`.

### Functions and lambdas

```js
fun fib(n) {
  if (n < 2) return n
  return fib(n - 1) + fib(n - 2)
}

let square = (x) => x * x              // an expression body is returned
let add = (a, b) => a + b
let twice = x => x * 2                 // one parameter needs no parentheses
let positive = (n) => {                // a block body uses 'return'
  if (n < 0) return 0
  return n
}
```

Parameters can have defaults, which are worked out at each call and can use the parameters before them:

```js
fun greet(name, greeting = "Hello") { print "${greeting}, ${name}!" }
greet("Ada")                           // Hello, Ada!
let area = (w, h = w) => w * h         // area(3) is 9
```

The last parameter can start with `...` to collect the arguments left over as a list, which is empty when there are none. `...` in a call spreads a list or a set into the arguments, in a list literal it spreads one list into another, and in a map literal it copies the entries of another map, with later entries winning:

```js
fun log(level, ...parts) { print "${level}: ${parts.join(" ")}" }
log("info", "saved", 3, "files")       // info: saved 3 files
let words = ["a", "b"]
log("debug", ...words)                 // debug: a b
let all = [...words, "c"]              // ["a", "b", "c"]
let settings = { ...defaults, ...options }
```

Functions are values: they can be stored, passed and returned, and they capture the variables around them (closures). A function with no `return` gives `nil`. The older `lambda (x) { return x }` form from the original dialect still works.

Parameters, variables and what a function returns can carry a type hint after a `:`. A hint is `number`, `string`, `boolean`, `list`, `set`, `map`, `function`, `any` or a class, such as `Circle` or `shapes.Circle`. Hints are for the editor, which completes, describes and checks with them; the script runs the same with or without them, and a value of another type isn't an error.

```js
fun area(c: Circle, scale: number = 1): number { return c.area() * scale }
let names: list = []
let twice = (x: number) => x * 2
```

### The pipeline operator

`x |> f` is `f(x)`, and `x |> f(a, b)` is `f(x, a, b)`: the value on the left becomes the **first argument** of the call on the right. A chain reads in the order things happen:

```js
fun clamp(n, low, high) { return Math.min(Math.max(n, low), high) }

let result = "12.5"
  |> num               // num("12.5")
  |> square            // square(12.5)
  |> clamp(0, 150)     // clamp(156.25, 0, 150)
print result           // 150
```

This is the Elixir style of pipe rather than the F# one. F#'s `x |> f a` relies on every function being curried, which would clash with Smolt's argument-count checks and make errors much harder to understand. Putting the value first needs nothing new at runtime: the parser rewrites each pipe into an ordinary call. Methods already chain with `.`, so pipes are mostly for standalone functions. An arrow lambda on the right needs parentheses, `x |> ((n) => n + 1)`, or its body would take in the rest of the chain.

### Classes

```js
class Shape {
  init(name) { self.name = name }                // 'init' runs when an instance is made
  describe() { return self.name + " with area " + self.area() }
}

class Circle < Shape {                           // '<' inherits
  init(radius) {
    base.init("Circle")                          // 'base' calls the superclass's version
    self.radius = radius
  }

  area() { return Math.PI * self.radius ^ 2 }
}

let c = Circle(2)
print c.describe()
let describe = c.describe                        // a method taken from an instance keeps its 'self'
```

Calling a class makes an instance. Fields are created by assigning to them, on `self` or from outside, at any time. A field hides a method with the same name.

A method marked `static` belongs to the class rather than its instances, and a method written without parentheses is a getter, which runs when its property is read:

```js
class Temperature {
  init(celsius) { self.celsius = celsius }

  static freezing() { return self(0) }           // 'self' in a static method is the class
  fahrenheit { return self.celsius * 9 / 5 + 32 } // a getter: read as t.fahrenheit
}

print Temperature.freezing().fahrenheit           // 32
```

A class with an `iterate()` method can be looped over: `for (let item in basket)` runs over the list, set, map or string that `basket.iterate()` returns.

```js
class Basket {
  init() { self.items = [] }
  add(item) { self.items.add(item); return self }
  iterate() { return self.items }
}

for (let item in Basket().add("apple").add("pear")) print item
```

Static methods are inherited, so a subclass can call them too, with `self` meaning the subclass.

### Imports

A script can use the functions, classes and variables of another file:

```js
// shapes.smolt
fun square(n) { return n * n }
class Circle { init(r) { self.r = r } }

// main.smolt
import "shapes.smolt" as shapes
print shapes.square(3)
let c = shapes.Circle(2)
```

A path with a folder in it, such as `"lib/shapes.smolt"`, is relative to the file doing the importing. A bare name is looked for in the importing script's folder, then a `modules` folder beside it, then your own modules folder (`%AppData%\Smolt\modules` on Windows, `~/.config/Smolt/modules` elsewhere), then each folder on the `SMOLT_PATH` environment variable, separated as `PATH` is. Leave off the extension and both are tried, `.smolt` first: `import "geometry" as geo` finds `geometry.smolt` or `geometry.dll`. Each file runs once, however many times it is imported, and keeps its own globals, so two files can use the same names without clashing. Imports go at the top level of a script, not inside functions or blocks. A global whose name starts with `_`, such as `fun _round(n)`, is private to its file: `shapes._round` is an error, and `help`, `dir` and the editor leave it out. Files that import each other in a loop are an error. The editor follows imports for completion, hover and go to definition, and lists errors in imported files in Problems with the file's name.

### Modules written in .NET

A module can also be a .NET assembly. Reference `Smolt.Modules` (the contract, which has nothing else of Smolt's in it), mark a class with `[SmoltModule]`, and its public static methods become the module's functions and its public static properties and fields its values, named in camelCase. `[Doc]` gives the text the editor shows on hover and in completion.

```csharp
using Smolt.Modules;

[SmoltModule("Geometry")]
[Doc("Shapes and their sizes.")]
public static class Geometry
{
    [Doc("Returns the area of a rectangle, or of a square when only one side is given.")]
    public static double Area(double width, double? height = null) => width * (height ?? width);

    [Doc("Makes a circle.")]
    public static Circle Circle(double radius) => new(radius);
}

public sealed class Circle(double radius)
{
    public double Radius { get; } = radius;
    public double Area() => Math.PI * Radius * Radius;
}
```

```js
import "Geometry.dll" as geo
print geo.area(3, 4)              // 12
let c = geo.circle(2)
print c.radius                    // 2: an object's properties and methods are in camelCase too
```

Parameters and results are plain .NET values: the number types, `string`, `bool`, and `null` for `nil`. `IList<object?>` takes a list and `IDictionary<string, object?>` a map; these are the script's own, so a change made to them is seen by the script. `object?` takes any value. A result that is a list, array, dictionary or set becomes a list, map or set, and anything else becomes an object whose properties and methods the script can use and pass back. Optional parameters can be left out, overloads are picked by the number and kinds of arguments, and a first parameter of type `IScriptContext` is filled in by Smolt: it resolves paths from the script's folder and holds the script's arguments, the random numbers and the stop signal. `[Value]` on a static method that takes only the `IScriptContext` reads it as a value, as `Env.args` is. Throw `ScriptError` to report a problem the script can catch; any other exception is reported as `Geometry.area failed: ...`. An assembly with several modules is imported as one module that holds them, such as `lib.Geometry.area(2)`. Assemblies are read into memory, not opened in place, so you can rebuild one while the editor has it imported. What it depends on is loaded from its own folder.

Smolt's own `Math`, `Random` and `File` are written this way (`dotnet/src/Smolt/StandardLibrary/`).

### Embedding in an application

The `Smolt` project is a library, so a .NET application can run scripts as an extension language. `SmoltLang` is the one type to use: make one per script, give it what the script may use, and run it. [docs/embedding.md](docs/embedding.md) walks through all of it, and `samples/host/` is a console app that prices orders with discount rules written as a script (`dotnet run --project samples/host`).

```csharp
StringWriter output = new();
SmoltLang smolt = new(output, Console.Error);

smolt.SetGlobal("order", order);                                   // any object: order.total, order.discounted(10)
smolt.SetGlobal("log", (string text) => logger.Info(text), "Writes to the application's log.");
smolt.AddModule(typeof(TaxModule));                                // a [SmoltModule] class, as Tax.add(100)
smolt.AddModule(new CounterModule(start: 10));                     // an object as a module, with its own state

smolt.Run(File.ReadAllText("rules.smolt"));
if (smolt.HasError || smolt.HasRuntimeError)
    foreach (Diagnostic problem in smolt.Diagnostics) Console.WriteLine(problem);
```

`SetGlobal` takes any .NET value. Numbers, strings and booleans become Smolt's own, lists and dictionaries are copied into a list or map, a delegate becomes a function whose parameters convert as a module function's do, and any other object is used through its public properties and methods in camelCase. `AddModule` takes a `[SmoltModule]` class, whose static members are the module's, or an object, whose instance members are, named by its `[SmoltModule]` attribute or the name given. What the host adds is a built-in of that `SmoltLang`: files the script imports see it too, `Reset` keeps it, and `help()` lists it.

After a run, the host can read the script's globals and call what it defined:

```csharp
smolt.Run("""
    let threshold = 100
    fun discount(order) { return order.total > threshold ? order.total * 0.1 : 0 }
    """);

int threshold = smolt.GetGlobal<int>("threshold");
double off = smolt.Call<double>("discount", order);
bool large = smolt.Evaluate<bool>("order.total > threshold");
```

`GetGlobal`, `Call` and `Evaluate` return `object?` (a number is a `double`, a list an `IList<object?>` and a map an `IDictionary<string, object?>`, both the script's own), and their generic forms convert to a number type, `string`, `bool`, those interfaces, or an object the host passed in, throwing `InvalidCastException` when the value is something else. A script that fails throws `ScriptException`, whose `Diagnostics` say what and where. A function the script hands the host arrives as a `ScriptValue`: the host calls it later with `smolt.Call(function, args)`, and a module function or delegate calls it while the script runs with `IScriptContext.Invoke(function, args)`. A `SmoltLang` does one thing at a time, so a call made while it is running is an `InvalidOperationException`; use one per script.

A script can use every built-in unless the host says otherwise. For scripts written by your users, keep to the ones that touch nothing outside the script, and decide what they may import:

```csharp
smolt.UseBuiltins(Builtins.Safe);              // the functions, Math, Random, Path, Json and Date
smolt.Imports = ImportPolicy.Scripts;          // other scripts, but no .NET assemblies; or ImportPolicy.None
smolt.Locator = new ModuleLocator(null, []);   // look for them only beside the script
```

`UseBuiltins` keeps the standard built-ins named and leaves what the host added; `Builtins.Safe` leaves out `File`, `Dir`, `Env`, `Http`, `OAuth` and `input`. A script that uses one left out stops with "'File' isn't available to this script." `ImportPolicy.All`, the default, also lets a script import a .NET assembly, which runs code with the host's rights.

Limits stop a script that runs away. Each applies to every run, call and evaluation, and is off unless set:

```csharp
smolt.Timeout = TimeSpan.FromSeconds(2);    // "The script took longer than 2 seconds."
smolt.MaxSteps = 1_000_000;                  // loop passes and function calls, the same on any machine
smolt.MaxOutput = 100_000;                   // characters written by print and modules
```

A script can't catch these errors, and its `finally` blocks don't run once one is hit. The timeout also cancels `IScriptContext.Cancellation`, so a module function that is waiting gives up. Memory isn't limited: run scripts you don't trust in a separate process.

A script runs on a thread of its own, so a host on ASP.NET or a UI thread can wait for it without blocking: `await smolt.RunAsync(source)`, `await smolt.CallAsync<double>("discount", order)` and `await smolt.EvaluateAsync<bool>("order.total > 100")` work as their synchronous forms do. A delegate or module function that returns `Task` or `Task<T>` is awaited on the script's thread, so the script sees its result, and the timeout stops the wait even if the task ignores the token:

```csharp
smolt.SetGlobal("lookup", async (string sku) => await catalogue.FindAsync(sku));
```

A host that lets its users write scripts can offer them the editor's help too, since the tooling is in the library. `smolt.LanguageServiceFor(source)` gives completion, hover, signature help, the Modules panel and Problems that know the host's globals and modules, and leave out the built-ins it withheld, so `discount` isn't reported as undeclared and `File` is.

### Lists, sets and maps

```js
let xs = [3, 1, 2]
xs[0] = 10                        // read and write by index
print xs[-1]                      // a negative index counts from the end: the last item
xs.add(4)
print xs.sort()                   // [1, 2, 4, 10]: sort and reverse change the list
print xs.map((x) => x * 2)        // map, filter, slice... return new lists
print xs.reduce((a, b) => a + b, 0)

let seen = Set(["a", "b"])
print seen.add("a")               // false: it was already there
print seen.union(Set(["c"]))      // also intersect, difference, symmetricDifference,
                                  // isSubsetOf, isSupersetOf, isDisjointFrom; a + b, a - b

let ages = { ada: 35, grace: 45 }  // a bare name as a key is that name as a string
ages["ada"] = 36
ages["ada"]++
print ages["nobody"]              // nil: a missing key isn't an error
print ages.get("nobody", 0)       // or give a default
print { [1 + 1]: "two", "a b": 3 } // other keys: computed in square brackets, or quoted
```

`{}` is an empty map. A `{` at the start of a statement begins a block, as in JavaScript, so a map can't start a statement; `Map()` and `Map(pairs)` make maps too.

Sets and maps keep the order things were added, so printing them is predictable. They compare values by content, so `[1, 2]` can be a set item or map key. If you change a list after using it as a key, though, it can no longer be found, as with mutable keys in other languages.

### Strings

Strings have `length`, `upper`, `lower`, `trim`, `contains`, `startsWith`, `endsWith`, `indexOf`, `substring`, `split`, `chars`, `replace`, `repeat`, and `padStart(width, fill)` and `padEnd(width, fill)` for lining up columns (`"7".padStart(3, "0")` is `"007"`; the fill is a space if not given). `s[i]` gives a one-character string, and `s[-1]` the last. `substring` and a list's `slice` take positions as Python does: a negative one counts from the end and one past either end stops there, so `xs.slice(0, 3)` is at most three items and `xs.slice(-2)` the last two. All of them return new strings, because strings never change.

Numbers have `fixed(digits)`, which gives a string with exactly that many decimals (`3.14159.fixed(2)` is `"3.14"`, `2.fixed(1)` is `"2.0"`), `round()` and `round(digits)`, `floor`, `ceiling`, `abs` and `isWhole`. Halves round away from zero.

`${...}` puts the value of any expression into a string, in its printed form: `"${name} has ${items.count()} items"`. Write `\$` for a dollar sign that doesn't start one.

### Built-ins

| | |
|---|---|
| `print value` | A statement, not a function: prints the value and a new line. |
| `str(x)`, `num(s)`, `type(x)` | Convert to a string; to a number (`nil` if it isn't one); name the type. |
| `input()`, `input(prompt)` | Read a line typed by the user (`nil` at the end of input). |
| `Math` | `abs`, `floor`, `ceiling`, `round(x)` and `round(x, digits)`, `sqrt`, `pow`, `min`, `max`, `clamp`, logarithms, trigonometry, and `PI`, `E` and `tau`. |
| `Random` | `next()`, `between(min, max)`, `choice(list)`, `shuffle(list)`, and `seed(n)` for repeatable runs. |
| `File` | `read`, `lines`, `write`, `append`, `exists`, `copy(from, to)` and `move(from, to)`, which replace a file already there only when given `true` as a third argument, `delete`, `size` in bytes, and `modified` in seconds since 1970, as `clock()` gives. Relative paths start from the script's folder. |
| `Dir` | `list(path)` gives the names in a folder; `files(path)`, `files(path, "*.json")` and `files(path, "*.json", true)` give full paths of files, the last including the folders below. `create` makes a folder and those above it, `delete(path)` an empty one (`delete(path, true)` everything in it), and `exists` checks. |
| `Path` | `join(a, b)` (up to four parts), `name`, `extension`, `folder` and `full`. These work on the text and don't look at the disk, except that `full` starts from the script's folder. |
| `Env` | `get(name)` reads an environment variable (`nil` if it isn't set), and `get(name, default)` gives the default instead; keep secrets there rather than in scripts. `Env.args` is the list of arguments given after the script's name. |
| `Json` | `parse(text)` makes maps, lists and `nil` from JSON, and an error names the line and column of a mistake. `stringify(value)` writes compact JSON, and `stringify(value, 2)` indents it by two spaces. |
| `Date` | `now()` (UTC), `local()`, `today()`, `of(year, month, day)` with an optional hour, minute and second, `parse(text)` and `fromTimestamp(seconds)`. A date has `year`, `month`, `day`, `hour`, `minute`, `second`, `dayOfWeek` and `timestamp`; `format("dd MMM yyyy")` and `iso()` write it; `addDays`, `addHours`, `addMinutes`, `addSeconds` and `addMonths` return a new date; `secondsUntil(other)`, `daysUntil(other)`, `isBefore`, `isAfter` and `isSame` compare two. |
| `range(end)`, `range(start, end)`, `range(start, end, step)` | A list of numbers counting up to, but not including, `end`. |
| `clock()` | Seconds since 1970, for timing code. |
| `help(x)`, `help()` | Print what `x` is and what it has, with documentation: a module's functions and values, a class's methods (inherited ones marked), an instance's fields, a function's parameters. With nothing, list the built-ins. |
| `dir(x)`, `dir()` | A list of the names you can write after `x.`; with nothing, the global variables. |
| `assert(condition)`, `assert(condition, message)` | Stop with "Assertion failed" and the message when the condition is false or `nil`. |

The `//` lines directly above a function, class, method or `let` holding a lambda are its documentation, which `help` prints and the editor shows on hover:

```
// Adds two numbers, the second 1 if not given.
fun add(a, b = 1) { return a + b; }

help(add)   // add(a, b = 1)
            //     Adds two numbers, the second 1 if not given.
dir(Http)   // ["all", "delete", "get", "patch", "post", "put", "request"]
```

### Calling web APIs

`Http` has `get`, `post`, `put`, `patch` and `delete`, each taking a URL and, optionally, a map of options, and `request(method, url, options)` for any other method.

```js
let response = Http.get("https://api.example.com/tickets", {
  query: { status: "open" },                  // added to the URL
  headers: { Accept: "application/json" },
  token: Env.get("API_TOKEN")                 // sent as "Authorization: Bearer ..."
})
if (response.ok) {
  for (let ticket in response.json()) print ticket["title"]
} else {
  print "Failed with ${response.status}: ${response.text}"
}
```

The options are `headers`, `query`, a body as `json` (any value, sent as JSON), `form` (a map, sent as a form) or `body` (a string), `timeout` in seconds (100 if not given) and `token`. A response has `status`, `ok` (true for 200 to 299), `headers` (a map by lower case name), `text` and `json()`. A status that isn't a success is returned, not thrown, so a test can check for a 404; a server that can't be reached, or a request that takes longer than its timeout, is an error that `try` can catch.

`Http.all(requests)` sends several requests at once and returns their responses in the same order. Each request is a URL, sent as a GET, or a map with `url` and, optionally, `method` and the options above. At most 8 are in flight at a time; `Http.all(requests, { limit: 3 })` changes that. When any fail, the first failure's error is raised after the rest have finished.

```js
let pages = Http.all(range(1, 6).map((n) => "https://api.example.com/tickets?page=${n}"))
for (let page in pages) {
  for (let ticket in page.json()) print ticket["title"]
}
```

`OAuth` gets access tokens. Each function returns a token to pass to `Http` as `token`; when the access token expires it fetches a new one by itself, with the refresh token if the server gave one, or else by asking again.

```js
let tokenUrl = "https://login.example.com/oauth2/token"

// A service calling an API as itself.
let service = OAuth.clientCredentials(tokenUrl, "my-client", Env.get("CLIENT_SECRET"))

// A user, by username and password (the resource owner password grant).
let user = OAuth.password(tokenUrl, "my-client", "ada@example.com", Env.get("ADA_PASSWORD"))

// A user signing in through the browser (the authorization code grant, with PKCE).
let signedIn = OAuth.authorizationCode("https://login.example.com/oauth2/authorize", tokenUrl, "my-client",
  { scopes: ["openid", "profile", "api"] })

print Http.get("https://api.example.com/me", { token: signedIn }).json()
```

The last argument of each is an optional map of options: `secret` (the client secret, for `password` and `authorizationCode`), `scopes` (a list or a space-separated string), `params` (extra form fields, such as `audience` or `resource`) and `auth` (`"basic"` to send the client id and secret in a Basic header instead of the form). `authorizationCode` opens the browser at the sign-in page, prints the address in case it doesn't open, and waits for the browser to come back to `http://127.0.0.1` on a free port at `/callback`; set `redirectUri`, such as `"http://localhost:8400/callback"`, if the client only allows ones registered in advance, and `timeout` for how many seconds to wait (300 if not given). A token has `accessToken`, `expiresAt` (in seconds since 1970, or `nil`) and `refresh()`. A refused request is an error naming the server's reason, such as `invalid_client (Bad secret)`.

### Errors

Mistakes are reported with a line number, and the parser keeps going after one, so a single run lists every syntax error in the script. Runtime errors such as calling a function with the wrong number of arguments, adding a number to `nil` or indexing past the end of a list stop the script with a message saying what went wrong and where.

`throw` raises an error with any value, and `try ... catch` handles it. Runtime errors are caught too, with their message as the value:

```js
fun parse(text) {
  let n = num(text)
  if (n == nil) throw "not a number: " + text
  return n
}

try {
  print parse("12") + parse("abc")
} catch (problem) {
  print problem                        // not a number: abc
}
```

A `finally` block, after the `catch` or in place of it, runs however the `try` ends: normally, through `return`, `break` or `continue`, or with an error, which carries on after it. Use it for clean-up that must happen either way:

```js
fun report(path) {
  File.write("report.lock", "busy")
  try {
    return build(path)
  } finally {
    File.delete("report.lock")
  }
}
```

A `return` inside `finally` replaces the result, and an error. Stopping a script doesn't run `finally` blocks, so it stops at once.

Deep recursion gives a "Stack overflow." error rather than crashing, and Smolt runs on a thread with a large stack, so recursion several thousand calls deep works.

## Design notes

- **Lines end statements.** Semicolons are optional, as in Kotlin, Swift and Go, so short scripts read cleanly. The rule for where a line carries on is kept small: inside brackets, after an operator, or before an operator that can't start a statement.
- **Familiar over clever.** The syntax is C-like, so anyone who has written JavaScript, C# or Java can read it straight away. Keywords were changed where the book's choices were less common: `let` rather than `var`, `self` rather than `this`, `base` rather than `super`.
- **One way to do common things, with built-in methods rather than global functions.** Values carry their own methods (`list.map`, `s.upper()`), and the editor can offer them after a `.`. The pipeline operator covers chains of standalone functions.
- **Values don't change behind your back.** Numbers, strings, booleans and `nil` are immutable. Lists, sets, maps and instances are shared by reference, and methods say clearly whether they change the receiver (`sort`, `reverse`, `add`) or return something new (`map`, `filter`, `union`).
- **Forgiving where it's harmless, strict where it isn't.** A missing map key reads as `nil` and `+` turns values into text for you. An out-of-range list index, the wrong number of arguments or a type mismatch is an error straight away.
- **No exceptions for control flow.** `break`, `continue` and `return` are passed back as ordinary values through the interpreter. Only errors, including the script's own `throw`, use .NET exceptions, which keeps loops and calls fast.
- **Fast enough for real scripts.** The resolver works out where each local variable lives before the script runs, so a lookup is an array index rather than a search by name. Globals are found once and cached.
- **Built for an editor.** The parser is designed for code that is half typed. It reports a missing `)` or `]` and carries on as if it were there; it guesses where an unclosed `{` should end from the indentation; and it keeps half-written functions and classes. That lets completion, the outline and error underlines keep working while you type. Type inference is a best guess that follows initializers, constructor calls, `self` and return values, so the editor can offer `shape.` members without the language having type annotations.

## Formatting

Smolt has one layout, which the formatter applies:

- Four spaces for each level: inside `{ }`, `( )` and `[ ]` left open at the end of a line (brackets opened together, as in `run({`, count once), for a statement on the line after `if (...)`, `while (...)`, `for (...)` or `else` without braces, and for a line that carries on an expression, after an operator or starting with `.`, `?.` or `|>`.
- One space around binary operators, `=`, `=>` and the ternary's `?` and `:`, after commas, after a map key's or type hint's `:`, and after keywords (`if (x)`); none inside `( )` and `[ ]`, before `(` in a call, or after `-`, `!` or `...` in front of a value. `{ a: 1 }` has spaces inside, `{}` none.
- No spaces at the ends of lines, at most one blank line in a row and none just inside a bracket, and one line break at the end of the file.

It keeps your line breaks, your comments and the spaces before a comment at the end of a line, strings exactly as written, and columns lined up after commas, as in a table of rows. A script with syntax errors is left as it is. It works from the tokens and checks that the result has the same ones, so formatting can't change what a script does.

In the editor, Edit > Format document (Shift+Alt+F) formats the open script, and Format on save in Preferences formats each script as it is saved. `smolt fmt` formats scripts in place: name files, folders (every `.smolt` file below them, leaving out `bin`, `obj`, `node_modules` and hidden folders), or both. `smolt fmt --check` changes nothing and lists the scripts that aren't formatted, exiting with `1` if there are any, for a build step. A script with syntax errors is reported and left alone, and the exit code is then `65`.

`Smolt.Tooling.Formatter.Format(source)` formats a script from .NET, and `TryFormat` gives `null` instead when it can't.

## The editor

`SmoltEditor` is an Avalonia desktop app:

- **Window:** the menus (File, Edit, Go, Run, View) on the top row, then a toolbar with the file, edit and find buttons followed by Run, Stop and the debugging buttons, and the panel toggles on the right. The status bar shows the problem count and turns teal while a script runs.
- **Editing:** syntax highlighting, error underlines as you type, completion after `.` and as you type a name, signature help, hover information, go to definition (F12), find references (Shift+F12), rename (F2), find and replace, auto-closing brackets and quotes, bracket matching, folding, and zoom.
- **Quick fixes:** names that aren't declared anywhere are underlined as you type, with suggestions for close names in scope ("Change to 'count'"). A missing `)`, `]` or `}`, or a `;` between two statements on one line, can be added the same way. Use the Fix button in Problems, or Ctrl+. at the caret.
- **Formatting:** Edit > Format document (Shift+Alt+F) lays the script out as `smolt fmt` does, as one step that Ctrl+Z takes back, with the caret by the same token. Turn on Format on save in Preferences to format each script as you save it; a script with syntax errors is saved as it is.
- **Running:** F5 to run and Shift+F5 to stop. Output appears below, errors link to their line, and `input()` opens an input box under the output.
- **Debugging:** click left of a line number or press F9 to set a breakpoint. The script pauses there, and the Call stack tab lists the calls it is in; pick one to see its variables and line. While paused, pointing at a variable shows its value, and its fields if it has any, in place of the usual tooltip; this works for `p.name` too, and only for code the chosen call is running in. F5 continues, F10 steps over, F11 steps into a call and Shift+F11 steps out. Pause stops a script that is running where it is. Breakpoints in an open file that the script imports work too, and the file opens when the script pauses in it.
- **Files**, left of the script above Modules: File > Open folder shows a folder's files and subfolders, reading each folder as you open it, and keeps the list up to date as files change on disk. Click a file to open it; the open script is marked, and the target button finds it. Make, rename and delete files and folders from the header buttons or the right-click menu (Ctrl+N, Ctrl+Shift+N, F2 and Delete while the list has the focus; deleted files go to the Recycle Bin on Windows). The arrow above the list, or Alt+Up, moves to the folder above, and "Show only this folder" moves into one. Files other than `.smolt` scripts, such as the text a script reads with `File`, open as text: no checks or Run. Markdown, HTML (with the JavaScript and CSS inside it), JavaScript, TypeScript, CSS, C#, JSON, YAML, CSV (each column in its own colour) and XML (including SVG, XAML and project files) are coloured in the theme's colours; other files are plain. Ctrl+Shift+E shows or hides the panel, and the folder is reopened next time. Ctrl+B, or the left toggle in the toolbar, hides or shows the whole left side, Files and Modules together.
- **Modules**, left of the script: what the script declares (its classes, functions and variables, following the cursor), each module it imports with what that declares, and the built-in modules and functions. Pick one to see how to call it, what it does and what it returns; for one declared in a script, click it to go there, opening an imported file if need be.
- **REPL**, a tab below the script (View > REPL): Smolt a line or a few at a time, as in the command-line REPL. What you define stays until Reset, an expression on its own shows its value, and `help(x)` describes anything. Enter runs a whole entry and starts a new line in one left open; Shift+Enter always starts a new line, and Up and Down bring back earlier entries. Relative paths start from the open script's folder. It has its own interpreter, so running a script doesn't touch it.
- **Variables**, right of the script: the global values after a run, including after a runtime error, to help work out what went wrong.
- **Preferences** (File > Preferences, Ctrl+,): the colour theme, the code font and its size, and Format on save. Changes show as you make them, and Cancel puts back what you had. Nine themes come built in: Smolt Dark (the default), Smolt Light, Dark+, Light+, Monokai, One Dark, Dracula, Solarized Dark and Solarized Light. A theme colours the whole window, not only the script, and a light theme makes the window light. Import theme adds a VS Code theme (`.json`, the file inside a VS Code theme extension's `themes` folder) or a TextMate theme (`.tmTheme`, as used by TextMate and Sublime Text). Imported themes are kept in `SmoltEditor\Themes` in your application data folder. Zooming starts from the chosen size, and Ctrl+0 comes back to it.
- **Workspace:** tabs (the middle button closes one, as in a browser), recent scripts, drag and drop, the previous session restored at start-up, and a prompt when an open file changes on disk.

## Other editors

`smolt lsp` is a language server: it speaks the Language Server Protocol over standard input and output, so any editor that supports LSP can check Smolt scripts as you type. Point the editor's LSP client at `smolt lsp` for `.smolt` files. It offers what the Smolt editor does:

- Problems as you type: syntax and scope errors, names that aren't declared, imports that can't be found.
- Completion (after `.` too), hover with documentation, and signature help.
- Go to definition (into imported files), find references, and rename, which says why when a name can't be renamed.
- The outline (document symbols), folding, formatting as `smolt fmt` does, and the quick fixes as code actions.

Imported files that are open with unsaved changes are read as they are in the editor.

`smolt dap` is a debug adapter: it speaks the Debug Adapter Protocol over standard input and output, so an editor that supports DAP can debug Smolt scripts with the same debugger as the Smolt editor. It runs one script (`program`, with `args` it reads as `Env.args`), sends its output to the editor, and gives the same exit code as `smolt script.smolt`. It offers:

- Breakpoints, in the script and in files it imports. A breakpoint where no statement starts, such as on a blank line or a comment, moves to the next line that has one.
- Continue, step over, step into, step out and pause.
- The call stack, each call's locals, the globals, and what lists, sets, maps and instances hold.
- Hover and watch for a variable and its fields and list items, such as `order.customer.name` or `rows[0]`. Other expressions aren't evaluated.

The script reads an empty input, because standard input carries the protocol.

`editors/vscode/` is an extension for VS Code: colouring, brackets and comments for `.smolt` files, a client that starts `smolt lsp`, and debugging with `smolt dap`. Build it with `npm install` then `npm run package`, install the `.vsix` it makes with "Extensions: Install from VSIX...", and set `smolt.server.path` to the `Smolt.Cli` executable. Its README has the details.

## Project layout

| Folder | |
|---|---|
| `dotnet/src/Smolt/` | The language as a library: scanner, parser, resolver, interpreter, standard library (`Runtime/Library/` and the modules in `StandardLibrary/`), the REPL and test runner, and the editor tooling (`Tooling/`): symbols, type inference, completion, hover, navigation and the outline. |
| `dotnet/src/Smolt.Cli/` | The `smolt` command, which runs scripts, their tests and the REPL, formats scripts, and runs the language server and the debug adapter. |
| `dotnet/src/Smolt.LanguageServer/` | The language server that `smolt lsp` runs. |
| `dotnet/src/Smolt.DebugAdapter/` | The debug adapter that `smolt dap` runs. |
| `dotnet/src/Smolt.Modules/` | The contract for modules written in .NET. |
| `dotnet/src/SmoltEditor/` | The Avalonia editor. |
| `dotnet/tests/Smolt.Tests/` | Tests that run Smolt source end to end, plus tests of the tooling. `dotnet/tests/Smolt.Tests.Modules/` is a module assembly they import. |
| `dotnet/tests/SmoltEditor.Tests/` | Headless UI tests of the editor. |
| `editors/vscode/` | The VS Code extension: a grammar for colouring and a client for the language server. |
| `benchmarks/` | Scripts that print their own timings. Run them with `-c Release`. |
| `samples/` | Larger programs that do a real job: a spending report from a CSV export, an on-call rota planner with a JSON reader and writer, a critical path project schedule, a maze maker and solver, a calculator, a weather forecast and an OAuth API client over HTTP, a folder size and duplicate report, and a command-line to-do list, plus `samples/features/` with a short file for each newer language feature and `samples/host/`, an application that embeds Smolt. See `samples/README.md`. |
| `docs/` | `embedding.md`, the guide to embedding Smolt in an application, and `plans/`, the plans features were built from. |

`CLAUDE.md` describes the architecture in more depth.

## Licence

See [LICENSE](LICENSE).
