# A debug adapter for VS Code

Status: built on `feature/debug-adapter`, one commit per step.

The interpreter already has a debugger (`Smolt/Runtime/Debugger.cs`): breakpoints by file and
line, pausing, stepping into, over and out, and a snapshot of the call stack, locals and
globals at each pause. The Smolt editor drives it. This plan puts the same debugger behind the
Debug Adapter Protocol (DAP), so VS Code can debug Smolt scripts: breakpoints in the gutter,
F5, the call stack, Variables, stepping, Pause, and the script's output in the Debug Console.
Visual Studio hosts DAP adapters too, so the adapter works there as well; registering it with
Visual Studio is a separate extension and isn't part of this plan.

Each step adds tests, documents what it adds in the README and CLAUDE.md, and leaves the
existing behaviour of the CLI and the editor as it was.

## 1. Lines a breakpoint can stop on

VS Code asks the adapter whether each breakpoint is valid, and where it really is. Today a
breakpoint on a line where no statement starts, such as a blank line, a comment or the middle of
a statement that spans lines, never stops and nothing says so.

The parser records the line each statement starts on (it already stamps `Stmt.Line` for the
debugger), and `AnalysisResult.StatementLines` lists them. `AnalysisResult.BreakpointLine(line)`
gives the line a breakpoint on `line` stops on: that line when a statement other than a block
starts there, otherwise the next line that has one, or null when no statement starts on or
after it.

## 2. The adapter: launching and output

A new project, `Smolt.DebugAdapter`, a library the CLI runs as `smolt dap`, as it runs the
language server as `smolt lsp`. DAP frames messages as LSP does, so the adapter reuses
`MessageStream`; its messages are DAP's own (`seq`, `type`, `command`, `request_seq`) rather
than JSON-RPC.

- `initialize` answers with the adapter's capabilities and sends `initialized`.
- `launch` takes `program` (the script's path), `args` (its `Env.args`) and `noDebug`. The run
  waits for `configurationDone`, so breakpoints sent before it apply from the first line.
- The script runs on its own thread, with its base directory the script's folder, as
  `smolt script.smolt` runs it. Its output and errors go to the Debug Console as `output`
  events. Standard input carries the protocol, so the script reads an empty input.
- When the script ends, `exited` gives the same exit code `smolt script.smolt` would (0, 65 for
  errors found before running, 70 for a runtime error), then `terminated`.
- `disconnect` and `terminate` stop the run.

## 3. Breakpoints, pausing and stepping

- `setBreakpoints` reads the file, moves each breakpoint to the line it stops on (step 1), and
  answers which are verified. Breakpoints in the launched script are the debugger's file null;
  those in any other file apply when the script imports it.
- A pause sends `stopped` with the reason (breakpoint, step or pause) and blocks the script's
  thread until `continue`, `next`, `stepIn`, `stepOut` or a stop. `pause` asks the debugger to
  pause at the next statement.
- `threads` gives the one script thread; `stackTrace` the pause's frames, innermost first, each
  with its file and line; `scopes` a frame's Locals and the Globals; `variables` a scope's
  values, and the contents of lists, sets, maps and instances, from the pause's snapshot.

## 4. Hover and watch

`evaluate` answers for a variable name and a path of fields, such as `order.customer.name`,
looking in the selected frame's locals and then the globals, from the pause's snapshot. This
gives hover values in the editor and watch expressions of that form. Other expressions answer
that only variables and fields can be shown; running arbitrary expressions while paused is
new interpreter work and isn't part of this plan.

## 5. The VS Code extension

The extension in `editors/vscode/` contributes a `smolt` debugger:

- breakpoints in `.smolt` files, a launch configuration (`program`, `args`), and F5 with no
  `launch.json` debugging the open script;
- it starts the adapter with `smolt.debugger.path` and `smolt.debugger.args`; left unset, they
  are the language server's command with `lsp` changed to `dap`, so one setting covers both.

The README says how to run the adapter through `dotnet` with the CLI's DLL, for machines whose
policy blocks running the CLI's own executable from VS Code.

## Not in this plan

- Evaluating arbitrary expressions while paused, conditional breakpoints, hit counts, logpoints
  and stopping on runtime errors.
- Columns: a pause marks the whole line.
- A Visual Studio extension that registers the adapter.
