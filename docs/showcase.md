# A showcase: rules your users write

The [embedding guide](embedding.md) shows each part of hosting Smolt on its own. This page puts
them together in a real kind of application: a web service for several shops, where each shop
writes its own business rules as Smolt scripts and changes them in a browser, with no release of
the service. It is `samples/shop` in the repository, an ASP.NET Core minimal API with its tests
in `samples/shop.Tests`. Run it from the repository root and open the address it prints:

```bash
dotnet run --project samples/shop
```

Each shop (a tenant of the service) has three rules files and any helpers they import:

- `pricing.smolt` defines `discount(order)`, which returns a percentage and adds its reasons to
  the order.
- `approval.smolt` defines `approve(order)`, which returns an `Approval`: approve, hold or reject,
  and why.
- `events.smolt` subscribes to the service's `OrderPlaced` event, and tags orders or sends
  messages when one is placed.
- `lib/*.smolt` are the shop's own helpers.

The steps below build the service in the order it was built. Each shows the code that matters;
[the sample's README](../samples/shop/README.md) is a tour of the rest.

## 1. The host's types

The service's types are ordinary C#, written with no thought for scripts: records for customers,
products and order lines, enums for a customer's tier and an approval's decision, and an `Order`
class with a list the rules add their reasons to. Scripts can make an `Order` too, as the rules'
tests do: a Smolt list converts to its `IReadOnlyList<Line>`.

```csharp
public enum Tier { Standard, Silver, Gold }

public enum Decision
{
    Approve, Hold, Reject
}

public sealed record Approval(
    Decision Decision, string Reason);

public sealed class Order(...)
{
    public Customer Customer { get; }
    public IReadOnlyList<Line> Lines
        { get; }
    public string Code { get; }
    public decimal Total => ...;
    public List<string> Reasons
        { get; } = [];
}
```

One method sets up a `SmoltLang` as every one of a shop's scripts runs: the types scripts may
use, the shop's own data as a module, and its orders. Scripts read them in camelCase. What a
script prints goes to the log a line at a time, through `LineWriter`:

```csharp
SmoltLang smolt = new(
    new LineWriter(line =>
        logger.LogInformation(
            "{Shop}: {Text}", id, line)),
    new LineWriter(line =>
        logger.LogWarning(
            "{Shop}: {Text}", id, line)));
smolt.AddType<Order>();
smolt.AddType<Line>();
smolt.AddType<Customer>();
smolt.AddType<Approval>();
smolt.AddType<Tier>();
smolt.AddType<Decision>();
// shop.name, shop.codeIsLive(code),
// shop.notify(to, message)
smolt.AddModule(
    new ShopModule(shop, logger), "shop");
smolt.SetGlobal("orders", shop.Orders);
```

So a shop's pricing reads like this, and the hint `order: Order` is checked when the service
calls it:

```js
fun discount(order: Order): number {
    let tier = order.customer.tier
    let percent = match (tier) {
        Tier.Gold => 5
        Tier.Silver => 2
        _ => 0
    }
    let beans = order.lines.filter(
        l => l.product.category == "beans")
    let bags = beans.reduce(
        (n, l) => n + l.quantity, 0)
    if (bags >= 4) {
        percent += 10
        order.reasons.add("${bags} bags")
    }
    return percent
}
```

## 2. Compiled once, run for each request

A rules file is compiled once, when the shop's rules load, and again only when a new version is
saved. `SmoltLang.Compile` checks the syntax and gives back a `SmoltScript` any number of
`SmoltLang`s can run. Given the file's path, its errors name the file, as errors in the files it
imports do:

```csharp
SmoltScript script = SmoltLang.Compile(
    rules.Read(shop, file) ?? "",
    rules.PathOf(shop, file));
```

A `SmoltLang` runs one thing at a time and keeps the globals its script made, so the service
keeps a [`SmoltPool`](embedding.md#pooling) for each shop and file, whose `SmoltLang`s are each
set up and have run the file once. A request rents one, calls the rule with the request's
cancellation token, and gives it back:

```csharp
SmoltPool pool = new(script,
    () => Create(shop, file),
    limits.PoolSize);
...
object? result = await pool.CallAsync(
    "discount", cancel, order);
```

Giving one back puts its globals back as they were after the file ran, so a call that failed
part way, or changed what the script keeps in globals, leaves nothing for the next request. A
file that fails as it loads is remembered, and each request reports it without running it again.

## 3. Untrusted scripts, safely

The shops' scripts are written by the shops, not by the service's developers, so each runs with
the safe built-ins (no files, environment or network), can import only scripts, and is stopped
by a time limit, a step limit and an output limit:

```csharp
smolt.UseBuiltins(Builtins.Safe);
smolt.Imports = ImportPolicy.Scripts;
smolt.BaseDirectory = shopFolder;
smolt.Timeout = TimeSpan.FromSeconds(1);
smolt.MaxSteps = 200_000;
smolt.MaxOutput = 20_000;
```

A rule that fails or reaches a limit never fails the request. Pricing falls back to no discount
and approval to Hold. The problem is kept for the page to show and logged with its file, line
and message and the script's stack (`Diagnostic.StackTrace`). Even a limit's error says where the
script was when it stopped:

```csharp
try
{
    result = await pricing.CallAsync(
        "discount", cancel, order);
}
catch (ScriptException e)
{
    // e.Diagnostics: file, line, message
    problem = Report(
        shop, "pricing.smolt", e);
    order.Reasons.Add("no discount");
}
```

Imports are confined to the shop's folder with `smolt.Locator = ModuleLocator.Within(shopFolder)`,
so `import "../other-shop/pricing.smolt"` can't read another shop's rules.

## 4. Scripts that react to the host

`OrderBook` raises a normal .NET event when an order is placed. A shop's `events.smolt`
subscribes with `on` and calls back into the shop:

```js
fun placed(e) {
    let order = e.order
    if (order.decision != Decision.Approve)
        return
    let id = order.customer.id
    let all = orders.forCustomer(id)
    if (all.count() == 1) {
        shop.tag(order, "first-order")
    }
}

orders.on("orderPlaced", placed)
```

This file runs once, in a `SmoltLang` of its own: in a pool, each copy would subscribe and every
handler would run once per copy. A handler that fails, or reaches a limit, is reported through
`HandlerFailed` instead of failing the code that placed the order, so the order is recorded and
the event's other handlers run. When a new version is saved, `Unsubscribe()` removes the old
version's handlers:

```csharp
SmoltLang events = Create(shop, file);
events.HandlerFailed += (_, e) =>
    Report(shop, file, e.Error);
events.Run(script);
...
// a new version is live
oldEvents.Unsubscribe();
```

`HandlerFailed` is raised on the thread that placed the order, so the service also returns the
problem with that order: `PlaceAsync` sets an `AsyncLocal` list that the handler adds to.

## 5. Checking a change before it goes live

A shop changes a rules file with `PUT /shops/{shop}/rules/{file}`. The service makes the new
version live only if it passes four checks; otherwise it answers 422 with the problems, and the
old version keeps running. The checks read the new version in place of the file, without saving
it, through a reader that `ScriptSources.Overlay` makes: the tooling's `Sources`, and the tests',
read the draft for its path and every other file from disk, so files that import it see it too.

```csharp
Func<string, string?> sources =
    ScriptSources.Overlay(
        [new(path, draft)]);
```

The problems the editor would show, for the shop's real setup. `LanguageServiceFor` knows the
host's types and modules, so `order.totl` or a `File.read` (withheld by `Builtins.Safe`) is
reported here:

```csharp
SmoltLang setUp = new();
scripts.Prepare(setUp, shop, folder);
setUp.Sources = sources;
LanguageService tooling =
    setUp.LanguageServiceFor(source, path);
var problems = tooling.Analysis.Diagnostics
    .Concat(tooling.GetImportDiagnostics())
    .Concat(tooling.GetNameDiagnostics());
```

That it defines what the service calls: a top-level `discount` (or `approve`) that can be
called with one argument:

```csharp
ScriptFunction? f = tooling.Analysis
    .Functions.FirstOrDefault(
        f => f.Name == "discount");
bool fits = f?.Accepts(1) == true;
```

That its imports stay in the shop's folder.

And that its own tests pass. A rules file can carry tests, functions whose names start with
`test`:

```js
fun testFourBagsEarnTheBagRate() {
    let beans = shop.product(
        "BEANS-HOUSE")
    let order = Order("test",
        shop.customer("mo"),
        [Line(beans, 4)])
    assert(discount(order) == 10,
        "four bags of beans earn 10%")
}
```

The service runs them with `TestRunner.RunAsync`, and `TestOptions.Prepare` sets each test's
`SmoltLang` up as the service sets up a real run, limits included, but over a copy of the shop,
so a test that places an order or sends a message doesn't touch the real one:

```csharp
TestOptions options = new()
{
    Imports = ImportPolicy.Scripts,
    Sources = sources,
    Prepare = smolt => scripts.Prepare(
        smolt, shop.Copy(), folder),
};
TestResults results =
    await TestRunner.RunAsync(
        source, folder, options, cancel);
```

A failing test is a problem at the line where it failed; a test that never ends fails with the
limit's message. When the file is a helper other files import, their checks and tests run too,
since a change to the helper can break them. Warnings, such as a value that doesn't fit a hint,
are reported but don't stop the change. `POST /shops/{shop}/rules/check` runs the same checks
for the editor. As a check writes nothing, checks run at once; only a `PUT`'s check and the
change going live wait for another `PUT` of the same shop.

```bash
shop=localhost:5250/shops/kiln-coffee
curl -X PUT $shop/rules/pricing.smolt \
  --data-binary @pricing.smolt
```

## 6. Editing in the browser

The page has an editor for a shop's rules: CodeMirror 6, loaded from a CDN so the sample needs
no front-end build. Everything it knows about Smolt comes from the library's own tooling, over
three small JSON endpoints beside the check:

```csharp
app.MapPost("/shops/{shop}/rules/complete",
    (string shop, EditorRequest request,
     ...) =>
    {
        var tooling = scripts.ToolingFor(
            s, request.File,
            request.Source);
        var found = tooling.GetCompletions(
            request.Line, request.Column);
        return new
        {
            From = found.ReplaceStartColumn,
            found.Items,
        };
    });
```

`hover` and `signature` are the same over `GetHover` and `GetSignatureHelp`. The tooling counts
lines and columns from 1 in UTF-16 units, as JavaScript strings do, so the page only has to
turn CodeMirror's 0-based offsets into a line and column and back:

```javascript
function where(state, pos) {
  const line = state.doc.lineAt(pos)
  return {
    line: line.number,
    column: pos - line.from + 1,
  }
}
```

So completion after `order.` lists the `Order`'s properties, after `Tier.` the enum's values,
and after `shop.` the module's functions with their documentation; hovering shows what a name
is, and typing a call's arguments shows its parameters. A moment after typing stops, the page
asks the check endpoint for problems, tests included, and marks them in the text. Save sends
the file with `PUT` and shows the problems when it is refused.

## 7. Editing outside the service

A shop's developer may rather edit the rules in VS Code. To the Smolt language server, `Order`,
`shop` and `orders` are names nobody declared, so the service tells it about them: at start-up it
writes `smolt-host.json` into each shop's folder, a description of what it gives scripts, made by
a `SmoltLang` set up as for a real run:

```csharp
SmoltLang smolt = new();
scripts.Prepare(smolt, shop, folder);
File.WriteAllText(
    Path.Combine(folder,
        HostDescription.FileName),
    smolt.DescribeHost());
```

The language server finds the nearest one above a script, so completion, hover, signature help
and hint checks know the service's types, module and orders, without loading any of its code.
The sample keeps the files it writes in `data/rules` too, so they are there for anyone opening
the repository, and a test fails when one no longer matches.

## What building it found

Building the service was also a way to find what Smolt lacked for a host like this one, and
[the plan that followed](plans/hosting-in-production.md) added it to the library: a pool, a way
to drop a script's event handlers and hear of their failures, a memory limit, script stack traces
and placed limit errors, host collections, properties and dates, a line writer for logs,
checking drafts without copying files, and editor help outside the host. What is still the
host's own work:

- Working out which files import the one that changed, so their tests run too: the sample reads
  each file's imports with `SmoltLang.Analyze` and finds them with the `ModuleLocator`.
- Tying a handler's failure to the event that raised it: `HandlerFailed` gives the error and the
  event's name, not its arguments, so the service collects them per order with an `AsyncLocal`.
- `TestRunner.RunAsync` takes source text without a path, so a failing test's error in the file
  itself has no `File`, and the service fills in the name.
