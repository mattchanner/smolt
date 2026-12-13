# Hosting in production

Status: done. Each step ends with a "Done:" note of what it decided.

The host showcase (`docs/plans/host-showcase.md`, `samples/shop`) built a realistic service on
Smolt, and its **Findings** list what the hosting API still lacks. This plan fixes them. Each
step removes a workaround from `samples/shop`, so the sample gets shorter as the library gets
better, and the walkthrough (`docs/showcase.md`) loses its caveats.

Order: safety first (a script must not be able to take the host down), then what every web
host writes by hand (errors, pooling), then the friction a host's own types run into, then
editor help outside the host, then speed. Every step adds tests, documents itself in
`docs/embedding.md` (code blocks at most 44 columns), CLAUDE.md and the changelog, and keeps
the editor tooling in step with the runtime. Released together as 0.5.0.

## 1. A memory limit

One call under a 200,000-step limit allocated 1.5 GB with `range(10000000)` and
`"x".repeat(100000000)`, one step each.

- `SmoltLang.MaxMemory` (bytes, null for none), checked with
  `GC.GetAllocatedBytesForCurrentThread()` against the value at `Begin`, wherever steps are
  counted. Each run has its own thread, so the count is the script's own (plus the host code it
  calls, which is fair: the script asked for it).
- Natives that build a large value in one go check the size first, before allocating: `range`,
  `repeat`, `padStart`/`padEnd`, list `+` and spread, `join`, `File.read` under a limit. A helper
  (`Interpreter.Reserve(bytes)`) estimates and refuses.
- The error is like the other limits' ("The script used more than 50 MB."), can't be caught, and
  says where (step 2).

Decision: allocated bytes, not live bytes. Live memory needs a GC to measure and isn't the
script's alone; allocation is cheap to read, only goes up, and a script that allocates without
end is the one to stop. Document that it counts allocation.

Done: `SmoltLang.MaxMemory`, checked in `CheckCancelled` (every loop pass and call) against
`GC.GetAllocatedBytesForCurrentThread()` at `StartLimits`; `Interpreter.Reserve(bytes)` in
`range` (48 bytes an item), `repeat`, `padStart`/`padEnd`, `join` (the separators and string
items), `+` on two lists (8 bytes a reference, the items are shared) or two strings, `...`
spread, and `File.read`/`File.lines` (twice the file's size). Decisions: string `+` is checked
too, as `s = s + s` doubles in one step; map spread and `Map`/`Set` constructors aren't, as each
copies at most what already exists and the next step catches it. The message gives GB, MB or KB
when the limit is a whole number of them, bytes otherwise. Measured with the CLI on the
benchmarks (Release, mean of 3 to 4 runs each, seconds):

| Benchmark | Before | After, no limit | After, 100 GB limit |
|---|---|---|---|
| fib | 0.281 | 0.273 to 0.285 | 0.285 |
| loops | 0.486 | 0.489 to 0.493 | 0.495 (+1%) |
| objects | 0.408 | 0.403 to 0.407 | 0.407 (+1%) |

No limit is within noise (the check is a null test); a limit costs about 1% on loop-heavy code.

## 2. Errors a web API can return

- `SmoltLang.Compile(source, path)`: errors in the compiled file name it (`Diagnostic.File`), as
  errors in imported files already do, and its imports resolve against its folder.
- A limit's error (steps, time, output, memory) carries the line and column of the statement or
  call that was running when it stopped, not line 0.
- A script stack trace: `ScriptException.StackTrace` (and on the runtime `Diagnostic`), the
  frames (function, file, line) from the innermost out, which the interpreter can keep cheaply
  without a debugger (it already keeps call depth). Printed by the CLI under a runtime error.
- `CallAsync<T>(string, CancellationToken, params object?[])` and the same for `ScriptValue`.

Done, with these decisions:

- The trace is built while the error unwinds, by exception filters that never catch: `Invoke`'s
  notes the call's paren, `ExecuteFunctionBody`'s adds the function at the last noted call (or
  the error's own place), and `RunModule`'s adds an imported file's top level. So a run that
  doesn't fail keeps nothing, and there is no rethrow per frame (a stack overflow's 10,000
  frames cost one pass). The benchmarks are unchanged (the table above was measured with it in).
  It lives on the `RuntimeError`; `WithToken` now sets the token in place instead of making a
  new error, so the frames go with it.
- Frames come from function bodies, not calls: natives aren't frames, but a function a native
  calls back (`xs.map(f)`) is. Lambdas are `<lambda>`, getters `area (getter)`, as the debugger
  names them; the outermost frame is `script` when the top level made the call, and absent when
  the host did.
- `ScriptException.ScriptStackTrace`, not `StackTrace`, which `Exception` already has (a string).
  `Diagnostic.StackTrace` keeps at most 50 frames, the innermost 40 and outermost 10, with
  `OmittedFrames` counting the rest, so a stack overflow doesn't make a 10,000-frame response.
  `Diagnostic.ToString()` (and so `ScriptException.Message`) is unchanged.
- A limit's place: `CheckCancelled(at)` takes the loop's keyword (`WhileStmt` gained `Keyword`)
  or the call's paren; a limit inside a native takes the native call's.
- `Compile(source, path)` gives the script's tokens the full path, so the main script's errors
  name it like an imported file's; its folder starts imports, and it counts in import cycles. A
  debugger then keys its breakpoints by that path, not null.
- `Call<T>`, `CallAsync` and `CallAsync<T>` for a `ScriptValue` came too, each with and without
  a token.
- The CLI prints the trace under a runtime error, `  in half (line 2)` a frame, a run of the
  same frame once with "... 39 more times", and nothing for an error at the top level.
- Two assertions in `samples/shop.Tests` checked that a limit's error had line 0 (the
  workaround this step removes); they now expect the loop's line.

## 3. Pooling

- `SmoltLang.Snapshot()` after set-up and a script's first run, and `Restore(snapshot)`: the
  globals (values and cells), imported modules, and nothing else; cheap enough to call after
  every request. A failed or limited call restores instead of throwing the `SmoltLang` away.
- `SmoltPool` in the library: `new SmoltPool(create, size)`, `RentAsync`/`Return` (restoring the
  snapshot on return), a `Lease` that returns itself on `Dispose`, a file that fails to load
  remembered. One pool per script, as one `SmoltLang` holds one script's globals.
- The sample's `SmoltPool` goes; `ShopScripts` uses the library's.

Decision: snapshot and restore rather than `Clone()`. A clone must copy every host object and
native the set-up added, which the library can't do for the host's own objects; a snapshot only
has to put the script's globals back.

Done: `SmoltLang.Snapshot()`/`Restore(snapshot)` (`SmoltSnapshot`, `Runtime/ScriptState.cs`) and
`SmoltPool` (`RentAsync`, `Lease`, `Return`, `WarmAsync`, `Failure`, `Idle`, `CallAsync`,
`Dispose`), tested in `SnapshotTests` and `SmoltPoolTests` (200 concurrent rents on a pool of 4).
The sample keeps its own pool until step 9. Decisions:

- Deep, not only the globals' values: a snapshot copies every script-owned list, map, set,
  instance and closure scope the globals (and imported files' globals, private ones included)
  reach, and `Restore` writes their contents back in place, so identity and aliasing are kept and
  `cache.add(x)` in a call is undone. Restore compares by reference before copying, so an
  unchanged value costs a scan. The host's objects and the lists and dictionaries it gave in
  place are the host's and aren't touched.
- Globals defined since are removed, and the same cell objects go back under each name; when the
  names changed, the cells cached by the `GlobalBinding`s the snapshot reached are forgotten, so a
  function that had found a later global gets "Undefined variable" again rather than a stale cell.
  `Run` and even `Reset` after a snapshot can be restored from.
- Event handlers: `Restore` removes those added with `on` since the snapshot and keeps the earlier
  ones. When an earlier one has gone (`Unsubscribe`, `Reset`, `off`) it can't be put back, so
  `Restore` returns false and changes nothing; the pool then drops that `SmoltLang` (unsubscribing
  it) and makes another when needed. A handler's changes to globals are undone at the next restore
  like a call's.
- Not restored: `Random` (pooled copies would repeat the same numbers), settings and limits (set
  up once; per-run counters start again anyway), diagnostics.
- Snapshot and Restore run on the caller's thread (the walk is iterative, so deep structures
  don't need the large stack) and take the `busy` flag, throwing `InvalidOperationException` while
  a run or a handler from another thread is in progress; the pool treats that as "can't restore".
- The pool's size is the most kept idle, not a cap on concurrency: a rent with none idle makes
  one, as the sample's did. A load failure is remembered unless the rent's token was cancelled;
  a new version of the script means a new pool.

Measured (Release, `SmoltPoolTests.Pool_benchmark`, 20,000 each, two runs):

| Script | Globals, values | Snapshot | Restore | `Call` | Rent + `Call` + return |
|---|---|---|---|---|---|
| About 20 globals (12 numbers, a map, a list, an instance, 5 functions) | 44, 3 | 4 to 15 µs | 2.4 to 2.8 µs | 3.5 to 4.1 µs | 9.1 µs |
| The same importing a file like it | 89, 6 | 4.4 to 5.0 µs | 3.8 to 4.2 µs | 2.8 to 3.7 µs | 8.9 to 11.1 µs |

(Globals include the built-ins, which every file has.) So pooling adds 5 to 7 µs to a call, about
half of it the restore and the rest `RentAsync`'s task and the bookkeeping.

## 4. The host's own types

- A Smolt list converts to a typed collection parameter or property: `List<T>`, `T[]`,
  `IReadOnlyList<T>`, `IList<T>`, `ICollection<T>`, `IEnumerable<T>`, converting each item as an
  argument, with a message naming what was wanted ("Order expects a list of Line for lines; item
  2 is a string."). Maps the same for `Dictionary<string, T>` and its interfaces.
- A script sets a host object's settable property: `order.decision = Decision.Approve`, through
  the same conversion; `+=` and `++` work. A read-only property is an error naming it.
- `DateOnly`, `DateTime` and `DateTimeOffset` become a Smolt `Date` and convert back for
  parameters and properties of those types.
- The sample's `shop.order(...)` helper goes (scripts call `Order(...)`), and
  `lib/loyalty.smolt` uses `Date` directly.

Done: collections, properties and dates as above (`HostConversionTests`). Decisions:
- A script's list is copied into a new `List<T>` (or `T[]`), so the host's object doesn't change
  with the script's list afterwards; a host's own live list of the right type still goes back as
  itself, and a collection of `object` still gets the live `ScriptList`/`ScriptMap`. Items are
  named by index, `lines[1]`, as scripts index (from 0); nested ones by path, `rows[0][1]`.
- Only a .NET object's instance properties can be set; an `init` setter counts as read-only, as
  do statics and a module's properties. The editor reports a read-only property where the
  receiver's type is known, with the runtime's message.
- A `DateOnly` is midnight UTC (as `Date.of`), a `DateTime` UTC unless `Kind` is `Local` (as
  `Date.parse` without an offset), and a `Date` goes back to a `DateTime` as UTC and to a
  `DateOnly` as the day it shows in its own offset. This replaces a .NET namespace's `DateTime`
  objects too: `sys.DateTime(...)` makes a `Date`, and `is sys.DateTime` and hints naming the date
  types accept any `Date`.
- Host properties now carry the object type they hold (`NativeProperty.ReturnsObject`), so the
  editor completes `order.placed.` and `order.customer.`, as it already did for a function's result.

## 5. Events a host controls

- `SmoltLang` remembers the subscriptions its scripts made with `on`; `Unsubscribe()` removes
  them all (and `Reset` does). The sample's internal `OrderPlacedHandlers` goes.
- `SmoltLang.HandlerFailed`, an event raised when a script handler fails or hits a limit while
  called from the host's code; when the host has subscribed to it, the failure goes there
  instead of being thrown into the code raising the event, so the event's other handlers run.

Done: `SmoltLang.Unsubscribe()` (returns the count; `Reset` calls it) and
`SmoltLang.HandlerFailed` (`HandlerFailedEventArgs`: `Error`, `EventName`), tested in
`HostEventTests`. Decisions:

- Subscriptions are kept per interpreter (`Interpreter.Subscriptions`, a `ScriptSubscriptions`)
  instead of in one process-wide table, so `off` only finds its own `SmoltLang`'s handlers.
  Targets are held weakly, so a subscription to a short-lived object doesn't keep it alive.
- One lock covers changing the event and recording it, so `Unsubscribe` from another thread
  while the script runs `on` never leaves a handler on the event unrecorded. A removed
  subscription's callback is detached too, so a raise already under way on another thread (the
  event copied its handlers first) doesn't run it.
- `HandlerFailed` covers every script function standing in for a delegate that returns nothing,
  not only those made by `on`: an `Action<T>` a script hands to host code is a handler in all but
  name. A delegate that returns a value always throws, since swallowing the failure would mean
  making up a result. A handler called inline (the script called the code raising the event)
  still fails the script's run: the failure is the script's own.
- It is raised on the raising thread after the `SmoltLang` is released, so the host's handler
  may call into it; an exception from the host's handler propagates to the raiser.

## 6. Editor help outside the host

A shop's developer editing rules in VS Code gets none of the host's names: `Order`, `shop` and
`orders` are undeclared there.

- `SmoltLang.DescribeHost()` writes what a host gives scripts (globals, modules, types with
  constructors, properties and methods, enums, their docs, the built-ins it withheld and its
  import policy) as JSON, `smolt-host.json`. A host writes it where its scripts live (the
  sample writes it into each shop's rules folder).
- The language server (and `smolt test`/`smolt fmt` where relevant) looks for `smolt-host.json`
  in a script's folder and the folders above it, and builds its natives from it: completion,
  hover, signature help, hint checks and undeclared names then match the host. The VS Code
  extension needs nothing new, except perhaps a schema for the file.
- Decision: a description, not loading the host's assembly into the language server. It works
  for any host, needs no build output, and can't run host code in the editor.

Done: `SmoltLang.DescribeHost()` returns the JSON; `HostDescription` (`Tooling/HostDescription.cs`)
writes and reads it, and `HostDescriptions` finds the nearest `smolt-host.json` above a script and
reads it again when its write time or length changes. Decisions:

- The format: `smoltHost` (the version, 1), `imports`, `withheld`, `globals` (kinds `function`,
  `module`, `object`, `value`, `type`) and `types` by .NET full name, each with `methods`,
  `properties`, `bases` (so a hint naming a base type fits without a CLR type) or `enum` names.
  A reader refuses a newer `smoltHost` and ignores fields it doesn't know, so 1 can grow by adding
  fields. Comments and trailing commas are allowed. The schema is
  `editors/vscode/schemas/smolt-host.schema.json`, one copy, which the extension contributes with
  `jsonValidation`; a test checks it knows every field and value written.
- Values aren't described, only names and docs; nor is the `Locator` (an import outside
  `ModuleLocator.Within`'s root is reported by `LanguageServiceFor` only). Framework types reached
  only through a member (a `Stream` property) are left out, or describing one object could pull in
  much of .NET; enums are always kept.
- To make `order.customer.` complete at all, `NativeProperty` gained `ReturnsObject` (a property
  holding an object or enum value), for `LanguageServiceFor` too; methods returning an enum now
  have it as well, and delegate and `ScriptValue` results no longer do.
- Tooling now reports a withheld built-in as the runtime does ("'File' isn't available to this
  script.", it said "isn't declared anywhere") and imports the policy refuses
  (`ImportedFiles.Policy`, `DotNet` by default, which `LanguageServiceFor` sets from `Imports`),
  so the description's `withheld` and `imports` change what the editor says.
- The language server shows a description it can't read once (`window/showMessage`) and uses the
  standard built-ins; a `smolt-host.json` change re-checks every open script. The extension
  watches `**/{*.smolt,*.lox,smolt-host.json}`. The Smolt editor uses `HostDescriptions` too.
- The CLI doesn't: `smolt script.smolt` and `smolt test` can't run the host's code, so a script
  using its names fails there anyway, and `smolt fmt` needs no names. Documented in
  `docs/tools/command-line.md`.

## 7. Smaller things for hosts

- `SmoltScript.Functions` (and on `AnalysisResult`): the top-level functions with their arity,
  defaults, rest and hints, so a host checks a contract without walking the tree. The sample's
  `RulesCheck.Missing` uses it.
- `SmoltLang.Sources`: a reader imports go through (as `ImportedFiles` has for tooling), so a
  host can check a draft with its importers without copying files. The sample's staging folder
  goes, and checks of one shop no longer wait for each other.
- `CompletionItem.SortText` and `InsertText` (members in declaration order for enums, `(`
  for functions); the language server passes them on.
- A line sink for output: `SmoltLang(Action<string> output, Action<string> errors)` or a
  `LineWriter`, so logging to `ILogger` needs no adapter class. The library takes no logging
  dependency.

Done: `SmoltScript.Functions`/`AnalysisResult.Functions` (`ScriptFunctionTests`),
`SmoltLang.Sources` with `ScriptSources` and `TestOptions.Sources` (`ScriptSourcesTests`),
`CompletionItem.SortText`/`InsertText` (`CompletionTextTests`) and `LineWriter`
(`LineWriterTests`). Decisions:

- `ScriptFunction` lists `fun` declarations and `let`s whose initializer is a lambda, at the top
  level only, one per name (the last declaration, as a run leaves it), with hints and defaults as
  source text, `MinArity`, `MaxArity` (null with a rest parameter), `Accepts(count)`, `Signature`
  and the name's place, so a host can report "takes 2 parameters" on the right line. Comparing
  hints with the host's types is left to the host (or the editor's hint warnings).
- `Sources` is a `Func<string, string?>` (full path to text, null for no file), the shape
  `ImportedFiles` already took, rather than a new interface; `ScriptSources.FromDisk` is the one
  disk reader both use, and `ScriptSources.Overlay(drafts, under)` the common case. Imports are
  *found* through it too, so a draft not yet saved can be imported. `LanguageServiceFor` reads
  through the same `Sources`. Assemblies always come from disk.
- The process-wide import cache compared text already, so a draft and the saved file never ran
  each other's code; but with one entry per path they replaced each other, compiling again on
  every alternation. It now keeps the last four texts per path, newest first
  (`SmoltScript.TextsKept`), tested by alternating and by 200 concurrent runs across 4 texts.
- `SortText` is the item's position in the list ("0000"...), so any editor that sorts shows the
  order the Smolt editor shows; enum values (script and host, by value for a host's) come first.
  `InsertText` is an LSP snippet, `name($0)` or `name()`, for functions and methods only
  (not getters, classes, which are also hints and patterns, or a `let` holding a lambda), and
  is null before a `(` already there or after `|>`, where a bare name is right. The language
  server sends it only to clients with `snippetSupport`; the Smolt editor commits on `(`, so it
  keeps inserting the label. Triggering signature help after the insert would need a
  VS Code-specific command, so it isn't sent.
- `LineWriter` only, no `SmoltLang(Action<string>, Action<string>)` constructor: with the existing
  `(TextWriter?, TextWriter?, TextReader?)` one, `new SmoltLang(null, null)` would stop compiling.
  It locks so lines from several threads stay whole (`WriteLine` takes text and break together),
  and calls the sink outside the lock.

## 8. Speed

Each read of a host member costs about a microsecond through reflection, most of a rule's time.
Compile a getter delegate per property (and an invoker per method overload) once, cached on the
`NativeType`, and measure the showcase's quote again (`QuoteTimingTests`), recording the
before and after here.

Done: `Invokers` (`Runtime/Modules/Invokers.cs`) gives each property getter, setter and method or
constructor overload a delegate that calls through reflection at its first use and is compiled
from an expression tree at its second; tested in `HostMemberInvokerTests`, and measured by
`CompiledScriptTests.Host_member_benchmark` (run as the host benchmark is). Measured on a busy
machine, Release, so the ranges are wide:

| What | Before | After |
|---|---|---|
| `order.customer.tier` (two reads), a loop pass less an empty one | 117 to 120 ns | 52 to 57 ns |
| `order.share(0.5)` | 257 to 268 ns | 74 to 82 ns |
| `order.points = i` (a whole loop pass) | 126 to 132 ns | 97 to 103 ns |
| `QuoteTimingTests`: `SmoltLang.Call` of Harbour Books' `discount` | 27 to 51 µs, median 39 | 21 to 49 µs, median 31 |
| the same, `CallAsync` | 30 to 62 µs, median 41 | 19 to 69 µs, median 36 |
| the same, `ShopScripts.PriceAsync` | 35 to 60 µs, median 48 | 20 to 86 µs, median 42 |
| a `Call` of a function that does nothing | 4.3 to 5.1 µs | 4.2 to 5.5 µs |

The `QuoteTimingTests` figures are from eight runs of each, alternated so both saw the same load;
their best runs, 27.2 against 21.3 µs for `Call`, say the same as the medians: the rule is about
a quarter quicker. The whole HTTP quote (145 to 290 µs before, 180 to 235 after) moved less than
its noise. `benchmarks/` didn't change (fib 0.27 to 0.29 s, loops 0.47 to 0.55 s, objects 0.39
to 0.43 s, before and after). Member reads were never a microsecond each in Release (about 60
ns); the rest of the rule's time is the interpreter's own work (calls, interpolation,
`filter`/`reduce`, `Date.today()`) and going to the script's thread, which this step doesn't
touch. Decisions:

- Compiled at the second use, not the first or when the type is built: building a `NativeType`
  (for the editor too) compiles nothing, and a member a script uses once costs no compile, which
  is about 150 to 250 µs a member. Kept for the life of the process, as the `NativeType`s are.
- Reflection stays for what a compiled call could do differently: a struct's setters and instance
  methods (reflection changes the boxed value, a compiled call a copy), and a call whose converted
  arguments aren't exactly the parameters' types or leave out an optional one (`Type.Missing`),
  so overload choice, defaults and conversions are as they were. Members an expression tree can't
  express stay with reflection too.
- Besides the delegates, the time went in three places that are now worked out once:
  `Interop.FromClr` looked through a value's interfaces (`GetInterfaces`, allocating) for every
  object it converted, and now keeps a converter per .NET type; an overload read its parameters'
  nullability at every call (through one `NullabilityInfoContext` shared between threads, which
  isn't safe), and now reads it once; and a single overload, most methods, skips the sorting
  that chooses between several.
- A getter or setter that throws now gives the script its own message ("Gauge.broken failed: No
  reading.", or a `ScriptError`'s message), as a method always has; through reflection it was
  "Exception has been thrown by the target of an invocation." No test depended on that.

## 9. The showcase, simpler

After the steps above, `samples/shop` loses its workarounds: its pool, `shop.order`, the
`OrderPlacedHandlers` member, the `LogWriter`, the staging folder and the date-by-parts helper.
`docs/showcase.md` is updated to match, and the walkthrough's "what's missing" section shrinks
to what is left.

Done. Removed from the sample: `Scripting/SmoltPool.cs` (60 lines; `ShopScripts` makes a library
`SmoltPool` per shop and file and calls `pool.CallAsync`, so a failed call now restores instead of
dropping the `SmoltLang`), `Scripting/LogWriter.cs` (38; two `LineWriter`s), `ShopModule.Order`
(`shop.order(customer, { sku: quantity })`; the rules' tests write
`Order("test", shop.customer("ada"), [Line(shop.product("BK-DUNE"), 2)])`, and `Order`'s `code`
became optional), `OrderBook.OrderPlacedHandlers` and the before/after diff (`Unsubscribe()` on
the events `SmoltLang` when its rules are replaced), the `catch` around `OrderBook.Place`
(`HandlerFailed`), `RulesStore.Stage` and the `checks/<shop>` folder (`ScriptSources.Overlay`,
as `SmoltLang.Sources` and `TestOptions.Sources`; checks no longer wait for each other, and only
`AcceptAsync` keeps a gate per shop), the tree walk in `RulesCheck.Missing`
(`AnalysisResult.Functions` and `Accepts(1)`), the test-name fallback for a limit's line 0, and
`lib/loyalty.smolt`'s date-by-parts comparison (`customer.joined.addMonths(12 * years)
.isAfter(now)`). Rules are compiled with `Compile(source, path)`, so `Report` no longer guesses the
file, and the log line carries `Diagnostic.StackTrace`. The sample's C# went from 1,180 lines to
1,007 (`Scripting/` from 692 to 544). Decisions:

- `smolt-host.json` is both written and committed. `LoadAsync` writes `ShopScripts.Describe(shop)`
  into each shop's folder when it differs, which is what a real host does (the data folder can be
  anywhere); the copies in `samples/shop/data/rules/<shop>` are committed so VS Code knows the
  names before the service has run, and `Each_shops_folder_has_an_up_to_date_host_description`
  fails when one is stale. `The_shops_rules_have_no_problems_in_the_editor` now also checks every
  rules file through the description, as the language server sees it. The two shops' files are
  identical (a description has no values), but each shop has its own, as a real service's shops
  might differ.
- A failing handler's problem still comes back with the order that raised it: `HandlerFailed`
  doesn't say which raise it belongs to, so `PlaceAsync` sets an `AsyncLocal` list that the
  handler adds to (it is raised on the placing thread).
- `yearsWithUs` compares with `Date.now()`, not `Date.today()`: a host `DateOnly` is midnight UTC,
  and `today()` is local midnight, so on the anniversary itself east of UTC it would be a year short.

What the library still doesn't cover (findings):

- Which files import a changed one: `RulesStore.ImportsOf` analyses each file and resolves its
  imports with a `ModuleLocator` (now through the same reader, `Find`'s `exists`). An
  "importers of" or import graph from the tooling would replace it.
- `HandlerFailedEventArgs` has the error and the event's name but not its arguments, so tying a
  failure to the order needs the `AsyncLocal` above.
- `TestRunner.RunAsync` takes source without a path, so a test's error in the file itself has no
  `File` (the sample fills it in) and the file isn't in import cycles; a path overload, as
  `Compile` has, would match the host's runs.
- Constructor signatures of records show .NET's parameter names, `Line(Product, Quantity)`, in
  help and `smolt-host.json`, while scripts read the members in camelCase.

## Not in this plan

- Live memory limits, or limits on host code a script calls.
- A hosted public demo of the showcase (possible once step 1 is in).
- Loading a host's assembly into the language server (step 6's decision).
