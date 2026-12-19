---
name: writing-smolt
description: Write, fix, test and explain Smolt scripts (.smolt files). Use when the user asks for a Smolt script, edits a .smolt file, asks how to do something in Smolt, or a host application's rules, mods or pipeline steps are written in Smolt.
---

# Writing Smolt

Smolt is a small, dynamically typed scripting language for .NET with C-like syntax. It is not
JavaScript, Lox or C#, though it looks like them, and guessing from those languages gives code
that doesn't parse. Before writing more than a line or two, read the cheat sheet:
https://smolt-lang.org/docs/cheatsheet.md (every docs page is Markdown at
https://smolt-lang.org/docs/<page>.md; the index is https://smolt-lang.org/llms.txt).

## Mistakes to avoid

- `let`/`const`, `fun`, `self`, `base`: not `var`, `function`, `this`, `super`.
- `print(x)` is a function. `print x` is an error.
- Arrow lambdas only: `x => x * 2`, `(a, b) => { return a + b }`. No `function` expressions and
  no `lambda`.
- `**` is power; `^` is an error. Logic is `and`, `or`, `!`.
- `Set([1, 2])` and `Map()` take a list or nothing, not loose arguments.
- `type(true)` is `"boolean"`.
- A list's size is `xs.count`, a string's `s.length`: properties, no `()`.
- `match` arms take one pattern each (no `1 | 2`); a `match` used as a value must have an arm
  that fits or it is an error, so end with `_ =>`.
- A statement ends at the end of its line. Don't start a line with `(`, `[` or `-` meaning to
  continue the line before.
- Numbers are exact decimals: `0.1 + 0.2 == 0.3`. Don't add rounding workarounds.
- Members starting with `_` are private to their class or module.
- Built-ins a host withholds (often `File`, `Http`, `Env`, `Shell`) fail with "'File' isn't
  available to this script." If the script runs inside an application, use what the host gives
  (look for a `smolt-host.json` near the script: it lists the host's globals and types) and
  don't reach for withheld modules.

## Checking your work

When the `smolt` command is available (`dotnet tool install -g Smolt.Cli`), use it rather than
reasoning about whether code works:

- `smolt script.smolt` runs a script. Exit code 65 is a syntax or scope error, 70 a runtime
  error.
- `smolt test script.smolt` runs every top-level `fun test...()` in the file; write tests that
  way, with `assert(condition, "message")`.
- `smolt fmt script.smolt` formats in place; `smolt fmt --check folder` lists files it would
  change. Format what you write.
- `help(value)` and `dir(value)` describe a value from inside a script or the REPL (`smolt`).

Without it, the playground at https://smolt-lang.org/play/ runs code in a browser.

## Style

Four-space indents, `{` on the same line, no semicolons at line ends, double-quoted strings
with `${...}` interpolation, camelCase names, PascalCase classes and enums. A function or
method body goes on its own lines; one-line bodies are for lambdas. Document a declaration with
`//` comments on the lines directly above it.
