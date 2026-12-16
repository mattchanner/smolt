# The command line

[Documentation](../README.md) > Tools

The `smolt` command does everything that doesn't need an editor. [Installation](../installation.md)
says how to build it and put it on your `PATH`.

```text
smolt
    start the REPL
smolt script.smolt [args]
    run a script; it reads the arguments
    as Env.args
smolt test [--json] script.smolt [test...]
    run the script's test functions, or
    those named; --json reports each as a
    line of JSON, for editors
smolt fmt [--check] path
    format scripts, or the .smolt files in
    a folder; --check lists those not
    formatted and changes nothing
smolt lsp
    run the language server, for editors,
    over stdin and stdout
smolt dap
    run the debug adapter, for editors,
    over stdin and stdout
smolt --version
    show the version
smolt --help
    show this message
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
| any | The script called `Env.exit(code)`: `Env.exit(1)` reports a failure of the script's own. |

A runtime error inside a function is followed by the calls that led to it, innermost first, so
you can see how the script got there:

```text
Undefined variable 'missing'.
[line 2]
  in half (line 2)
  in main (line 5)
  in script (line 7)
```

A function in an imported file shows the file's name (`in area (shapes.smolt line 3)`), and a
run of the same call, as in a recursion that went too deep, is shown once with a count
(`... 39 more times`). An error at the top level of the script has no trace: its line says it all.

Scripts use the `.smolt` extension. `.lox` files from before the language was renamed still run.

On Linux and macOS, a script whose first line is `#!/usr/bin/env smolt` runs on its own once it
is marked executable: `chmod +x tidy.smolt`, then `./tidy.smolt`.

Scripts run by `smolt` may import .NET namespaces (`import dotnet "System.Text" as text`; see
[Imports and modules](../reference/modules.md#net-namespaces)): the command runs your own scripts,
so it allows what an application embedding Smolt has to opt in to. So do `smolt test`, the REPL
and the debug adapter.

## The REPL

The REPL starts with a small fish and how to quit. Each entry runs as soon as it is complete, so
`1 + 2` runs at the first Enter. An entry left open, such as `fun double(n) {`, a list still
waiting for its `]` or a line ending in `+`, carries on at a `...` prompt until it is complete. An
empty line runs whatever has been typed. Because a line ending in `}` is complete, an `else` goes
on the same line as the `}` before it.

An expression typed on its own shows its value, as in Python or Node: `1 + 2` shows `3`,
`names.count` the count, and a string shows in quotes. Declarations and `print` work as in a
script, and a value of `nil` shows nothing, so a call that gives nothing stays quiet. `help(x)`
describes anything, and `dir(x)` lists what can follow `x.`.

## Tests

`smolt test script.smolt` runs the script's tests: each function whose name starts with `test`
and that takes no arguments, in the order they are written. The script runs again before each
test, so every test starts from fresh globals. A test passes when it ends without an error, so
`assert` is the usual way to check something. A failed test shows its error and what it printed,
and the exit code is `1` when any test failed.

```js
fun add(a, b) {
    return a + b
}

fun testAdds() {
    assert(add(1, 2) == 3)
}

fun testAddsNegatives() {
    assert(add(1, -1) == 0, "should be 0")
}
```

Name tests after the script to run only those, still in the order they are written:
`smolt test maths.smolt testAdds`. Naming a test the script doesn't have is an error (exit code
`64`). Tests read an empty input, so a test that calls `input()` gets `nil` rather than waiting.

`--json` is for editors and other tools: instead of text, each line is one JSON object, whose
`event` is `started` (with the `test`), `passed` (the `test`, its `duration` in milliseconds and
the `output` it printed), `failed` (those, and the error's `message`, `line`, `column` and
`file`, which is `null` for the script itself), or `error` (the script doesn't compile: the
`message`, `line` and `column`). The [VS Code extension](vscode.md) uses it.

`smolt test` and `smolt script.smolt` give scripts the standard built-ins only. A script written
for an application that embeds Smolt uses names only that application gives it, so the
`smolt-host.json` such an application may write beside its scripts helps the editor, not these:
the application runs those scripts' tests itself (see
[Running a script's tests](../embedding.md#running-a-scripts-tests)).

## Formatting

`smolt fmt` lays scripts out in Smolt's one style, in place. Give it files, folders, or both;
`smolt fmt --check` changes nothing and fails a build when a script isn't formatted. See
[Formatting](formatting.md).

## For editors

`smolt lsp` and `smolt dap` are the language server and the debug adapter. They talk to an
editor over standard input and output, so you don't run them yourself. See [VS Code](vscode.md)
and [Other editors](other-editors.md).
