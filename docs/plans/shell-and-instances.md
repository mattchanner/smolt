# Scripts in the shell, and better instances

Status: built on `feature/shell-and-instances`, one commit per step.

Smolt's core language is in place. What holds it back as a script language run from a terminal
or CI is the shell around it: a script can't be run directly, can't choose its exit code, can't
run another program and can't read piped input in one go. And instances of Smolt classes print
as `Account instance`, compare by identity, and have no private state, so a setter can be
walked round by writing the field it guards.

Each step adds tests, documents what it adds (the reference page, `standard-library.md`,
`tour.md` for headline features, the command line page), adds a file to `samples/features/`,
notes the change under **Unreleased** in `CHANGELOG.md`, and keeps CLAUDE.md, the editor's
tooling and the VS Code grammar in step.

## Part 1: the shell

### 1. A `#!` line

`#!/usr/bin/env smolt` as the first line of a file, so a script marked executable runs on its
own on Linux and macOS. Today it is a syntax error ("Unexpected character '#'").

Decision: the scanner skips a first line starting `#!` and records it as a comment
(`AnalysisResult.Comments`), so the formatter keeps it as written and nothing else needs to know.
It is never documentation, even directly above a function. A `#!` anywhere else is still an
error.

### 2. Exit codes

`Env.exit(code = 0)` ends the script at once with that exit code. Like a stop it can't be
caught, and `finally` blocks don't run; output already written is kept.

Decision: a `ScriptExit` error (a `RuntimeError` carrying the code) that sets the interpreter's
`stopped`, so no catch or finally runs it. `SmoltLang.ExitCode` (null unless the script called
`Env.exit`) records it and no diagnostic is reported. The CLI returns it; the debug adapter
sends it in `exited`; the REPL ends with it. In a host's `Call`/`Evaluate` it is a
`ScriptException` ("The script exited with code 3."). Codes outside 0-255 are an error, since
shells only keep the low byte.

### 3. The environment and standard input

- `Env.set(name, value)` sets an environment variable for the rest of the script and for the
  programs it runs; `nil` removes it.
- `Env.stdin()` reads the rest of standard input as one string, and `Env.stdinLines()` as a list
  of lines (without their line breaks), so `cat data.csv | smolt report.smolt` works. Both read
  `SmoltLang.Input`, as `input()` does.

### 4. Running programs

A `Shell` module (`StandardLibrary/ShellModule.cs`):

- `Shell.run(program, args = [], options = {})` starts a program directly (no shell, so arguments
  need no quoting) and waits for it.
- `Shell.sh(command, options = {})` runs a command line through the system's shell (`cmd /c` on
  Windows, `/bin/sh -c` elsewhere), for pipes and redirection.

Both return a `ShellResult`: `code`, `output` and `errors` (the text written to standard output
and standard error) and `ok` (code 0). A non-zero code is not an error: scripts check `ok`.
Options: `cwd` (relative to the script's folder, like `File` paths), `input` (text written to
the program's standard input), `env` (a map of variables to add, `nil` to remove), `timeout`
(seconds; the program is killed and it is an error) and `echo` (true: print each line of output
as it arrives, as well as capturing it, for long builds).

Decisions: a program that can't be started is an error naming it. Stopping the script kills
the program and everything it started. `Shell` is not in `Builtins.Safe`, so the playground and
hosts that use the safe list don't have it; hosts that give scripts everything do, as they
have `File`.

## Part 2: instances

### 5. `toString()`

When a class has a `toString()` method (its own or inherited), `print`, `str`, interpolation,
`+` with a string and collections' printed forms use it. Today they print `Account instance`.

Decision: it must return a string ("Odd.toString() must return a string, not number."), and one
with a required parameter isn't used. An error in it is an error like any other, at its own
line and with the call that printed the instance in its stack trace. The debugger's Variables panel and
`help` keep showing fields, not `toString()`, since running script code while paused is not
safe.

### 6. Private members

A field or method whose name starts with `_` (other than `_` itself) can only be used inside
the class that declares it and its subclasses, on any instance of them: `ada._balance = -5`
outside `Account` is an error ("'_balance' is private to Account."). This is the rule modules
already have for their names, so there is no new syntax.

Decision: the resolver records the class each `a.b` sits inside (`GetExpr`/`SetExpr`), and at
run time a private name is allowed when that class is the instance's class or one of its
superclasses. Maps are unaffected (`m._x` is a key). The editor reports the same error where the
receiver's class is known, and leaves private members out of completion outside the class.
`dir()` and `help()` leave them out too. This breaks scripts that reach into another class's
`_` fields: CHANGELOG lists it under breaking changes.

### 7. Equality

A class with `equals(other)` is compared with it by `==` and `!=`, and a class with `equals`
must have `hash()` for its instances to be set items or map keys ("Account has equals() but no
hash(), so it can't be a set item or map key."). Today instances compare by identity, so a set
of `Point(1, 2)` and `Point(1, 2)` holds both.

## Part 3: smaller additions

### 8. `const`

`const rate = 0.2`: a variable that can't be assigned again. The resolver reports any
assignment, compound assignment or `++`/`--` to it as an error before the script runs, so it
costs nothing at run time. Allowed wherever `let` is, including destructuring and
`for (const x in xs)`. `const` becomes a keyword (the VS Code grammar, the editor's highlighting
and completion).

### 9. Fields declared in the class body

`class Account { balance = 0 ... }`, so a class's shape is written in one place and tooling
needn't find fields in `init`. Also `name: hint` and `name: hint = value`. The values are worked
out for each new instance, the superclass's fields first, before `init` runs. No static fields:
a static getter covers a class's value.
