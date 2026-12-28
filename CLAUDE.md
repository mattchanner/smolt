# CLAUDE.md

Smolt is a small scripting language with a tree-walking interpreter, written in C# (.NET 10). It began as Lox from *Crafting Interpreters* (jlox) and keeps that structure, but has its own syntax and library. Scripts use `.smolt`; the editor and CLI still open `.lox` files.

## Architecture notes

`architecture/` holds the detail: how each feature works, which methods own it, and the traps. **Before changing an area, read its file**; grep the folder for a class or feature name to find the entry. When a change makes an entry wrong or adds a feature, update that file, and keep this one to what every task needs.

| Changing | Read |
|---|---|
| Operators, literals, strings, loops, functions, arguments, destructuring, `match`, generators, errors, `using` | `architecture/language-syntax.md` |
| Classes, private members, getters and setters, data classes, traits, enums, type hints, `is` | `architecture/language-types.md` |
| `SmoltLang`, REPL, resolver, environments, compiled closures, threads, values and numbers, parser recovery | `architecture/runtime.md` |
| Built-in functions, methods on values, standard modules (`Http`, `File`, `Date`, `OAuth`...), `help` | `architecture/library.md` |
| `import`, `[SmoltModule]` classes, .NET value conversion, `import dotnet` | `architecture/modules.md` |
| Embedding API: host types, callbacks, events, limits, policies, snapshots, pools, host descriptions | `architecture/hosting.md` |
| Completion, hover, type inference, problems, quick fixes, outline, formatter | `architecture/tooling.md` |
| CLI, exit codes, `smolt test`, language server, debugger and debug adapter, VS Code extension, test projects | `architecture/tools.md` |
| The Avalonia desktop editor, themes, logo | `architecture/editor.md` |
| `site/` and the browser playground | `architecture/site.md` |
| `samples/` (including the shop host) and benchmarks | `architecture/samples.md` |

## Layout

.NET code is under `dotnet/` (`Smolt.slnx`, shared settings in `Directory.Build.props`), with projects in `dotnet/src/` and tests in `dotnet/tests/`.

- `Smolt/`: the language as a library. `Smolt.Cli/`: the `smolt` command. `Smolt.LanguageServer/` and `Smolt.DebugAdapter/`: libraries the CLI runs as `smolt lsp` and `smolt dap`. `Smolt.Playground/`: the browser build. `SmoltEditor/`: the desktop editor.
- `Smolt.Modules/`: the contract for modules written in .NET. It references nothing of Smolt's, so module authors need only it.
- `editors/vscode/`: the VS Code extension. `site/`: the website, deployed from `main`.
- `docs/`: the user documentation, all published on the website. `docs/plans/` has the plans features were built from.

## Commands

```bash
dotnet build dotnet/Smolt.slnx
dotnet test dotnet/Smolt.slnx
dotnet test dotnet/tests/Smolt.Tests --filter "FullyQualifiedName~Base_calls"  # a single test
dotnet run --project dotnet/src/Smolt.Cli -- path/to/script.smolt              # run a file; no arguments: REPL
dotnet run --project dotnet/src/Smolt.Cli -- fmt --check samples               # list scripts the formatter would change
dotnet run --project dotnet/src/SmoltEditor -- optional/file.smolt             # the editor
dotnet run -c Release --project dotnet/src/Smolt.Cli -- benchmarks/fib.smolt   # benchmark (always Release)
dotnet csharpier format .                                                      # format C# (the pre-commit hook does staged files)
```

- Warnings are errors, so fix a warning rather than leave it. CSharpier owns C# and MSBuild layout, and CI checks it.
- "File is locked by SmoltEditor" (MSB3021/MSB3027) means the editor is running. Close it, or build with `--artifacts-path .artifacts` (gitignored). Executables in the temp folder are blocked from running, so don't build there.
- `MainWindowTests` saves `main-window.png` to `SMOLT_SCREENSHOT_DIR` (or the test bin folder). Read it to check UI changes visually.

## Rules that span files

Pipeline: `Scanner` → `Parser` → `Resolver` → `ClosureCompiler` → `Interpreter`, with `SmoltLang` as the entry point.

- **Book names survive in the code.** `let` is `TokenType.VAR`, `self` is `THIS`, `base` is `SUPER`; code that looks these up as strings (resolver scopes, `SmoltFunction.Bind`, `Interpreter.VisitSuper`) uses `self`/`base`.
- **A new AST node** needs its visitor method in both `Interpreter` and `Resolver`, and its own `Stmt.Run`/`Expr.Evaluate` override.
- **How a node runs lives in two places**: its `Interpreter` visitor and its closure in `ClosureCompiler`. Change both. CI also runs `Smolt.Tests` with `SMOLT_CLOSURES=0`, so the two must agree.
- **Every scope the resolver pushes needs exactly one runtime `Environment`** (made with `Environment.Scope`). A mismatch shows as wrong values or nil reads, not an error.
- **The syntax tree is read-only during a run**, since one `SmoltScript` may run in several `SmoltLang`s at once; run state belongs to the `Interpreter`. `CompiledDoubles` is the one exception.
- **Code runs only against its own file's `GlobalBinding`**, because global slot numbers mean nothing in another file's.
- **Never mutate a `SmoltObject`**: values are shared between variables, lists and AST literals. It is a struct whose `default` is nil, so `FirstOrDefault`, `TryGetValue` and the like give nil, not null.
- **Errors**: pass a token when throwing `RuntimeError` if there is one, and set its `Kind` (`ErrorKinds`). Describe values with `SmoltObject.Described`.
- **Recursion over values** goes through `Nesting.Enter`, or a deep or self-holding value ends the process.
- **Native code that builds a large value at once** calls `Interpreter.Reserve` first, so `MaxMemory` holds.
- **Quick fixes match diagnostics by message**, so changing a parser or resolver message can silently drop its fix (`QuickFixTests`).
- **`smolt lsp` and `smolt dap` own stdout**: nothing else may write to it.

## With each user-visible change

- Put it under **Unreleased** in `CHANGELOG.md`.
- Document a language feature in its `docs/reference/` page (and `docs/tour.md` if it is a headline one), a built-in in `docs/reference/standard-library.md`, a tool change in its `docs/tools/` page. Check links still resolve. The top-level `README.md` is a front page, not the reference.
- Add a file to `samples/features/` for a new language feature (`FeatureSampleTests` runs them), and run the larger samples.
- Keep every highlighter in step with `Scanner`: the VS Code grammar, `SmoltEditor/Assets/Smolt.xshd`, and the playground's and shop's `editor.js`.
- After a hosting API change, keep `samples/host/`, `samples/shop/` and `docs/embedding.md` in step.

Releases: the version in `dotnet/Directory.Build.props` is repeated in `editors/vscode/package.json`, and a `v<version>` tag publishes; the steps are in `docs/contributing.md`.
