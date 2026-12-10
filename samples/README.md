# Samples

Programs that do a real job, to show what Smolt looks like beyond a few lines. Open the folder in the editor (File > Open folder) and run any of them, or from the repository root:

```bash
dotnet run --project Smolt -- samples/maze.smolt
dotnet run --project Smolt -- samples/web/weather.smolt Edinburgh
```

| Sample | What it does | What it shows |
|---|---|---|
| `expenses/report.smolt` | Reads a bank statement export, fills in missing categories from the payee, and prints spending by category and month, what went over budget, and the biggest payees. | Imports (`csv.smolt` parses quoted CSV fields, `format.smolt` lines up columns and formats money), `File.lines`, classes with a getter, maps of maps, `match` with guards, sorting with a comparison. |
| `json/rota.smolt` | Plans an on-call rota from a team file: who covers each skill, single points of failure, and a primary and backup for each week that cover the most skills and share the load. Writes the plan out as JSON. | A JSON reader and writer in Smolt (`json.smolt`): a recursive-descent parser that reports the line and column of a mistake, and `match` on `type(value)` to write each kind of value. Sets for skill coverage, `File.write`, `try`/`catch`. |
| `project-plan.smolt` | Schedules a project by the critical path method: orders the tasks by what they wait for, finds each task's earliest start and slack, and draws a text chart of the plan. Refuses a plan whose tasks wait for each other in a loop. | Topological sorting (Kahn's algorithm), forward and backward passes, getters for derived values, default parameters. |
| `maze.smolt` | Makes a maze with a randomised depth-first walk and finds the shortest way through with a breadth-first search, then prints it. | `Random.seed` for a repeatable result, static methods, lists as map keys and set items, list unpacking. |
| `calculator.smolt` | A calculator with variables and functions you define (`pay(p, r, n) = ...`): runs some examples, then reads lines you type. | A small language in Smolt: a tokenizer, a Pratt parser building a tree of classes, and an evaluator that uses `match` on those classes. The pipeline operator, lambdas in a map. |
| `web/weather.smolt` | The week's weather for a place (London unless you name another), from Open-Meteo, which needs no key: each day's low and high as a bar on one scale, the rain and a description. | `Http.get` with a `query` map, `response.json()`, `Env.args`, `match` with guards over ranges of codes, working out the day of the week from a date. |
| `web/api-client.smolt` | Calls an API protected by OAuth as a service: finds the token endpoint from the server's discovery document, gets a token with the client credentials grant, calls the API with it and lists what the API was told, then fetches a fresh token. Uses Duende's public demo server unless `OAUTH_ISSUER` and the variables listed at the top are set. | `OAuth.clientCredentials`, passing a token to `Http` as `token`, `token.refresh()`, secrets from `Env.get` with defaults. |
| `files/folder-report.smolt` | What takes up room in a folder (the samples folder unless you give a path): size by kind of file, the largest files, what changed lately, and files that are copies of each other. Only reads. | `Dir.files` through the folders below, `File.size`, `File.modified` and `File.read`, `Path`, grouping in maps, comparing only files of the same size. |
| `todo/todo.smolt` | A to-do list on the command line: `add "Renew the car tax" due 2026-12-31 #home`, `done 2`, `tag home`, `tidy` and more. Keeps the list in `todo.json` beside it, or where `TODO_FILE` says. | `Env.args` as commands picked by `match`, a JSON file read with `Json.parse` and written with `Json.stringify(list, 2)` to a new file that replaces the old with `File.move`, map literals. |

`json/rota.smolt` writes `json/rota.out.json` next to itself, and `todo/todo.smolt` keeps `todo/todo.json`; neither is kept in the repository. The two `web` samples need an internet connection. Smolt has `Json` built in, so scripts don't need `json.smolt`; it is here to show a parser written in Smolt.
