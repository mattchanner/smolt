# Other editors: the language server and debug adapter

[Documentation](../README.md) > Tools

`smolt lsp` is a language server: it speaks the Language Server Protocol over standard input and output, so any editor that supports LSP can check Smolt scripts as you type. Point the editor's LSP client at `smolt lsp` for `.smolt` files. It offers what the Smolt editor does:

- Problems as you type: syntax and scope errors, names that aren't declared, imports that can't be found.
- Completion (after `.` too), hover with documentation, and signature help.
- Go to definition (into imported files), find references, and rename, which says why when a name can't be renamed.
- The outline (document symbols), folding, formatting as `smolt fmt` does, and the quick fixes as code actions.
- Inlay hints: the type a `let` holds when its value doesn't make it plain, and parameter names before literal arguments.
- `smolt/tests`, a request of Smolt's own: given a `textDocument` `uri`, it answers with the tests `smolt test` would run in that file, open or not, as `{ name, range }`, for a test explorer.

Imported files that are open with unsaved changes are read as they are in the editor. When an imported file changes, in the editor or on disk, the problems of the open scripts that import it are published again; for changes on disk, the client must send `workspace/didChangeWatchedFiles` for `.smolt` files.

`smolt dap` is a debug adapter: it speaks the Debug Adapter Protocol over standard input and output, so an editor that supports DAP can debug Smolt scripts with the same debugger as the Smolt editor. It runs one script (`program`, with `args` it reads as `Env.args`), sends its output to the editor, and gives the same exit code as `smolt script.smolt`. It offers:

- Breakpoints, in the script and in files it imports. A breakpoint where no statement starts, such as on a blank line or a comment, moves to the next line that has one.
- Continue, step over, step into, step out and pause.
- Exception breakpoints: the filters `uncaught` (on by default) and `all` stop where an error happens, before anything unwinds, with the reason `exception`; `exceptionInfo` gives the error's message.
- The call stack, each call's locals, the globals, and what lists, sets, maps and instances hold.
- Hover and watch for a variable and its fields and list items, such as `order.customer.name` or `rows[0]`. Other expressions aren't evaluated.

The script reads an empty input, because standard input carries the protocol.

To run the script's tests instead, add `tests` to the launch: the names of the tests to run, or an empty list for all of them. Each test runs as `smolt test` runs it, with the breakpoints, and the adapter sends a `smoltTest` event as each starts and ends: `test`, `state` (`started`, `passed` or `failed`), `duration`, and for a failure the error's `message`, `line`, `column` and `file`. The exit code is `1` when any failed. A name the script has no test for fails the launch.

For VS Code, the Smolt extension sets both up: see [VS Code](vscode.md). Both come with the
`smolt` command, so an editor that can run one can run the other. See
[Installation](../installation.md) for building it.
