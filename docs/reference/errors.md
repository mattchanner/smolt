# Errors

[Documentation](../README.md) > Language reference

Mistakes are reported with a line number, and the parser keeps going after one, so a single run lists every syntax error in the script. Runtime errors such as calling a function with the wrong number of arguments, adding a number to `nil` or indexing past the end of a list stop the script with a message saying what went wrong and where.

`throw` raises an error with any value, and `try ... catch` handles it:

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

## The Error a catch receives

The interpreter's own errors, such as an index past the end of a list or a call to something that isn't a function, are caught as an `Error`. It prints as its message, and joins strings as its message, so `print(e)` and `"failed: ${e}"` read naturally, and it says more:

| | |
|---|---|
| `e.message` | What went wrong: `"List index 5 is out of range (count 1)."` |
| `e.kind` | What sort of error: `"type"` (the wrong type of value), `"name"` (an undefined name), `"member"` (a missing, private or read-only property or method), `"index"`, `"arguments"` (the wrong number), `"assertion"`, `"module"` (a module function failed, such as reading a missing file), `"import"`, `"refused"` (something the host doesn't allow, such as an Http request its policy refuses), or `"error"` for anything else. |
| `e.line`, `e.column` | Where it happened, or `nil` if that isn't known. |
| `e.file` | The full path of the imported file it happened in, or `nil` for the script being run. |
| `e.cause` | The error that led to this one, if it was given one, or `nil`. |
| `e.stack` | The calls it passed out of on its way to the `catch`, innermost first: `["parse (line 3)", "load (line 9)"]`. |

`type(e)` is `"error"` and `e is Error` is true. Check `kind` rather than matching the message, as messages may be reworded:

```js
try {
    total += prices[name]
} catch (e: Error if e.kind == "type") {
    print("no price for ${name}")
}
```

`Error(message)` makes one to throw, `Error(message, kind)` gives it a kind of your own, and `Error(message, cause: e)` keeps the error that led to it; `line` and `column` are those of the `throw`. A value thrown that isn't an `Error`, such as a string, reaches the `catch` as it was thrown. Rethrowing an `Error` keeps where it first happened.

## Errors of your own

A class that inherits from `Error` is an error that can carry more than a message. It has everything in the table above, prints as its message, and `catch (e: Error)` takes it:

```js
class PaymentError < Error {
    init(message, order, cause = nil) {
        base.init(message, "payment", cause)
        self.order = order
    }
}

try {
    throw PaymentError("card refused", 42)
} catch (e: PaymentError) {
    // card refused (order 42)
    print("${e} (order ${e.order})")
}
```

Without an `init`, the class takes `Error`'s: a message, a kind and a cause, all optional. Any other value can be thrown too, but only an `Error` knows where it came from.

## Choosing what to catch

A catch may name the type of error it takes after a `:`, as a [type hint](functions.md) does, and add a condition after `if`. A `try` may have several catches: the first whose type and condition fit the error runs, and when none does, the error carries on as if there were no catch, after any `finally`.

```js
class NetworkError < Error {}
class Timeout < NetworkError {}

try {
    fetchAll()
} catch (e: Timeout) {
    print("too slow, trying again")
} catch (e: NetworkError) {
    print("offline: ${e.message}")
} catch (e: Error if e.kind == "index") {
    print("a list was too short")
}
```

The type may be a class (its subclasses fit too), a trait, an enum, `Error` or another host type, a built-in type such as `string` or `number`, or several joined with `|`. Unlike a parameter's hint, `nil` fits only a type that says `nil`, and a type that names nothing takes nothing, so a misspelt name lets the error through rather than hiding it; the editor underlines it. Use `_` as the name when only the type matters: `catch (_: Timeout) { ... }`. A catch with neither type nor condition takes every error, so it must come last.

## finally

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

Deep recursion gives a "Stack overflow." error rather than crashing, and Smolt runs on a thread with a large stack, so recursion several thousand calls deep works. A list, set or map nested deeper than that gives "The value is nested too deeply to print." (or to compare, write as JSON or pass to .NET), as each level counts as a call; see [Values and types](values.md).
