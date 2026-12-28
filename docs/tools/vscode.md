# VS Code

[Documentation](../README.md) > Tools

The Smolt extension makes VS Code a full Smolt editor. It runs the same tooling as the `smolt`
command, through the language server (`smolt lsp`) and the debug adapter (`smolt dap`), so
what VS Code reports is exactly what the script will do.

## What it does

**Editing**

- Colouring, comment toggling, bracket matching and auto-closing for `.smolt` files.
- Problems as you type: syntax and scope errors, names that aren't declared anywhere, and
  imports that can't be found; code that never runs and names never used, faded; and warnings for values that don't fit a type hint, such as a
  string passed where `number` is hinted, where the type is certain, and for a named argument
  the function has no parameter for.
- Quick fixes (Ctrl+.): change a mistyped name to a close one in scope, add a missing `)`,
  `]` or `}`, or rewrite an old `print x` as `print(x)` and an old `lambda (x) { ... }` as an
  arrow function.
- Completion as you type a name and after `.`, using the types the tooling infers and any type
  hints, with documentation from the `//` comments above a declaration. Choosing a function or
  method adds its parentheses, with the cursor between them when it takes arguments (not before
  a `(` already there, or after `|>`), and an enum's values are listed in order.
- Hover for what a name is, and signature help as you type a call's arguments.
- Inlay hints: the type a `let` was worked out to hold, such as `let total: number = sum(xs)`,
  when the value doesn't make it plain, and the parameter name before an argument that is a
  number, string, `true`, `false` or `nil`, as in `move(fast: true)`. Calls that take only one
  argument, and one-letter parameter names, get none. The **Editor > Inlay Hints: Enabled**
  setting turns them off.
- Go to definition (F12), into imported files too; find references (Shift+F12); rename (F2),
  which says why when a name can't be renamed.
- The outline and breadcrumbs, folding, and Format Document (Shift+Alt+F), which lays the
  script out as [`smolt fmt`](formatting.md) does.

Imported files that are open with unsaved changes are checked as they are in the editor. When
an imported file changes, whether you edit it or something else changes it on disk, the
problems of the scripts that import it update straight away.

**Scripts an application runs**

A script written for a .NET application that embeds Smolt uses names the application gives it,
such as its `Order` type or a `shop` module. When the application writes a `smolt-host.json`
beside its scripts (see [Editor help outside the host](../embedding.md#editor-help-outside-the-host)),
the extension uses the nearest one in the script's folder or a folder above it: completion,
hover, signature help, type hint warnings and undeclared names then know the application's
names (including the keys of a map it takes and the types of a callback's parameters),
built-ins it took away are reported as "'File' isn't available to this script.", and imports
it refuses are problems. When the file changes, open scripts are checked again. VS Code
checks the file itself against its schema, and if the language server can't read it, it says so
once and uses the standard built-ins.

**Debugging**

- Click left of a line number to set a breakpoint, in the script or a file it imports. A
  breakpoint on a line with no code, such as a blank line or a comment, moves to the next line
  that has some.
- F5 debugs the open script, with no `launch.json` needed. Ctrl+F5 runs it without stopping.
- Continue, step over (F10), step into (F11), step out (Shift+F11) and pause.
- Stopping at errors: with **Uncaught Errors** ticked under Breakpoints, as it is to start with,
  an error that would end the script stops it where the error happened instead, with that
  call's variables still there to look at. **All Errors** stops at errors a `try`/`catch` will
  catch too. Continue lets the error go on.
- The call stack, each call's local variables, the globals, and what lists, sets, maps and
  instances hold.
- Hover over a variable while paused to see its value, and watch a variable and its fields and
  list items, such as `order.customer.name` or `rows[0]`.
- The script's output, and its errors, in the Debug Console.

A script being debugged reads an empty input, because standard input carries the debugger's
messages.

**Testing**

- The Test Explorer lists the tests in every script in the workspace: the functions whose name
  starts with `test` and that take no arguments, which [`smolt test`](command-line.md#tests)
  runs. It keeps up as you type, and with files that change on disk.
- Run a test, a script's tests or all of them from the Test Explorer, or with the buttons beside
  each test in the editor. A failure shows its message at the line that failed, and the
  Test Results panel shows what each test printed.
- Debug a test the same way: it stops at your breakpoints, as debugging a script does.

Unsaved scripts are saved before their tests run, because tests run from the file on disk.

**Themes**

- **Smolt Dark** and **Smolt Light**, the [Smolt editor](smolt-editor.md)'s own themes, in the
  website's colours: pick one with **Preferences: Color Theme** (Ctrl+K Ctrl+T). They colour
  code in any language, and Smolt code as the website and the Smolt editor do.

## Installing

Install the `smolt` command and the extension as [Installation](../installation.md) describes.
The extension runs `smolt` from your `PATH`. If that can't be started, it runs the newest
`Smolt.Cli` .NET tool installed (`dotnet tool install -g Smolt.Cli`) through `dotnet` instead,
and if there is none it says how to install it. To use another build, set **Smolt: Server
Path**.

## Settings

| Setting | Default | |
|---|---|---|
| `smolt.server.path` | `smolt` | The command that runs the language server: a name on the `PATH`, or the full path to `Smolt.Cli.exe`. |
| `smolt.server.args` | `["lsp"]` | Its arguments. |
| `smolt.debugger.path` | (empty) | The command that runs the debug adapter. Empty uses `smolt.server.path`. |
| `smolt.debugger.args` | (unset) | Its arguments. Unset uses `smolt.server.args` with `lsp` changed to `dap`. |

**Smolt: Restart language server** in the Command Palette starts the server again, after you
rebuild the `smolt` command, for example.

## Launch configurations

To debug with arguments, or a script other than the open one, add a `launch.json`. The
**Smolt: Debug a script** snippet starts one:

```json
{
  "version": "0.2.0",
  "configurations": [
    {
      "type": "smolt",
      "request": "launch",
      "name": "Debug the report",
      "program":
        "${workspaceFolder}/report.smolt",
      "args": ["march.csv"]
    }
  ]
}
```

`program` is the script to run, and `args` are the arguments it reads as `Env.args`.

## When VS Code can't start the server

On some machines, a security policy stops VS Code starting programs it doesn't know
(`spawn EPERM`). With the settings left at their defaults, the extension gets round this by
itself: it runs the installed `Smolt.Cli` tool's DLL through `dotnet`, which is signed, and
keeps finding the newest after `dotnet tool update`. It remembers this, so later starts go straight to `dotnet` without trying `smolt.exe` again (which on some machines raises a security alert each time). (For `smolt` in a terminal on such a
machine, see [When running smolt is refused](../installation.md#when-running-smolt-is-refused).)
For a build of your own, point the settings at its `Smolt.Cli.dll` in the same way:

```json
"smolt.server.path":
  "C:\\Program Files\\dotnet\\dotnet.exe",
"smolt.server.args": [
  "C:\\Tools\\Smolt\\Smolt.Cli.dll",
  "lsp"
]
```

Debugging needs no settings of its own: it uses the same command with `dap`.
