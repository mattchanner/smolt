# Design notes

[Documentation](README.md)

- **Lines end statements.** Semicolons are optional, as in Kotlin, Swift and Go, so short scripts read cleanly. The rule for where a line carries on is kept small: inside brackets, after an operator, or before an operator that can't start a statement.
- **Familiar over clever.** The syntax is C-like, so anyone who has written JavaScript, C# or Java can read it straight away. Keywords were changed where the book's choices were less common: `let` rather than `var`, `self` rather than `this`, `base` rather than `super`.
- **One way to do common things, with built-in methods rather than global functions.** Values carry their own methods (`list.map`, `s.upper()`), and the editor can offer them after a `.`. The pipeline operator covers chains of standalone functions.
- **Values don't change behind your back.** Numbers, strings, booleans and `nil` are immutable. Lists, sets, maps and instances are shared by reference, and methods say clearly whether they change the receiver (`sort`, `reverse`, `add`) or return something new (`map`, `filter`, `union`).
- **Forgiving where it's harmless, strict where it isn't.** A missing map key reads as `nil` and `+` turns values into text for you. An out-of-range list index, the wrong number of arguments or a type mismatch is an error straight away.
- **No exceptions for control flow.** `break`, `continue` and `return` are passed back as ordinary values through the interpreter. Only errors, including the script's own `throw`, use .NET exceptions, which keeps loops and calls fast.
- **Fast enough for real scripts.** The resolver works out where each local variable lives before the script runs, so a lookup is an array index rather than a search by name. Globals are found once and cached.
- **Built for an editor.** The parser is designed for code that is half typed. It reports a missing `)` or `]` and carries on as if it were there; it guesses where an unclosed `{` should end from the indentation; and it keeps half-written functions and classes. That lets completion, the outline and error underlines keep working while you type. Type inference is a best guess that follows initializers, constructor calls, `self` and return values, so the editor can offer `shape.` members without the language having type annotations.
