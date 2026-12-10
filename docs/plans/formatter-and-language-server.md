# A formatter and a language server

Status: built on `feature/formatter-and-lsp`, one commit per step.

Two additions that reuse what the library already has. The formatter gives every script the
same layout, in the editor, from the command line and in any other editor. The language server
puts the library's tooling (completion, hover, signature help, definitions, references, rename,
the outline, Problems and quick fixes) behind the Language Server Protocol, so VS Code and any
other editor that speaks it can edit Smolt as well as the Smolt editor does.

Each step adds tests, documents what it adds in the README and CLAUDE.md, and leaves the
existing behaviour of the CLI and the editor as it was.

## 1. The formatter

`Smolt.Tooling.Formatter.Format(source)` returns the script laid out in the house style.

Decision: format from the tokens, keeping the author's line breaks, rather than printing the
syntax tree afresh. Printing the tree would have to decide where every line breaks, and would
lose blank lines and comments unless each were carried through the tree. Working from the
tokens keeps every comment, keeps the lines the author chose, and can't change what the script
means: the formatter scans its own result and gives back the original unchanged if the tokens
differ.

What it changes:

- Indentation: four spaces for each bracket still open from an earlier line. Brackets opened on
  one line and closed on one line count once, so `foo({` and `})` indent the lines between them
  one level. A statement on the line after `if (...)`, `while (...)`, `for (...)` or `else`
  with no brace is indented one more level, as is a line that starts with `.`, `?.` or `|>`, or
  follows a line ending in an operator.
- Spaces: one around binary operators, `=`, `=>` and the ternary's `?` and `:`; one after `,`,
  after a map key's or type hint's `:` and after keywords; none inside `()` and `[]`, before
  `,`, `.` and `(` in a call, or after a unary operator or `...`. One inside `{ }` that holds
  something, none in `{}`.
- Lines: no trailing spaces, at most one blank line in a row, none at the start or the end of a
  block, and one line break at the end of the file. Line endings stay as the file has them.

What it keeps: strings exactly as written, including what is inside `${...}`; the space before a
comment at the end of a line, so comments lined up in a column stay lined up; extra spaces after
a comma when the line above or below is laid out as a table too; and a script with syntax
errors, which it returns unchanged.

## 2. Formatting from the command line

`smolt fmt file.smolt ...` formats files in place; given a folder, every `.smolt` file below it.
`smolt fmt --check` changes nothing and lists the files that aren't formatted, exiting 1 if
there are any, for a CI step.

## 3. Formatting in the editor

Edit > Format document (Shift+Alt+F) formats the script in one undoable step, keeping the caret
on the same token. A preference, Format on save, off by default, formats before each save.

## 4. The language server

A new project, `Smolt.LanguageServer`, a library the CLI runs as `smolt lsp`, so there is one
program to install. It speaks LSP over standard input and output.

Decision: write the JSON-RPC framing by hand with `System.Text.Json` rather than take a
dependency such as OmniSharp's server. The base protocol is a `Content-Length` header and a JSON
body; the server needs a dozen methods; and the library has no other dependencies.

This step covers the transport, `initialize`, `shutdown` and `exit`, full-text document sync
(`didOpen`, `didChange`, `didClose`), and Problems: after each change the server analyses the
document and sends `publishDiagnostics` with the syntax, import and name problems the editor
shows. Lines and columns are converted between LSP's zero-based UTF-16 positions and Smolt's
one-based ones in one place.

## 5. Language server features

`textDocument/completion`, `hover`, `signatureHelp`, `definition`, `references`, `rename`
(with `prepareRename`), `documentSymbol` from the outline, `foldingRange`, `formatting` from
step 1, and `codeAction` for the quick fixes `GetFixes` offers. Imports are followed through one
shared `ImportedFiles` that reads open documents from the server's memory and the rest from
disk.

## 6. A VS Code extension

`editors/vscode/`: a TextMate grammar for syntax colouring, a language configuration (comments,
brackets, auto-closing pairs, indentation), and a client that starts `smolt lsp`, with a
setting for the path to `smolt`. It is built with `npm run compile` and packaged with `vsce`;
it isn't published.

## 7. Documentation

The README gains "Formatting" and "Other editors" sections, the editor section lists Format
document, and CLAUDE.md describes the formatter and the server.
