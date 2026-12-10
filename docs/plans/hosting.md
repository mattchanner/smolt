# Embedding Smolt in a host application

Status: in progress on `feature/hosting`, one commit per step.

A .NET application should be able to run Smolt scripts as an extension language: hand scripts
its own objects, call functions the scripts define, decide what the scripts may touch, and stop
a script that runs too long. Today `SmoltLang` runs a script and reports errors, and the
`Smolt.Modules` contract converts values, but the host can't pass anything in except through a
module DLL, can't get anything back, and every script can read files and call the network.

Decision: extend `SmoltLang` rather than add a separate host class. It is already the one entry
point the CLI, the editor and the tests use, so a host learns one type, and the editor's REPL and
the CLI gain the same abilities for free. Each step adds tests to `Smolt.Tests`, documents the
API in the README's new "Embedding" section and CLAUDE.md, and keeps the existing CLI and editor
behaviour unchanged.

## 1. A library, and a separate command line

`Smolt` becomes a class library: the language, its runtime, standard library and tooling, plus
`Repl` and `TestRunner`, which a host may want. A new `Smolt.Cli` project holds `Program.cs`
and builds the `smolt` command (`Smolt.Cli.exe`). `Smolt` and `Smolt.Modules` get package
metadata so `dotnet pack` makes NuGet packages; nothing is published.

Decision: `Repl` stays in the library rather than moving with `Program`, since it takes any
`SmoltLang`, reader and writer and a host can offer a console with it.

## 2. Giving scripts the host's values

- `smolt.SetGlobal("order", order)` defines a global from any .NET value, converted as module
  results are: numbers, strings, lists, maps, and any other object as an object whose public
  properties and methods the script uses in camelCase.
- A delegate becomes a function: `smolt.SetGlobal("log", (string text) => logger.Info(text))`.
  Its parameters convert as a module function's do, including a leading `IScriptContext`.
- `smolt.AddModule(typeof(OrdersModule))` adds a `[SmoltModule]` class (static members), and
  `smolt.AddModule(new OrdersModule(db))` adds an instance, whose public instance members are
  the module's functions, so a host can give each script its own state.

These are built-ins of that `SmoltLang`: imported files see them too, they survive `Reset`, and
`help()` lists them. The process-wide `Builtins.All` is no longer what the interpreter defines;
each interpreter has its own list, starting as a copy of it.

## 3. Calling into scripts

- `smolt.GetGlobal("total")` returns a global as a .NET value (`object?`), and
  `GetGlobal<T>` converts it, such as to `double`, `string`, `List<object?>` or the host's own
  type for an object the host passed in.
- `smolt.Call("onOrderPlaced", order)` calls a function the script defined, and `Call<T>`
  converts its result.
- `smolt.Evaluate("order.total > 100")` runs an expression and returns its value;
  `Evaluate<T>` converts it.
- A function a module or host receives (`ScriptValue`) can be called back:
  `smolt.Call(function, args)` from the host, and `IScriptContext.Invoke(function, args)` from a
  module function while the script runs.

`Call`, `Evaluate` and `GetGlobal` throw `ScriptException`, which carries the diagnostics, when
the script fails; `Run` keeps reporting through `Diagnostics` as it does now. Calls run on the
same large-stack thread as `Run`, and calling while a run is in progress is an
`InvalidOperationException`, since a `SmoltLang` runs one thing at a time.

## 4. Choosing what scripts may use

- `smolt.UseBuiltins(names)` keeps only the named built-ins. `Builtins.Safe` names the ones that
  touch nothing outside the script: the functions, `Math`, `Random`, `Json`, `Date` and `Path`.
  `File`, `Dir`, `Env`, `Http` and `OAuth` are left out of it.
- `smolt.Imports` is `ImportPolicy.All` (scripts and .NET assemblies, as now),
  `ImportPolicy.Scripts` (no assemblies, so a script can't load code) or `ImportPolicy.None`.
  Where scripts are looked for is already `smolt.Locator`.

Decision: an allow list of names rather than flags per module, so a module added later is never
let in by default.

## 5. Limits

- `smolt.Timeout`: a run, call or evaluation that takes longer stops with "The script took
  longer than 2 seconds."
- `smolt.MaxSteps`: a cap on loop passes and function calls, which catches a runaway loop in a
  way that doesn't depend on the machine's speed ("The script took more than 100000 steps.").
- `smolt.MaxOutput`: the most characters `print` and modules may write.

Each is off unless set. Memory use isn't limited: a host that runs untrusted scripts should run
them in a separate process.

## 6. Async

`RunAsync`, `CallAsync` and `EvaluateAsync` return a `Task` that completes when the script's
thread finishes, so a host on ASP.NET or a UI thread doesn't block. A module function or host
delegate that returns `Task` or `Task<T>` is awaited on the script's thread, so modules can be
written with async I/O.

Decision: the interpreter stays synchronous. Scripts already run on their own thread, so waiting
there costs a thread that exists anyway, and nothing in the language changes.

## 7. The editor tooling knows the host's globals

`LanguageService` takes the built-ins a host defines, so a host that offers an editor (the
tooling is in the library) gets completion, hover, signature help and Problems for its own
modules and globals, and no "isn't declared" for them.

## 8. A guide and a sample host

`docs/embedding.md` walks through embedding: running, passing values in, calling back,
restricting, limits and async. `samples/host/` is a small console app that uses the library: a
pricing rules engine where scripts decide discounts for orders the host passes in.
