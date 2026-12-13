# A host showcase

Status: built. Steps 1 to 8 are in `samples/shop`, tested by `samples/shop.Tests`, and walked
through in `docs/showcase.md`; see **Findings** for the next plan.

Smolt's pitch is now "the scripting language for your .NET application", and 0.2.0 and 0.3.0
built what a host needs: its own types, enums, collections and events used directly, compiling
once and running many times, capabilities and limits, and editor tooling that knows the host.
But the only application that shows it is `samples/host`, a console program that prices four
orders. Nobody can see from it what embedding Smolt looks like in a real service, and we can't
see what is still missing until something real is built on it.

This plan builds that application, and treats what it finds as the input for the next plan.

Decision: one realistic sample, a web service whose business rules are Smolt scripts that each
customer of the service (a tenant) writes and changes themselves, in a browser, without a
deployment. It is a .NET developer's first question about an embedded language ("could my users
change this without us shipping?"), and it exercises everything at once: per-tenant scripts,
untrusted code under limits, compile-once caching, host types, events, validation before a
change goes live, and editor help in a page.

`samples/host` stays as it is: the smallest complete example, which `docs/embedding.md` walks
through. The showcase is the big one.

## The application

**Shop rules**, `samples/shop/` (an ASP.NET Core minimal API, `net10.0`, in `Smolt.slnx`). A shop
platform with several shops (tenants). Each shop has rules scripts:

- `pricing.smolt`: `discount(order)` returns a percentage, and adds to `order.reasons`.
- `approval.smolt`: `approve(order)` returns `Decision.Approve`, `Decision.Hold` or
  `Decision.Reject`, a host enum, with a reason.
- `events.smolt`: handlers for the host's events (`orders.on("orderPlaced", e => ...)`, where
  `orders` is the host's `OrderBook`), which call host functions such as `notify(...)` and
  `tag(order, "...")`.
- `lib/*.smolt`: the shop's own helpers, imported by the three above (`ImportPolicy.Scripts`).

Data lives in memory, seeded from JSON at start-up: shops, customers, products and orders.
There is no database, authentication or deployment story; those aren't what the sample is
about. The host's types are ordinary C# records, enums and classes, written as a .NET developer
would write them without Smolt in mind. Where Smolt forces something unnatural on them, that is
a finding (see **What we expect to find**).

Endpoints:

| Endpoint | Does |
|---|---|
| `POST /shops/{shop}/quote` | Prices an order with the shop's `pricing.smolt`. |
| `POST /shops/{shop}/orders` | Places it: prices, runs `approve`, raises `OrderPlaced`. |
| `GET /shops/{shop}/rules/{file}` | Returns a rules file. |
| `PUT /shops/{shop}/rules/{file}` | Checks a new version (step 4) and, if it passes, makes it live. |
| `POST /shops/{shop}/rules/check` | Checks without saving, for the editor. |
| `POST /shops/{shop}/rules/complete`, `hover`, `signature` | Editor help (step 5). |
| `GET /` | The page: orders, a quote form and the rules editor. |

## 1. The host and its types

The records (`Order`, `Line`, `Customer`, `Product`), the enums (`Tier`, `Decision`) and a
`Shop` module object with the shop's own data (`shop.name`, `shop.codeIsLive(code)`,
`notify(...)`, logging through `ILogger`), as `AddModule` gives it. One `ShopScripts` service
owns everything Smolt.

Decision: the scripts see the host through `AddType`, `AddModule` and `SetGlobal` only, with no
adapter types written for Smolt's sake. Hints (`order: Order`) are checked.

## 2. Compiled once, run per request

Each rules file is compiled once (`SmoltLang.Compile`) and cached by shop and file, replaced
only when a new version is accepted (step 4). A `SmoltLang` runs one thing at a time and keeps
its globals, so each shop gets a small pool of `SmoltLang`s, each set up once (types, module,
limits), with the scripts run once into it. A request borrows one, `CallAsync`s the function
with `HttpContext.RequestAborted`, and gives it back.

Decision: build the pool in the sample first, in about a page of code. If it is general (it
probably is: every web host needs one), the next plan moves it into the library as something
like `SmoltPool`, with the sample as its first user.

## 3. Untrusted scripts, safely

`Builtins.Safe`, `ImportPolicy.Scripts` (the shop's own `lib/` only; check that a path can't
leave the shop's folder), `Timeout`, `MaxSteps` and `MaxOutput` per call. A rule that fails or
hits a limit doesn't fail the request: pricing falls back to no discount, approval to `Hold`,
and the failure is logged with the file, line and message, and shown on the page. A test fires
a script that loops for ever, one that recurses without end and one that prints without end,
and checks that the service carries on.

## 4. Checking a change before it goes live

`PUT` a rules file and the host:

1. compiles it and collects the editor's problems through `LanguageServiceFor` (syntax, scope,
   undeclared names, hint mismatches) for the shop's real setup;
2. checks that it defines what the host calls (`discount`, with one parameter);
3. runs the file's own tests (`fun test...()`), set up as the host sets up a real run;
4. makes it live only if all of these pass. Otherwise it answers `422` with the problems
   (file, line, column, message), and the old version keeps running.

Item 3 is the first expected gap: `TestRunner` makes its own `SmoltLang` with no way for a host
to add its types and modules. The sample shows what it needs, and the fix is a library change
in this plan (a `TestOptions` hook that configures each test's `SmoltLang`, or `RunTestAsync`
taking one), made with tests and docs.

Done: `TestOptions.Prepare` (an `Action<SmoltLang>`) sets up each test's fresh `SmoltLang`, and
`TestRunner.RunAsync(source, baseDirectory, options)` runs a script's tests from its text and
returns a `TestResults` (the compile `Diagnostics`, and a `TestOutcome` per test: `Name`,
`Passed`, `Error`, `Duration`, `Output`), for the sample's step 4 to use.

Built: `Scripting/RulesCheck.cs`, behind `PUT /shops/{shop}/rules/{file}` (`AcceptAsync`) and
`POST /shops/{shop}/rules/check` (`CheckAsync`). It copies the shop's files with the new version in
place to a staging folder, then for the file and every file importing it (directly or not):
collects `LanguageServiceFor`'s problems (`Analysis.Diagnostics`, `GetImportDiagnostics`,
`GetNameDiagnostics`) for a `SmoltLang` set up by `ShopScripts.Prepare`; checks that
`pricing.smolt` and `approval.smolt` have a top-level `discount`/`approve` callable with one
argument (from the AST); and, when there is no error so far,
runs the file's tests with `TestRunner.RunAsync` and `TestOptions.Prepare` set to the same
`Prepare` over `Shop.Copy()`, so tests can't touch the real shop. Errors refuse the version (`422`
with file, line, column, length, message and severity, and the tests run); warnings don't. A
failed test is reported where it failed, or on the test's name for a limit. The shipped rules
files now carry tests, which make orders with a new `shop.order(customer, { sku: quantity })`.

## 5. Editing in the browser

The page has an editor (CodeMirror 6, loaded from a CDN so the sample needs no front-end
build) for a shop's rules, with:

- problems as you type, from the check endpoint (debounced);
- completion that knows `order.` is an `Order`, `Tier.` is the host's enum, and `shop.`'s
  members;
- hover and signature help.

All of this comes from `LanguageServiceFor` over plain JSON endpoints, with no LSP in the
browser. This is the step that best shows something other embeddable languages don't have, so
the walkthrough gives it the most room.

Built: `POST /shops/{shop}/rules/complete`, `hover` and `signature` take `{ file, source, line,
column }` (1-based, UTF-16 units, as the library counts) and answer with `GetCompletions` (as `{
from, items }`), `GetHover` and `GetSignatureHelp` from `ShopScripts.ToolingFor`, or JSON `null`.
`wwwroot/editor.js` is the editor: CodeMirror 6 from esm.sh through an import map in
`index.html` (each package with a `*` URL, so its own imports stay bare and there is one copy of
`@codemirror/state`), a `StreamLanguage` tokenizer for colouring in the website's palette, a
`linter` over the check endpoint (700 ms after typing stops; problems in other files and the
tests' results are listed beside the editor), `autocompletion` over `complete`, `hoverTooltip`
over `hover`, a tooltip field for `signature` refreshed as the caret moves, and Save, which PUTs
and shows a refusal's problems. Checked in headless Edge driven over the DevTools protocol
(typing, completion, signature help, a problem, hover, a refused save).

## 6. Events

The host raises `OrderPlaced` (a normal .NET event on an `OrderBook` service). `events.smolt`
subscribes with `on` when the shop's scripts load, and a handler runs for each placed order,
calling `notify` and `tag`. This shows a script reacting to the host, not only being called by
it, and tests that a handler throwing or hitting a limit doesn't break placing the order.

## 7. Documentation and the website

- `samples/shop/README.md`: how to run it, and a tour of the code in the order a reader should
  read it.
- A walkthrough page, `docs/showcase.md` (in the sidebar under the embedding guide): building
  the service step by step, with each step's code. Code blocks follow the 44-column rule.
- `docs/embedding.md` links to it from "The sample host".
- The website's "Inside your application" section gets a link to the walkthrough, and perhaps
  a screenshot of the browser editor.
- `samples/README.md` lists it. CLAUDE.md describes it.

Built: `docs/showcase.md` (in the sidebar under the embedding guide, linked from its "The sample
host"), the website's "Inside your application" section with a screenshot of the editor
(`site/assets/shop-editor.png`) and a link to the walkthrough, and the shop's README, the samples
README, CLAUDE.md and the changelog.

## 8. Tests

A test project for the sample (`samples/shop.Tests`, or in `Smolt.Tests` through
`WebApplicationFactory`, since that already references ASP.NET Core) covering:

- quoting and placing orders for two shops with different rules;
- each limit tripping without failing the request;
- a bad `PUT` being refused with its problems while the old rules keep running;
- the completion and check endpoints;
- events.

CI builds and tests it with the rest.

Built: `ShopTests` (steps 1 to 3 and 6) and `RulesEditingTests`: every shipped file passes its
check; a helper's check runs its importers' tests; a `PUT` that passes goes live; one with a
syntax error or an undeclared name, one whose test fails (or never ends), one without the function
the service calls, one importing another shop's file, and a helper that would break its importer
are refused with their problems while the old rules keep running; warnings don't refuse; a check
saves nothing; names outside the rules are 404; completion, hover and signature help; and orders
placed at once get different numbers.

## What we expect to find

The point of building this is to learn. Each of these is a guess to confirm or rule out while
building, and to list in the plan's notes as found or not found, with what it would take. Fix
one in this plan only when the sample can't be written sensibly without it (as with the
`TestRunner` hook). The rest go into the next plan.

- **Pooling:** a general `SmoltPool` (or a `SmoltLang.Clone()` that copies a set-up host) in the
  library.
- **Errors for APIs:** `ScriptException` should be easy to turn into a problem response:
  file, line, column, message and a script stack trace.
- **Logging:** a script's output, warnings and failures going to `ILogger` without the host
  writing a `TextWriter` adapter.
- **Editor help outside the host:** a shop's developer editing rules in VS Code gets none of
  the host's types, because the language server only knows the built-ins. A host could write a
  description of what it gives scripts (globals, modules, types, enums, as JSON) that `smolt lsp`
  reads from the rules folder. This may be the most valuable finding.
- **Cost per request:** measure a quote's time with a warm pool, and what dominates it
  (borrowing, `Call`, interop, the rule itself). It's a baseline for any speed work.
- **Memory:** a script that builds a huge list isn't stopped by any limit today.
- **Host type friction:** anything about ordinary C# records or collections that scripts can't
  use naturally (read-only collections are copied, for example).

## Not in this plan

- Authentication, persistence and multi-server deployment. The sample is about embedding.
- Publishing the sample as a hosted demo. Possible later, but running untrusted scripts on a
  public server needs the memory limit first.
- Fixing the findings, apart from the `TestRunner` hook.

## Findings

From building the sample (`samples/shop`, tested by `samples/shop.Tests`). Each guess above is
marked found or not, with what fixing it would take; nothing here was fixed in the library
beyond the `TestRunner` hook. The sample's workarounds are small and marked where they are.

**Pooling: found.** The pool is `Scripting/SmoltPool.cs`, about 40 lines over a
`ConcurrentBag`: take one or make one, give it back unless the call failed, keep at most a few
idle, and remember a file that fails as it loads so each request doesn't run it again. Three
things made it more than the obvious page:

- One `SmoltLang` can't hold several rules files. Running `pricing.smolt` then `approval.smolt`
  into one puts both in one set of globals, so a `let limit` in each would silently become one
  variable, and pricing would read approval's value. The sample keeps a pool per shop *and file*.
- There is no way back to the state just after set-up. A call stopped part way by a limit, or a
  script that changes its own globals, leaves that `SmoltLang` unlike a fresh one; `Reset` clears
  the script too, so it would have to run again. The sample drops a `SmoltLang` after any failed
  call, and a script that keeps state in globals still sees it differ between pooled copies.
- Event handlers can't be pooled: each pooled copy of `events.smolt` would subscribe again, and
  every handler would run once per copy. The sample runs it once in a `SmoltLang` of its own.

What it would take: a `SmoltPool` in the library (a set-up callback, `RentAsync`/`Return`, a size,
dropping one whose call failed), and a cheap `Snapshot()`/`Restore()` of a `SmoltLang`'s globals
after set-up, or a `Clone()`, so a pool can hand out a clean copy without running the file again.

**Errors for APIs: found.** `ScriptException.Diagnostics` turns into a problem response easily
(`ShopScripts.Report`), but:

- `SmoltLang.Compile(source)` takes no file name, so an error in the compiled file has a null
  `File` while one in a file it imports has a full path. The host fills in the name it compiled.
  `Compile(source, path)` would fix it (and let imports resolve against the file's own folder).
- A limit's error ("took more than 200,000 steps", "wrote more than 20,000 characters", the
  timeout) has line 0: it doesn't say where the script was. `Stop` could take the token of the
  statement or call being run.
- There is no script stack trace, only the line of the innermost error. A list of the frames
  (function, file, line), which the interpreter already keeps for the debugger, on `Diagnostic`
  or `ScriptException` would do.
- `CallAsync<T>` has no `CancellationToken` overload, so passing `HttpContext.RequestAborted`
  means the untyped `CallAsync(name, token, args)` and converting the result by hand (the
  library's own conversion, `Interop.To`, is internal). Add `CallAsync<T>(name, token, args)`.

**Logging: found.** `SmoltLang` writes to `TextWriter`s, so the sample has a `LogWriter` that
turns writes into one `ILogger` entry a line (`Scripting/LogWriter.cs`, 40 lines), one per
`SmoltLang` so each line names its shop and file. Warnings reach the error writer as text, not as
`Diagnostic`s with a level. A line sink (`Action<string>`) or a small `Smolt.Extensions` package
with an `ILogger` writer would remove the adapter; the library itself shouldn't depend on
`Microsoft.Extensions.Logging`.

**Editor help outside the host: found.** The browser editor gets everything through the host, but
a shop's developer in VS Code still gets none of it: the shops' scripts use `Order`, `Approval`,
`Decision`, `shop` and `orders`, all of which `smolt lsp` would report as undeclared. The guess
stands: a description of what the host gives scripts that the language server can read.

**Cost per request: measured.** A warm quote of Harbour Books' pricing (a two-line order with a
code; the rule imports `lib/loyalty.smolt`, reads the customer's tier and joining date, filters
and sums the lines, and adds four reasons), Release build, mean of 2,000 after a warm-up, from
`QuoteTimingTests`:

| What | Time | After compiled host members (`hosting-in-production.md`, step 8), median |
|---|---|---|
| The whole `POST /quote` through the in-memory test server (routing, JSON both ways) | 160 to 215 µs | unchanged within its noise |
| `ShopScripts.PriceAsync`: borrow from the pool, `CallAsync`, give back, clamp | 40 to 57 µs | 42 µs, against 48 before on the same machine |
| `SmoltLang.CallAsync` on a `SmoltLang` already set up | 29 to 40 µs | 36 µs, against 41 |
| `SmoltLang.Call` on the same | 27 to 37 µs | 31 µs, against 39 (best runs 21 against 27) |
| `Call` of a function that does nothing with the order | about 4.5 µs | about 4.5 µs |

So the rule itself is most of Smolt's share (about 25 to 30 µs), and ASP.NET's own work is most
of the request. Within the rule, each member read of a host object (`order.customer.tier`) costs
about a microsecond, through reflection, as do `Date.today()` and a host module call; a
`filter`/`reduce` over two lines about 4 µs. Going to the script thread (`CallAsync` over `Call`)
adds 2 to 3 µs, and the pool and the host's bookkeeping about 10 to 15 µs. Compiled delegates
for host members would be the first place to look for speed. **Done in the library**
(`hosting-in-production.md`, step 8): the "after" column was measured on a busier machine than
the first, so compare it with the "against" figures, taken alternately with it. Measured again in
isolation, a member read is about 60 ns before and 25 ns after, rather than the microsecond
guessed above, and a method call about 260 ns before and 80 ns after; the rule is about a quarter
quicker, and the rest of its time is the interpreter's own work.

**Memory: found.** One call under a 200,000-step limit ran `range(10000000)` and
`"x".repeat(100000000)`, each a single step, and allocated about 1.5 GB. Nothing stops it. What it
would take: a `MaxMemory` limit checked at each step with `GC.GetAllocatedBytesForCurrentThread()`
(cheap, and exact enough since each run has its own thread), plus size checks in the natives
that build large values in one go (`range`, `repeat`, `padStart`, `+` on long lists).

**Host type friction: found, small.** Ordinary records, enums, a class with `List<string>`
properties and an event all worked as written, including `Approval(Decision.Hold, "why")` from a
script coming back to the host as the record. What didn't:

- A hint naming a host enum, `fun tierPercent(tier: Tier)`, is an editor error ("'Tier' isn't a
  type") although it runs and is checked at run time. The sample leaves that hint out. The
  editor's `HostTypeOfHint` should accept an enum added with `AddType`. **Fixed in the library:**
  `HostTypeOfHint` now takes an `AddType` enum (or a namespace's) as its values' type, so the
  hint is accepted, completes and is checked.
- A `DateOnly` (or `DateTime`) from the host is an opaque object, not a Smolt `Date`, so a script
  can't compare it with `Date.today()` or use `daysUntil`; `lib/loyalty.smolt` reads it by parts.
  Converting `DateOnly`, `DateTime` and `DateTimeOffset` to `Date` (and back for parameters) in
  `Interop` would fix it.
- Read-only collections (`order.lines` is an `IReadOnlyList<Line>`) are copied at each read, as
  documented. It costs about a microsecond for a short list and caused no trouble here.
- There is no way for the host to drop a script's event subscriptions. When a shop's
  `events.smolt` is replaced, the old handlers must go, but only the script's `off` can remove
  one. The sample compares the event's invocation list before and after running the file, which
  needs an internal `OrderPlacedHandlers` on `OrderBook`: a Smolt-specific member on a host type.
  What it would take: `SmoltLang` keeping the subscriptions its scripts made, with an
  `Unsubscribe()` (or `Dispose()`) that removes them all.
- A handler that fails (or hits a limit) throws `ScriptException` into the code that raised the
  event, `OrderBook.Place`, which stops the event's other handlers, and the raising thread waits
  for the handler's whole timeout. The host catches around the raise. A way to have handlers
  called from other threads report failures to the host (an event on `SmoltLang`) instead of
  throwing into the raiser would suit event sources the host doesn't control.

**Imports leaving the folder: found.** `ImportPolicy.Scripts` refuses assemblies and .NET
namespaces but not paths: `import "../other-shop/pricing.smolt"` reads another shop's rules. The
sample checks every file's imports when a shop's rules load (`RulesStore.ImportsOutside`) and runs
none of them if one leaves the shop's folder. What it would take: a `ModuleLocator` confined to a
root folder, refusing any import that resolves outside it. **Fixed in the library:** `ModuleLocator.Within(root)`
refuses an import resolving outside `root` (after `..`, or through a link) at the import, and
`LanguageServiceFor` uses the host's `Locator`, so the editor reports it too. The sample now sets
`smolt.Locator = ModuleLocator.Within(shopFolder)` in `ShopScripts.Prepare`, and its own check is gone;
a file that imports outside fails on its own, and a change that does is refused by the editor's
import problems.

**Host type friction, from steps 4 and 5: found.**

- A Smolt list doesn't convert to a typed collection parameter. `Order("T", customer, [line], "")`
  fails with "Order expects a list for lines but got list.": `Interop.Convert` gives a list only
  to a parameter that a `ScriptList` (a list of `object?`) can be assigned to, and `Order` takes an
  `IReadOnlyList<Line>`. So a script can't make one of the host's own orders. The sample's rules
  tests use `shop.order(customer, { sku: quantity })` instead, a module function taking an
  `IReadOnlyDictionary<string, object?>` (whose numbers arrive as `decimal`, converted by hand).
  What it would take: `Convert` copying a list into a new `List<T>`, `T[]`, `IReadOnlyList<T>`,
  `IEnumerable<T>` or `ICollection<T>`, converting each item as an argument; and a message naming
  the type it wanted ("a list of Line").
- A script can't set a host object's property. `order.decision = Decision.Approve` fails with "Only
  instances and maps have fields." although `Order.Decision` has a public setter. The sample's
  events test is the weaker for it. What it would take: `SetMember` on a `NativeObject` writing a
  settable property through the same conversion as arguments.

**Checking a change: found, small.**

- `TestRunner.RunAsync` (and any run) reads imports from disk, so checking a helper as its
  importers would see it, or a file that imports a helper being changed too, needs the files on
  disk. The sample copies the shop's folder with the change in place to a staging folder for each
  check. Since compiled imports are cached process-wide by path (`SmoltScript.ForImport`), the
  staging folder is the same for every check of a shop, so checks of one shop wait for each other.
  What it would take: a source reader on `SmoltLang` (as `ImportedFiles` has for tooling) that
  imports go through, so a host could overlay drafts without copying files.
- Checking that a script defines what the host calls means walking the syntax tree
  (`FunctionStmt`, `IFunctionNode.Defaults`, `HasRest`, or a `let` holding a lambda). A
  `SmoltScript` or `AnalysisResult` that lists its top-level functions with their arity (and
  hints) would do, and could compare the hints with the host's types.
- No way to say which files import a file; the sample works it out from each file's
  `ImportStmt`s and `ModuleLocator.Find`. Small, and maybe not the library's job.
- Tests need the host's data. The sample's tests run against `Shop.Copy()`, which shares the
  `Order` objects of the real shop, so a test that tags an existing order changes the real one.
  A host-side concern rather than Smolt's.

**`LanguageServiceFor` for a browser editor: enough.** Completion, hover and signature help
answered everything the page needed, and the library's 1-based lines and columns in UTF-16 units
convert to CodeMirror's 0-based offsets in two lines. What it lacked was small:

- Completion items have no sort order or insert text: a host enum's values come alphabetically
  with `parse` and `values` among them, and the page can't offer `codeIsLive(` with its
  parentheses. A `SortText` and an `InsertText` on `CompletionItem` would do.
- Each request makes a new `SmoltLang`, sets it up and analyses the whole text, since a
  `LanguageService` is for one text. That is cheap here (below), but a host with many types pays
  for `AddType` reflection on every keystroke; a way to reuse a set-up host's natives for tooling
  without a `SmoltLang` would help.
- A limit's error still has no line (above), so a test that never ends is marked on its name.

**Cost of a check: measured** (Debug build, local requests, Harbour Books): checking
`pricing.smolt` (staging five files, the editor's problems, the contract, and its two tests, each
in a fresh `SmoltLang` that runs the file and its import) takes 11 to 19 ms; checking
`lib/loyalty.smolt`, which brings `pricing.smolt`'s checks and tests along, 13 to 19 ms. Each
completion, hover or signature request takes about 2 ms, most of it setting up the `SmoltLang`.
Fast enough to check on every pause in typing.
