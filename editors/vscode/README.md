# Smolt for VS Code

Colouring for Smolt scripts (`.smolt`), and, from the Smolt language server:

- Problems as you type, and quick fixes for them.
- Completion, hover and signature help.
- Go to definition, find references and rename.
- The outline, folding and Format Document.

And debugging, from the Smolt debug adapter:

- Breakpoints in `.smolt` files, which move to the next line with code when set on a blank
  line or a comment.
- F5 debugs the open script with no `launch.json`. A launch configuration of type `smolt`
  takes `program` and `args`, which the script reads as `Env.args`.
- Continue, step over, into and out, pause, the call stack, Variables, and hover and watch for
  a variable and its fields, such as `order.customer.name`. The script's output goes to the
  Debug Console.

## Setting up

The extension runs `smolt lsp`, so it needs the `smolt` command. Install it as a .NET tool from
the repository root:

```bash
dotnet pack dotnet/src/Smolt.Cli -c Release -o packages
dotnet tool install -g Smolt.Cli --add-source packages
```

Or build the command line with `dotnet build dotnet/src/Smolt.Cli` and set **Smolt: Server
Path** (`smolt.server.path`) to the `Smolt.Cli` executable it builds. **Smolt: Restart language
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

## Building the extension

```bash
npm install
npm run compile
npm test          # the tests of finding the smolt command
npm run package   # makes smolt-<version>.vsix; install it with "Extensions: Install from VSIX..."
```
