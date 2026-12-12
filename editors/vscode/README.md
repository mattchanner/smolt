# Smolt for VS Code

Colouring for Smolt scripts (`.smolt`), and, from the Smolt language server:

- Problems as you type, and quick fixes for them.
- Completion, hover and signature help.
- Go to definition, find references and rename.
- The outline, folding and Format Document.
- Inlay hints for inferred types and parameter names.

And debugging, from the Smolt debug adapter:

- Breakpoints in `.smolt` files, which move to the next line with code when set on a blank
  line or a comment.
- F5 debugs the open script with no `launch.json`. A launch configuration of type `smolt`
  takes `program` and `args`, which the script reads as `Env.args`.
- Continue, step over, into and out, pause, the call stack, Variables, and hover and watch for
  a variable and its fields, such as `order.customer.name`. The script's output goes to the
  Debug Console. A runtime error pauses where it happens.

And the Test Explorer: a script's `fun test...()` functions, run or debugged one at a time or
all together, with a failure's message at the line that failed.

## Setting up

The extension runs `smolt lsp`, so it needs the `smolt` command. Install it as a .NET tool
(you need the [.NET 10 SDK](https://dotnet.microsoft.com/download)):

```bash
dotnet tool install -g Smolt.Cli
```

To use a build of your own, set **Smolt: Server Path** (`smolt.server.path`) to the `Smolt.Cli`
executable it makes. **Smolt: Restart language
server** in the Command Palette starts it again after a rebuild.

Debugging runs `smolt dap` with the same command. **Smolt: Debugger Path** and **Smolt:
Debugger Args** (`smolt.debugger.path`, `smolt.debugger.args`) set it apart; left unset they
use the server's, with `lsp` changed to `dap`.

If VS Code can't start `smolt` (`spawn EPERM`), as on machines whose policy blocks executables
it doesn't know, the extension runs the installed tool's `Smolt.Cli.dll` through `dotnet`
instead, with no settings needed. For a build of your own, set the same up by hand:

```json
"smolt.server.path": "C:\\Program Files\\dotnet\\dotnet.exe",
"smolt.server.args": ["C:\\path\\to\\Smolt.Cli.dll", "lsp"]
```

See the [documentation](https://github.com/mattchanner/smolt/blob/main/docs/README.md) for the
language.

## Building the extension

From `editors/vscode` in the [repository](https://github.com/mattchanner/smolt):

```bash
npm install
npm run compile
npm test          # the tests of finding the smolt command
npm run package   # makes smolt-<version>.vsix; install it with "Extensions: Install from VSIX..."
```
