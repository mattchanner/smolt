# Working on Smolt

[Documentation](README.md)

## Building and testing

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). From the repository root:

```bash
dotnet build dotnet/Smolt.slnx
dotnet test dotnet/Smolt.slnx
dotnet run -c Release --project dotnet/src/Smolt.Cli -- benchmarks/fib.smolt   # benchmarks, always in Release
```

`CLAUDE.md` describes the architecture in depth.

## Layout

| Folder | |
|---|---|
| `dotnet/src/Smolt/` | The language as a library: scanner, parser, resolver, interpreter, standard library (`Runtime/Library/` and the modules in `StandardLibrary/`), the REPL and test runner, and the editor tooling (`Tooling/`): symbols, type inference, completion, hover, navigation and the outline. |
| `dotnet/src/Smolt.Cli/` | The `smolt` command, which runs scripts, their tests and the REPL, formats scripts, and runs the language server and the debug adapter. |
| `dotnet/src/Smolt.LanguageServer/` | The language server that `smolt lsp` runs. |
| `dotnet/src/Smolt.DebugAdapter/` | The debug adapter that `smolt dap` runs. |
| `dotnet/src/Smolt.Modules/` | The contract for modules written in .NET. |
| `dotnet/src/SmoltEditor/` | The Avalonia editor. |
| `dotnet/tests/Smolt.Tests/` | Tests that run Smolt source end to end, plus tests of the tooling. `dotnet/tests/Smolt.Tests.Modules/` is a module assembly they import. |
| `dotnet/tests/SmoltEditor.Tests/` | Headless UI tests of the editor. |
| `editors/vscode/` | The VS Code extension: a grammar for colouring, and clients for the language server and the debug adapter. |
| `benchmarks/` | Scripts that print their own timings. Run them with `-c Release`. |
| `samples/` | Larger programs that do a real job: a spending report from a CSV export, an on-call rota planner with a JSON reader and writer, a critical path project schedule, a maze maker and solver, a calculator, a weather forecast and an OAuth API client over HTTP, a folder size and duplicate report, and a command-line to-do list, plus `samples/features/` with a short file for each newer language feature and `samples/host/`, an application that embeds Smolt. See `samples/README.md`. |
| `docs/` | This documentation, and `plans/`, the plans features were built from. |

## The logo

A smolt is a young salmon at the stage where it leaves the river for the sea; lox is smoked
salmon. The logo is a smolt mid-change: turning silver towards the head, with the stripes it had
as a young fish (parr marks) fading away. The artwork is in `logo/`: `smolt-mark.svg` is the
master, and `python logo/build-icons.py` (Edge and Pillow) renders it into `smolt.ico` (the icon
of the editor window and of both executables) and `smolt-256.png`.
