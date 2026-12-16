# Embedding first

Status: done. Every step was released by 0.3.0, and the website and README lead with embedding.

Smolt has been growing in two directions at once: a language a .NET application embeds, and a
language people run on its own, as they would Python. This plan picks the first and lists what
it still lacks.

Decision: Smolt is the scripting language you embed in a .NET application, and running scripts
on their own stays good but secondary. Most of what is already built only matters to a host:
the capabilities a script may use (`UseBuiltins`, `ImportPolicy`), limits a script can't catch,
one interpreter per `SmoltLang` sharing nothing, and editor tooling that learns the host's own
objects. A standalone language would need what Smolt can't realistically get (a package
ecosystem, a large standard library, speed), and Python and PowerShell are already on the same
machines. A first-class .NET language, compiled to IL with static types and generics, would be
a new back end competing with C# and F#, and at odds with sandboxing.

Interop is the gap that matters most, in one direction: the host decides what a script sees,
and that has to feel native. Scripts reaching for all of .NET comes last, and only when a host
allows it.

Each step lists what it adds, the decision where there is a choice, and where the work lands.
Every step adds tests to `Smolt.Tests`, documents itself in `docs/` (the reference page, or
`embedding.md` for the hosting API), adds a file to `samples/features/` for a language change,
updates CLAUDE.md, and keeps the editor's tooling in step with the runtime. Steps 1 and 2 are
the most important; the rest can come in any order.

## What is there today

Checked against the code when this plan was written:

- Every number is a `double` (`SmoltObject` holds one). A .NET `decimal` passed in is
  converted to a double, so `0.1 + 0.2 == 0.3` is false and money loses exactness.
- `m.name` on a map is an error ("Map does not contain a method named 'name'"); only
  `m["name"]` reads a key. JSON is maps, so this shows in nearly every script that calls an API.
- Lists and maps a script passes to .NET are live views (`ScriptList`, `ScriptMap`), but any
  `IEnumerable` .NET returns becomes a new Smolt list, so a script can't change a host's
  collection in place.
- A .NET enum becomes a string, with no way to name its values or tell it from text.
- A script can use objects the host gives it and the static members of `[SmoltModule]`
  classes, but can't create a .NET object unless the host writes a function that does.
- A module function that returns a `Task` is waited on with the script's thread blocked.
  Scripts have no `await`, and no way to handle a .NET event.
- Type hints (`order: Order`) are recorded for tooling but never checked, and a hint can't name
  a host type.
- Every `Run` scans, parses and resolves the source again. A parsed script can't be kept: its
  global lookups cache a `GlobalCell` on the syntax tree, tied to one interpreter's globals.
- A `SmoltLang` runs one thing at a time; a second call while it runs throws
  `InvalidOperationException` ("use one per script that runs at the same time"). So a web host
  makes a `SmoltLang`, and parses the script, for each request at the same time.
- The standard library has no regular expressions.

## 1. Exact decimal numbers

Status: done. Whole numbers below 2^53 stay on a double fast path, and `object` results give
exact numbers as `decimal`; see CLAUDE.md and `docs/reference/values.md#numbers`.

Numbers written in a script, and `decimal`s from the host, are exact: `0.1 + 0.2 == 0.3`, and
`19.99 * 3` is `59.97`. A number becomes a double only when something inexact touches it:
`Math.sqrt`, `Math.PI`, a `double` from .NET, or a result too large or too small for a decimal.
`type()` still says `number`, and both print the same way.

Decision: one number type that is exact unless told otherwise, rather than a second number type
(`1.5m`, as C# has) or a per-host switch. Scripts for prices and rules then get it right with no
extra syntax, and a host can't configure scripts into behaving differently from the docs.
Considered and rejected: all-decimal (no `Math` functions, no infinities), and a `Decimal`
module (every script would have to remember it).

- `SmoltObject` gets a decimal form beside the double. `Interpreter.Apply` does decimal
  arithmetic when both sides are decimal, and double arithmetic otherwise; overflow moves to
  double instead of throwing. `/` is decimal division (28 significant digits), `^` with a whole
  exponent stays decimal.
- `==` compares a decimal and a double by value. Sets and maps hash both forms of a value
  alike.
- `Interop`: `decimal` in and out without loss; `double` and `float` stay doubles; `int` and
  `long` become decimals.
- `n.fixed(2)`, `n.round(2)` and the rest work on both forms.
- Measure `benchmarks/` before and after. Decimal arithmetic is slower than double; if loops
  suffer, keep whole numbers that fit in a `long` as doubles, which are exact for them anyway.

## 2. Reading map keys with `.`

Done. Setting a key named like a Map method with `.` (`m.count = 1`) is a runtime error, since
`.` could never read it back; `++` and `--` work on instance fields as well as map keys.

`user.name` reads the key `"name"` of a map, and `user.name = "Ada"` sets it, so JSON reads as
it does in JavaScript. A key that isn't there reads as `nil`, as `user["name"]` does.

Decision: a map's methods win over its keys, so `m.keys` is still the method. The editor warns
when a map literal or `Json.parse` result is given a key named like a method, and the reference
says to use `m["keys"]` for such a key. Considered and rejected: a separate record type (two
kinds of map to learn), and keys winning (would break `m.get(...)` for any map with a `get`
key).

- `Interpreter.VisitGet`/`VisitSet` and `?.`. Compound assignment and `++` on `m.count` too.
- Tooling: completion after `m.` offers the keys type inference knows from a map literal, then
  the methods; hover shows a key's inferred type. `MemberAccess` on a map is no longer an
  unknown member.
- The examples in `README.md`, `site/examples/5-web.smolt` and `docs/` that use `["key"]` for
  JSON move to `.`.

## 3. Host types scripts can create

Done. `is` is a keyword at equality's precedence and also works with Smolt classes (subclasses
included); it doesn't take built-in kinds (`x is number`), since those aren't values: scripts use
`type(x)`. A struct can be made with no arguments; a type with no public constructor is still
usable for its statics and `is`. A generic type must be given a name.

`smolt.AddType<Discount>()` lets a script write `Discount(10, "SUMMER")`, picking the
constructor by the arguments as module functions pick overloads. The type's public static
members are reached through it (`Discount.none`), its instances are objects as today, and `is`
checks a value's type: `if (d is Discount)`. A `match` pattern can name a host type:
`Discount d => ...`.

Decision: types are added one by one by the host, by name, like modules; nothing is reachable
by namespace. `AddType<T>(name)` renames.

- `NativeModules` builds a constructor from `T`'s public constructors. `SmoltLang.AddType`
  defines it as a built-in, so imported files see it too, and the editor knows it through
  `LanguageServiceFor`.
- `match` and `is` learn `NativeType` as well as `SmoltClass`.

## 4. Enums as values

Done. `type()` of an enum value is `"enum"` (like `"object"` for host objects); `Status.parse(name)`
was added beside `values()`. An enum value is never equal to a string, so a script that compared
`order.status == "Shipped"` must now use `Status.Shipped` or `str(...)` (in the changelog). A match
arm can't name an enum value as a pattern; a guard does it.

A .NET enum becomes a value of its own: `order.status == Status.Shipped`, printed `Shipped`,
with `Status.values()` listing them. Adding an enum type (`smolt.AddType<Status>()`) makes its
names reachable; an enum value from the host is usable whether or not the type was added.
Flags enums support `has`: `access.has(Access.Write)`.

Decision: an enum value is its own kind of value, not a string or number, so comparing it with
the wrong enum's value is false rather than a coincidence. `str(status)` gives the name, and
passing a string to a .NET enum parameter still converts by name, so existing scripts keep
working.

## 5. Collections that stay the host's

Done. `SmoltList.Items` became an `IList<SmoltObject>`, with a converting view over the host's
list, rather than a second list class; `SmoltMap` holds either its own entries or the host's
dictionary. Read-only lists and dictionaries are copied like arrays. `Json.parse` now builds
Smolt values directly, so its maps and lists stay the script's own. Benchmarks unchanged.

A `List<T>`, `IList<T>` or `Dictionary<string, T>` the host gives a script, or a .NET method
returns, is used in place: `order.lines.add(line)` changes the host's list. Arrays and other
`IEnumerable`s are still copied, since they can't change size or can't be changed at all.

Decision: wrap rather than copy whenever the .NET collection can be written, because a script
changing a copy that is thrown away is the surprising case. Values crossing in are converted as
they are added (a number added to a `List<int>` must be whole, or the error says so).

- `SmoltList` and `SmoltMap` gain .NET-backed forms behind the same methods, so `forEach`, `for`,
  indexing and printing need no changes.

## 6. Events and callbacks

Done. A callback called on the thread running the script runs inline; on any other thread it waits
for the `SmoltLang` to be free (only callbacks wait; `Run` and `Call` still throw when busy). A
handler of the usual `(sender, e)` shape gets `e` first, and a function taking fewer parameters
than the delegate gets the first ones. Event names match in any case. Delegates are built with a
compiled expression tree per delegate type.

A script handles a .NET event with `on`: `order.on("shipped", (e) => log("shipped ${e.id}"))`,
and `off` removes it. A .NET parameter of a delegate type (`Func<Order, bool>`, `Action<string>`)
accepts a Smolt function directly: `orders.where((o) => o.total > 100)`.

Decision: a handler runs on the script's interpreter, so it is subject to the script's limits
and can't run while the script itself is running; the host raises the event when the script is
idle, or the call waits. This keeps one thread in an interpreter at a time.

- `Interop` turns a Smolt function into a delegate of the parameter's type (`ScriptValue`
  already carries the function and its interpreter). `NativeObject` exposes events.

## 7. Type hints checked against host types

Done, as far as it goes without step 3. The editor warns (`GetNameDiagnostics`, `IsWarning`)
where a call's argument, a `return` or a hinted `let` certainly doesn't fit its hint, using a
stricter inference than completion's so it never warns on a guess. At run time every hinted
parameter is checked on entry, not only host types: a built-in name or a class, with "discount(order:
Order) was given a string." `nil` fits every hint, as there is no way to write "or nil", and a
subclass fits its superclass. The run-time check is on by default (`SmoltLang.CheckHints`), since
a hint is a promise the editor already holds scripts to, unhinted scripts are unchanged, and the
cost is a length test per call plus one type test per hinted parameter (the benchmarks, which have
no hints, measured within noise); a host running scripts whose hints were never true can turn it
off. Hints can name a host object's type by its .NET name (objects given with `SetGlobal`, and
results of functions that return objects), which the editor checks and completes; the run-time
check for host types waits for `AddType`, through `HintChecks.HostType` and
`LanguageService.HostTypes`.

A hint can name a host type (`fun discount(order: Order)`), and the editor checks calls against
hints where types are known: passing a string where `Order` is expected is a problem shown as
you type. At run time, a hinted parameter of a host type is checked on entry, with an error that
names the parameter.

Decision: checking is the editor's job first, and at run time only for host types and only at
function entry, so scripts without hints behave exactly as now and the check costs one type
test per hinted parameter.

- `GetNameDiagnostics` gains argument checks from `TypeOfSymbol`. The resolver accepts host type
  names in hints when the `LanguageService` has them.

## 8. Parse once, run many

Done. `SmoltLang.Compile` returns a `SmoltScript` with its diagnostics rather than throwing;
global cells live in a per-run `GlobalBinding` indexed by numbers the resolver gives each file's
globals; the host benchmark is `CompiledScriptTests.Host_benchmark` (`SMOLT_BENCHMARK=1`).

`SmoltScript script = SmoltLang.Compile(source)` scans, parses and resolves once, reporting
errors as `Check` does; `smolt.Run(script)` and `smolt.Call(...)` after it run it in any
`SmoltLang`, on any thread. A web host keeps one `SmoltScript` per rule and a pool of
`SmoltLang`s.

Decision: a `SmoltScript` is immutable and shared; anything a run changes belongs to the
`SmoltLang`. That means moving the `GlobalCell` cache off the syntax tree: the resolver numbers
the script's globals, and each interpreter keeps its cells in an array indexed by that number.
Imported files are compiled once per text in the same way.

- `embedding.md` gets a section on threads: one run per `SmoltLang` at a time, `SmoltScript`s
  shared freely, and a pooling example for ASP.NET.
- `benchmarks/` gains a host benchmark: the same rule run 100,000 times, compiled once versus
  parsed each time.

## 8a. Reusing script threads

Done. Every run, call and evaluation started a new thread with a 512 MB stack, and the host
benchmark showed that was nearly all of a run's cost: about 100 us of a 10-line rule's 101.
Scripts now run on `ScriptThreads`, a pool of large-stack threads shared by every `SmoltLang`.
On 100,000 runs, compiled once: 99.2 us a run before, 1.2 us after for the 10-line rule, and
94.9 us before, 2.5 us after for the 250-line one (parsed each time: 112.8 to 24.4 us, and 366.8
to 253.7 us). `fib`, `loops` and `objects` are unchanged.

Decision: one shared pool rather than a thread per `SmoltLang`. A host may make thousands of
`SmoltLang`s and drop them without disposing (`SmoltLang` isn't `IDisposable`), so a thread each
would mean an idle timer each and as many threads as live `SmoltLang`s; a pool's size follows
how many runs are in progress instead. The pool has no upper limit, because a run may block for
as long as it likes (a debugger pause, `input()`, a host callback, a nested run of another
`SmoltLang`) and must never wait behind one. Work goes to the most recently idle thread, whose
stack is warm, and a thread goes back on the idle list before the caller is told the work is
done, so a caller's next run finds it there. Threads are background threads and end after ten
idle seconds, which also gives back stack that deep recursion committed. Each piece of work runs
in the caller's captured `ExecutionContext` and culture, as a new thread inherited them, and the
context is restored afterwards, so an `AsyncLocal` or culture a run sets doesn't reach the next.
Exclusivity (`busy`) is unchanged, and async runs still clear it before completing their task.

## 9. Regular expressions

Done. The functions are `find` and `findAll` rather than `match` and `matchAll`, since `match` is
a keyword.

`Regex` in the standard library: `Regex.test(pattern, text)`, `match` (the match and its groups,
or `nil`), `matchAll`, `replace(pattern, text, replacement)` and `split`, plus `s.matches(pattern)`
on strings. A timeout of one second per match, so a pattern can't hang a script past its limits.

Decision: a module of functions taking the pattern, not a regex literal (`/a+/`), so the
scanner doesn't have to tell division from a pattern and the formatter needs nothing new.
Patterns are .NET's, documented as such, and cached per pattern.

## 10. Reaching .NET from a script, when the host allows it

Done. Notes on what the plan left open:

- Only namespaces are imported. `import dotnet "System.Text.StringBuilder" as SB` is an error that
  names the namespace to import instead; `let SB = text.StringBuilder` gives a type a short name.
  One meaning per import keeps the alias a module in the runtime and the tooling alike.
- Types are found in the assemblies loaded into the process and in the shared framework it runs
  on (the folder System.Private.CoreLib came from). The framework is indexed once per process by
  reading each assembly's metadata (`System.Reflection.Metadata`, nothing loaded); only the
  assemblies that define a namespace are loaded when it is imported. Other shared frameworks count
  once the host has loaded them. A namespace is rebuilt only when another assembly has been loaded
  since, and kept if its types are the same; each type's `HostType` (constructors, statics) is
  made on first use, so completing `sys.` reflects nothing.
- Top-level public, non-generic types only; ref structs, and any member that takes or returns one
  (for `AddType` types too), are left out, since reflection can't pass them. Reading a generic
  type's name says it is generic and that the host can add it closed with `AddType`.
- Allowed by the `smolt` command, `smolt test` (`TestOptions.Imports`), the CLI's REPL, the debug
  adapter, and the editor's runs and REPL. The language server and `LanguageServiceFor` don't know a
  host's policy, so the editor completes a namespace a host would refuse.
- The Modules panel lists a namespace's types by name without their constructors or statics, so a
  namespace as large as `System` costs no reflection there.

`import dotnet "System.Text.Json" as json;` makes a namespace's public types available, as
`AddType` does for one type. It needs `ImportPolicy.DotNet`, a new level that allows what `All`
does and namespaces too. `All` stays the default, so no host has it unless it opts in; the CLI
opts in, so command-line scripts can use .NET.

Decision: last, and off by default, because it undoes sandboxing for any host that turns it on.
Generic types are reached only with their type arguments fixed by the host (`AddType<List<int>>`);
scripts don't write generics.

## 11. `print` as a function

Done. Notes on what the plan left open:

- The old form is recognised when `print` at the start of a statement is followed on its line by
  something that starts an expression (a name, literal, string, `[`, `{`, `-`, `!`, `nil`,
  `true`, `false`, `self`, `base`, `lambda`, `match`, or `++`/`--` before a name), or by a `(`
  whose matching `)` is followed on its line by an operator, `.`, `?.`, `(`, `[`, `|>` or `=>`.
  Anything else (`print = f`, `let p = print`, `print;`) is the name.
- The warning is a syntax-kind `Diagnostic` with `IsWarning`. Warnings don't count as errors
  anywhere (`HasErrors`, `HasError`, the CLI's exit code, imports); `Run` writes them to the
  error writer as `[line 1] Warning at 'print': ...` once per run and runs the script. An
  imported file's warnings are shown only when it is open in an editor.
- `print` is in `Builtins.Safe`, so a host that passes its own list to `UseBuiltins` must name it.
- Variadic natives: a signature parameter written `...values` makes a `NativeMethod` take any
  number of arguments from there, so signature help keeps it active as for a script's rest
  parameter.
- The repository was rewritten with a throwaway tool over `AnalysisResult.OldFormPrints`
  (Roslyn to find C# string literals in tests); tests about parse errors now use other
  statements where the old form was part of what they tested.

`print(value, ...)` is a built-in function: it prints its arguments separated by spaces,
followed by a new line, and returns `nil`. As a function it works in an arrow lambda
(`xs.forEach((x) => print(x))`), can be passed along (`xs.forEach(print)`) or piped into
(`total |> print`), has `help(print)`, and a host can withhold or replace it like any other
built-in (`UseBuiltins`, `AddNative`).

Decision: replace the statement, as Python 3 did, but without breaking every script at once.
For one minor release the parser still accepts `print x`, reports it as a warning with a quick
fix that rewrites it to `print(x)`, and runs it as before; the release after makes it an error.
`print` stops being a keyword, so it is an ordinary name (a script may shadow it, as any
built-in).

- Parser: the `PRINT` token and `PrintStmt` go; at the start of a statement, `print` followed on
  the same line by anything but `(` (or `(` that doesn't close before the end of the statement's
  first expression) is the old form, parsed as a call with the warning. `print (a) + 1` is the
  one case whose meaning changes, and the old-form warning catches it while both exist.
- `Synchronize`'s list of statement starters, `KeywordDocs`, the VS Code grammar and
  `Smolt.xshd` lose `print` as a keyword; `help()` documents the built-in.
- The repository's own scripts (samples, site examples, benchmarks, the editor's welcome script,
  docs examples and test sources) are rewritten with a one-off tool that uses the parser, so only
  real `print` statements change, never strings or comments.
- The changelog lists it as a breaking change, with the quick fix and the timeline.

In 0.4.0 the old form became a syntax error, "print is a function: write print(x).", at the
`print`. The parser still recognises it, so the rest of the script parses, every one is
reported at once, and the quick fix still rewrites it.

## 12. Setters

A class can run code when a property is assigned, to pair with getters:

```js
class Circle {
  init(radius) { self.radius = radius }

  area { return Math.PI * self.radius ** 2 }
  set area(value) { self.radius = Math.sqrt(value / Math.PI) }
}

let c = Circle(1)
c.area = 50          // runs the setter
c.area += 10         // the getter, then the setter
```

Hosts care because it lets a script class keep its own invariants (validating, converting,
updating a related field) behind ordinary property syntax, the same way the .NET objects a host
gives it already behave.

Decision: `set name(value) { ... }` in a class body, with exactly one parameter, its value
ignored as the assignment's result (`c.area = 50` gives 50, as any assignment does).

- `set` is matched by its lexeme, not a keyword: it means a setter only in a class body when
  followed by a name and `(`, so a method named `set(key, value)` and `Set(...)` keep working.
  `static set name(value)` is a static setter.
- Parser and AST: `FunctionStmt.IsSetter`; a setter must take exactly one parameter (no default
  or rest), reported as a syntax error otherwise.
- Runtime: `SmoltClass` keeps setters in their own table (inherited, as methods are), since a
  getter and a setter share a name. `Interpreter.SetMember` checks for a setter before writing a
  field, so `c.area = v`, compound assignment, `++`/`--` and `base.area = v` all run it; the
  getter is used for the read half. Inside the setter, `self.area = v` calls the setter again,
  so a setter keeps its value in a field of another name, by convention `_area` (private by the
  leading `_`); the recursion otherwise ends at `MaxCallDepth` with the usual error.
- A getter without a setter becomes read-only: assigning it is a runtime error ("'area' has a
  getter but no setter."), where today the field silently hides the getter. This is the one
  breaking change, listed in the changelog. A setter without a getter is allowed (write-only),
  and reading it is an error.
- Tooling: completion lists a property with a getter and a setter once, and hover shows its
  getter's type and says it can be set; the outline lists a setter beside its getter; go to definition on `c.area = ...` goes to the setter; rename renames both; the
  formatter lays out `set name(value)` as it does a method. An editor problem for assigning a
  getter that has no setter, when the receiver's class is known.
- Debugger: the Variables panel and `VariableNode` show fields only, as now; a setter never runs
  for display.
- Docs, samples and extension in the same change: `docs/reference/classes.md`, the tour's class
  section, a `samples/features/setters.smolt`, the VS Code grammar and `Smolt.xshd` colouring
  `set` before a name in a class body, `KeywordDocs`, the CHANGELOG and CLAUDE.md.

Done. Decisions made along the way:

- `base.area = v` is a new node, `SuperSetExpr`; `base.area += v` and `base.area++` take the
  `SuperExpr` itself as their target, so they need no node of their own. Assigning through `base`
  when the superclass has no setter is an error ("'area' has a getter but no setter." or "The
  superclass has no setter 'area'."), never a field.
- A static setter makes a class a valid assignment target for that name only; other static
  assignments are still "Only instances and maps have fields."
- The setter lookup is guarded by `SmoltClass.HasAccessors`, worked out once when the class is
  made, so a class without getters or setters writes its fields as before (the `objects`
  benchmark is unchanged).
- Getters and setters are now called through `Interpreter.Invoke`, so they count towards
  `MaxCallDepth`. Before, a getter that read its own property crashed the process with a real
  stack overflow; now both end in "Stack overflow.".
- `self.area = v` in a class that declares a getter or setter `area` doesn't record a field for
  tooling, and the tooling ignores a field named like a property inherited from a superclass.
- The editor problem for assigning a getter with no setter is an error, not a warning: when the
  receiver's class is known the assignment fails every time it runs, as `m.count = ...` on a map
  does, which is also an error. It covers `=`, compound assignment and `++`/`--`
  (`MemberAccess.IsUpdate`), on `self`, `base` and known instances and classes.
- Hover on a getter gives its inferred type and adds "Has a setter, so it can be assigned." or
  "Read-only: it has no setter."; a setter alone is "Write-only". `help()` lists a property once,
  as "area (getter and setter)", or "line (setter)" for one with no getter; `dir()` includes
  setters.
- Neither grammar knows it is in a class body, so both colour `set` when a name and `(` follow it,
  which is only valid code in a class body; `set(` and `x.set(` stay plain.

## 13. Enums declared in scripts

Today only a host can give a script an enum (step 4), so a script's own sets of named values are
strings or map entries, where a misspelt name is just `nil` and nothing tells one set from another.
A script declares its own:

```js
enum Status { Pending, Shipped, Delivered }

let s = Status.Shipped
print(s)                        // Shipped
print(s == Status.Shipped)      // true
print(s == "Shipped")           // false, as for a host's enum
print(Status.values())          // [Pending, Shipped, Delivered]
print(Status.parse("pending"))  // Pending

let label = match (s) {
  Status.Pending => "waiting",
  Status.Shipped => "on its way",
  Status.Delivered => "here"
}
```

Decision: a script enum is the same kind of value as a host's (step 4): it prints as its name,
`type()` gives `"enum"`, `==` is true only for the same member of the same enum, it hashes so it
works as a map key and in a set, `Json.stringify` writes its name, and `values()`, `parse(name)`
and `is` work the same. Methods and data attached to members are not planned: that is what a class
is for.

- Syntax: `enum Name { A, B, C }`, members separated by commas or line breaks, a trailing comma
  allowed, wherever a class may be declared. A member may give a whole number, `Low = 1`; the rest
  count on from the one before, from 0, as in C#. Each member has `name` and `value`, and host
  enums gain them too.
- `enum` is matched by its lexeme, like `set`: it starts an enum only before a name and `{` at the
  start of a statement, so a variable or function called `enum` keeps working.
- Runtime: a `ScriptEnum` (members in order, by name and by value) and its member values share
  the host enum's `SmoltType`, so printing, equality, hashing, `values()`, `parse`, `is` and hints
  have one implementation. Members are made once, when the declaration runs; the declaration binds
  the enum like a class (global or local, exported from a module unless its name starts with
  `_`).
- `match` gains value patterns: a dotted name not followed by a binding name, `Status.Shipped`
  (or `shapes.Status.Shipped`), fits a value equal to it. `Status s` and `shapes.Circle c` stay
  class patterns. This works for host enums too, so the guard the embedding docs show today
  becomes unnecessary.
- Hints: `s: Status` is checked at run time like a class (step 7).
- Hosting: a script enum value goes to the host as its name for a `string`, its value for an
  `int` or `long`, and a `ScriptValue` otherwise; `GetGlobal<string>("status")` reads its name.
- Tooling: completion after `Status.` (members, then `values`, `parse`), hover with the member's
  value, go to definition and rename of members and the enum, the outline (the enum with its
  members), type inference (`let s = Status.Shipped` is a `Status`), `GetNameDiagnostics`
  reporting `Status.Shiped` as a member the enum doesn't have (with a "did you mean" fix), and a
  warning on a `match` expression over an enum whose arms leave a member out with no `_`. The
  formatter lays out an enum on one line or one member a line, as written.
- Debugger and Variables panel: a member shows as `Status.Shipped`.
- Docs, samples and extension in the same change: a reference page section (classes.md or a new
  enums.md, linked from the index and the website's sidebar), the tour, `samples/features/enums.smolt`
  reworked to declare its own enum first and then show a host's, the VS Code grammar and
  `Smolt.xshd` colouring `enum` before a name, `KeywordDocs`, the CHANGELOG and CLAUDE.md.

Done. Decisions made along the way:

- The enum itself is a class to scripts (`type(Status)` is `"class"`, as for a host's enum), so it
  binds, exports, works with `is` and class patterns (`Status s`) and hints with no new kind of
  value; calling it is an error naming a member to use instead. Its members share `SmoltType.Enum`
  with host values and are made once per run of the declaration, so `==` is identity: an enum
  declared in a function makes new members each call.
- Member values are worked out by the parser, as `long`s, and may be negative (`Cold = -2`);
  repeated values are allowed, as in C#. A repeated name, a value that isn't whole, and a member
  called `values` or `parse` (which would hide the enum's own) are syntax errors. An empty enum,
  `enum E {}`, is allowed.
- Value patterns are any dotted name with nothing after it, so `limits.max =>` matches a module's
  constant too. A dotted name with no binding, which used to be a syntax error asking for one, now
  means this.
- `name` and `value` were added to host enum values; `value` is the number as an exact number.
  `has` stays a host flags enum's only.
- A host asking for a `string`, `int` or `long` gets the name or the value; an `int` that doesn't
  fit is an error. Anything else, `object` included, gets a `ScriptValue`, which `Json.stringify`
  writes as the name.
- The editor's problem for a member the enum doesn't have is an error, as it fails every time it
  runs; the uncovered match is a warning, only for match expressions (a match statement may leave
  members out on purpose), only when the subject is known to be the enum (`KnownTypeOf`), and a
  guarded arm doesn't count as covering its member.
- The formatter needed no change: it already lays out `{ A, B }` on one line and one member a line
  as written. The Modules panel shows an enum as a class and its members as values, and the
  Variables panel gives a member's type as its enum's name, for host enum values too.

## Not planned

- Compiling to IL, static typing, and Smolt types that C# can subclass or implement. These
  belong to a first-class .NET language, which Smolt isn't aiming to be.
- A package manager. Scripts share code with `import` and folders, and modules ship as .NET
  assemblies, which NuGet already distributes.
- `async` and `await` in scripts. A script waits on a `Task` without blocking its host
  (`RunAsync`), and `Http.all` covers sending requests at the same time. Revisit if events
  (step 6) show a need.

## The website

Done. The headline is "The scripting language for your .NET application", the hero's main
button goes to the embedding guide, and the "Inside your application" section opens the page,
pairing the host's C# with the script it runs (a `match` over the host's `Tier` enum). The
README, the `Smolt` package's description and the site's title follow.

The home page's pitch changes to match: "The scripting language for your .NET application",
with the embedding section moved above the language examples, and the examples showing a
script working with host objects.
