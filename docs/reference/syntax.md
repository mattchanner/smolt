# Syntax

[Documentation](../README.md) > Language reference

## Statements and semicolons

A statement ends at the end of its line, so `;` is optional. It is only needed to put two statements on one line:

```
let price = 12
let tax = price * 0.2; print(tax)
```

A statement carries on to the next line when:

- the line is inside `( )` or `[ ]`, as in a call whose arguments are spread over several lines;
- the line ends with an operator, `,` or `=`;
- the next line starts with an operator that can't start a statement, such as `.`, `|>`, `+`, `*`, `??`, `?`, `:`, `and` or `or`.

A line that starts with `(`, `[`, `-`, `++` or `--` starts a new statement, because each of those can also start one. So `total` followed by a line `(a + b) |> show` is two statements, not a call, and `let a = b` followed by `-c` is not a subtraction. Write the operator at the end of the first line to carry on: `let a = b -` then `c`.

A `return` takes a value only if it starts on the same line, so `return` on a line of its own returns `nil`.

An `else` ends the statement before it too, so a short `if` and its `else` fit on one line: `if (n < 0) sign = -1 else sign = 1`.

## Keywords

These words are reserved and can't name a variable, function or class:

`and`, `base`, `break`, `catch`, `class`, `const`, `continue`, `else`, `false`, `finally`, `for`, `fun`, `if`, `import`, `in`, `is`, `let`, `match`, `nil`, `or`, `return`, `self`, `static`, `throw`, `true`, `try`, `while`, `yield`.

Some other words mean something only where they appear, and are ordinary names everywhere else, so a script that already uses one as a name keeps working: `as` and `dotnet` in an import, `data` before `class`, `enum` and `trait` before a name and `{`, `with` after a class's name, `set` before a setter's name in a class, and `using` before `(` and `let`. `print`, `lambda` and the built-in functions are ordinary names too, which a script may shadow.

## Comments

`//` starts a comment that runs to the end of the line. `/*` starts one that runs to the next
`*/`, over several lines if need be; block comments don't nest, and one left open is an error.

The `//` lines, or a `/* ... */` comment, directly above a function, class, method or `let`
holding a lambda are its documentation (a `*` starting each line of a block comment is left
out): `help(name)` prints them, and VS Code and the Smolt editor show them on hover and
in completion. See [help and dir](standard-library.md#built-ins).

```js
// Adds a and b; b is 1 if not given.
fun add(a, b = 1) {
    return a + b
}
```

## Files

Scripts are UTF-8 text files ending in `.smolt`. `.lox` files, from before the language was
renamed, open and run too.

A script's first line may start with `#!`, so a script marked executable runs on its own on
Linux and macOS. Smolt skips the line, and the formatter keeps it. Anywhere else, `#!` is an
error.

```js
#!/usr/bin/env smolt
print("Hello from the shell")
```

