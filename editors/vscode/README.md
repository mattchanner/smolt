# Smolt for VS Code

[Smolt](https://smolt-lang.org/) is a small scripting language for .NET. This
extension makes VS Code a home for `.smolt` scripts: problems as you type, completion,
navigation and formatting, a debugger, and your scripts' tests in the Test Explorer.

```js
// orders.smolt
fun total(orders) {
    return orders
        .map(o => o.qty * o.price)
        .reduce((a, b) => a + b, 0)
}

fun testTotal() {
    let orders = [
        { qty: 2, price: 3.5 },
        { qty: 1, price: 4 }
    ]
    assert(total(orders) == 11)
}

print(total([{ qty: 3, price: 2 }]))
```

## Getting started

1. Install the `smolt` command, which the extension runs for everything but colouring. It is a
   .NET tool, so you need the [.NET 10 SDK](https://dotnet.microsoft.com/download):

   ```bash
   dotnet tool install -g Smolt.Cli
   ```

2. Open a folder with a `.smolt` file in it, or make one.
3. Press **F5** to run the open script under the debugger, or open the **Testing** view to run
   its tests.

New to the language? Start with
[Getting started](https://smolt-lang.org/docs/getting-started.html) and
[a tour of Smolt](https://smolt-lang.org/docs/tour.html).

## Features

**Editing**

- Problems as you type, with quick fixes (**Ctrl+.**) for misspelt names, missing brackets and the old `print x` statement.
- Completion, hover and signature help, for your own code, imported scripts and the standard
  library.
- Go to definition (**F12**), find references (**Shift+F12**) and rename (**F2**).
- The outline and breadcrumbs, folding, and **Format Document**.
- Inlay hints for inferred types and for parameter names at calls.

**Debugging**

- **F5** debugs the open script, with no `launch.json` needed. To pass arguments or run another
  script, add a launch configuration of type `smolt` with `program` and `args` (which the script
  reads as `Env.args`).
- Breakpoints, stepping, the call stack, Variables, and hover and watch for a variable and its
  fields, such as `order.customer.name`. The script's output goes to the Debug Console.
- A runtime error pauses where it happens, with its message, so you can look at the variables
  first. In the Breakpoints view, **Uncaught Errors** (on by default) and **All Errors** (even
  one a `try` will catch) choose which.

**Testing**

- Each top-level `fun test...()` in a script appears in the Test Explorer, with a run button
  beside it in the editor.
- Run or debug one test, a script's tests or all of them. A failure shows its message at the
  line that failed, and the Test Results panel shows what each test printed.

**Themes**

- **Smolt Dark** and **Smolt Light**, in the colours of the website and the Smolt editor. Pick
  one with **Preferences: Color Theme**.

## Settings

The defaults work once `smolt` is installed; these are for using a build of your own.

| Setting | Default | |
|---|---|---|
| `smolt.server.path` | `smolt` | The command that runs the language server: a name on the `PATH`, or the full path to `Smolt.Cli.exe`. |
| `smolt.server.args` | `["lsp"]` | Its arguments. |
| `smolt.debugger.path` | (empty) | The command that runs the debug adapter. Empty uses `smolt.server.path`. |
| `smolt.debugger.args` | (unset) | Its arguments. Unset uses `smolt.server.args` with `lsp` changed to `dap`. |

After changing them, or updating the tool, run **Smolt: Restart language server** from the
Command Palette.

## Troubleshooting

- **"The smolt command isn't installed"**: install it as above, then run **Smolt: Restart
  language server**.
- **`spawn EPERM`, or "Access is denied"**: on machines whose policy blocks programs it doesn't
  know, VS Code can't start the `smolt.exe` that the tool installs. The extension notices and
  runs the tool through `dotnet` instead, which is signed, with no settings needed. For `smolt`
  in a terminal on such a machine, see
  [When running smolt is refused](https://smolt-lang.org/docs/installation.html#when-running-smolt-is-refused).
- **Anything else**: the **Smolt** channel in the Output panel shows what the language server
  said. Problems and ideas are welcome as [issues](https://github.com/mattchanner/smolt/issues).

## More

- [Documentation](https://smolt-lang.org/docs/): the language
  reference, the standard library and the tools.
- [VS Code](https://smolt-lang.org/docs/tools/vscode.html): this
  extension in more detail.
- [Changelog](https://github.com/mattchanner/smolt/blob/main/CHANGELOG.md).
