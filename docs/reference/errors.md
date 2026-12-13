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

Deep recursion gives a "Stack overflow." error rather than crashing, and Smolt runs on a thread with a large stack, so recursion several thousand calls deep works.
