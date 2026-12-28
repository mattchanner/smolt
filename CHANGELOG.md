# Changelog

Smolt's version numbers follow [semantic versioning](https://semver.org/). While the version starts
with 0, the language and the hosting API may still change between minor versions; each change
that breaks scripts or hosts is listed here.

The `Smolt`, `Smolt.Modules` and `Smolt.Cli` packages and the VS Code extension are released
together under one version. The heading of each release is what its GitHub Release shows.

## Unreleased

## 0.20.0

Errors of your own, wider match patterns, parameters that unpack, hints for functions, dates in time zones, and return hints checked when a script runs.

- `SmoltLang.Numbers = NumberMode.Double` makes every number a script produces an IEEE double, for
  scientific hosts. Counts and lengths from built-ins may stay exact until used in arithmetic.
- `LanguageService.GetFreeReads()` lists the host globals, built-ins and undeclared names a script
  reads, with the members it reads on them.
- A host's editor that calls `LanguageService.Rename` must write each location's new
  `SourceLocation.Prefix` before the new name.
- `class Timeout < Error` makes an error of a script's own, with `message`, `kind`, `cause`, `line`
  and `stack`; `catch (e: Error)` takes it. `Error(message, kind, cause)` keeps the error behind
  one, and an `Error` a script throws now has its `stack`.
- Match patterns take alternatives, `Day.Sat | Day.Sun =>`, and comparisons, `>= 90 =>`.
- `sorted()`, `sorted(key)` and `sorted(compare)` give a list in order without changing the
  original. Lists compare item by item with `<` and the like, so `people.sort(p => [p.team, p.name])`
  sorts by two things.
- A failed `assert(a == b)` with no message shows both values: "Assertion failed: [1, 2] == [1, 3]
  is false." `assertThrows(function)` checks that a call fails and returns what it threw.
- The editor warns about a `let` or `const` in a function or block that is never used, an import
  that isn't used, and code after a `return`, `throw`, `break` or `continue`, which it fades in
  VS Code.
- Parameters can unpack their argument: `fun area({ width, height = 1 })`, `([key, value]) => ...`.
- `{ name, age }` is short for `{ name: name, age: age }`. Renaming a variable written so, there or
  in `let { name } = user`, now keeps the key: `{ name: newName }`.
- Numbers may have a `_` between digits, `1_000_000`, and strings take `\u00e9` and `\u{1F600}`.
- Hints can say what a function takes and gives, `function(Order): string`. The editor types an
  arrow's parameters from it and warns about a function that doesn't fit; when the script runs the
  value must be a function.
- Dates in time zones: `date.inZone("Europe/London")`, `date.zone`, and a zone as the last argument of
  `Date.of` and `Date.parse`. Days and months added keep the clock's time as the clocks change.
- `not x`, `x not in xs` and `x is not T` say to write `!`, with a quick fix.
- **Return hints are checked when a script runs**, as parameters' are: `fun f(): number` returning
  a string stops with "f() should return number, but returned a string." A script whose return
  hints were wrong ran before and now fails. `CheckHints = false` turns off both checks.
- **Looping over a string, `chars()` and `split("")` keep an emoji whole** instead of giving its two
  halves. `length` and indexes are unchanged.
- `Json.stringify` writes a class's instances, as their fields without the private ones, and dates,
  as ISO text. Both were errors.
- A `for` loop over `range(...)` counts without making the list, so a long one takes no memory.

## 0.19.4

Scripts run as compiled closures, much faster on calls, loops and classes, and .NET property reads no longer allocate.

- Scripts run faster: each function is turned into closures once, before it runs, instead of its
  syntax tree being walked each time. Arithmetic loops take about half the time, function calls
  and classes about two thirds. Compiling a script (`SmoltLang.Compile`, or the first step of
  `Run`) takes about a fifth longer.

- Reading a .NET property that holds a number, string, boolean or character no longer allocates,
  and finds the member in one lookup instead of two.

## 0.19.3

Faster calls of functions given to list methods, and of .NET methods with overloads.

- Lambdas and functions given to `map`, `filter`, `reduce`, `sort` and the other list methods are
  called with no argument array: about five times faster per item.
- A .NET method with several overloads, such as `Math.abs`, works out the order to try them in once
  per pattern of arguments instead of on every call: about three times faster.

## 0.19.2

A list, set or map that holds itself, or is nested very deep, can no longer end the process.

- A list, set or map that holds itself no longer crashes the process when it is printed,
  compared or used as a set item or map key: it prints `[1, [...]]`, hashes, and comparing two
  such values is an error. Any process running scripts could be ended by three lines of one.
- Printing, comparing, `Json.stringify`, and handing values to .NET or taking them from it count
  each level of a nested list, set or map as a call, towards `MaxCallDepth`. A value nested
  deeper is the error "The value is nested too deeply to print." (or compare, write as JSON,
  pass to .NET), not a stack overflow, which with `RunInPlace` came much sooner. JSON nested
  past 1,000 levels gives the same error instead of `System.Text.Json`'s.
- `InspectGlobals` and the debugger's variables show children only 100 levels deep
  (`VariableNode.MaxDepth`), so a snapshot of a deeply nested value is quick.

## 0.19.1

Scripts and hosts run faster: host calls take half the time, JSON is read and written 1.7 to
1.8 times as fast, and a new page compares Smolt with Jint.

- A host's calls into a script are about twice as fast: handing each call to the script's thread
  and back now costs 0.3 to 0.5 microseconds instead of about 1, as the threads spin for a moment
  before sleeping and a thread stays with the caller it last ran for. A `Call` to a function
  that returns its argument went from 1.13 to 0.51 microseconds.
- `Json.parse` is about 1.8 times faster and allocates 40% less: it reads the text once with
  `Utf8JsonReader`, straight into maps and lists of the right size, and shares repeated keys and
  short strings. `Json.stringify` is about 1.7 times faster, writing Smolt values directly. The
  output of both is unchanged.
- Whole numbers of up to 18 digits are read as `long`s, not through `BigInteger`, in
  `Json.parse`, `num` and number literals.
- Smolt is compared with Jint, the JavaScript interpreter for .NET, on the same work:
  [Performance](https://smolt-lang.org/docs/performance.html) has the results and how to run the benchmarks
  (`dotnet/benchmarks/Smolt.Benchmarks`).

## 0.19.0

Security: `Http` sends nothing until the host gives it a policy, scripts can no longer be handed
.NET reflection, and the docs gain a Security page, a cheat sheet and Markdown for language models.

- **Breaking for hosts:** `Http` and `OAuth` send nothing until the host sets `SmoltLang.Http`;
  a request without one is an error saying so. `ScriptHttp` now says what a script may send:
  `Urls` (prefixes matched on scheme, exact host, port and whole path segments, so
  `https://example.com` doesn't allow `https://evil-example.com`; `ScriptHttp.Any` for every
  URL), `Methods` (`GET` unless others are named), `Headers` (`ScriptHttp.DefaultHeaders` unless
  others are named; `token` and `auth` need `Authorization`), `MaxRequestBytes` and
  `MaxResponseBytes` (a larger response is refused as it arrives). A host that set
  `ScriptHttp(client, allow)` must add `Urls = [ScriptHttp.Any]` to keep sending where `allow`
  accepts, and name any other methods and headers. OAuth's token requests are checked the same
  way, and `OAuth.authorizationCode` checks its sign-in URL (as a GET) before it listens or opens
  the browser, opening nothing but a full `http` or `https` URL. Under a path prefix, a path with
  `%2f`, `%5c`, `%25` or `;` is refused. A refused request is an error of the new kind
  `"refused"`. The `smolt` command, the debugger and the Smolt editor use
  `ScriptHttp.Unrestricted`.
- A header name or value with a line break or other control character is refused, under any
  policy: it could add headers of the script's own, or split the request.
- Smolt's own Http client keeps no cookies. A cookie one response set went out with later
  requests, from any script in the process; now a script sends a cookie only by naming it in
  `headers`. A response's `cookies` are still there to read.
- A host value that would give a script .NET reflection is refused on its way in: a `Type`,
  anything in `System.Reflection`, an `AssemblyLoadContext`, an `AppDomain` or a runtime handle,
  whether a member returns it, a list holds it or it is passed to a script's function, with "A
  script can't be given a System.Type: it would reach .NET reflection, which only
  ImportPolicy.DotNet allows." `SetGlobal`, `AddType` and `AddModule` throw for one. Under
  `ImportPolicy.DotNet` they are allowed, as before; the interpreter a value is converted for
  decides, not another one running on the thread.
- **Breaking for hosts:** a delegate a host gives as a value (a property's, a list's item) is a
  function the script can call, no longer an object showing its `target` and `method`, which
  handed a script the object behind a method group.
- The docs have a [Security](https://smolt-lang.org/docs/security.html) page: what a script can reach, a locked-down
  setup, and why the objects a host gives scripts are part of the sandbox.
- The website serves every docs page as Markdown beside its HTML, with `llms.txt` and
  `llms-full.txt` for language models, and a new [cheat sheet](https://smolt-lang.org/docs/cheatsheet.html) puts the
  language and the hosting API on one page.
- Two agent skills, for writing Smolt and for embedding it, install in Claude Code from this
  repository (`/plugin marketplace add mattchanner/smolt`). [AI assistants](https://smolt-lang.org/docs/tools/ai-assistants.html)
- The embedding guide explains how a script waits for `Http` and how work runs side by side:
  `Http.all`, a host function that fetches in parallel and calls the script back, and several
  `SmoltLang`s.

## 0.18.1

- Errors about a map made into a host's class or record name its keys as a script writes them:
  "no 'hp' was given for MonsterDefinition." and "definition.hp is a string.", not `Hp`.
- A host type whose name starts with a vowel reads "expects an ItemDefinition", not "a".

## 0.18.0

The editor helps with maps and lambdas passed to a host, and hosts get stricter, clearer
checks on what scripts give them.

- The editor helps with a map or a lambda passed to a host's function, method or constructor.
  Where the parameter is a record or class, completion offers the keys not yet written, hover
  shows each key's type and documentation, and an unknown key is a warning (only when the call
  is certain). A lambda with no hints, where the host expects a delegate such as
  `Func<Monster, World, int>`, has its parameters typed from it, so `act: (me, world) => world.`
  completes. `smolt-host.json` carries this as optional `parameters` and `keys` (`smoltHost`
  stays 1; older files still load).
- **Breaking for hosts:** a map made into a host's class or record must not have keys the type
  has no place for. They were ignored, so a misspelt key was lost silently; now it is an error
  that lists the keys the type has ("MonsterDefinition has no 'atack'. Its keys: glyph, hp, act,
  speed."). A key any public constructor or settable property takes is accepted, and one only a
  constructor that wasn't chosen takes is refused ("no 'x' was given for T.") instead of dropped.
  An instance's extra fields are still left alone.
- `Timeout` stops a script in a browser. It never fired there, as the timer behind it waits for
  the event loop that a running script holds, so only `MaxSteps` could stop a runaway script,
  and nothing could stop `sleep`.
- A keyword used as a parameter's name, such as `fun act(self, world)`, says it is a keyword
  instead of "Expect parameter name."
- `ScriptValue.IsCallable` and `ScriptValue.TypeName` let a host check what a script gave it, such
  as a callback, when it is given rather than when it is called.
- `IScriptContext.Reserve(bytes)` lets host code stop a script before building something too
  big for `MaxMemory`, as the standard library's functions do.
- Named arguments work for a host's .NET methods, functions and constructors:
  `world.spawn("rat", near: player)`. A parameter left out before a named one takes its
  default, as in C#.

## 0.17.0

The command line uses colour in a terminal, and the REPL colours code as you type it.

- The REPL has a line editor: what you type is syntax-highlighted as you type it, values are
  shown in colour, Up and Down recall earlier lines (kept between sessions), and the usual keys
  move and delete by character and word. Ctrl+C drops the entry being typed, or stops one that is
  running, rather than ending the REPL.
- Errors and warnings are in colour and show the line of source they are on, with a mark under
  the place; the stack trace is dimmed, and log messages colour their level. Output to a file
  or another program, or with `NO_COLOR` set, is plain as before.
- `help(x)` is coloured: headings, signatures as code, and descriptions wrapped to the terminal.
  A value wider than the terminal, such as a long list from `dir`, is laid out over lines.
- The colours are the Smolt Dark theme's, or Smolt Light's with `SMOLT_THEME=light` (or a light
  `COLORFGBG`), in 24-bit colour where the terminal takes it.
- The REPL's banner shows the version.
- On Windows, the console takes ANSI escapes while a script runs, so a script's own colour
  codes work.
- Hosting: `SmoltLang.FormatDiagnostic`, `FormatValue` and `FormatHelp` change the text written
  for errors, the values a REPL shows and the lines of `help()` (`HelpText.DescribeLines` and
  `OverviewLines` give them with their `HelpLineKind`), `SmoltLang.Version` is the library's version, `Repl.Run` takes a
  `ReplReader` to read lines its own way, and `Highlighter.Highlight` gives the spans to colour
  in Smolt source.

## 0.16.0

Everyday scripting and embedding: CSV, hashes, date arithmetic, more string and list helpers,
defaults in patterns and trailing commas for scripts; for hosts, results as their own records,
confined files and web requests, their own clock and logger, and scripts kept in memory.

### Language

- A trailing comma is allowed in lists, maps, call arguments, parameter lists and patterns, so
  a list written one item a line can end each item with a comma.
- A list or map built with `for` takes a position, or a map's key and value, as a `for` loop
  does: `{ for (let k, v in totals) if (v > 20) [k]: v }`.

- A name in a list or map pattern may have a default, used when the value is `nil` or the list
  is too short: `let { retries = 3, timeout = 30 } = options`, `let [w, h = w] = size`.

### Library

- Strings have `trimStart`, `trimEnd`, `lastIndexOf`, `at`, `isEmpty`, `lines` and `dedent`.
- Lists have `first`, `last`, `take`, `skip`, `flatten`, `flatMap`, `groupBy`, `countBy` and
  `partition`.
- `Csv.parse` reads CSV text into a map per row (or a list with `header: false`), with quoted
  fields, another `separator` and `numbers: true`; `Csv.stringify` writes rows back.
- `Hash.sha256`, `sha384`, `sha512`, `sha1`, `md5` and `hmac` hash text or bytes, as hex, base64
  or bytes, and `Hash.same` compares signatures in constant time. `Random.uuid()` and
  `Random.bytes(count)` come from the secure generator.
- Dates take operators: `later - earlier` is the seconds between them, `date + seconds` and
  `date - seconds` give another date, `<`, `<=`, `>` and `>=` (and so `sort`, `min`, `max`)
  order them, and `==` is true for the same moment, as `isSame` is.
- `Env.os`, `Env.home` and `Env.temp` say where the script runs, and `File.temp(extension?)` makes
  a new empty temporary file and returns its path.
- `Log.debug`, `info`, `warn` and `error` log a message with an optional map of fields. A host
  receives them through `SmoltLang.Log` (its logger, at the matching level); otherwise, as on the
  command line, they go to standard error as `warn: message key=value`.

### Hosting

- A script's map, or an instance's fields, converts to the host's own class, record or struct:
  `smolt.Call<Decision>("discount", order)` builds a `Decision` from the map the rule returns,
  through its constructor and settable properties, nesting as deep as the type does. The same
  works for `GetGlobal<T>`, `Evaluate<T>` and host function parameters.
- `SmoltLang.Files = ScriptFiles.Within(folder, readOnly)` keeps a script's `File` and `Dir` in
  one folder, and may forbid changing anything there.
- `SmoltLang.Http = new ScriptHttp(client, allow)` sends a script's `Http` and `OAuth` requests
  through the host's own `HttpClient`, and only to the URLs `allow` accepts.
- `SmoltLang.Time` (a `TimeProvider`) is the clock `Date`, `clock()` and `sleep` read, so a
  host's tests can set the time; .NET modules read it as `IScriptContext.Time`. `SmoltLang.Seed`
  starts `Random` from a seed at each run.
- `SmoltLang.AddScript(name, source)` gives scripts a script of the host's by name, such as
  shared rules kept in a database, which `import "name"` finds before looking on disk.

### Fixes

- An error for a call with the wrong number of arguments says "Expected 1 argument" when one
  is expected, not "1 arguments".
- A missing member of a module such as `Bytes` reads "Bytes has no 'x'.", as for other modules.
- Calling a method a map doesn't have, such as `m.nope()`, says the map has neither that method
  nor that key, rather than that `nil` can't be called.

## 0.15.0

`**` is now the only power operator: `^` is gone. The tour, tools pages and samples catch up
with 0.14.0.

### Breaking

- `^` is no longer the power operator: write `**` (and `**=` for `^=`). `^` and `^=` are now
  syntax errors that say what to write instead.

### Documentation

- The tour shows labelled loops and collection hints such as `list<Order>`; the VS Code and
  Smolt editor pages list the quick fix for an old `lambda` and the warning for an unknown
  named argument; the feature samples write powers with `**`.

## 0.14.0

Named arguments, labelled loops, for loops with positions, element types in hints, map
destructuring assignment, `**` for power, and `is number`. The old `lambda` form is gone.

### Breaking

- The old `lambda (x) { ... }` form is gone; write an arrow function, `(x) => { ... }`. A script
  that still uses `lambda` gets an error saying so, and the editor's quick fix rewrites it.
  `lambda` is an ordinary name now.

### Language

- Named arguments: `fetch(url, retries: 5)` gives an argument by its parameter's name, after any
  given by position, so a call can skip the defaults before it. They work for functions,
  methods, lambdas and classes written in Smolt; the editor checks the names and their hints.
- Labelled loops: `search: for (...)` or `outer: while (...)`, and `break search` or
  `continue outer` inside them, to leave or go on with an outer loop from an inner one.
- `for (let i, x in xs)` gives each item's position as well, and `for (let key, value in m)`
  each key of a map with its value.
- Hints can say what a collection holds: `list<Order>`, `set<string>`, `map<string, number>`.
  The editor types items, indexes and loop variables from them (`for (let o in orders) o.`
  completes `Order`'s members); a run checks only the outer type. Loop variables over list and
  map literals are typed too.
- `{ name, email: e, ...rest } = user` assigns a map's keys, or an instance's fields, to
  variables, fields or items that already exist, as `[a, b] = pair` does for a list.
- `**` is power, as in Python and JavaScript, and `**=` raises in place. `^` still works and
  means the same; `**` is the spelling the documentation now uses.
- `is` takes the built-in types as hints name them: `x is number`, `x is list`, `x is nil` and
  the rest. Match patterns take them too: `number n => ...`.
- Arrow functions can hint what they return: `(id): string => ...`.
- A `for` loop that ends early, by `break`, `return` or an error, closes a generator it made, so
  the generator's `finally` blocks run and what it opened with `using` is disposed. Generators
  have `close()` to do the same by hand.
- A map literal with a key named like a map member, such as `{ count: 3 }`, is warned about
  when the script runs, not only in the editor. The script still runs.

### Library

- Numbers have `isExact()`, true while a number is held exactly and false once something
  inexact has made it a double.

### Documentation

- The syntax reference lists the keywords, and the words (`enum`, `trait`, `data`, `using`,
  `set`, `with`, `as`, `dotnet`) that are keywords only where they appear.

## 0.13.1

The VS Code extension stops raising a security alert each time it starts on machines that block `smolt.exe`.

- VS Code: once `smolt` has had to run through `dotnet`, later starts go straight to `dotnet`, so a policy that blocks `smolt.exe` no longer raises a security alert each time VS Code opens.

## 0.13.0

Local functions that call each other in either order, `else` on its `if`'s line, a list's
`pop()`, `Math.double`, clearer errors, and the Python Challenge solved in Smolt.

### Language

- A function declared inside another may call one declared after it in the same block, as
  top-level functions may.
- An `else` may follow its `if` on the same line: `if (n < 0) sign = -1 else sign = 1`.

### Library

- `pop()` removes a list's last item and returns it.
- `Math.double(x)` gives a number as a double, for matching another language's floating-point
  arithmetic.
- A member written in the wrong case, as .NET spells it (`MD5.HashData`), says how Smolt spells
  it: "MD5 has no 'HashData': it's spelled 'hashData'."

### Fixes

- A whole number too big for a function's parameter, such as `Bytes.uint(data, 2992359956, 4)`,
  is reported as out of range, giving the range, not as "must be a whole number".
- A `match` arm's guard that ends in a name, as in `Rect(w, h) if w == h => ...`, no longer
  reads `h => ...` as an arrow function.

### Documentation and samples

- The website's home page shows data classes and traits, generators, exact numbers and typed
  catches; the playground's tour has a generators step; and the samples and README use data
  classes, generators, typed catches, block comments and the built-in padding methods.
- `samples/pythonchallenge/` solves all 34 levels of the Python Challenge in Smolt, with image,
  zip and bzip2 readers written in Smolt.
- The home page's mascot is larger, and the pitch sits at the top of the hero with its buttons
  in view.

## 0.12.0

Generators, and catches that choose what they take by type and condition.

### Language

- **Generators.** A function with `yield` in it gives a generator when called, whose body runs a
  little at a time as values are wanted, so it can go on for ever. A `for` loop takes its values
  one at a time; it has `next()`, `done`, `take(n)` and `toList()`, spreads with `...`, and
  `yield ...items` hands on everything a list, set or other generator gives. Methods, lambdas and
  `iterate()` can yield, and `generator` is a type hint and what `type()` gives.
- **Typed catches.** `catch (e: Timeout)` takes only what fits the type (a class and its
  subclasses, a trait, an enum, `Error`, a built-in type, or a union such as `string | number`),
  and `catch (e: Error if e.kind == "index")` adds a condition. A `try` may have several catches;
  the first that fits runs, and an error none takes carries on unchanged, after any `finally`.

### Breaking changes

- `yield` is a keyword, so it can no longer be a variable's or function's name.

## 0.11.0

Whole numbers of any size, instances that order themselves with `compare`, block comments, `^=`
and `??=`, and `sleep`.

### Language

- **Whole numbers of any size stay exact.** `2 ^ 100` is `1267650600228229401496703205376`
  rather than `1.2676506002282294E+30`, a factorial is exact, and long runs of digits in a
  script, `num` and JSON read exactly. A result that isn't whole and is too big for a decimal is
  still a double, and a power of more than 4,194,304 bits is an error. A host gets a
  `BigInteger` for such a number and can pass one in.
- **`compare(other)` orders instances**: a class with it can use `<`, `<=`, `>` and `>=`, and its
  instances sort, and give `min` and `max`, without a key.
- **Block comments**, `/* ... */`, which may span lines and document what follows like `//`
  lines.
- **`^=` and `??=`**: `a ??= b` sets `a` to `b` only when `a` is `nil`, and only then works out
  `b`.
- **`sleep(seconds)`** waits, and is ended by stopping the script or its time limit.

### Breaking changes

- A whole number too big for a decimal (from about 7.9e28) used to become a double; it is now
  exact, so it prints all its digits, and comparing it with a double compares it as a double.

### Tools

- Every highlighter colours block comments and the new operators, and VS Code's comment command
  knows block comments.

## 0.10.0

Traits: methods that classes share without inheriting from each other, with the editor checking
that each class has what its traits require.

### Language

- Traits: `trait Comparable { compare(other); lessThan(other) { ... } }` declares methods that
  classes share without inheriting from each other, and `class Money with Comparable` takes
  them. A method with no body is required, and a class without it is an error when the class is
  declared; one with a body is given to the class unless it has its own, and two traits giving
  the same name need the class to have its own. `is`, hints and match patterns accept an
  instance of any class taking the trait, and `help` describes it. `trait` and `with` stay
  ordinary names outside these places.

### Tools

- The editors report a class missing a method a trait requires, with a quick fix that adds it,
  complete a trait's methods on a class that takes it and on a value hinted with it, and show
  traits in the outline. Every highlighter colours `trait` and `with`.

## 0.9.0

Values and errors you can inspect. Data classes for values made of named fields, lists and maps
built with `for`, union type hints, and catch blocks that receive an `Error` with a kind and a
place, alongside the small things people reach for first: numbers with an exponent, raw strings
for regular expressions, `format`, sorting by a key and swapping two variables. The Smolt editor
goes to a definition on Ctrl+click and has a right-click menu.

### Breaking changes

- **A catch block receives an `Error` for a runtime error**, not its message as a string. It
  prints, and joins strings, as its message, so `print(e)` and `"failed: ${e}"` are unchanged,
  but calling string methods on it (`e.contains(...)`), comparing it with a string or checking
  `type(e) == "string"` no longer works: use `e.message`, or better `e.kind`. Values a script
  throws itself still arrive as they were thrown.
- **A string's `length` and a list's, set's or map's `count` are properties**: write
  `s.length` and `xs.count`, not `s.length()` and `xs.count()`. Calling one says to leave out
  the brackets.
- **`Error` is a new built-in name.** A script's own global of that name still wins, but hides
  it.
- **Runtime error messages name types as `type()` does**: "Cannot apply operator '*' to a string
  and a number" instead of "operands of type Str and Num", "Can't read 'x' of nil" instead of
  "Only instances have properties", and "not a number" instead of "not number". A host or test
  that matches message text may need updating.

### Errors

- **`Error` values** have `message`, `kind` (`"type"`, `"name"`, `"member"`, `"index"`,
  `"arguments"`, `"assertion"`, `"module"`, `"import"` or `"error"`), `line`, `column`, `file`
  and `stack`. `type(e)` is `"error"` and `e is Error` works. `Error(message, kind)` makes one to
  throw, and the editor completes a caught error's members.

### Strings and numbers

- **Numbers can be written with an exponent**: `6.02e23`, `2.5e-3`, `1E-05`, so a number that
  prints in exponent form can be pasted back into a script.
- **Raw strings**, `r"\d+\.\d+"`, take their text as written, with no escapes or interpolation,
  for regular expressions and Windows paths.
- **`format`** fills in a string: `"{} of {}".format(a, b)`, `{0}` by position, `{name}` from a
  map, and .NET formats and widths, `{0:N2}`, `{0,8}`.
- **Strings have `slice`**, the same as `substring`, as lists do.

### Lists and assignment

- **`sort` takes a key**, a function of one item, as `min` and `max` do:
  `people.sort(p => p.age)`, `words.sort(w => w.lower())`. A function of two is still a
  comparison.
- **Destructuring assignment**: `[a, b] = [b, a]` swaps, and `[self.x, self.y] = pair`,
  `[xs[0], _] = ...`, `[first, ...rest] = ...` and nested targets assign existing variables,
  fields and items.
- **`for` and `if` inside list and map literals** build one from another collection:
  `[for (let x in xs) if (x > 0) x * 2]`, `{ for (let u in users) [u.id]: u }`. They mix with
  ordinary items and `...`, nest, and take the same patterns as a `for` loop.

### Classes and hints

- **Data classes**: `data class Line(product: string, qty: number, price = 0) { ... }` gets an
  init from its fields, can't be changed once made, is equal to another with equal fields (so it
  works as a set item or map key), prints as `Line(product: "tea", qty: 2, price: 0)`, has
  `with({ qty: 3 })` for a changed copy, and is taken apart by `match` with `Line(p, q, _)`, as
  in `let` and `for`. `data` is still an ordinary name elsewhere.
- **Union type hints**: `fun label(id: number | string)`, `fun find(name): Square | nil`. A value
  fits when it fits any part, as the function starts and in the editor's warnings.
- **A class's hinted fields type by their hints** in the editor, so `order.customer.` completes
  from `customer: Customer`.

### Smolt editor

- **Ctrl+click** (Cmd+click on a Mac) a name to go to its definition; the pointer becomes a hand
  over names it can follow while the key is held.
- **A right-click menu in the script**: go to definition, find references and rename for the
  name under the pointer, the fixes for a problem there, cut, copy and paste, toggle comment,
  format document and a breakpoint on the line. A right-click outside the selection moves the
  caret there first.

## 0.8.0

Bits and bytes. Scripts can work with binary data: bitwise operators and hexadecimal literals,
numbers in any base, character codes, a `Bytes` module for the formats files and networks use,
compression, and files and downloads read as bytes. Lists gain the helpers that kept being
written by hand, and `using` disposes of what a block opens.

### Breaking changes

- **`char`, `Bytes` and `Compress` are new built-in names.** A script's own global of that name
  still wins, but it hides the built-in.
- **A line that starts with `~` or `-` starts a new statement**, as one starting with `(` or `[`
  does, so `~` can't continue the expression on the line above. Put the operator at the end of
  the line before instead.
- **A bare `|` is the bitwise or operator**; it used to be a syntax error.
- **For hosts: a .NET collection type with public methods of its own stays an object** instead
  of being copied into a list, so its methods can be called. Scripts go through its items with
  `for` or copy them with `toList()`. The types of `System.Collections` and `System.Linq` are
  copied as before.

### Bits and bytes

- **Bitwise operators** `&`, `|`, `~` (exclusive or, and not as a prefix), `<<` and `>>`, with
  `&=`, `|=`, `<<=` and `>>=`, on whole numbers that fit in 64 bits.
- **Hexadecimal and binary literals**: `0xff`, `0b1010`.
- **`str(number, base)` and `num(text, base)`** write and read whole numbers in a base from 2 to
  36.
- **`char(code)`** and the string methods **`code(index)`** and **`reverse()`**.
- **A `Bytes` module** over lists of bytes: `fromText`/`toText` in an encoding (UTF-8, Latin-1,
  ASCII, UTF-16, UTF-32), `uint`/`int`/`fromInt` for whole numbers stored in bytes either way
  round, `hex`/`fromHex`, `base64`/`fromBase64`, `find` and `crc32`.
- **A `Compress` module**: `compress` and `decompress` for gzip, zlib, deflate and Brotli.
- **`File.readBytes`, `File.writeBytes` and `File.appendBytes`.**
- **Http responses have `bytes`** (the body as bytes) **and `cookies`**, and `text` is decoded
  with the character set the response names. The **`auth` option** sends a user name and
  password as basic authentication.

### Lists

- **New list methods**: `findIndex`, `sum`, `min` and `max` (with an optional key function),
  `unique`, `chunk(size)`, `zip(other)` and `repeat(count)`. `Math.min` and `Math.max` stay at
  two arguments: `[a, b, c].max()` covers more.

### using

- **`using (let file = ...) { }`** disposes of a .NET object, or calls an instance's
  `dispose()`, when the block ends, however it ends.

## 0.7.0

Scripts in the shell, and classes that hold their own. A script can start with `#!`, run other
programs with the new `Shell` module, read piped input and choose its exit code, so Smolt can
replace a shell script or a build step. Classes declare their fields in the body, keep `_`
members private, print with `toString()` and compare with `equals` and `hash`, and `const`
names a value that can't be assigned again.

### Breaking changes

- **Members whose names start with `_` are private to their class.** A script that reads or
  writes another class's `_field`, or calls its `_method()`, from outside it now stops with
  "'_balance' is private to Account.". Rename the member, or reach it through a method.
- **`const` is a keyword**, so a variable, parameter or function named `const` must be renamed.

### Scripts in the shell

- **A `#!` first line**, such as `#!/usr/bin/env smolt`, is skipped, so a script marked
  executable runs on its own on Linux and macOS. The formatter keeps it, and the editors colour
  it as a comment.
- **`Env.exit(code)`** ends the script with an exit code (0 to 255), which `smolt` returns to the
  shell and the debug adapter reports. No `catch` or `finally` runs, and it ends a REPL session.
  `SmoltLang.ExitCode` gives the code to a host after a run; a host's `Call` or `Evaluate` that
  exits fails with "The script exited with code 3.".
- **`Env.set(name, value)`** sets an environment variable for the rest of the script and the
  programs it runs; `nil` removes it.
- **`Env.stdin()`** reads the rest of standard input as one string and **`Env.stdinLines()`** as a
  list of lines, so piped input (`cat data.csv | smolt report.smolt`) can be read in one go.
- **A `Shell` module** runs other programs: `Shell.run(program, args)` with arguments that need
  no quoting, and `Shell.sh(command)` through the system's shell for pipes and redirection. Each
  waits and returns the exit `code`, `ok`, `output`, `errors` and `lines()`, and takes options for
  the folder (`cwd`), standard `input`, `env` variables, a `timeout` and `echo` to print output as
  it comes. Stopping the script ends the program. It isn't in `Builtins.Safe`.

### Constants

- **`const rate = 0.2`** declares a variable that can't be assigned again. Assigning it (`=`,
  `+=`, `++`) or declaring a global of the same name again is an error before the script runs,
  which the editors underline. It works in destructuring (`const [a, b] = pair`) and `for`-in
  loops (`for (const item in items)`); a constant list or map can still be changed.

### Classes

- **Fields declared in the class body**: `balance = 0`, `owner: string` or
  `history: list = []`. Each new instance gets them, the superclass's first, before `init` runs,
  with the value worked out afresh, so every instance has its own list. The editor completes,
  hovers, outlines and goes to them, and warns when a value doesn't fit its hint.
- **Private members.** A field, method or static method whose name starts with `_` can only be
  used inside its class and the classes that inherit from it, on any of their instances, as `_`
  globals already were for modules. The editor reports a use from outside when it knows the
  class, and completion, `dir` and `help` leave them out. So a setter can now guard its field.
- **`toString()`**: an instance whose class has a `toString()` method (its own or inherited)
  prints with it, in `print`, `str`, interpolation, `+` with a string and lists, sets and maps,
  rather than as `Point instance`. It must return a string. The debugger's Variables panel still
  shows the class and fields.
- **`equals(other)` and `hash()`**: a class with `equals` is compared with it by `==`, `!=`,
  `in`, `indexOf` and list equality, and with `hash()` its instances work as set items and map
  keys by value. A class with `equals` but no `hash` can't be a set item or map key, which is an
  error saying so.

## 0.6.0

Smolt in the browser, and a faster interpreter. The new
[playground](https://smolt-lang.org/play/) runs scripts on .NET's WebAssembly runtime, with the
editors' checks, completion and help, and no server. Values no longer allocate, so loops and
calls run faster and a counting loop allocates nothing.

### Breaking changes

- **`SmoltObject` is a struct.** Hosts that used the runtime's types directly (`ISmoltCallable`,
  `NativeMethod` and the like) need recompiling, and code that compared values with
  `ReferenceEquals`, or used null for a missing `SmoltObject`, needs changing: `default` is nil,
  and `SmoltObject?` is a `Nullable`. `Environment.Values` is a `SmoltObject[]`. The hosting API
  (`SmoltLang`, `ScriptValue`, the module contract) doesn't change.

### Performance

- **Loops and calls allocate far less, and run faster.** Numbers, booleans and nil are no longer
  objects of their own, and a loop body with no variables of its own makes nothing each pass, so
  a counting loop allocates nothing: `while (true) {}` now meets `MaxSteps` rather than
  `MaxMemory`, and a loop of millions of passes fits in a small memory limit. Calls to Smolt
  functions and methods no longer make an array of their arguments or a bound copy of the
  method, and a `for (let x in ...)` loop whose body makes no functions reuses one scope. `fib`
  runs about a quarter faster and the loop benchmark a fifth.

### Running in a browser

- **Smolt runs in a browser**, on .NET's WebAssembly runtime: `smolt-lang.org/play/` runs
  scripts with the editors' checks, completion and help, from `Smolt.Playground`.
- `SmoltLang.RunInPlace` runs scripts on the calling thread rather than a script thread of their
  own, and is on by default in a browser. `SmoltLang.MaxCallDepth` sets how deep a script's calls
  may go: 10,000 as before, or 250 in place, where the stack is far smaller.
- A `SmoltLang` given no input reads nothing where there is no console, as in a browser, rather
  than failing.

## 0.5.0

What running scripts inside a real service needs, worked out by building
[the showcase](https://smolt-lang.org/docs/showcase.html) and then put in the library: a pool of
set-up scripts that are restored after each call, a memory limit, errors that say where they
happened, the host's own collections, properties and dates, control of event handlers, and
editor help for a host's scripts in VS Code through a `smolt-host.json`. The shop sample now
uses all of it in place of its own workarounds.

### Breaking changes

- **A host's dates are a `Date` in scripts.** A `DateOnly`, `DateTime` or `DateTimeOffset`,
  from the host or from `import dotnet "System"`, was a .NET object with .NET's members
  (`date.dayOfYear`, `ticks`); it is now a Smolt `Date`, prints in ISO form, and has `Date`'s
  members.
- **A limit's error message ends with where the script was** (`[line 3]`), so a host that
  compared the whole message needs to compare its start.
- **`off` finds only handlers its own `SmoltLang` added.**
- **A built-in the host withheld** is reported as "'File' isn't available to this script."
- **An exception from a host property's getter or setter** reaches the script with its own
  message, as a method's does, rather than "Exception has been thrown by the target of an
  invocation."

### Running scripts in a service

- **Snapshots.** `smolt.Snapshot()` takes a script's state after set-up and `smolt.Restore(snapshot)`
  puts it back: the globals of the script and the files it imported, and the contents of the
  lists, maps, sets, instances and closures they reach, so a call that changed them, failed part
  way or hit a limit leaves nothing behind. Event handlers added with `on` since are removed. It
  costs a few microseconds for a script of about 20 globals.
- **`SmoltPool`**: `SmoltLang`s for one script, set up and with the script run once, for many
  threads to rent (`RentAsync`, a `Lease` that gives it back on `Dispose`) and call into. Each is
  restored as it comes back, one that can't be is dropped, at most `size` are kept idle, and a
  script that fails to load is remembered (`Failure`) so later rents fail at once.
- **A memory limit.** `smolt.MaxMemory` (bytes) stops a run, call or evaluation that allocates
  more, with "The script used more than 50 MB.", which the script can't catch. It counts what
  the script's thread allocates, not what it still holds. `range`, `repeat`, `padStart`/`padEnd`,
  `join`, `+` on lists and strings, spread and `File.read`/`File.lines` check the size of what
  they would build first and stop before allocating it.
- **A limit's error says where the script was**: the line and column of the loop or call that was
  running (or the `print` that wrote too much), where it used to have line 0.
- **Script stack traces.** A runtime error's `Diagnostic.StackTrace` lists the calls in progress,
  innermost first (`ScriptStackFrame`: function, file, line, column), and
  `ScriptException.ScriptStackTrace` gives the same for a failed call. The trace is gathered as
  the error unwinds, so it costs nothing while a script runs. `smolt` prints it under a runtime
  error.
- `SmoltLang.Compile(source, path)`: errors in the compiled file name it, as errors in the files
  it imports do, and its imports are found from its own folder (`SmoltScript.Path`).
- `CallAsync<T>(name, cancellationToken, ...)`, and `Call<T>`, `CallAsync` and `CallAsync<T>` for
  a `ScriptValue`, with or without a token.
- **`LineWriter`**, a `TextWriter` that calls a function with each line written to it, so a host
  sends a script's output and errors to its logger without an adapter class of its own.
- **Faster host objects.** Reading a host object's property, setting one and calling its
  methods (and a module's or type's) go through a delegate compiled for each member at its second
  use instead of reflection every time: a member read costs about 25 ns rather than 60, a method
  call about 80 ns rather than 260, and Harbour Books' quote in the shop sample about a quarter
  less. What a property's getter or setter throws now reaches the script with its own message,
  as a method's does, rather than "Exception has been thrown by the target of an invocation."

### The host's own types

- **Scripts make and change the host's objects.** A script's list goes to a parameter or
  property of a typed collection (`List<T>`, `T[]`, `IList<T>`, `ICollection<T>`,
  `IEnumerable<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>`) as a copy with each item
  converted, and a map to a `Dictionary<string, T>` or its interfaces, so
  `Order("B2", [Line("tea", 2)])` works. An item that doesn't fit is named: "Order expects a list
  of Line for lines, but lines[1] is a string." The generic hosting calls convert the same way
  (`GetGlobal<List<string>>`).
- **Scripts set a host object's properties** that have a public setter, `order.decision =
  Decision.Approve`, including with `+=` and `++`; a read-only (or `init`) property is an error
  naming it, "'id' is a read-only property of Order.", which the editor reports too.
- **`DateOnly`, `DateTime` and `DateTimeOffset` are a `Date` in scripts**, and a `Date` converts
  back to each for parameters and properties. A `DateOnly` is midnight UTC; a `DateTime` is UTC
  unless its `Kind` is `Local`, and goes back as UTC. This changes what a script sees of a host's
  dates, which were objects with .NET's members (`date.dayOfYear`): they now have `Date`'s, and
  a .NET namespace's `sys.DateTime(...)` makes a `Date` too. The editor completes a host
  property's object (`order.placed.`), not only a function's result.

### Events

- **Hosts control their scripts' event handlers.** A `SmoltLang` remembers the handlers its
  scripts added with `on`; `Unsubscribe()` removes them all (and returns how many), and `Reset()`
  does too, so a new version of a script no longer runs beside the old one's handlers. A handler
  an event was already calling on another thread doesn't run once removed. `off` now finds only
  handlers its own `SmoltLang` added.
- **`SmoltLang.HandlerFailed`.** With a handler here, a script's event handler (or any script
  function standing in for a delegate that returns nothing) that fails or hits a limit while
  called from outside the script's run reports there, with the `ScriptException` and the event's
  name, instead of throwing into the code that raised the event, so the event's other handlers
  run. Functions that return a value, and handlers called while the script runs, still throw.

### Checking scripts

- **`SmoltScript.Functions`** (and `AnalysisResult.Functions`) lists the functions a script
  declares at its top level, `fun` or a `let` holding a lambda, with their parameters (hints,
  defaults, rest), return hint, `MinArity`, `MaxArity` and `Accepts(count)`, so a host checks a
  script defines what it calls without walking the syntax tree.
- **`SmoltLang.Sources`** reads the scripts imports name (a function from full path to text), so a
  host can run a script, or its tests (`TestOptions.Sources`), against drafts that aren't saved:
  `ScriptSources.Overlay(drafts)` gives drafts by path over the files on disk. `LanguageServiceFor`
  reads imports through it too. Compiled imports keep a few texts per path, so a draft and the
  saved file don't keep recompiling each other.

### Editors and tools

- **Editor help for a host's scripts, outside the host.** `SmoltLang.DescribeHost()` writes what
  a host gives its scripts (its globals, modules, types with their constructors, members and
  documentation, the types those return, enums, the built-ins it withheld and its import policy)
  as JSON, which the host saves as `smolt-host.json` beside its scripts. The language server, and
  so VS Code, uses the nearest one in a script's folder or above: completion, hover, signature
  help, hint warnings and undeclared names then know the host's names, without running its code.
  The extension watches the file and checks it against its schema. See "Editor help outside the
  host" in the embedding guide.
- The editor tooling follows a .NET object's property to the object it holds, so
  `order.customer.` completes; reports a built-in the host withheld as "'File' isn't available to
  this script.", as the script would be told; and reports imports the host's `Imports` policy
  refuses.
- **Completion items have `SortText` and `InsertText`.** `SortText` keeps the order items are
  listed in, with an enum's values (a host's too) first and in order rather than among `parse`
  and `values`; `InsertText` adds a function's or method's parentheses as a snippet,
  `total($0)`, except before a `(` or after `|>`. The language server passes both on (the
  snippet only to clients that take snippets), so VS Code adds the parentheses and sorts enum
  values in order. The Smolt editor still inserts the name.

### Samples

- **The host showcase is simpler.** `samples/shop` now uses the library's `SmoltPool`,
  `LineWriter`, `Unsubscribe()` and `HandlerFailed`, `Compile(source, path)` and
  `SmoltScript.Functions`, and checks a draft through `ScriptSources.Overlay` instead of copying
  the shop's files to a staging folder. Its rules make orders with `Order(...)` and read a
  customer's joining date as a `Date`, and each shop's folder has a `smolt-host.json`, so VS Code
  knows the service's names. [The walkthrough](docs/showcase.md) follows.

## 0.4.0

A web service in which users write the rules shows what embedding Smolt looks like in practice:
`samples/shop` and the walkthrough [A showcase: rules your users write](https://smolt-lang.org/docs/showcase.html).
Building it brought a host the ability to run a script's tests with its own setup, and to keep
a script's imports inside one folder.

### Breaking changes

- **The old `print x` statement is now a syntax error**, "print is a function: write
  print(x).", as 0.2.0 announced, so a script that still has one doesn't run. Every one is
  reported at once, and the quick fix in VS Code and the Smolt editor still rewrites it as
  `print(x)`.

### Hosting

- **Hosts can run a script's tests.** `TestRunner.RunAsync(source, baseDirectory, options)` runs
  the `fun test...()` functions of a script given as text and returns a `TestResults`: the
  script's compile errors, and for each test its name, whether it passed, the error (message,
  line, column, file) and what it printed. `TestOptions.Prepare` is called with each test's fresh
  `SmoltLang`, so the tests run with the host's types, modules, globals, capabilities and limits;
  `smolt test` honours it too. See "Running a script's tests" in the embedding guide.
- **Hosts can keep imports inside a folder.** `smolt.Locator = ModuleLocator.Within(root)` finds
  imports only in the script's folder and its `modules` folder, and an import that resolves
  outside `root` (through `..`, a full path or a link) stops with "'../other/rules.smolt' is
  outside the folder scripts may import from." `ImportPolicy.Scripts` alone never did this.
  `LanguageServiceFor` now finds imports with the `SmoltLang`'s `Locator`, so the editor reports
  the same.
- A hint naming a .NET enum the host added with `AddType`, `fun percent(tier: Tier)`, is no
  longer reported as "'Tier' isn't a type" by the editor: `tier.` completes `name`, `value` and
  `has`, and a call passing something else is warned about, as at run time.
- **A host showcase.** `samples/shop` is an ASP.NET Core service whose shops each write their
  own pricing, approval and event rules as scripts, showing compiling once, a pool of set-up
  `SmoltLang`s, host types and events, limits, and falling back when a rule fails. A change to a
  rules file is checked before it goes live: the editor's problems for the host's setup, the
  functions the service calls, imports, and the file's own tests run with `TestOptions.Prepare`.
  The page edits the rules in a browser, with problems as you type, completion, hover and
  signature help from `LanguageServiceFor` over JSON endpoints. The new page
  [A showcase: rules your users write](https://smolt-lang.org/docs/showcase.html) builds it step by step.

### Editors and tools

- Completion in VS Code and the Smolt editor offers `enum` with the other keywords, and `set`
  where a member of a class can start.
- The VS Code extension adds the Smolt Dark and Smolt Light colour themes, the Smolt editor's
  own, in the website's colours.
- `smolt --version` (or `-v`) prints the version, such as `smolt 0.3.0`.

### Website

- On a phone, the website's docs pages no longer run off the right edge: a wide table scrolls
  sideways in its own box, and long inline code wraps.

## 0.3.0

Scripts can declare their own enums, and `match` can test a value against one of an enum's
members directly. The Smolt editor's default themes now use the website's colours.

### Language

- **Enums declared in scripts.** `enum Status { Pending, Shipped, Delivered }` declares a set of
  named values, with members separated by commas or line breaks and an optional whole-number
  value (`Low = 1`; the rest count on from the one before, from 0). A member behaves as a host's
  enum value does: it prints as its name, `type()` is `"enum"`, `==` holds only for the same
  member, it works as a map key and in a set, and `Json.stringify` writes its name. `Status.values()`,
  `Status.parse(name)`, `is` and hints (`s: Status`) work, an enum is exported from a module like
  any global, and every member, a host's too, has `name` and `value`. `enum` is a keyword only
  before a name and `{`, so a variable called `enum` keeps working. A host reads a member as its
  name for a `string` and its value for an `int` or `long`.
- **Value patterns in `match`.** A dotted name with nothing after it, `Status.Shipped =>` or
  `orders.Status.Shipped =>`, fits a value equal to it, for script and host enums alike, where a
  guard was needed before. `Status s` is still a class pattern. A dotted name that was a mistake
  for a class pattern (`shapes.Circle =>`, with no name) is now this pattern rather than a syntax
  error.
### Editors

- The editor completes an enum's members, shows each one's value on hover, follows and renames
  them, lists the enum in the outline, reports a member the enum doesn't have (with a fix to the
  nearest name), and warns about a match expression over an enum that leaves a member out with no
  `_`. Both grammars colour `enum` declarations. The Variables panel shows a member as
  `Status.Shipped`.
- The Smolt editor's Smolt Dark (the default) and Smolt Light themes now use the website's
  colours: navy, teal and coral, with code coloured as on smolt-lang.org.

### Fixes

- `smolt fmt` and Format Document indent a ternary's `: else` part on a line of its own like its
  `? then` part, where before it was pushed to the start of the line.

## 0.2.0

Smolt becomes the scripting language for your .NET application. Scripts use the host's own
types, enums, collections and events, a host can compile a script once and run it many times,
and where the host allows it a script can import any .NET namespace. The language gains setters,
`is`, `.` on map keys, regular expressions, exact decimal numbers and `print` as a function, and
type hints are now checked.

This release changes some things scripts and hosts rely on: read **Breaking changes** first.

### Breaking changes

- **`print` is now a function.** Write `print(x)`, or `print(a, b, c)` to print several
  values separated by spaces (`print()` prints an empty line). As a function it works in an arrow
  lambda (`xs.forEach((x) => print(x))`), can be passed along (`xs.forEach(print)`) or piped into
  (`total |> print`), has `help(print)`, and a host can withhold or replace it like any other
  built-in. `print` is no longer a keyword, so a script may declare its own. The old statement,
  `print x`, still runs in this release, with a warning (shown in VS Code and the Smolt editor, and
  written to standard error by `smolt`, which still exits 0) and a quick fix that rewrites it to
  `print(x)`; the next minor release makes it an error. `print (a) + 1` is read the old way, printing
  `a + 1`, and warned about, since as a call it would mean `print(a) + 1`. Hosts that list built-ins for `UseBuiltins` must now include `"print"` to keep
  it; `Builtins.Safe` has it.
- **A getter without a setter is read-only.** Assigning it (`c.area = 5`, `c.area += 1`,
  or `self.area = ...` in the class) is now an error, "'area' has a getter but no setter.", where
  before it made a field that hid the getter from then on. Give the class a setter, or keep the
  value in a field of another name. The editors report the assignment when they know the class.
- **Numbers are exact.** A number written in a script, or a `decimal` from the host, is a decimal,
  so `0.1 + 0.2 == 0.3` is true and `19.99 * 3` is `59.97`. A number becomes a double only when
  something inexact touches it: `Math.sqrt` and the other `Math` functions, `Math.PI`, a .NET
  `double` or `float`, or a result too large or too small for a decimal. `type()` still says
  `number`, and whole numbers print as before. For hosts: `decimal` goes in and out without loss,
  `int` and `long` become exact numbers, and the untyped `GetGlobal`, `Call` and `Evaluate` (and a
  module parameter of type `object`) now give an exact number as a `decimal` rather than a
  `double`. `Json.parse` reads numbers as exact where they fit.
- **Type hints are checked.** A function checks its hinted parameters as it starts, and one given a
  value of another type stops with an error naming it: "discount(order: Order) was given a
  string." `nil` fits every hint, a subclass fits its superclass's, and parameters without hints
  are never checked; a host can turn the check off with `SmoltLang.CheckHints = false`. The editor
  warns as you type where a call's argument, a `return` or a hinted `let` certainly doesn't fit,
  and a hint can name the type of an object the host gives scripts, such as `Order`, or a type
  the host added with `AddType`, which is checked at run time too.
- **Enums are values.** A .NET enum value is now a value of its own instead of a string. It prints as its name
  and `str` gives the name, but `==` is true only for the same value of the same enum, so
  **`order.status == "Shipped"` is now false**: compare with `Status.Shipped` (after
  `smolt.AddType<Status>()`) or `str(order.status)`. `type()` gives `"enum"`. `Status.values()`
  lists the values and `Status.parse(name)` finds one; flags enums have `has`. A name still
  converts to an enum parameter, in any case.
- **Host collections are used in place.** A `List<T>` (or other writable `IList<T>`) or `Dictionary<string, T>` (or other writable
  `IDictionary<string, T>`) that the host gives a script, or a .NET method returns, is now used in
  place instead of copied, so `order.lines.add(line)` changes the host's list. Values going in are
  converted to the item type, with an error that says what fits. Arrays and read-only
  collections are still copied. Two reads of the same .NET object are now `==`.

### Language

- Setters: `set area(value) { ... }` in a class body runs when `c.area` is assigned, alongside
  the getter `area { return ... }` that runs when it is read. Assignment, `+=` and the other
  compound assignments, `++`/`--` and `base.area = v` all run it; `static set name(value)` is a
  static setter. A setter takes exactly one parameter. `set` is not a keyword: it means a setter
  only before a name and `(` in a class body, so a method called `set(key, value)` still works.
  The editors colour it, complete the property once, show in hover whether it can be set, list
  the setter beside its getter in the outline, go to the setter from an assignment, and rename
  both together.
- `is` tests a value's class: `c is Shape` is true for an instance of `Shape` or of a class that
  inherits from it. `is` is now a keyword, so it can't be a variable's name.
- `.` reads and sets a map's keys: `user.name` is `user["name"]` (nil when missing), and
  `user.name = "Ada"`, `+=`, `++` and `?.` work on keys, so JSON reads as in JavaScript. A Map
  method wins over a key of the same name (`m.keys` is the method); setting such a key with `.`
  is an error, and the editor warns about map keys named like a method. Completion after `m.`
  offers a map literal's keys, and hover shows their types. `++` and `--` now work on fields
  too (`counter.n++`).
- A `Regex` module for regular expressions: `test`, `find`, `findAll`, `replace` (with a
  replacement string or a function of the match), `split` and `escape`, with flags such as `"i"`,
  and `s.matches(pattern)` on strings. A match that takes longer than a second is stopped with an
  error. `Regex` is one of the safe built-ins.
- `import dotnet "System.Text" as text` lets a script use a .NET namespace's public types, when its
  host allows it: `text.StringBuilder("Hi")` constructs one (the constructor picked by the
  arguments), `sys.Math.max(3, 7)` reads a static, enums are values, events are handled with `on`,
  and `is`, `match` patterns and hints such as `b: text.StringBuilder` name the types. Generic types
  are left out (a host can add a closed one with `AddType`). Hosts opt in with the new
  `ImportPolicy.DotNet`, which undoes sandboxing and is off by default; the `smolt` command,
  `smolt test`, the REPL, the debug adapter and the Smolt editor's runs and REPL allow it. The
  editor completes and hovers a namespace's types, lists them in the Modules panel, and marks an
  import of a namespace that doesn't exist. `dotnet` is a keyword only right after `import`.

### Hosting

- `smolt.AddType<Discount>()` (or `AddType(type, name)`) lets scripts create the host's
  type, `Discount(10, "SUMMER")`, picking the constructor by the arguments; read its public static
  members, `Discount.none`; and test for it with `d is Discount` or the `match` pattern
  `Discount d`. The editor completes its constructors and members.
- A script function can be passed wherever .NET expects a delegate (`Func<Order, bool>`,
  `Action<string>`, the host's own delegate types), and `GetGlobal<Func<...>>` gives one. Objects
  with .NET events have `on(event, handler)` and `off(event, handler)`. A handler runs on the
  script's interpreter and never alongside the script: at once when raised on the script's own
  thread, otherwise once the `SmoltLang` is free.
- `SmoltLang.Compile(source)` parses and resolves a script once, and `Run(script)` or
  `RunAsync(script)` runs the `SmoltScript` in any `SmoltLang`, on any thread, as often as
  needed; one compiled script can be run by many `SmoltLang`s at the same time. Imported files
  are compiled once per text. `docs/embedding.md` has a section on threads and pooling.
- Runs, calls and evaluations reuse a shared set of large-stack threads instead of starting a
  thread each time, so a short compiled run takes about a microsecond instead of about a hundred.
  Idle threads end after ten seconds and never keep a process alive.
- .NET members that take or return a ref struct such as `Span<char>`, which reflection
  can't pass, are no longer offered to scripts.
- A .NET type's `toString`, `equals` or `getHashCode` overloads of its own now come with
  `object`'s method of the same name, so `sb.toString()` works on a `StringBuilder` as well as
  `sb.toString(0, 2)`.

### Editors

- The Smolt editor shows warnings in the warning colour: their underlines, their dots in
  Problems, and the problem count when every problem is a warning.

### Fixes

- A getter that reads its own property, or a setter that assigns its own, now stops with
  "Stack overflow." instead of crashing the process.
- A default parameter value now reads the globals of the file its function is in, even when the
  function is called from another file.

## 0.1.2

- A website, [smolt-lang.org](https://smolt-lang.org/), with the documentation and a home page
  of examples. The packages on NuGet and the VS Code extension link to it.
- A new logo: Smolt's mascot, a cheerful young salmon, on the editor, the `smolt` command, the
  packages and the VS Code extension.
- The REPL greets you with the mascot drawn in colour, in terminals that can show it.

There are no changes to the language or the libraries' API.

## 0.1.1

- The VS Code extension's page on the Marketplace is written for people installing it: what
  Smolt is, getting started, the features, settings and troubleshooting.
- The release workflows run on Node 24 versions of their GitHub Actions.

There are no changes to the language, the `smolt` command or the libraries.

## 0.1.0

The first release.

### The language

- Classes with getters, static methods and `base`; functions with default values, rest
  parameters and type hints; arrow lambdas and pipelines (`|>`).
- Lists, maps and sets, with spread, destructuring (with `...rest` in list and map patterns),
  `in`, negative indexes and string interpolation.
- `match` on literals, lists and classes, as a statement or an expression; `try`, `catch`,
  `finally` and `throw`; optional chaining and `??`.
- Imports of other scripts and of modules written in .NET.
- A standard library: `Math`, `Random`, `File`, `Dir`, `Path`, `Json`, `Env`, `Date`, `Http` and
  `OAuth`, `help()` and `dir()`, and `assert`.

### The smolt command (`Smolt.Cli`, a .NET tool)

- Runs scripts and the REPL, runs a script's `test` functions (`smolt test`, with `--json`), and
  formats scripts (`smolt fmt`).
- `smolt lsp`, a language server: problems with quick fixes, completion, hover, signature help,
  go to definition, references, rename, outline, folding, formatting and inlay hints.
- `smolt dap`, a debug adapter: breakpoints, stepping, the call stack, variables, watches, and
  pausing where a runtime error happens.

### Embedding (`Smolt` and `Smolt.Modules`)

- `SmoltLang` runs scripts in an application, gives them the host's values, functions and
  modules, and calls the functions they define, also asynchronously.
- Hosts choose a script's built-ins and imports, and limit its time, steps and output.
- `Smolt.Modules` is the contract for modules written in .NET, on its own.

### VS Code

- Colouring and everything `smolt lsp` offers, debugging with `smolt dap`, and a script's tests
  in the Test Explorer.
- Starts the installed `Smolt.Cli` tool through `dotnet` where policy blocks `smolt.exe`.
