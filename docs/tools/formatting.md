# Formatting

[Documentation](../README.md) > Tools

Smolt has one layout, which the formatter applies:

- Four spaces for each level: inside `{ }`, `( )` and `[ ]` left open at the end of a line (brackets opened together, as in `run({`, count once), for a statement on the line after `if (...)`, `while (...)`, `for (...)` or `else` without braces, and for a line that carries on an expression, after an operator or starting with `.`, `?.`, `|>`, `and`, `or`, `??`, or a ternary's `?` or `:`.
- One space around binary operators, `=`, `=>` and the ternary's `?` and `:`, after commas, after a map key's or type hint's `:`, and after keywords (`if (x)`); none inside `( )` and `[ ]`, before `(` in a call, or after `-`, `!` or `...` in front of a value. `{ a: 1 }` has spaces inside, `{}` none.
- No spaces at the ends of lines, at most one blank line in a row and none just inside a bracket, and one line break at the end of the file.

It keeps your line breaks, your comments and the spaces before a comment at the end of a line, strings exactly as written, and columns lined up after commas, as in a table of rows. A script with syntax errors is left as it is. It works from the tokens and checks that the result has the same ones, so formatting can't change what a script does.

In the editor, Edit > Format document (Shift+Alt+F) formats the open script, and Format on save in Preferences formats each script as it is saved. `smolt fmt` formats scripts in place: name files, folders (every `.smolt` file below them, leaving out `bin`, `obj`, `node_modules` and hidden folders), or both. `smolt fmt --check` changes nothing and lists the scripts that aren't formatted, exiting with `1` if there are any, for a build step. A script with syntax errors is reported and left alone, and the exit code is then `65`.

`Smolt.Tooling.Formatter.Format(source)` formats a script from .NET, and `TryFormat` gives `null` instead when it can't.
