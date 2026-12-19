---
name: embedding-smolt
description: Embed the Smolt scripting language in a .NET application with the Smolt NuGet package - run scripts, expose host objects and types, call script functions, sandbox untrusted scripts, set limits, and give editors completion for the host's API. Use when C# code references SmoltLang, ScriptException, SmoltPool or the Smolt package, or the user wants user-editable rules, plugins, mods or pipeline steps in a .NET app.
---

# Embedding Smolt in .NET

The `Smolt` NuGet package is the whole language as a library; `SmoltLang` is the entry point.
Read https://smolt-lang.org/docs/embedding.md for the API and
https://smolt-lang.org/docs/security.md before running scripts someone else wrote. The language
itself is on https://smolt-lang.org/docs/cheatsheet.md.

## The shape of a host

```csharp
var smolt = new SmoltLang(output, errors);
smolt.UseBuiltins(Builtins.Safe);       // untrusted scripts
smolt.Imports = ImportPolicy.Scripts;
smolt.Locator = ModuleLocator.Within(rulesFolder);
smolt.Timeout = TimeSpan.FromSeconds(2);
smolt.MaxSteps = 1_000_000;
smolt.MaxMemory = 64 * 1024 * 1024;

smolt.SetGlobal("shop", shopFacade);    // an object: its public members
smolt.AddType<Order>();                 // a type: constructor, statics, `is`, hints

SmoltScript script = SmoltLang.Compile(source, path);   // once per version of the file
smolt.Run(script);
Decision d = smolt.Call<Decision>("discount", order);
```

## Rules that matter

- **A new `SmoltLang` trusts its scripts**: every built-in, including `File`, `Shell` and `Env`,
  and imports of .NET assemblies. Lock it down for anything a user wrote.
- **`Http` and `OAuth` send nothing until `smolt.Http` is set**: a `ScriptHttp` with the `Urls`
  (prefixes), `Methods` (GET by default) and `Headers` scripts may use, and size limits.
  `ScriptHttp.Unrestricted` allows everything, for scripts that are the user's own. A separate
  host is a firmer boundary than a path prefix; with your own `HttpClient`, set
  `AllowAutoRedirect = false`.
- **Everything reachable through public members of what you give is the script's.** Give
  records, values and narrow façade classes; never an `IServiceProvider`, `DbContext`,
  `HttpClient` or `Stream` (reflection objects are refused for you, unless
  `ImportPolicy.DotNet`). Make properties `get` or
  `init` unless scripts should set them.
- **`ImportPolicy.DotNet` undoes sandboxing**; only for scripts you'd run as a program.
- Errors from runs and calls are `ScriptException` with `Diagnostics` and `ScriptStackTrace`;
  check `smolt.HasError` after `Run`, or let `Call` throw.
- One `SmoltLang` runs one script at a time. For concurrent requests use `SmoltPool`, which
  restores each interpreter's state from a snapshot when it is returned.
- Compile once per file version (`SmoltLang.Compile(source, path)`); a `SmoltScript` is
  immutable and shared between interpreters.
- Scripts pass maps where a method takes a record or class (built by its constructor; unknown
  keys are errors) and lambdas where it takes a delegate. Numbers arrive as `decimal`.
- Use `CallAsync`/`RunAsync` from ASP.NET and UI threads.
- `smolt.DescribeHost()` writes the JSON for a `smolt-host.json` beside the scripts, so VS Code
  and the language server complete the host's globals, types, record keys and callback
  parameters. `smolt.LanguageServiceFor(source, path)` gives the same help inside the app.
- Test rules with `TestRunner.RunAsync(source, baseDirectory, options)`, setting
  `TestOptions.Prepare` to configure each test's `SmoltLang` as the host does.

A complete example lives in the repository: `samples/host/` (a console host) and
`samples/shop/` (an ASP.NET Core service whose tenants edit rules in a browser).
