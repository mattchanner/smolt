# Everyday use

Status: in progress on `feature/usable-everyday`, one commit per step. Each step ends with a
"Done:" note of what it decided.

A review after 0.15.0 looked for what still stops Smolt being used for the two jobs it is for:
rules and extensions inside a .NET application, and small scripts on their own. The language
itself is in good shape; the gaps are where a script's results meet the host, what a host can
safely hand an untrusted script, and the everyday library a scripter expects to find. Every gap
below was checked against the CLI or the source, not assumed.

Order: small bugs first, then the embedding gaps (most valuable first), then the library and
language. Every step adds tests, documents itself (`docs/embedding.md`, `docs/reference/`,
`standard-library.md`), CLAUDE.md and the changelog, and keeps the editor tooling in step with
the runtime.

## 0. Rough edges

- "Expected 1 arguments but got 2." should be "1 argument".
- A missing module member reads "Bytes does not contain a method named 'sha256'." while every
  other missing member reads "String has no 'trimStart'.": one wording.
- `m.map(f)` on a map reads the key `"map"`, gets nil, and fails with "Only functions and
  classes can be called, not nil." Calling a missing key read with `.` should say so: "Map has
  no method 'map', and the key 'map' isn't set."

Done: `RuntimeError.WrongArgumentCount` words every argument-count error; the "does not contain a
method named" wording is gone. A call through `.` on a map whose key is missing or nil reads "Map
has no method 'nope', and the map has no key 'nope'." (kind `member`).

## 1. Results in the host's own types

A rule naturally returns a map or a data class instance, and the host wants its own record:

```csharp
record Decision(decimal Percent, string Reason);
var d = smolt.Call<Decision>("discount", order);
```

Today `Interop.Convert` gives a map only to dictionaries and `ScriptMap`, so this throws.

- A map, or an instance (its fields; a data class's in order), converts to a .NET class or
  record: through the public constructor whose parameters all match keys by name (ignoring
  case; missing ones take their default or fail), then any public settable or `init` property
  left over that has a key. Each value converts as an argument does, so nested records, lists of
  records and enums work. An unknown key is ignored, a missing required one is an error naming
  it ("the result has no 'reason' for Decision.").
- The same conversion serves `GetGlobal<T>`, `Evaluate<T>`, `Call<T>` and host method
  parameters typed as such a class.
- Not for types `Interop` already treats specially (collections, delegates, dates, `object`).

Done: `Interop.Build` (`Runtime/Modules/Interop.HostObjects.cs`) from `Convert`'s map branch
(after the typed collections) and for instances (before the `ScriptValue` fallback), for any
`IsBuildable` type: concrete, not a collection, delegate, enum, date, or a type of the core
library's, Smolt's or Smolt.Modules'. Decisions: the constructor with the most parameters the
keys can fill wins; a struct with no such constructor starts from `default`; `required`
properties are checked; a constructor's own exception becomes "Checked refused c: ...". Messages
follow the typed collections' ("'d' isn't a Decision: d.Percent is a string."). Only fields of
an instance are read, not getters, as running script code during a conversion could re-enter
the script. `HostObjectTests`.

## 2. Standard modules a host can confine

`File`/`Dir` and `Http` are all or nothing: a host can't give a script one folder, or only some
web hosts, and `Http` sends through one static `HttpClient` the host can't replace (proxies,
auth handlers, `IHttpClientFactory`, mocks in tests).

- `SmoltLang.Files`: a `FileAccess`-like policy object, `ScriptFiles.Within(root, readOnly)`;
  `File`, `Dir` and `Path.full` refuse a path outside the root (the same `..` and link checks
  as `ModuleLocator.Allows`) and refuse writes when read-only, with an error saying so.
- `SmoltLang.Http`: `ScriptHttp(HttpClient client, Func<Uri, bool>? allow)`; `Http` sends
  through the given client and refuses a URL `allow` rejects (and a redirect to one).
- `Builtins.Safe` stays as it is; a host adds `File` or `Http` back by name with a policy set.

Done: `ScriptFiles` (`ScriptFiles.cs`) checks in `FileModule.Allowed`, which `Io`, `exists` and
the second path of `copy`/`move` use; `read`, `list` and the source of `copy` aren't writes.
`ScriptHttp` (`ScriptHttp.cs`): `HttpModule.ClientFor` and `CheckAllowed`, also used by OAuth's
token requests. Decision on redirects: with `allow` and no client, Smolt's own client is one
that doesn't follow them (`Unredirected`), so the script follows a 3xx itself through the check;
a host's client follows them as set, and the final URL is checked after the fact (documented,
with `AllowAutoRedirect = false` recommended). `Path.full` and Shell's `cwd` aren't confined:
`Path` doesn't touch the disk, and Shell can't be confined at all. `ConfinedModulesTests`.

## 3. Time and chance the host controls

- `SmoltLang.Time` (a `TimeProvider`, `TimeProvider.System` by default) drives `Date.now`,
  `local`, `today`, `clock()` and `sleep`.
- `SmoltLang.Seed` (null for none) seeds `Random` at each run, so a host's tests and replays
  repeat.

Done: `Interpreter.Time`/`Seed`, and `IScriptContext.Time` (a default interface member, so the
contract doesn't break) for modules; `Date.now`/`local`/`today` take the context. Decisions:
`sleep` with a clock other than the system's waits with `Task.Delay(wait, Time, ...)`, so a fake
clock decides when it ends; the system's keeps the old loop (the browser can't block). The seed
is applied by `Interpret`, the start of a run, not by host calls, so calls between runs go on
from where the run left the numbers. `HostClockTests`.

## 4. Logging

`print` goes to one writer. A service wants levels and fields in its own log.

- Built-in `Log` module: `Log.debug/info/warn/error(message, fields?)`.
- `SmoltLang.Log` (an `Action<LogEntry>`: level, message, fields as a .NET dictionary, file,
  line); with none set, entries go to the error writer as `warn: message {fields}`. The CLI
  writes them to stderr, which also gives scripts a way to write there.
- In `Builtins.Safe`.

Done: `LogModule`, `ScriptLogEntry`/`ScriptLogLevel` (`ScriptLog.cs`), `Interpreter.Log`, set by
`SmoltLang`'s constructor to write `entry.ToString()` to `Errors` (looked up at each entry, so
`Console.Error` as it is then). Decisions: `Log` capitalised like the other modules, so `log` stays
a name scripts use; no line or file on an entry, since natives aren't told where they were called
from and a host's logger adds its own context; fields are copied when logged. The shop sample
sends entries to its `ILogger`. `LogTests`.

## 5. Script modules the host names

`Sources` overlays text by full path, so a host that keeps rules in a database invents paths.

- `SmoltLang.AddScript(name, source)`: `import "common/tax" as tax` finds it before looking on
  disk. Tooling sees it through `LanguageServiceFor`.

Done: `HostScripts` (`Runtime/Modules/HostScripts.cs`, `Interpreter.Scripts`, `ImportedFiles.Scripts`)
gives each name a path under `HostScripts.Root`, a folder named `<host scripts>` at the root of the
drive, which can't exist on Windows, so module caching, cycles, `Token.File`, error file names and
breakpoints work unchanged. `VisitImport` asks it before `LocateImport`; a host's script skips the
locator's root and the policy's file checks, but not `ImportPolicy.None`. Not in a
`smolt-host.json`: an editor outside the host reports such an import as not found.
`HostScriptsTests`.

## 6. Everyday helpers

- Strings: `trimStart`, `trimEnd`, `lastIndexOf`, `lines()`, `at(i)`, `isEmpty()`, `dedent()`.
- Lists: `first()`, `last()`, `take(n)`, `skip(n)`, `flatten()`, `flatMap(f)`, `groupBy(f)`,
  `countBy(f)`, `partition(f)`.
- Maps: `map(f)`, `filter(f)` (given key and value), `mapValues(f)`, and `Map.fromEntries`.
- Generators: lazy `map`, `filter`, `take`, and `toList()`.

Done: the string and list methods. Also found and fixed: collection-for didn't take `let i, x`
(`ForElement.Position`, shared `UnpackPass`), and trailing commas weren't allowed in lists, maps,
calls, parameters and patterns. Decisions: no map `map`/`filter`, since a map's methods hide keys
of the same name (`{ filter: ... }` would break) and collection-for does it; `Map(entries)`
already builds a map from pairs; no lazy generator methods, as a generator function does it in
three lines and a second kind of generator would complicate `Resume`. `EverydayHelpersTests`,
`samples/features/everyday-helpers.smolt`.
Documented in `collections.md` and `values.md`.

## 7. CSV

`Csv.parse(text, options)` (header row to maps by default, `header: false` for lists, a
`separator`, quoted fields with commas and line breaks) and `Csv.stringify(rows, options)`.

Done: `CsvModule`, in `Builtins.Safe`, with `numbers: true` too (fields stay strings unless
asked, so codes like `007` survive). A long row is an error, a short one fills with nil, blank
lines are skipped. `CsvTests`.

## 8. Hashes and ids

`Hash.sha256/sha1/md5(textOrBytes)` as hex, `Hash.hmac(algorithm, key, data)`, `Random.uuid()`
and `Random.bytes(n)` (secure).

Done: `HashModule` (in `Builtins.Safe`) with `sha384`/`sha512` too, a `form` argument ("hex",
"base64", "bytes") instead of separate functions, and `Hash.same` for checking signatures.
`Random.uuid`/`bytes` ignore `seed`, as they are for ids and secrets. `HashTests`.

## 9. Durations

`date - date` is the seconds between them; `Date.duration(seconds)` formatting is left to
`format`. Decision recorded when done.

Done: `SmoltObject.Dates.cs`: `date - date` is exact seconds, `date + n`/`date - n` a date, the
order operators compare dates, and `Date.Equals` makes `==` the same moment (so dates work in
sets and as keys). No duration type or `Date.duration`: seconds are a number, `/ 86400` gives
days, and a duration type would need its own formatting for little gain. Tooling types
`date + n` as a Date (`IsDate`). Tests in `DateTests`.

## 10. Where the script runs

`Env.os` ("windows", "linux", "macos"), `Env.home`, `Env.temp`, and `File.temp()`.

Done: `Env.os` also gives "browser" (the playground) and "other". `File.temp(extension?)` goes
through `FileModule.Io`, so a script confined by `ScriptFiles` can't make one outside its folder.
Tests in `EnvTests` and `ConfinedModulesTests`.

## 11. Defaults in destructuring

`let { retries = 3, timeout = 30 } = options` and `let [a, b = 0] = pair`, for options maps.

Done: `DefaultPattern` (an inner pattern, the `=` and the value) wraps an item of a list or map
pattern, so it works after `let`, in `for` and in `match`. It is used when the value is nil or a
list is too short; `ListPattern.Required` counts the items before the first default, and an item
without a default can't follow one. The resolver resolves the default in `DefinePattern`, after
the names before it, which is also when it runs. Not done: defaults in assignment without `let`
(`{ a = 1 } = m` is a map literal there, which has no `=`). `DestructuringDefaultTests`,
`samples/features/destructuring-defaults.smolt`.

## Not in this plan

- A source generator for modules and host types, so NativeAOT and trimmed hosts work, and
  targets older than .NET 10 (Unity, Godot). Worth deciding before 1.0.
- `do ... while`.
