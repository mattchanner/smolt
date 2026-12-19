# Smolt documentation

Smolt is a small, dynamically typed scripting language for .NET. These pages cover installing
it, writing scripts, the tools that come with it, and running scripts inside your own
application. To try it first, with nothing to install,
[write and run Smolt in your browser](https://smolt-lang.org/play/).

## Start here

- [Installation](installation.md): build the `smolt` command, the VS Code extension and the
  library.
- [Getting started](getting-started.md): your first script, running it, the REPL, and working
  in VS Code.
- [A tour of the language](tour.md): everything Smolt has, one short example at a time.
- [Cheat sheet](cheatsheet.md): the language, its built-ins and embedding on one page, for a
  quick reminder or for a language model to read first.

## Language reference

- [Syntax](reference/syntax.md): statements, line breaks, semicolons and comments.
- [Values and types](reference/values.md): numbers, strings, booleans, `nil`, truthiness and
  equality.
- [Variables and scope](reference/variables.md): `let`, assignment and unpacking.
- [Operators](reference/operators.md): precedence, `??`, `?.`, `in` and the pipeline `|>`.
- [Control flow](reference/control-flow.md): `if`, loops and `match`.
- [Functions and lambdas](reference/functions.md): defaults, rest parameters, spreading,
  closures and type hints.
- [Classes](reference/classes.md): fields, inheritance, static methods, getters, setters and iteration.
- [Enums](reference/enums.md): sets of named values, and matching them.
- [Lists, sets and maps](reference/collections.md).
- [Errors](reference/errors.md): `throw`, `try`, `catch` and `finally`.
- [Imports and modules](reference/modules.md): splitting scripts into files, and modules
  written in .NET.
- [The standard library](reference/standard-library.md): `Math`, `File`, `Json`, `Date`, `Http`,
  `OAuth` and the rest.

## Tools

- [The command line](tools/command-line.md): running scripts, the REPL, tests and exit codes.
- [VS Code](tools/vscode.md): checks as you type, completion, formatting and debugging.
- [Formatting](tools/formatting.md): the one layout `smolt fmt` gives every script.
- [Other editors](tools/other-editors.md): the language server and debug adapter for any editor
  that speaks LSP and DAP.
- [The Smolt editor](tools/smolt-editor.md): the desktop editor that comes with Smolt.
- [AI assistants](tools/ai-assistants.md): the docs as Markdown and `llms.txt`, and skills that
  teach an assistant to write and embed Smolt.

## Using Smolt from .NET

- [Embedding Smolt in an application](embedding.md): give scripts your objects, call the
  functions they define, decide what they may touch, and stop them when they run too long.
- [Security](security.md): what a script can reach, a locked-down setup, and why the objects
  you give scripts are part of the sandbox.
- [Performance](performance.md): Smolt measured against Jint, the JavaScript interpreter for
  .NET, on the same work, and what each is faster at.
- [A showcase: rules your users write](showcase.md): a web service whose shops write their own
  rules as scripts, check them before they go live, and edit them in a browser.

## About Smolt

- [Design notes](design.md): the choices behind the language.
- [Working on Smolt](contributing.md): the repository's layout, building and testing.
- [Plans](plans/): the plans that recent features were built from.
