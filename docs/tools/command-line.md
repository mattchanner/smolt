# The command line

[Documentation](../README.md) > Tools

The `smolt` command does everything that doesn't need an editor. [Installation](../installation.md)
says how to build it and put it on your `PATH`.

```text
smolt                      start the REPL
smolt script.smolt [args]  run a script; it reads the arguments as Env.args
smolt test script.smolt    run the script's test functions
smolt fmt [--check] path   format scripts, or the .smolt files in a folder;
                           --check lists those not formatted and changes nothing
smolt lsp                  run the language server, for editors, over stdin and stdout
smolt dap                  run the debug adapter, for editors, over stdin and stdout
smolt --help               show this message
```

## Running a script

`smolt script.smolt` runs the script. Anything after its name is passed to it as the list
`Env.args`, so `smolt report.smolt march.csv` gives the script `["march.csv"]`. Relative paths in
`File`, `Dir` and imports start from the script's folder, wherever it is run from.

The exit code says how it went, so scripts can be used from build tools and other scripts:

| Code | Meaning |
|---|---|
| `0` | The script ran to the end. |
| `65` | A syntax or scope error: nothing ran. Every such error in the script is listed. |
| `70` | A runtime error stopped the script. The message says what and on which line. |

Scripts use the `.smolt` extension. `.lox` files from before the language was renamed still run.

## The REPL

The REPL starts with a small fish and how to quit. Each entry runs as soon as it is complete, so
`1 + 2` runs at the first Enter. An entry left open, such as `fun double(n) {`, a list still
waiting for its `]` or a line ending in `+`, carries on at a `...` prompt until it is complete. An
empty line runs whatever has been typed. Because a line ending in `}` is complete, an `else` goes
on the same line as the `}` before it.

An expression typed on its own shows its value, as in Python or Node: `1 + 2` shows `3`,
`names.count()` the count, and a string shows in quotes. Declarations and `print` work as in a
script, and a value of `nil` shows nothing, so a call that gives nothing stays quiet. `help(x)`
describes anything, and `dir(x)` lists what can follow `x.`.

## Tests

`smolt test script.smolt` runs the script's tests: each function whose name starts with `test`
and that takes no arguments, in the order they are written. The script runs again before each
test, so every test starts from fresh globals. A test passes when it ends without an error, so
`assert` is the usual way to check something. A failed test shows its error and what it printed,
and the exit code is `1` when any test failed.

```js
fun add(a, b) { return a + b }

fun testAdds() { assert(add(1, 2) == 3) }
fun testAddsNegatives() { assert(add(1, -1) == 0, "1 + -1 should be 0") }
```

## Formatting

`smolt fmt` lays scripts out in Smolt's one style, in place. Give it files, folders, or both;
`smolt fmt --check` changes nothing and fails a build when a script isn't formatted. See
[Formatting](formatting.md).

## For editors

`smolt lsp` and `smolt dap` are the language server and the debug adapter. They talk to an
editor over standard input and output, so you don't run them yourself. See [VS Code](vscode.md)
and [Other editors](other-editors.md).
