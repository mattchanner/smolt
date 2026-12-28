# Embedding Smolt in an application

Smolt can be the extension language of a .NET application: the application (the host) hands
scripts its own objects and functions, calls the functions the scripts define, decides what the
scripts may touch, and stops one that runs too long. Nearly everything here is on one type, `SmoltLang`.

`samples/host/` is a small console app that does all of this: a shop whose discount rules are a
script. Run it from the repository root with `dotnet run --project samples/host`.

## Adding Smolt to a project

Add the `Smolt` package. It brings `Smolt.Modules`, which holds the attributes and interfaces
for modules written in .NET.

```bash
dotnet add package Smolt
```

## Running a script

Make a `SmoltLang`, giving it where `print` writes and where errors go, and run the source:

```csharp
SmoltLang smolt = new(
    Console.Out, Console.Error);
smolt.Run(File.ReadAllText("rules.smolt"));

if (smolt.HasError || smolt.HasRuntimeError)
{
    foreach (var d in smolt.Diagnostics)
        Console.WriteLine("{0}:{1} {2}",
            d.Line, d.Column, d.Message);
}
```

`HasError` means the script didn't parse or resolve, so nothing ran; `HasRuntimeError` means it
started and then failed. Each `Diagnostic` has the line, column, length and message, and `File`
when the problem is in a file the script imported.

To send what a script prints, and its errors, to a log, give `LineWriter`s, which call a
function once for each line written, without its line break:

```csharp
SmoltLang smolt = new(
    new LineWriter(line =>
        logger.LogInformation(
            "{Name}: {Line}", name, line)),
    new LineWriter(line =>
        logger.LogWarning(
            "{Name}: {Line}", name, line)));
```

Text after the last line break waits for the rest of its line, or for `Flush` or `Dispose`. A
`LineWriter` can be shared by several `SmoltLang`s on different threads: each line goes out whole.
The library has no logging dependency, so any logger will do.

`FormatDiagnostic` changes the text written for each error and warning (`Diagnostics` keeps
them as they are), `FormatValue`, with `ShowExpressionValues`, the text of a value a REPL
shows, and `FormatHelp` each line `help()` prints, given as a `HelpLine` that says whether it is
a heading, code or prose. The command line colours all three. To colour Smolt source yourself, `Highlighter.Highlight`
(in `Smolt.Tooling`) gives its spans, each a `HighlightKind` such as `Keyword` or `String`, from
the tokens alone, so code still being typed colours too.

A script can also log at a level, with fields: `Log.warn("stock is low", { sku: "A1" })`, and
`Log.debug`, `Log.info` and `Log.error`. Hand them to the host's logger with `Log`:

```csharp
smolt.Log = e => logger.Log(
    e.Level == ScriptLogLevel.Error
        ? LogLevel.Error
        : LogLevel.Information,
    "{Message} {@Fields}",
    e.Message, e.Fields);
```

Each `ScriptLogEntry` has the `Level` (`Debug`, `Info`, `Warning`, `Error`), the `Message` as
`print` would show it, and the `Fields`, a copy of the map converted as a module function's
argument is. Without a `Log` of the host's, entries go to the error writer as `warn: stock is
low sku=A1`; set it to null to drop them. `Log` is in `Builtins.Safe`.

A `SmoltLang` keeps its globals between runs, as the REPL does, so a second `Run` sees what the
first defined. `Reset()` clears them and keeps what the host added.

A `SmoltLang` runs one script at a time: starting a second while the first is still running
throws `InvalidOperationException`. Make one per script that runs at the same time, such as one
per request in a web application. They share nothing. A script run often is better compiled
once and shared, as [Compiling once, running many times](#compiling-once-running-many-times)
describes.

## Giving scripts the host's values

`SetGlobal` gives a script a value by name:

```csharp
smolt.SetGlobal("order", order);
smolt.SetGlobal("taxRate", 0.2m);
smolt.SetGlobal("log",
    (string text) => logger.Info(text),
    "Writes to the application's log.");
```

| The host gives | The script sees |
|---|---|
| `decimal`, `int`, `long` and the other whole types | an exact number |
| `double`, `float` | a number that is a double (see [Numbers](reference/values.md#numbers)) |
| `string`, `char` | a string |
| `bool` | `true` or `false` |
| `null` | `nil` |
| a `List<T>` or other `IList<T>` | a list, the host's own: changes reach it (see [Collections](#collections)) |
| a `Dictionary<string, T>` or other `IDictionary<string, T>` | a map, the host's own |
| an array, a read-only list or dictionary, any other collection | a list or map, copied |
| a collection type with methods of its own, such as `HttpHeaders` or a host's `Basket` | the object (see [Collections](#collections)) |
| an enum value | an [enum value](#enums) |
| a `DateOnly`, `DateTime` or `DateTimeOffset` | a `Date` (see [Dates](#dates)) |
| a delegate | a function; its parameters convert as a module function's do, and the documentation is what `help(log)` shows |
| a `Type`, anything in `System.Reflection`, an `AssemblyLoadContext`, an `AppDomain` or a runtime handle | nothing: it would give the script .NET reflection, so `SetGlobal` throws and a member returning one is an error, unless `Imports` is `ImportPolicy.DotNet` (see [Security](security.md#no-reflection)) |
| any other object | the object, through its public properties and methods in camelCase: `order.total`, `order.discounted(10)`, and `order.note = "gift"` for a property with a public setter (see [Setting properties](#setting-properties)) |

A module groups functions and values under one name. Mark a static class with `[SmoltModule]`
and its public static members are the module's; mark an ordinary class and pass an instance, and
its instance members are, so each script can have its own state:

```csharp
[SmoltModule("Tax")]
public static class TaxModule
{
    [Doc("Adds tax to an amount.")]
    public static double Add(double amount)
        => amount * 1.2;
}

[SmoltModule("Shop")]
public sealed class ShopModule(
    IReadOnlySet<string> codes)
{
    [Doc("Whether a code is live today.")]
    public bool CodeIsLive(string code)
        => codes.Contains(code);
}

// Tax.add(100)
smolt.AddModule(typeof(TaxModule));
// Shop.codeIsLive("SPRING10")
smolt.AddModule(new ShopModule(liveCodes));
// the same, named Store
smolt.AddModule(
    new ShopModule(liveCodes), "Store");
```

What the host adds is a built-in of that `SmoltLang`: files the script imports see it too,
`Reset` keeps it, and `help()` lists it. A name that isn't an identifier, or is a keyword, is an
`ArgumentException`.

A script reads, sets and calls the host's objects (and modules and types) quickly: each property
and method goes through reflection the first time it is used and through a delegate compiled for
it from then on, kept for the life of the process, so the compile is paid once, at the second use,
and a member used only once costs none. In a Release build, reading `order.customer.tier` costs
about 25 ns a member and calling `order.share(0.5)` about 80 ns. What a property or method throws
reaches the script as an error it can catch: a `ScriptError` (from `Smolt.Modules`) as its
message, anything else as "Order.total failed: " and the message.

## Types scripts can create

`AddType` lets scripts use one of the host's types by name, as they would a class of their own:

```csharp
// Discount(10, "SUMMER")
smolt.AddType<Discount>();
// under another name
smolt.AddType<SeasonalDiscount>("Seasonal");
// the same, for a Type known at run time
smolt.AddType(typeof(Discount));
```

```js
// calls a public constructor
let d = Discount(10, "SUMMER")
// an object, as any the host gives
print(d.apply(order.total))
// a public static member, in camelCase
print(Discount.none)
// also true for a type derived from it
if (d is Discount) { ... }
print(match (offer) {
    Seasonal s => "seasonal ${s.code}"
    Discount d => "${d.percent}% off"
    _ => "none"
})
```

The constructor is picked by the arguments, as a module function's overloads are: those that
take that many arguments, and the first whose parameters the arguments convert to. A type with
no public constructor (an abstract or static class) can still be used for its static members and
with `is`, and a struct can always be made with no arguments. Types are added one at a time;
nothing else in their namespace is reachable, unless the host allows whole namespaces (see
[.NET namespaces](#net-namespaces)). A generic type needs a name
(`AddType<List<int>>("Numbers")`). The type is a built-in like a module: imported files see it,
`help(Discount)` describes it, and the editor completes its constructors, static members and,
after `Discount(...)`, an instance's members.

### Type hints

A script's hints can name a type the host added with `AddType`, by the name scripts use, or the
type of an object the host gives it, by its .NET class name: `fun discount(order: Order)`. An
enum added with `AddType` works too: `fun percent(tier: Tier)`. The editor tooling then completes
`order.` (or `tier.`) inside the function and warns where a call passes something else (an
object of a derived type fits). A function checks its hinted parameters as it
starts (see [Functions](reference/functions.md)), so `discount("x")` stops with
"discount(order: Order) was given a string.", and a function with a return hint checks what it
returns. Hosts that run scripts written before hints were
checked can turn that off:

```csharp
// hints are for the editor only
smolt.CheckHints = false;
```

At run time a hint is checked against a type the host added with `AddType`; a hint naming only
the class of an object the host gives (with no `AddType`) is checked by the editor alone.

### Setting properties

A script sets an object's property that has a public setter, converting the value as an
argument is converted, and `+=`, `-=`, `++` and `--` work as they do on a field:

```js
order.decision = Decision.Approve
order.tags = ["gift", "rush"]
order.points += 10
order.attempts++
```

A property with no public setter, or an `init` one, is read-only: `order.id = "B2"` stops with
"'id' is a read-only property of Order.", and the editor reports it where it knows the object's
type. A value that doesn't convert names the property: "Order expects a Decision for decision but
got number." Static properties and a module's properties are read-only to scripts.

## Collections

A list or dictionary the host gives a script, or a .NET method or property returns, is used in
place when it can be changed: `order.lines.add(line)` adds to the order's own `List<Line>`, and
`stock.tea += 1` changes the `Dictionary<string, int>`. That covers `List<T>` and any `IList<T>`
that isn't read-only, and `Dictionary<string, T>` and any `IDictionary<string, T>` that isn't.
Arrays (which can't change size), read-only collections and other `IEnumerable`s are copied, as
before, so changing one in a script changes only the script's copy.

A type that holds items but also has public methods of its own, beyond those of the collection
interfaces, stays an object, since copying it would lose them: `client.defaultRequestHeaders.add(...)`
reaches the `HttpClient`'s headers, and a host's `Basket : IEnumerable<string>` keeps its
`add` and `total`. A script goes through its items with `for (let item in basket)`, and
`basket.toList()` copies them into a list (unless the type has a `toList` of its own). The types
of `System.Collections` and `System.Linq`, such as `Queue<T>`, `HashSet<T>` and a LINQ query,
are copied as before.

Everything a list or map does works on the host's: indexing, `for`, `in`, `forEach` and the other
methods, `==`, `+` (which makes a new list of the script's own), spreading and printing. A value
put into the host's collection is converted to its item type, and one that doesn't fit is an
error that says so: adding `1.5` to a `List<int>` is "The item must be a whole number, not 1.5.",
an exact number goes into a `List<decimal>` without loss, and a map key must be a string. Passed
back to a .NET parameter of its own type, such a list or dictionary is the host's object itself.

A script's own list goes to a parameter or property of a typed collection as a new one, with each
item converted as an argument is: a `List<T>`, a `T[]`, or an `IList<T>`, `ICollection<T>`,
`IEnumerable<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>`. A map does the same for a
`Dictionary<string, T>`, `IDictionary<string, T>` or `IReadOnlyDictionary<string, T>`. So a
script can make the host's own objects:

```csharp
public sealed record Order(string Id,
    IReadOnlyList<Line> Lines);
```

```js
let o = Order("B2", [Line("tea", 2)])
```

An item that doesn't fit is named: `Order("B2", [line, "cake"])` stops with "Order expects a list
of Line for lines, but lines[1] is a string.", and nested collections name the path
(`rows[0][1]`). The copy is the host's from then on: the script's list doesn't change with it.
A collection of `object` still gets the script's own list or map, live, as before.

## Enums

A value of a .NET enum is a value of its own in a script: it prints as its name (`Shipped`), `str`
gives the name, `type` says `"enum"`, and `==` is true only for the same value of the same enum, so
`order.status == Colour.Red` is false even if both are 1. Add the enum type to name its values:

```csharp
smolt.AddType<Status>();
smolt.AddType<Access>();   // [Flags]
```

```js
if (order.status == Status.Shipped) { ... }
// [Pending, Shipped, Delivered]
print(Status.values())
// Shipped; nil for a name it doesn't have
print(Status.parse("shipped"))
// flags enums only
print(order.access.has(Access.Write))
```

An enum value the host gives works whether or not its type was added. Going back to .NET, a
parameter of the enum's type takes the value, or its name as a string (any case), so scripts that
passed names keep working; a name the enum doesn't have is an error that lists the ones it does.
An enum value is not equal to its name: compare with `Status.Shipped`, or `str(status) == "Shipped"`.
`Json.stringify` writes the name. A `match` arm names one as a value: `Status.Shipped => ...`.
Every enum value has `name` and `value` (its number).

Scripts can declare enums of their own, `enum Status { Pending, Shipped }` (see
[Enums](reference/enums.md)), which behave the same. Read from the host, such a member converts to
a `string` as its name and to an `int` or `long` as its value, and is a `ScriptValue` otherwise:
`smolt.GetGlobal<string>("status")` gives `"Shipped"`.

## Dates

A `DateOnly`, `DateTime` or `DateTimeOffset` the host gives a script is a `Date`, the same as
`Date.today()` gives (see the [standard library](reference/standard-library.md)), so a script
can compare it and do arithmetic with it:

```js
let joined = customer.joined   // DateOnly
let years = joined.daysUntil(
    Date.today()) / 365
if (order.due.isBefore(Date.now())) { ... }
```

A `Date` goes back to a parameter or property of any of the three types:

| .NET type | Becomes a Date | A Date becomes |
|---|---|---|
| `DateOnly` | midnight UTC that day, as `Date.of(y, m, d)` | the day it shows, in its own offset |
| `DateTime` | UTC, unless its `Kind` is `Local` | the same moment, `Kind` `Utc` |
| `DateTimeOffset` | the same moment and offset | the same moment and offset, without its time zone's name |

A value made in a script from a .NET namespace's `DateTime` (`sys.DateTime(2026, 12, 31)`) is a
`Date` too, so it has `Date`'s members, not `DateTime`'s; `is sys.DateTime` and a hint naming
one of the three types accept any `Date`.

## Calling into scripts

After a run, the host can read the script's globals, call its functions and evaluate
expressions:

```csharp
smolt.Run("""
    let threshold = 100
    fun discount(order) {
        return order.total > threshold
            ? 10
            : 0
    }
    """);

int threshold = smolt.GetGlobal<int>(
    "threshold");
double percent = smolt.Call<double>(
    "discount", order);
bool large = smolt.Evaluate<bool>(
    "order.total > threshold");
```

The arguments to `Call` convert as `SetGlobal`'s do. The untyped forms return `object?`: an
exact number is a `decimal` and one that has become a double a `double`, a string a `string`, a list an `IList<object?>` and a map an
`IDictionary<string, object?>` (both the script's own, so changes show in the script), an object
the host passed in comes back as itself, and anything else is a `ScriptValue`. The generic forms
convert to a number type, `string`, `bool`, those interfaces, a typed collection
(`GetGlobal<List<string>>`), a date type or the host's own type, and throw
`InvalidCastException` saying what the value was: "'name' is a string, not a number."

### Results as the host's own records

A rule often answers with a map or a data class, and the host wants its own type. Ask for it:

```csharp
record Decision(decimal Percent,
    string Reason, Level Level = Level.Low);

smolt.Run("""
    fun discount(order) {
        return { percent: 10,
            reason: "big order" }
    }
    """);
Decision d = smolt.Call<Decision>(
    "discount", order);
```

A map, or an instance's fields (not private ones; a data class's are its fields), becomes a new
object of a class, record or struct of the host's: through the public constructor with the most
parameters its keys can fill, matched by name without regard to case (a parameter with a
default may be left out), then any public settable or `init` property a key is left for. Each
value converts as an argument does, so records nest, `list<...>` becomes `IReadOnlyList<Line>`
of records and a string becomes an enum. A missing constructor parameter or `required` property
throws `InvalidCastException`: "What discount returned isn't a Decision: no 'reason' was given
for Decision." So does a map's key that no public constructor or settable property takes, as it
is most likely a misspelling ("Decision has no 'percnt'."); an instance's other fields are left
alone. The same goes for `GetGlobal<T>`, `Evaluate<T>`, and a host function's parameter of such
a type, which a script can then call with a map: `apply({ percent: 3, reason: "r" })`.

### Numbers and money

A script's numbers are exact decimals, so use `decimal` for money and other figures that must
add up: a `decimal` goes into a script and comes back out without loss, and `19.99m` passed in
times `3` comes back as `59.97m`. A `double` or `float` stays a double in the script, with a
double's rounding, so `SetGlobal("rate", 0.1)` then `rate + 0.2` is `0.30000000000000004`.
Asking for a `double` or `int` (`Call<double>`, a module parameter of type `double`) converts
either form; an `int` or `long` must be whole. A module function with both a `decimal` and a
`double` overload gets the `decimal` one for an exact number and the `double` one for a double.

A scientific or statistical host can set `smolt.Numbers = NumberMode.Double` (before giving it
values (`SetGlobal`, `AddType`...) or running anything, as values converted before the switch keep
their form; it can't change while a script runs) so scripts compute as in JavaScript: every number
a script writes, reads from text (`num`, `Json.parse`, `Csv.parse`) or is given (`decimal`, `int`
and `long` from `SetGlobal` and `Call`) is an IEEE double, and arithmetic gives doubles, so
`0.1 + 0.2` is `0.30000000000000004`. Don't use it for money. The one exception: whole numbers that
built-ins make (counts, lengths, indexes, `range` items and the like, such as `list.count`) may
stay exact and report `isExact()`; any arithmetic on them gives a double. Compiled scripts run in either mode.

A script that fails during a call throws `ScriptException`, whose `Diagnostics` say what and
where, as `Run` would have reported them. So does asking for a global the script doesn't have
("The script has no global named 'discount'.") or calling one that isn't a function;
`HasGlobal("discount")` asks first.

A runtime error's `Diagnostic` also has a `StackTrace`: the script's calls in progress when it
happened, innermost first, each a `ScriptStackFrame` with the function's name, the file (null
for the script itself) and the line it was on. `ScriptException.ScriptStackTrace` is the same
list, ready for a log or a problem response:

```csharp
catch (ScriptException e)
{
    foreach (var f in e.ScriptStackTrace)
        log.LogWarning("  in {Frame}", f);
}
```

A frame prints as `area (shapes.smolt line 3)`. Lambdas are `<lambda>`, a getter `area
(getter)`, and the last frame is `script`, the top level of the file, when the call started
there; a function the host called has no `script` frame above it. Calls into native functions
aren't frames, but a function they call back is. A deep stack keeps its innermost 40 frames and
its outermost 10, and `OmittedFrames` says how many were left out between them. The trace costs
nothing until an error happens: it is gathered as the error leaves each call.

### Functions as values

A script can hand the host a function, as a callback or a rule to keep:

```csharp
ScriptValue onLate =
    smolt.GetGlobal<ScriptValue>("onLate");
smolt.Call(onLate, order);
```

A `ScriptValue` can hold any value the host can't look into, not only a function. Check it when
it is given rather than when it is called: `IsCallable` is true for a function, a method or a
class (calling one makes an instance), and `TypeName` is what `type()` says (`"function"`,
`"instance"` and so on).

A module function or delegate that is called while the script runs can call back into it with
`IScriptContext.Invoke`; take an `IScriptContext` parameter to get it:

```csharp
smolt.SetGlobal("each", (
    IScriptContext context,
    IList<object?> items,
    ScriptValue action) =>
{
    foreach (object? item in items)
        context.Invoke(action, item);
});
```

## Events and callbacks

A script function can go wherever .NET expects a delegate: a parameter of type `Func<Order, bool>`,
`Action<string>` or a delegate type of the host's own takes it directly, and so does
`GetGlobal<Func<decimal, decimal>>("discount")`.

```js
// List<Order> Where(Func<Order, bool> keep)
let large = orders.where(o => o.total > 100)
```

Arguments convert as they do for `Call`, and the result converts to the delegate's return type,
with an error if it can't ("The function's result must be a boolean, not string."). A function
that takes fewer parameters than the delegate gives gets the first ones.

A script handles a .NET event of an object with `on`, and stops with `off`; both take the event's
name, in any case:

```js
let onShipped = e => log("shipped ${e.id}")
order.on("shipped", onShipped)
...
// true if it was handling the event
order.off("shipped", onShipped)
```

For an event of the usual shape, `(object sender, TEventArgs e)`, the handler is given `e` first
and the sender second, so `(e) => ...` is enough. `on` and `off` are offered on any object with
public events, unless the type has members of those names.

**Threads.** A handler or delegate runs on the script's interpreter, under the script's limits,
and never at the same time as the script itself:

- Called on the thread that is running the script, as when a .NET method the script called raises
  the event or calls the delegate, it runs straight away, inside that call.
- Called on any other thread, it waits until the `SmoltLang` is free, then runs as a host's `Call`
  would, with the `Timeout` and `MaxSteps` limits of its own. The thread that raised the event
  waits for it, and a script error reaches that thread as a `ScriptException`, unless the host
  takes it with `HandlerFailed` (below).

So raise events from the host when the script is idle, or from work the script is calling. Don't
make the script wait (in a module function) for other work that raises an event handled by the
same script: the handler would wait for the script, and the script for the handler. A `Run` or
`Call` started while a handler from another thread runs throws `InvalidOperationException`, as for
any call while the `SmoltLang` is busy.

**Removing a script's handlers.** A `SmoltLang` remembers the handlers its scripts added with
`on` (until `off` removes one). `Unsubscribe()` removes them all from their events and returns
how many there were; `Reset()` does it too. Do it before running a new version of a script that
handles the host's events, or its old handlers would run as well:

```csharp
// the old version's handlers go
smolt.Unsubscribe();
smolt.Run(File.ReadAllText("events.smolt"));
```

It only removes this `SmoltLang`'s handlers, may be called from any thread, and a handler that an
event was already calling on another thread doesn't run.

**Handler failures.** An event source the host doesn't control shouldn't be stopped by a script.
Subscribe to `HandlerFailed`, and a handler that fails or hits a limit while called from outside
the script's run reports there instead of throwing into the code that raised the event, so that
code, and the event's other handlers, carry on:

```csharp
smolt.HandlerFailed += (_, e) =>
    log.LogWarning(e.Error,
        "Handler for {Event} failed",
        e.EventName);
```

`e.Error` is the `ScriptException` a `Call` would have thrown, and `e.EventName` the event's
.NET name (`"Shipped"`). It is raised on the thread that called the handler, once the `SmoltLang`
is free again, so it may call into the script. It covers every script function standing in for a
delegate that returns nothing, so an `Action<T>` a script passed to the host's code too (with
`EventName` null). A function that returns a value always throws, since there is no result to
give back, and so does a handler called while the script runs (a .NET method the script called
raising the event), whose failure is the script's own error.

## Choosing what scripts may use

[Security](security.md) sets out everything a script can reach and how to lock it down; this
section and the next two are the settings.

A script can use every built-in and import any file unless the host says otherwise, though `Http`
and `OAuth` send nothing until the host sets a policy (see
[Files and web requests, within limits](#files-and-web-requests-within-limits)). For scripts
written by the application's users, keep to the built-ins that touch nothing outside the script,
and decide what they may import:

```csharp
smolt.UseBuiltins(Builtins.Safe);
smolt.Imports = ImportPolicy.Scripts;
smolt.Locator = new ModuleLocator(null, []);
```

`Builtins.Safe` is `print`, `clock`, `str`, `num`, `char`, `type`, `Set`, `Map`, `range`,
`help`, `dir`, `assert`, `assertThrows`, `sleep`, `Error`, `Math`, `Random`, `Path`, `Json`, `Csv`, `Hash`,
`Regex`, `Date`, `Bytes`, `Compress` and `Log`, so it leaves out `File`, `Dir`, `Env`, `Shell`,
`Http`, `OAuth` and `input`. `UseBuiltins` takes any list of standard names, and never removes
what the host added. A script that uses one left out stops with "'File' isn't available to this
script."

| `Imports` | The script may import |
|---|---|
| `ImportPolicy.All` (the default) | other scripts, and .NET assemblies, which run code with the host's rights |
| `ImportPolicy.Scripts` | other scripts only |
| `ImportPolicy.None` | nothing |
| `ImportPolicy.DotNet` | what `All` allows, and .NET namespaces (`import dotnet "System.Text" as text`) |

`Locator` decides where imports are looked for. By default that is the script's folder, a
`modules` folder beside it, the user's modules folder and the folders on `SMOLT_PATH`;
`new ModuleLocator(null, [])` keeps to the first two.

Neither keeps a script in its folder: `import "../other/rules.smolt"` reaches anything the host
can read. When each tenant's scripts live in a folder of their own, confine imports to it:

```csharp
smolt.Locator = ModuleLocator.Within(dir);
```

`ModuleLocator.Within(root)` looks only in the script's folder and its `modules` folder, as above,
and refuses an import that resolves outside `root` (after `..`, a full path, or a link that
leads out) with "'../other/rules.smolt' is outside the folder scripts may import from." at the
import, whichever file it is in. The tooling `LanguageServiceFor` gives finds imports with the
same `Locator`, so the editor reports it too.

### Files and web requests, within limits

Rather than leave `File`, `Dir` or `Http` out, a host can give them back with limits:

```csharp
smolt.UseBuiltins([.. Builtins.Safe,
    "File", "Dir", "Http"]);
smolt.Files = ScriptFiles.Within(
    dir, readOnly: true);
smolt.Http = new ScriptHttp(httpClient)
{
    Urls = ["https://api.example.com/v2"],
    Methods = ["GET", "POST"],
    Headers = [
        .. ScriptHttp.DefaultHeaders,
        "Authorization",
    ],
    MaxRequestBytes = 64 * 1024,
    MaxResponseBytes = 1024 * 1024,
};
```

`ScriptFiles.Within(root, readOnly)` refuses any path outside `root`, after `..`, a full path or
a link that leads out ("'../secret.txt' is outside the folder this script may use."), and with
`readOnly` anything that writes, moves, copies to or deletes ("Can't change 'in.txt': this
script may only read files."). It doesn't confine `Shell`, which runs other programs, so leave
that out.

**`Http` and `OAuth` send nothing until the host sets `SmoltLang.Http`.** Without it, every
request is refused: "Http isn't set up for this script: the host must set SmoltLang.Http to
allow requests." A `ScriptHttp` says what a script may send:

| Setting | Allows | Default |
|---|---|---|
| `Urls` | URLs under these prefixes | none |
| `Methods` | these methods, ignoring case | `GET` |
| `Headers` | these request headers, ignoring case | `ScriptHttp.DefaultHeaders` |
| `MaxRequestBytes` | requests up to about this size: URL, headers and body | no limit |
| `MaxResponseBytes` | response bodies up to this size | no limit |

A prefix matches on the scheme, the host (exactly, ignoring case: `https://example.com` doesn't
allow `https://api.example.com` or `https://evil-example.com`), the port and the path, a whole
segment at a time: `https://api.example.com/v2` allows `/v2` and `/v2/orders?page=2` but not
`/v2-admin`, and a prefix ending in `/` allows only what is under it. Under a path, a request whose
path has an encoded separator or escape (`%2f`, `%5c`, `%25`) or a `;` is refused, as a server
may resolve it outside the prefix (see [Security](security.md#web-requests)). A query or
fragment in a prefix is ignored. Each prefix must be a full `http` or `https` URL, or
`ScriptHttp.Any` (`"*"`), which allows every URL; `Any` works in `Methods` and `Headers` too, and
`ScriptHttp.Unrestricted` is all three, which the `smolt` command, the debugger and the Smolt
editor use.

`ScriptHttp.DefaultHeaders` is `Accept`, `Accept-Language`, `Content-Type`, `If-None-Match`,
`If-Modified-Since` and `User-Agent`. Anything else, `Authorization` and `Cookie` included, must
be named, and the `token` and `auth` options need `Authorization`, as they set it. The headers
Smolt sets itself (`Content-Type` for a `json` body, and those `OAuth` sends) aren't checked. A
response larger than `MaxResponseBytes` is refused as it arrives, without reading the rest.
`OAuth`'s token requests are checked like any other: its token URL must be allowed, and `POST`.

A request the policy refuses is an error of kind `"refused"`, such as "This script may not send
requests to 'https://evil.example/'.", "This script may not send POST requests." or "This script
may not send the header Cookie.". `Http.all` checks every request before it sends any. A header
name or value with a line break or other control character is refused under any policy, and
Smolt's own client keeps no cookies: a response's `cookies` are there to read, and a script
sends one only by naming `Cookie` in `headers`, which the policy must allow. `Methods` and
`Headers` may be empty lists, which allow none, but not null.

`ScriptHttp(client, allow)` takes two more things. `client` is the host's own `HttpClient`, with
its handlers, proxy and policies (or a stand-in in tests); null sends through Smolt's own.
`allow` is a last check of each URL the lists allow, for rules a prefix can't say. When the URLs
are limited (anything but `Any`, or with `allow`) and there is no client, Smolt's own client
doesn't follow redirects: the script gets the 3xx response and its `location`, and a request
there is checked like any other. A client of the host's follows redirects as its handler is set
to, so the URL a response finally came from is checked as well and the response refused if it
isn't allowed, but by then the request has been sent; set `AllowAutoRedirect = false` on its
handler so no request is ever sent where it may not go.

`OAuth.authorizationCode` checks its sign-in and token URLs (GET and POST) before it listens for
the browser or opens it, and refuses anything but a full `http` or `https` URL.

A policy limits where data can go, not what is in it: a script may send whatever it can read to
a URL it is allowed, in a body, a query or an allowed header. Allow only the hosts scripts need,
and keep secrets they shouldn't send out of their reach.

### .NET namespaces

`ImportPolicy.DotNet` lets scripts import a .NET namespace and use its public types as if each
had been added with `AddType`:

```csharp
smolt.Imports = ImportPolicy.DotNet;
```

```js
import dotnet "System.Text" as text
let sb = text.StringBuilder("Hello")
```

Types are found in the assemblies loaded into the process and the shared framework it runs on;
generic types are left out, so add a closed one with `AddType` if scripts need it. Each namespace
is reflected once per process and each type when first used. [Imports and
modules](reference/modules.md#net-namespaces) has the details.

**This undoes sandboxing.** A script that can import `System.IO`, `System.Diagnostics` or
`System.Net` can read and write any file, start processes and reach the network with the host's
rights, whatever built-ins it was given: `UseBuiltins(Builtins.Safe)` is no protection once
`DotNet` is on, and neither is withholding `File` or `Http`. It is off by default (`All` doesn't
include it), and the `smolt` command, the debugger and the Smolt editor turn it on because the
scripts they run are the user's own. Turn it on only for scripts you would run as a program.

## Time and chance

A script reads the time from the host's clock, so a host's tests can run a rule at a moment of
their choosing ("is this a weekend order?"), and its random numbers from a seed the host can
fix:

```csharp
smolt.Time = new FakeTimeProvider(
    new DateTimeOffset(2026, 3, 7,
        9, 0, 0, TimeSpan.Zero));
smolt.Seed = 42;
```

`Time` is a `TimeProvider` (the system's by default): `Date.now()`, `Date.local()`,
`Date.today()` (with its `LocalTimeZone`), `clock()` and `sleep` read it, and `sleep` waits for
it to move on. A module written in .NET reads it as `IScriptContext.Time`. With `Seed` set,
`Random` starts again from it at the start of each run, so a run repeats exactly; a script's own
`Random.seed(n)` still replaces it for the rest of the run.

## Limits

Limits stop a script that runs away. Each applies to every run, call and evaluation, and is off
until set:

```csharp
smolt.Timeout = TimeSpan.FromSeconds(2);
smolt.MaxSteps = 1_000_000;
smolt.MaxOutput = 100_000;
smolt.MaxMemory = 50 * 1024 * 1024;
```

A script that goes past one stops with an error saying which: "The script took longer than 2
seconds.", "The script took more than 1,000,000 steps.", "The script wrote more than 100,000
characters." or "The script used more than 50 MB." The error's line and column are where the
script was when it stopped: the loop or call it was running, or the `print` that wrote too much.

A step is a pass of a loop or a call of a function, so `MaxSteps` stops the same script at the
same place on any machine, where a timeout depends on how fast the machine is. `MaxOutput`
counts what `print` and modules write.

A script can't catch these errors, and its `finally` blocks don't run once one is hit. The
timeout also cancels `IScriptContext.Cancellation`, so a module function that is waiting on it
gives up. `Run` and the async forms also take a `CancellationToken` of the host's own.

`MaxMemory` (bytes) counts what the run allocates, not what it still holds: it reads
`GC.GetAllocatedBytesForCurrentThread()` at each step, against its value when the run began.
Allocation is cheap to read, only goes up, and doesn't need a garbage collection, and a script
that allocates without end is the one to stop; but a script that makes and drops large values
over and over reaches the limit too, so set it for the whole of a call, not for what it keeps.
Each run has a thread of its own, so the count is the script's, plus whatever the host code it
calls allocates (which the script asked for). Numbers, booleans and nil take no memory of their
own, and a loop pass or a call that makes nothing new allocates nothing or little, so a script
that only counts or computes uses almost none, and an endless empty loop meets `MaxSteps` or the
timeout, not `MaxMemory`: set one of those with it. One step can build a large value in one go, so
the natives that do (`range`, `repeat`, `padStart` and `padEnd`, `join`, `+` on lists or
strings, `...` spread, and `File.read` and `File.lines`) work out the size first and stop the
script before allocating it. Host code should do the same when a script chooses a size: take an
`IScriptContext` and call `Reserve(bytes)` first, so `grid(20000, 20000)` stops the script
instead of allocating 1.6 GB. Setting a limit costs about 1% on loop-heavy scripts; without one
the check costs nothing measurable.

Run scripts you don't trust at all in a separate process: the limits stop a script, not host
code it calls that never returns.

## Async

A script runs on a thread of its own, with room for deep recursion, so a host on ASP.NET or a UI
thread can wait for it without blocking:

```csharp
await smolt.RunAsync(source);
double percent =
    await smolt.CallAsync<double>(
        "discount", order);
bool large =
    await smolt.EvaluateAsync<bool>(
        "order.total > 100");
```

They behave as their synchronous forms do, throwing the same exceptions. `CallAsync` and
`CallAsync<T>` also take a `CancellationToken` after the function, such as ASP.NET's
`HttpContext.RequestAborted`, and both forms take a `ScriptValue` (a function the script gave
the host) in place of a name:

```csharp
double percent =
    await smolt.CallAsync<double>(
        "discount", ct, order);
```

A delegate or module function that returns `Task` or `Task<T>` is awaited on the script's
thread, so the script sees its result and needs no `await` of its own. The timeout and
cancellation stop the wait even if the task ignores its token:

```csharp
smolt.SetGlobal("price",
    async (string sku) =>
        await catalogue.PriceAsync(sku));
```

```smolt
let total = price("KETTLE-01") * 2
```

## Compiling once, running many times

`Run(source)` scans, parses and resolves the source each time. A host that runs the same script
over and over, such as a rule for each order, can do that once with `SmoltLang.Compile` and run
the result as often as it likes:

```csharp
SmoltScript rules = SmoltLang.Compile(
    File.ReadAllText("rules.smolt"));
if (rules.HasErrors)
{
    foreach (var d in rules.Diagnostics)
        Console.WriteLine("{0}:{1} {2}",
            d.Line, d.Column, d.Message);
    return;
}

// or await smolt.RunAsync(rules)
smolt.Run(rules);
double percent = smolt.Call<double>(
    "discount", order);
```

`Compile` doesn't throw for a mistake in the script: the `SmoltScript`'s `Diagnostics` are the
syntax and scope errors `Check` gives, and running a script that has any reports them, as
`Run(source)` would, without running anything. Everything else is as for `Run(source)`: the
globals stay in the `SmoltLang` afterwards for `Call`, `GetGlobal` and `Evaluate`, a runtime
error is in `Diagnostics`, and the files the script imports are read again on each run (each
file is compiled again only when its text has changed).

`SmoltLang.Compile(source, path)` compiles a script saved at `path`. Its errors then name the
file, at compile time and when it runs, as errors in the files it imports do
(`Diagnostic.File`, and "[rules.smolt line 3]" in a message), and its imports are found from
the file's own folder rather than `BaseDirectory`. `SmoltScript.Path` is the full path. A
debugger keys the script's breakpoints by that path too, rather than null.

A `SmoltScript` never changes once compiled. Everything a run changes, its globals, the files it
imported and its limits, belongs to the `SmoltLang` that ran it, so one `SmoltScript` can be run
by any number of `SmoltLang`s, on any threads, at the same time.

### Checking what a script defines

A host that calls `discount(order)` can check that a script defines it, and how, before running
anything. `SmoltScript.Functions` lists the functions declared at the script's top level, with
`fun` or as a `let` holding a lambda, in the order they are declared:

```csharp
ScriptFunction? discount = rules.Functions
    .FirstOrDefault(
        f => f.Name == "discount");

if (discount == null)
    Console.WriteLine("No discount.");
else if (!discount.Accepts(1))
    Console.WriteLine(
        $"{discount.Signature} at line "
        + $"{discount.Line} can't take one "
        + "argument.");
```

Each `ScriptFunction` has its `Name`, `Parameters` (each a `ScriptParameter` with its `Name`,
its `Hint` and `Default` as written, and `IsRest`), `ReturnHint`, `MinArity` (the parameters
without a default), `MaxArity` (null with a rest parameter), `HasRest`, `Accepts(count)`, whether
it `IsLambda`, its `Documentation` and where its name is (`Line`, `Column`, and `File` when
compiled with a path). `Signature` shows it as hover does, `discount(order: Order, rate = 5)`. A
name declared twice is listed once, as the declaration a run would leave. Nested functions and
methods aren't listed, nor is a `let` whose value isn't a lambda written there.

`AnalysisResult.Functions` gives the same for a `SmoltLang.Analyze` or the tooling's
`Analysis`, where a script with syntax errors still lists the functions that parsed, so an editor
can report a missing one as the user types.

### Finding what a script reads

A host can learn which of its globals and members a script depends on without running it, as a
calculation engine does to decide what data to load. `LanguageService.GetFreeReads()` lists each
read of a name the script doesn't declare, in source order. It analyses the given script only,
not the files it imports:

```csharp
LanguageService service =
    smolt.LanguageServiceFor(
        "100 * plate.hcMean / CPM");

foreach (FreeRead read in
    service.GetFreeReads())
    Console.WriteLine(
        $"{read.Name} "
        + $"{string.Join(".", read.Path)} "
        + read.Kind);
// plate hcMean Host
// CPM  Host
```

Each `FreeRead` has the `Name`, the `Path` of members read on it, its `Kind` (`Host` for a
global, module or type the host added, `Builtin` for a standard built-in, `Undeclared` for a
name nothing provides) and its `Line` and `Column`.

- A name read twice is listed twice, once for each read.
- The path is the members written after the name, up to the first call or index:
  `group.CPM.filter(...)` has the path `CPM.filter`, and `plate[0].a` has none.
- Names the script declares, lambda parameters, map keys, argument names and names in strings
  aren't reads, and nor is a plain assignment such as `total = 1`. `total += 1` and `total++`
  are.
- A script with syntax errors has no reads, since skipped code would hide some.

## Threads

- A `SmoltLang` does one thing at a time: a run, a call or an evaluation. Starting another
  while one is in progress throws `InvalidOperationException`. It doesn't matter which thread
  starts each one.
- `SmoltLang`s share nothing with each other, so any number can run at once.
- A `SmoltScript` is shared freely: compile it once and give it to every `SmoltLang`.
- A script function the host holds as a delegate or event handler (see
  [Events and callbacks](#events-and-callbacks)) runs on its `SmoltLang`, and never at the same
  time as anything else there: called on the thread that is running the script, it runs straight
  away; called on any other thread, it waits until the `SmoltLang` is free. While it runs, the
  `SmoltLang` is busy like any other call.
- Scripts run on threads with a 512 MB stack, so deep recursion stops with "Stack overflow."
  rather than ending the process. The threads are shared by every `SmoltLang` and kept between
  runs, so handing a run or call to one and back costs about half a microsecond rather than the
  hundred it takes to start a thread: both sides spin for a moment before they sleep, and a
  thread stays with the caller it last ran for, so a host calling a script function in a loop
  keeps getting the same, already running thread. Each run gets one of its own (a run that
  waits, in `input()`, a debugger pause or a host function, never holds up another), and it
  sees the culture and `AsyncLocal` values of the code that started it, as a new thread would,
  and leaves none behind for the next run. They are background threads, so they never keep a
  process from ending, and one left idle for ten seconds ends, so a `SmoltLang` needs no
  disposing: make and drop as many as you like.
- `RunInPlace` runs everything on the calling thread instead, which waits for it, and the async
  methods have finished when they return. It is on in a browser, which has only the one thread
  (the [playground](https://smolt-lang.org/play/) runs Smolt there). That thread's stack is far
  smaller, so `MaxCallDepth`, how deep a script's calls may go before "Stack overflow.", is then
  250 instead of 10,000. Set `MaxCallDepth` to choose another depth, but no deeper than the
  thread's stack holds: overflowing it ends the process.
  Outside a browser it saves the handoff to a script thread, about half a microsecond a call,
  which matters only to a host calling a short function very many times
  ([Performance](performance.md) has the measurements). `MaxCallDepth` also limits values:
  printing, comparing, writing as JSON or handing to .NET a list, map or set counts each level
  it goes into as a call, so a value nested deeper, or one that holds itself, is an error, not
  a stack overflow.
  In a browser `Timeout` still works, though no timer can fire while the script holds the
  thread: the run reads the clock itself as it goes, and `sleep` ends when the time is up.
  `IScriptContext.Cancellation` isn't cancelled by the timeout there, so a host module that
  polls it in a long loop won't stop: the clock is only read between the script's own steps, so
  return to the script (or call back into it with `IScriptContext.Invoke`) for the limit to
  apply.
- A `SmoltLang` given no input reads `Console.In`, or nothing where there is no console, as in a
  browser.

A web application keeps a pool of `SmoltLang`s per script: see [Pooling](#pooling).

### Concurrency inside a script

A script does one thing at a time. Smolt has no `async`, `await` or threads of its own: a call
that waits, such as `Http.get`, `sleep` or a host function returning a `Task`, holds the script
until it is done. It doesn't hold the host, as the script has a thread of its own and
`RunAsync`/`CallAsync` await it, and the script's timeout and cancellation stop the wait.

Work can still happen side by side in three ways:

- **`Http.all`** sends many requests at once (8 at a time unless told otherwise) and gives back
  the responses in order, for the script to go through.
- **A host function** does the concurrent part in .NET and hands the script results. It can
  call a function the script passed it as each result arrives, so the script works on one
  result while others are still being fetched.
- **Several `SmoltLang`s** run at once, sharing nothing, such as one per partition of an ETL
  job, or a [pool](#pooling) serving web requests.

A host function that fetches in parallel and calls the script back on the script's own thread,
reading a `Channel` that the workers fill:

```csharp
public sealed class Fetcher(
    HttpClient client)
{
    public void Each(
        IScriptContext script,
        List<string> urls,
        Action<string, string> handle)
    {
        var done = Channel.CreateUnbounded<
            (string Url, string Body)>();
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = 8,
            CancellationToken =
                script.Cancellation,
        };
        Parallel.ForEachAsync(urls, options,
          async (url, ct) =>
          {
              var body = await client
                  .GetStringAsync(url, ct);
              await done.Writer.WriteAsync(
                  (url, body), ct);
          })
          .ContinueWith(t => done.Writer
              .Complete(t.Exception));

        foreach (var (url, body) in done
            .Reader.ReadAllAsync()
            .ToBlockingEnumerable())
            handle(url, body);
    }
}
```

```csharp
smolt.AddModule(
    new Fetcher(client), "Fetch");
```

```js
let totals = []
Fetch.each(urls, (url, body) => {
    totals.add(Json.parse(body).total)
})
```

Call the script's function on the thread the host function was called on, as `handle` is here.
Called from a worker thread, it would wait for the `SmoltLang` to be free, which it isn't while
the script waits for the host function to return. The host's own requests aren't the script's
`Http`, so `SmoltLang.Http`'s policy doesn't cover them: decide in the host function which URLs
it fetches.

## Pooling

A web request can't wait for a script to be set up and run before calling it, and one
`SmoltLang` serves one request at a time. `SmoltPool` keeps `SmoltLang`s for one script, each set
up and with the script run once, for requests to rent, call into and give back:

```csharp
SmoltScript rules = SmoltLang.Compile(
    File.ReadAllText(path), path);

SmoltPool pool = new(rules, () =>
{
    SmoltLang smolt = new(
        TextWriter.Null, TextWriter.Null);
    smolt.Timeout =
        TimeSpan.FromSeconds(1);
    smolt.UseBuiltins(Builtins.Safe);
    smolt.AddType<Order>();
    return smolt;
}, size: 8);
await pool.WarmAsync();

app.MapPost("/discount", async (
    Order order, CancellationToken token) =>
{
    using SmoltPool.Lease lease =
        await pool.RentAsync(token);
    SmoltLang smolt = lease.Smolt;
    decimal percent =
        await smolt.CallAsync<decimal>(
            "discount", token, order);
    return Results.Ok(percent);
});
```

- The set-up function makes a `SmoltLang` with what the host gives the script; the pool runs the
  script in it. It may be called on several threads at once. The other constructor takes a
  `Func<CancellationToken, Task<SmoltLang>>` that does both, for a host that sets up in its own
  way.
- `RentAsync` gives an idle `SmoltLang`, or makes one when every one is in use. Disposing the
  lease gives it back (`pool.Return(lease)` does the same; only the first counts). At most
  `size` are kept idle; the rest are dropped as they come back.
- Giving one back puts its script's state back as it was after set-up (below), so a call that
  changed globals, failed part way or hit a limit leaves nothing for the next request. One
  whose state can't be put back is dropped, and another is made when needed.
- A script that fails to load (a mistake, or an error or limit as it runs) is remembered: every
  rent after throws the same `ScriptException`, without running the script again, and
  `pool.Failure` says why. `WarmAsync` makes one at start-up so that shows early; it doesn't
  throw. For a new version of the script, make a new pool.
- `pool.CallAsync(name, token, ...)` and `CallAsync<T>` rent, call and give back in one.
- `Dispose` drops the idle ones and removes the event handlers their scripts added; those still
  rented are dropped as they come back.

One pool per script: a `SmoltLang` holds one script's globals, so two rules files run in one
would share them.

### Snapshots

The pool is built on `Snapshot()` and `Restore(snapshot)`, which a host can use itself:

```csharp
smolt.Run(rules);
SmoltSnapshot ready = smolt.Snapshot();

smolt.Call("discount", order);
smolt.Restore(ready);
```

A snapshot holds the globals of the script and of the files it imported, which files those
are, and a copy of every list, map, set, instance and closure's variables the globals reach.
`Restore` removes globals defined since, puts the others' values back, and puts the contents of
those lists, maps, sets, instances and closures back too, so `cache.add(x)` or `self.hits++`
in a call is undone, and two globals holding one list still hold one list. Event handlers the
script added with `on` since the snapshot are removed; those it added before stay.

What isn't in it: the host's own objects, and lists and dictionaries it gave in place (they are
the host's to keep); a value made after the snapshot that the host still holds; the settings
and limits; `Random`'s state, so pooled copies don't repeat each other's numbers; and
`Diagnostics`. A script that keeps something between calls in a global, such as a count, loses
it at each restore, as each request should see the script as it was after set-up.

`Restore` returns false, changing nothing, when a handler added before the snapshot has since
been removed (by `Unsubscribe`, `Reset` or the script's `off`), since it can't be added again.
Both throw `InvalidOperationException` while the `SmoltLang` is running something, and a
snapshot only restores the `SmoltLang` it was taken of.

Restoring compares before it copies, so its cost is about the number of globals and values it
holds (`snapshot.Globals`, `snapshot.Values`) when little changed: 2 to 4 microseconds for a
script of about 20 globals, with or without an import, and a rent, call and return costs 5 to 7
microseconds more than the bare call.

## Editor help for the host's scripts

The editor tooling is in the library, so a host that lets its users write scripts can check them
and offer completion as the Smolt editor does. `LanguageServiceFor` makes the tooling for a
script this `SmoltLang` will run, knowing the host's globals and modules and leaving out the
built-ins it withheld:

```csharp
LanguageService tooling =
    smolt.LanguageServiceFor(source, path);

var problems = tooling.Analysis.Diagnostics
    .Concat(tooling.GetNameDiagnostics());
CompletionResult completions =
    tooling.GetCompletions(line, column);
HoverInfo? hover =
    tooling.GetHover(line, column);
SignatureHelp? help =
    tooling.GetSignatureHelp(line, column);
```

`Analysis.Diagnostics` are the syntax and scope errors that stop a script running;
`GetNameDiagnostics` adds names that aren't declared anywhere, which would only fail when the
line runs, and warnings (`Diagnostic.IsWarning`) such as values that don't fit a type hint. With `Builtins.Safe`, a script that uses `File` is reported here, before it runs, as "'File'
isn't available to this script.", and `GetImportDiagnostics` reports imports the host's
`Imports` policy refuses. Lines and columns count from 1.

Each `CompletionItem` has a `Label`, its `Kind`, a `Detail` line and `Documentation`. The items
come in the order an editor should show them, which `SortText` repeats for editors that sort
(compare it ordinally): names alphabetically, except an enum's values, which come first in their
own order. `InsertText` is what to insert for a function or method, `total($0)` or `now()`, in
the snippet form editors such as VS Code and CodeMirror take, `$0` marking where the caret goes;
it is null for everything else and wherever parentheses would be wrong (before a `(` already
there, or after `|>`), so insert the `Label` then. An editor without snippets can remove the
`$0` and put the caret there.

When a host function, method or constructor takes a record or class, the editor knows what a map
passed for it may hold. A record with a callback shows it:

```csharp
public record MonsterDefinition(
    string Glyph,
    int Hp,
    Func<Monster, World, int> Act,
    int Speed = 1);

smolt.SetGlobal("defineMonster",
    (string name, MonsterDefinition m) =>
        game.Define(name, m));
```

```js
defineMonster("rat", {
    glyph: "r",
    hp: 4,
    act: (me, world) => world.
})
```

Inside the braces, completion offers the keys not yet written (`glyph`, `hp`, `act`, `speed`),
and hover on a key shows its type and documentation. The lambda's parameters take the types the
delegate gives them, so `world.` completes `World`'s members; a hint written in the script wins.
A key the type has no place for is a warning, but only when the call is certain (a guess about a
receiver never warns). At run time such a key is an error that lists the keys the type has:
"MonsterDefinition has no 'atack'. Its keys: glyph, hp, act, speed."

### Editor help outside the host

Developers who write the host's scripts in VS Code, or another editor with the Smolt language
server, get none of this by default: to `smolt lsp`, `Order` and `shop` are names nobody
declared. `DescribeHost` writes what the `SmoltLang` gives its scripts as JSON, which the host
saves as `smolt-host.json` in the folder its scripts live in:

```csharp
File.WriteAllText(
    Path.Combine(rulesFolder,
        HostDescription.FileName),
    smolt.DescribeHost());
```

Call it once the `SmoltLang` is set up, as for a real run, and write the file again whenever
the setup changes, at start-up or as a build step. It describes, without values:

- every global the host added, with its documentation: `SetGlobal` values, functions and objects,
  modules from `AddModule` (static or instance), and types from `AddType` with their
  constructors and static members;
- the types those give scripts, by their .NET full name: each object type's properties and
  methods with their signatures and documentation, the types they in turn return (so
  `order.customer.` completes), the types it derives from (so a hint naming a base type fits),
  and each enum's names;
- what a method's or constructor's parameters take, as a record's keys or a callback's parameter
  types (`parameters` and `keys`), so keys and lambda parameters complete there as well;
- the standard built-ins the host withheld with `UseBuiltins`, and its `Imports` policy.

The language server looks for `smolt-host.json` in each script's folder and the folders above
it, and uses the nearest. Completion, hover, signature help, hint warnings and undeclared names
then match `LanguageServiceFor`'s, without loading or running any of the host's code. The
[VS Code extension](tools/vscode.md#what-it-does) tells the server when the file changes, and
the [Smolt editor](tools/smolt-editor.md) reads it too. A short one looks like this:

```json
{
  "smoltHost": 1,
  "imports": "scripts",
  "withheld": ["File", "Http"],
  "globals": [
    {
      "name": "Order",
      "kind": "type",
      "type": "Shop.Order",
      "constructor": {
        "signatures": [
          "Order(code, customer, total)"
        ]
      }
    }
  ],
  "types": {
    "Shop.Order": {
      "name": "Order",
      "properties": [
        {
          "name": "customer",
          "doc": "Who placed the order.",
          "returnsType": "Shop.Customer"
        }
      ]
    }
  }
}
```

(The `"Shop.Customer"` entry is left out here.) The schema,
[`smolt-host.schema.json`](../editors/vscode/schemas/smolt-host.schema.json), documents every
field, and VS Code checks the file against it. `smoltHost` is the format's version: a reader
refuses a newer number than its own, and within one number later versions only add fields,
which older readers ignore, so a file written by one release keeps working with the next.
`HostDescription.Parse` and `Load` read one, for tooling of your own.

Some things aren't described. Values aren't, only names, so `rate` is known to exist but not to
be a number. The `Locator` isn't, so an import outside the folder `ModuleLocator.Within` allows
is reported only by `LanguageServiceFor`. .NET framework types that are only reached through a
member, such as a property of type `Stream`, are left out, so their members don't complete. And
the `smolt` command, `smolt test` included, never uses the file: it can't run the host's code,
so the host runs its scripts' tests itself, as the next section shows.

## Running a script's tests

A script can carry its own tests: functions whose names start with `test` and that take no
arguments, which `smolt test` runs (see [the command line](tools/command-line.md#tests)). A host can run
them too, before it accepts a script, with `TestRunner.RunAsync`. It takes the source rather than
a file, and the folder imports are found in:

```csharp
TestOptions options = new()
{
    Prepare = smolt =>
    {
        smolt.AddType<Order>();
        smolt.AddModule(shop, "Shop");
        smolt.UseBuiltins(Builtins.Safe);
        smolt.Imports = ImportPolicy.None;
        smolt.MaxSteps = 100_000;
    }
};

TestResults results =
    await TestRunner.RunAsync(
        source, rulesFolder, options);

foreach (TestOutcome test in results.Tests)
{
    if (test.Error is { } error)
        Console.WriteLine(
            $"{test.Name}: {error.Message}"
            + $" at line {error.Line}");
}
```

Each test runs in a fresh `SmoltLang`: the script is run, then the test is called. `Prepare` is
called with that `SmoltLang` before the script runs, after `TestOptions.Imports` is applied, so it
can set the script up as the host does for a real run, limits included. Limits count each test on
its own, and a test that never ends fails with the limit's message. `TestOptions.Only` runs only
the tests named, and a name the script doesn't have throws `ArgumentException`.

`results.Passed` is true when the script compiled and every test passed. When it doesn't compile,
`results.Diagnostics` has the errors and no test runs. Each `TestOutcome` has the test's `Name`,
`Passed`, the `Error` that failed it (a `Diagnostic`, with `File` set when the error was in an
imported file), its `Duration` and the `Output` the script and the test printed.

## Checking a draft with the files around it

A script being edited usually imports others, and others import it, so checking a change means
running files as they would be with the change saved. `Sources` reads the scripts imports name,
so a host can give a draft in place of the file on disk without copying anything:

```csharp
smolt.Sources = ScriptSources.Overlay(
    new Dictionary<string, string>
    {
        [loyaltyPath] = draft
    });
```

`ScriptSources.Overlay(drafts)` gives each draft's text for its path (compared as full paths,
ignoring case) and reads every other file from disk, or through another reader given as its
second argument. Any `Func<string, string?>` will do: it is given a full path and returns the
text, or null when there is no such file. Imports are found through it too, so a draft that isn't
on disk yet can be imported; assemblies are still loaded from disk. `TestOptions.Sources` does the
same for `TestRunner.RunAsync`, so a file's tests can run against a draft of a file it imports,
and `LanguageServiceFor` reads imports through `Sources`, so the editor sees the drafts as the run
does.

Compiled imports are shared by the whole process, by path, and each is compiled again only when
its text changes. A few texts are kept for each path, so checking a draft doesn't make runs of
the saved file compile it again, or the other way round, and checks of different drafts can run
at the same time.

## Scripts the host keeps

Shared code a host keeps somewhere other than files, such as rules in a database, can be given
to scripts by name:

```csharp
smolt.AddScript("common/tax", taxSource);
```

`import "common/tax" as tax` (or `"common/tax.smolt"`) then finds it before looking on disk,
from the script or any file it imports, and even when `Locator` confines imports to a folder,
since the host gave it; `ImportPolicy.None` still refuses it. Adding a name again replaces the
script for the next run. Its errors name it as `[tax.smolt line 3]`, and `LanguageServiceFor`
completes and checks its members as for a file.

### Several scripts, each with its own globals

`Run` keeps the script's globals from one call to the next, as the REPL needs, so two files run
in turn in one `SmoltLang` share them: a second file's `fun think()` replaces the first's. To
give each file globals of its own, as a game does for its mods, add each as a host script and
import it under a name of its own:

```csharp
smolt.AddScript("monsters/goblin", goblin);
smolt.AddScript("monsters/rat", rat);
smolt.Run("""
    import "monsters/goblin" as goblin
    import "monsters/rat" as rat
    """);
```

Each file runs once with its own globals, and a function it hands the host (a callback it
registers, say) keeps using them. After a file changes, `AddScript` it again and run its
import again: the new version runs, and callbacks the old one gave the host can still be called.

## The sample host

`samples/host/Program.cs` prices four orders with the rules in `samples/host/discounts.smolt`:

- It gives the rules a `Shop` module made from an object holding the live promotion codes, the
  `Order` type (so the rules' hint `order: Order` is checked) and the `Tier` enum, which the rules
  compare with `Tier.Gold`. The rules record why they gave a discount by adding to the order's
  own `Reasons` list (`order.reasons.add(...)`), which the host then prints.
- It keeps the rules to `Builtins.Safe`, lets them import nothing, and stops them after a second
  or 100,000 steps.
- Before running, it reports the problems the editor would show, with the file, line and column.
- It runs the rules once, then calls `discount(order)` for each order, clamps the result and
  prints a table. A call that fails is reported for that order and the rest carry on.

Pass another rules file to try it: `dotnet run --project samples/host -- my-rules.smolt`. A file
that uses `File`, or a name it never declares, is refused before it runs; one with
`while (true) {}` in `discount` fails each order with "The script took more than 100,000 steps."

The larger sample, `samples/shop`, is a web service whose shops each write their own rules: it
pools set-up `SmoltLang`s, handles the host's events, checks a change (tests included) before it
goes live, and has an editor in the page with completion from `LanguageServiceFor`.
[A showcase: rules your users write](showcase.md) builds it step by step.
