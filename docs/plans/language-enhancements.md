# Language enhancements

Status: built on `feature/language-enhancements`, one commit per step. `samples/features/` has an example of each, and the welcome tour covers them.

> This is a record of what was planned at the time, not a description of the language now. Two of its decisions were later reversed: Smolt has generators (`yield`), and type hints are checked when the script runs. See the [documentation](../README.md) for the language as it is.

Each step lists what it adds, the decision taken where there was a choice, and where the work
lands. Every step adds tests to `Smolt.Tests`, updates the README's language section and
CLAUDE.md, and keeps the editor's tooling (completion, hover, signature help, the Modules
panel) in step with the runtime.

## 0. CLI usage instead of a crash

`smolt --help`, `smolt -h` and a script path that doesn't exist print a usage message and exit
with 64, instead of a .NET stack trace. `Program.cs`.

## 1. Formatting numbers and padding strings

- Numbers get methods, as strings do (`Library.Number`, dispatched in `Interpreter.VisitGet`):
  `n.fixed(digits)` returns a string with exactly that many decimals (`3.14159.fixed(2)` is
  `"3.14"`), `n.round()` / `n.round(digits)` returns a number, `n.floor()`, `n.ceiling()`,
  `n.abs()`, `n.isWhole()`.
- Strings get `padStart(width)`, `padStart(width, fill)`, `padEnd(width)`, `padEnd(width, fill)`.
- Tooling: type inference already knows a number literal is a number; completion after `n.` and
  hover come from the same `NativeType`.

## 2. A Date module

`Date` (`StandardLibrary/DateModule.cs`, written against the module contract like `Http`):
`Date.now()`, `Date.today()`, `Date.of(year, month, day)` and with hour, minute, second,
`Date.parse(text)` (ISO 8601 and the invariant culture's formats), `Date.fromTimestamp(seconds)`.
Each returns a `DateTime` object (a `NativeObject`) with `year`, `month`, `day`, `hour`,
`minute`, `second`, `dayOfWeek` ("Monday"), `timestamp` (seconds since 1970, as `clock()`),
`format(pattern)` (.NET custom format strings, `"yyyy-MM-dd HH:mm"`), `iso()`,
`addDays(n)`, `addHours(n)`, `addMinutes(n)`, `addSeconds(n)`, `secondsUntil(other)`,
`isBefore(other)`, `isAfter(other)`.

Decision: times are UTC unless a parsed text gives an offset; `Date.now()` is UTC and
`Date.local()` gives local time. Values are immutable: `add...` returns a new date.

## 3. Forgiving slices and negative indexes

- `xs[-1]` is the last item, for lists and strings, reading and writing; `-count` is the first,
  anything further is still an error.
- `slice(start, end)` and `substring(start, end)` clamp to the length and accept negative
  positions counted from the end, as Python does; `slice()` with no arguments copies the list.

Decision: an index outside the list stays an error (reading `xs[10]` from three items is
usually a bug), but a slice clamps (asking for "the first ten" of three items is normal).

## 4. Module classes in match patterns

`match (e) { wf.ApiError err => ... }`: a type pattern may name a class through an imported
module, `module.Class name`. `Ast.Pattern`'s type pattern takes an expression for the class.

## 5. Optional chaining

`a?.b`, `a?.b(c)` and `a?.[i]`: when the value left of `?.` is `nil`, the rest of the chain is
skipped and the whole chain is `nil`, as in JavaScript and C#. The parser wraps a chain that has
a `?.` in an `OptionalChainExpr`; a skipped step returns a private sentinel that the steps after
it pass along and the wrapper turns into `nil`, so no exception is used for control flow.

## 6. finally

`try { } catch (e) { } finally { }` and `try { } finally { }`. The `finally` block runs however
the `try` ends: normally, by `return`, `break` or `continue`, or by an error that is caught or not.
A `return` inside `finally` replaces the result. A Stop (cancellation) doesn't run it, so a script
stops at once.

## 7. The `in` operator

`x in xs`: membership in a list or set, a key in a map, a substring in a string, at the same
precedence as `==`. `for (let x in xs)` is unaffected, because the loop header is parsed before
any expression. Anything else on the right is a runtime error.

## 8. Destructuring maps and instances

`let { name, email } = user;` and `let { name: who } = user;` (rename), also in `for`
loops: `for (let { id, name } in users)`. A missing key gives `nil`. The right side may be a map
or an instance (its fields); anything else is a runtime error.

## 9. Rest parameters and spread

- `fun log(level, ...parts)`: the last parameter may collect the remaining arguments as a list.
  Lambdas and methods too. Arity becomes "at least N".
- `f(...args)` spreads a list into the arguments, and `[...a, ...b, 3]` into a list literal.
  `{ ...defaults, ...options }` merges maps.

## 10. Iterating your own classes

`for (let x in obj)` where `obj` is an instance whose class has an `iterate()` method: the loop
runs over what `iterate()` returns, which must be a list, set, map or string.

Decision: no generators. `iterate()` returning a collection covers the common case (a class
wrapping a collection) without adding suspended functions to the interpreter.

## 11. assert and a test runner

- `assert(condition)` and `assert(condition, message)`: a runtime error when the condition is
  falsy ("Assertion failed: message").
- `smolt test file.smolt`: runs the file, then every global function whose name starts with
  `test` and takes no arguments, in declaration order, each in a fresh state of the file's
  globals. Prints a line per test (`ok` / `FAILED` with the error) and a summary; exit code 1 if
  any failed.

## 12. Requests in parallel

`Http.all(requests)` sends several requests at once and returns their responses in the same
order. Each request is a URL string (a GET) or a map with `url` and, optionally, `method` and the
usual options. `options` may give `limit`, the most requests in flight at once (8 if not given).

Decision: no `async` in the language. Parallel HTTP is what scripts need concurrency for, and a
library function gives it without changing the interpreter's single-threaded model.

## 13. Private names in modules

A global whose name starts with `_` isn't visible to a script that imports the file:
`shapes._helper` is an error ("'_helper' is private to the module 'shapes'"), it is left out of
`dir(shapes)` and `help(shapes)`, and the editor doesn't offer it.

Decision: a naming convention rather than an `export` keyword, so existing modules keep working
and nothing new is needed to write one.

## 14. Optional type hints

`fun area(r: number): number`, `let names: list = []`, and `(x: number) => x * 2`. Hints are
names: `number`, `string`, `boolean`, `list`, `set`, `map`, `function`, `any`, or a class. They
are parsed and kept on the AST, and the runtime ignores them. The editor uses them: a parameter
with a hint has that type for completion and hover, hover and signature help show the hints,
`help()` shows them, and a hint naming an unknown class is reported in Problems.

Decision: not enforced at run time. Checking would cost every call and turn a hint written for the
editor into a new way for working scripts to fail.
