# Errors

[Documentation](../README.md) > Language reference

Mistakes are reported with a line number, and the parser keeps going after one, so a single run lists every syntax error in the script. Runtime errors such as calling a function with the wrong number of arguments, adding a number to `nil` or indexing past the end of a list stop the script with a message saying what went wrong and where.

`throw` raises an error with any value, and `try ... catch` handles it. Runtime errors are caught too, with their message as the value:

```js
fun parse(text) {
    let n = num(text)
    if (n == nil) {
        throw "not a number: ${text}"
    }
    return n
}

try {
    print(parse("12") + parse("abc"))
} catch (problem) {
    print(problem) // not a number: abc
}
```

A `finally` block, after the `catch` or in place of it, runs however the `try` ends: normally, through `return`, `break` or `continue`, or with an error, which carries on after it. Use it for clean-up that must happen either way:

```js
fun report(path) {
    File.write("report.lock", "busy")
    try {
        return build(path)
    } finally {
        File.delete("report.lock")
    }
}
```

A `return` inside `finally` replaces the result, and an error. Stopping a script doesn't run `finally` blocks, so it stops at once.

## using

`using (let name = value) { ... }` runs the block, then disposes of the value however the block ends, as `finally` would. The value is a .NET object that can be disposed, such as a file stream from [`import dotnet`](modules.md#net-namespaces), an instance whose class has a `dispose()` method, or `nil`, which is ignored; anything else is an error before the block runs. The name belongs to the block.

```js
import dotnet "System.IO" as io

let path = Path.full("data.csv")
using (let reader = io.StreamReader(path)) {
    print(reader.readLine())
}
// the file is closed here
```

The value the name held at the start is the one disposed of. A .NET object is disposed of even when the script is stopped; an instance's `dispose()` isn't, as no script code runs after a stop. `using` is a keyword only there, so a variable may still be called `using`.

Deep recursion gives a "Stack overflow." error rather than crashing, and Smolt runs on a thread with a large stack, so recursion several thousand calls deep works.
