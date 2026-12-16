# Getting started

[Documentation](README.md)

This page assumes the `smolt` command is installed; see [Installation](installation.md). Without
it, put `dotnet run --project dotnet/src/Smolt.Cli --` in place of `smolt`.

Or try the scripts here first in [the playground](https://smolt-lang.org/play/), which runs
Smolt in your browser with nothing to install: the same checks, completion and help as you type
as VS Code, a Run button, and a Share button that puts the script in a link. Scripts there
can't use files, the web, .NET namespaces or `input()`, and stop after 10 seconds.

## Your first script

Make a file called `hello.smolt`:

```js
let name = "world"
print("Hello, ${name}!")
```

and run it:

```bash
smolt hello.smolt
```

`print` writes its values and a new line. `let` declares a variable, and `${...}` puts a value into a
string. Statements end at the end of the line, so there are no semicolons to type.

## Something more useful

Scripts are good at small jobs: reading a file, working something out, and printing the answer.
This one counts the words in a file and lists the most common:

```js
// words.smolt: the five most common words
// in a file.
let path = Env.args.count > 0
    ? Env.args[0]
    : "words.smolt"

let counts = Map()
let text = File.read(path).lower()
for (let word in text.split(" ")) {
    let clean = word.trim()
    if (clean == "") continue
    counts[clean] = counts.get(clean, 0) + 1
}

let top = counts.entries()
    .sort((a, b) => b[1] - a[1])
    .slice(0, 5)
for (let [word, count] in top) {
    print("${word.padEnd(12)} ${count}")
}
```

```bash
smolt words.smolt notes.txt
```

The arguments after the script's name are `Env.args`. `File` reads and writes files, with paths
starting from the script's folder. When something goes wrong, the error says where:

```text
Can't read 'notes.txt': Could not find
file '/home/you/notes.txt'.
[line 8]
```

`smolt` exits with `65` when a script has a syntax error, so nothing ran, and `70` when it
stopped with a runtime error, so build tools can tell.

## Trying things out in the REPL

`smolt` on its own starts the REPL. An expression shows its value, and what you declare stays
for the next entry:

```text
> let prices = [3.5, 4, 12]
> prices.map(p => p * 2)
[7, 8, 24]
> help(prices)
```

`help(x)` describes anything, with its methods, and `dir(x)` lists what you can write after
`x.`.

## Working in VS Code

Open the folder in VS Code with the Smolt extension installed (see
[Installation](installation.md#vs-code)):

- Mistakes are underlined as you type, with quick fixes for names that are close to one in
  scope.
- Completion offers what a value has after a `.`, and hover shows documentation.
- F12 goes to a definition, Shift+F12 finds references, and F2 renames.
- Shift+Alt+F formats the script.
- Click left of a line number to set a breakpoint and press F5 to debug the open script: step
  through it, and see its variables and call stack.

See [VS Code](tools/vscode.md) for more.

## Testing a script

A function whose name starts with `test` is a test. `smolt test` runs each one with fresh
globals, and a test passes when it ends without an error:

```js
fun add(a, b) {
    return a + b
}

fun testAdds() {
    assert(add(1, 2) == 3)
}

fun testAddsNegatives() {
    assert(add(1, -1) == 0, "1 + -1 is 0")
}
```

```bash
smolt test maths.smolt
```

## Where next

- [A tour of the language](tour.md) shows everything Smolt has, briefly.
- The [samples](../samples/README.md) are larger programs that do a real job: a spending report
  from a CSV export, a rota planner, a project schedule, a maze, a weather forecast over HTTP.
- [Embedding Smolt in an application](embedding.md) is for running scripts from .NET.
