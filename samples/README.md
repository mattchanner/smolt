# Samples

Programs that do a real job, to show what Smolt looks like beyond a few lines. Open the folder in the editor (File > Open folder) and run any of them, or from the repository root:

```bash
dotnet run --project dotnet/src/Smolt.Cli -- samples/maze.smolt
dotnet run --project dotnet/src/Smolt.Cli -- samples/web/weather.smolt Edinburgh
```

| Sample | What it does | What it shows |
|---|---|---|
| `expenses/report.smolt` | Reads a bank statement export, fills in missing categories from the payee, and prints spending by category and month, what went over budget, and the biggest payees. | Imports (`csv.smolt` parses quoted CSV fields, `format.smolt` lines up columns and formats money), `File.lines`, rows read with `row.Date`, classes with a getter, maps of maps, `match` with guards, sorting with a comparison. |
| `json/rota.smolt` | Plans an on-call rota from a team file: who covers each skill, single points of failure, and a primary and backup for each week that cover the most skills and share the load. Writes the plan out as JSON. | A JSON reader and writer in Smolt (`json.smolt`): a recursive-descent parser that reports the line and column of a mistake, and `match` on `type(value)` to write each kind of value. Sets for skill coverage, `File.write`, `try`/`catch`. |
| `project-plan.smolt` | Schedules a project by the critical path method: orders the tasks by what they wait for, finds each task's earliest start and slack, and draws a text chart of the plan. Refuses a plan whose tasks wait for each other in a loop. | Topological sorting (Kahn's algorithm), forward and backward passes, getters for derived values, default parameters. |
| `maze.smolt` | Makes a maze with a randomised depth-first walk and finds the shortest way through with a breadth-first search, then prints it. | `Random.seed` for a repeatable result, static methods, lists as map keys and set items, list unpacking. |
| `calculator.smolt` | A calculator with variables and functions you define (`pay(p, r, n) = ...`): runs some examples, then reads lines you type. | A small language in Smolt: a tokenizer, a Pratt parser building a tree of classes, and an evaluator that uses `match` on those classes. An enum for the kinds of token, the pipeline operator, lambdas in a map literal, spreading a call's arguments. |
| `web/weather.smolt` | The week's weather for a place (London unless you name another), from Open-Meteo, which needs no key: each day's low and high as a bar on one scale, the rain and a description. | `Http.get` with a `query` map, `response.json()`, `Env.args`, `match` with guards over ranges of codes, working out the day of the week from a date. |
| `web/api-client.smolt` | Calls an API protected by OAuth as a service: finds the token endpoint from the server's discovery document, gets a token with the client credentials grant, calls the API with it and lists what the API was told, then fetches a fresh token. Uses Duende's public demo server unless `OAUTH_ISSUER` and the variables listed at the top are set. | `OAuth.clientCredentials`, passing a token to `Http` as `token`, `token.refresh()`, secrets from `Env.get` with defaults. |
| `files/folder-report.smolt` | What takes up room in a folder (the samples folder unless you give a path): size by kind of file, the largest files, what changed lately, and files that are copies of each other. Only reads. | `Dir.files` through the folders below, `File.size`, `File.modified` and `File.read`, `Path`, grouping in maps, comparing only files of the same size. |
| `todo/todo.smolt` | A to-do list on the command line: `add "Renew the car tax" due 2026-12-31 #home`, `done 2`, `tag home`, `tidy` and more. Keeps the list in `todo.json` beside it, or where `TODO_FILE` says. | `Env.args` as commands picked by `match`, a JSON file read with `Json.parse` and written with `Json.stringify(list, 2)` to a new file that replaces the old with `File.move`, map literals. |

## Language features

`features/` has a short file for each newer part of the language, each with a comment at the top saying what it shows. Run any of them the same way, such as `dotnet run --project dotnet/src/Smolt.Cli -- samples/features/rest-and-spread.smolt`.

| File | What it shows |
|---|---|
| `features/numbers-and-padding.smolt` | `fixed`, `round`, `floor`, `ceiling`, `abs` and `isWhole` on numbers, and `padStart` and `padEnd` lining up a table. |
| `features/dates.smolt` | The `Date` module: making, formatting, shifting and comparing dates, and counting working days. |
| `features/indexes-and-slices.smolt` | Negative indexes from the end, and slices that stop at the ends of a list or string. |
| `features/optional-chaining.smolt` | `a?.b`, `a?.b()` and `a?.[i]`, with `??` for a fallback. |
| `features/map-dot-keys.smolt` | `map.name` reading and setting a map's keys, as with JSON, and methods winning over keys. |
| `features/in-operator.smolt` | `x in xs` for lists, sets, map keys and text in a string. |
| `features/is-operator.smolt` | `x is Shape` testing a value's class, subclasses included. |
| `features/enums.smolt` | `enum Status { Pending, Shipped, Delivered }`: members that print as their names, `name` and `value`, `values()` and `parse`, and match arms naming a member. |
| `features/host-enums.smolt` | .NET enum values from a host: printing, comparing, `values()`, `parse` and `has`. It needs a host that adds the enums, so the tests run it rather than `smolt`. |
| `features/dotnet-import.smolt` | `import dotnet` using .NET namespaces: constructing `StringBuilder`, statics, enums and a hint naming a .NET type. `smolt` runs it; a host must allow it with `ImportPolicy.DotNet`. |
| `features/destructuring.smolt` | `let [a, b]` and `let { name, email: e }` from maps and instances, nested, and in `for` loops. |
| `features/rest-and-spread.smolt` | `...rest` parameters, and spreading into calls, lists and maps. |
| `features/rest-patterns.smolt` | `...rest` in list and map patterns, in `let` and in `match`. |
| `features/finally.smolt` | `try` with `finally`, with and without `catch`. |
| `features/iterate.smolt` | Looping over your own classes with `iterate()`. |
| `features/setters.smolt` | Setters, `set name(value)`, paired with getters: converting, checking, inherited through `base`, and static. |
| `features/custom-errors.smolt` | `class OrderError < Error`: errors of your own with more to say, and `cause`. |
| `features/pattern-choices.smolt` | Match arms with alternatives, `Day.Sat \| Day.Sun`, and comparisons, `>= 90`. |
| `features/sorting.smolt` | `sorted()`, and sorting by several things with a list as the key. |
| `features/unpacking-parameters.smolt` | Parameters that unpack a map or list, `{ name }` in a map, `1_000_000` and `\u{2615}`. |
| `features/function-hints.smolt` | Hints for functions, `function(Order, number): string`. |
| `features/time-zones.smolt` | Dates in a time zone, across a change of the clocks. |
| `features/match-patterns.smolt` | Match patterns naming a class from an imported module (`geometry.smolt`). |
| `features/private-names.smolt` | Names starting with `_` kept private to their module. |
| `features/type-hints.smolt` | Type hints on parameters, variables and results, and what the editor does with them. |
| `features/print-function.smolt` | `print` as a function: several values, in a lambda, passed to `forEach` and at the end of a pipeline. |
| `features/help-and-dir.smolt` | `help` and `dir`, and doc comments. |
| `features/testing.smolt` | `assert`, `assertThrows`, and tests run with `smolt test samples/features/testing.smolt`. |
| `features/constants.smolt` | `const` names that can't be assigned again, in destructuring and `for` loops, holding a list that still changes. |
| `features/instances.smolt` | Fields declared in the class body, and instances with a printed form from `toString()`, private `_` members guarded by a setter, and `equals` and `hash` comparing by value. |
| `features/shell.smolt` | Scripts in the shell: a `#!` line, `Shell.sh` and `Shell.run`, `Env.set`, piped input with `Env.stdinLines` and `Env.exit`. |
| `features/parallel-requests.smolt` | `Http.all` fetching the weather in five cities at once. Needs an internet connection. |
| `features/local-functions.smolt` | Local functions calling each other in either order, `else` on its `if`'s line, a list's `pop()` and `Math.double`. |

## The Python Challenge

`pythonchallenge/` solves all 34 levels of [the Python Challenge](https://www.pythonchallenge.com/), a puzzle site meant for Python, in Smolt instead, one folder and `solve.smolt` per level. Each prints the next level's answer. Run one from the repository root, as `dotnet run --project dotnet/src/Smolt.Cli -- samples/pythonchallenge/24-ambiguity/solve.smolt`. They need an internet connection, as they fetch each level's files, and write what they find (pictures, sounds, archives) beside themselves; only the scripts are kept in the repository. They spoil the puzzles, down to the folder names, so solve them yourself first; [pythonchallenge/README.md](pythonchallenge/README.md) says more.

The levels lean on parts of Smolt that the other samples don't: binary data as lists of bytes, with PNG, GIF and JPEG readers, zip and bzip2 decoders and a BMP writer written in Smolt (`lib/`); `Http` with a login; `import dotnet` for MD5; `Math.double` to draw a Mandelbrot set that matches one drawn in floating point; and a nonogram solver.

## Embedding

`host/` is a C# console app that uses Smolt as a library, as [docs/embedding.md](../docs/embedding.md) describes. The shop's discount rules are a script, `host/discounts.smolt`: the app gives it a `Shop` module, the `Order` type and the `Tier` enum, and the rules add their reasons to the order's own list; keeps it to the safe built-ins with a step limit, reports the problems the editor would show before running it, then calls `discount(order)` for each order and prints what each customer pays. Run it with `dotnet run --project samples/host`, or pass another rules file after `--`.

`shop/` is the larger example: an ASP.NET Core web service for several shops, each of which writes its own pricing, approval and event rules as scripts. It compiles each shop's rules once and keeps a pool of set-up `SmoltLang`s per shop, gives the scripts its own records, enums and an `OrderBook` whose `OrderPlaced` event `events.smolt` handles, keeps them to the safe built-ins, the shop's own files and limits, and falls back when a rule fails, loops or prints without end. A change to a rules file is checked before it goes live (the editor's problems, what the service calls, imports, and the file's own tests), and the page has an editor with problems as you type, completion, hover and signature help from Smolt's tooling. Run it with `dotnet run --project samples/shop` and open the page it serves; [shop/README.md](shop/README.md) has a tour of the code, and `shop.Tests` tests it through `WebApplicationFactory`.

`json/rota.smolt` writes `json/rota.out.json` next to itself, and `todo/todo.smolt` keeps `todo/todo.json`; neither is kept in the repository. The two `web` samples need an internet connection. Smolt has `Json` built in, so scripts don't need `json.smolt`; it is here to show a parser written in Smolt.
