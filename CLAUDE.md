# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Smolt is a small scripting language with a tree-walking interpreter, written in C# (.NET 10). It began as Lox from *Crafting Interpreters* (jlox) and keeps that structure, but has grown its own syntax and library. Scripts use `.smolt`; the editor and CLI still open `.lox` files. Projects in `Smolt.sln` (shared settings in `Directory.Build.props`):

- `Smolt/` — the language: scanner, parser, resolver, interpreter, plus a CLI/REPL.
- `SmoltEditor/` — Avalonia 12 desktop editor (AvaloniaEdit, CommunityToolkit.Mvvm): tabs, live error underlines, Outline and Variables panels either side of the script, Output and Problems panels, run/stop.
- `Smolt.Tests/` — xUnit (v2) tests that run Smolt source end to end through `SmoltRunner`.
- `SmoltEditor.Tests/` — xUnit v3 + Avalonia.Headless tests for the view model and main window.
- `benchmarks/` — `.smolt` scripts that print their own timings.

## Commands

```bash
dotnet build Smolt.sln
dotnet test Smolt.sln
dotnet test Smolt.Tests --filter "FullyQualifiedName~Base_calls"     # a single test
dotnet run --project Smolt -- path/to/script.smolt                     # run a file
dotnet run --project Smolt                                           # REPL: input runs at each empty line
dotnet run --project SmoltEditor -- optional/file.smolt                # the editor
dotnet run -c Release --project Smolt -- benchmarks/fib.smolt          # benchmark (always Release)
```

If a build fails with MSB3021/MSB3027 "file is locked by SmoltEditor", the editor is running. Close it, or build elsewhere with `--artifacts-path .artifacts` (gitignored). Don't use the temp folder for that: executables there are blocked from running.

`MainWindowTests` saves a rendered screenshot, `main-window.png`, to `SMOLT_SCREENSHOT_DIR` (or the test bin folder). Read it to check UI changes visually.

CLI exit codes: `65` for syntax or scope errors, `70` for runtime errors, `64` for bad usage.

## Differences from the book's Lox

Keywords are renamed in the scanner, but the `TokenType` names were kept: `let` → `VAR`, `self` → `THIS`, `base` → `SUPER`. Code that looks up these names as strings (Resolver scopes, `SmoltFunction.Bind`, `Interpreter.VisitSuper`) must use `self`/`base`.

Extensions:
- `break`/`continue`.
- Lambdas: arrow functions `(a, b) => a + b` (the expression is returned), `x => x * 2`, `() => 1` and `(x) => { ...; return ...; }`, plus the older `lambda (a, b) { ... }`. The parser spots an arrow by looking ahead for `(` names `)` `=>` (`Parser.IsArrowAhead`), so `(x)` alone is still a grouping. An expression body is desugared to a `ReturnStmt` inside an ordinary `LambdaExpression`, so nothing after the parser needs to know about arrows.
- Pipelines: `x |> f` is `f(x)` and `x |> f(a)` is `f(x, a)`. `|>` binds looser than `or` and chains left to right. `Parser.Pipe` turns it into an ordinary `CallExpr` (with the `|>` as its paren token when there are no parentheses), so nothing after the parser knows about pipes. Signature help skips the piped parameter when a `|>` comes just before the callee. An arrow lambda on the right needs parentheses, or its body takes the rest of the chain.
- Lists `[1, 2]`, with `+` to concatenate or append. Indexing (`IndexExpr`/`IndexSetExpr`) works on lists, maps and strings: `x[i]` reads, `x[i] = v` writes (not strings), and `x[i]++`/`--` evaluate the target and index once. A list index out of range or not whole is a runtime error; a missing map key reads as `nil`; a string index gives a one-character string.
- String interpolation: `"total: ${a + b}"`. The scanner emits an `INTERPOLATION` token for each piece of text that ends in `${` (its literal is the text) and a `STRING` for the last piece, tracking brace depth so `}` inside the code doesn't end it; nested strings with their own `${}` work. `Parser.Interpolation` desugars to a `+` chain that starts with a string literal, so every piece is converted with `+`'s string rules and nothing after the parser knows about interpolation.
- String escapes `\n \t \r \" \\ \$` (others are a syntax error). Collections print strings quoted and escaped (`SmoltObject.Repr`).
- Standard library (`Smolt/Runtime/Library/`): methods on strings, lists, sets and maps; `Set(...)` and `Map(...)` (printed `Set {1, 2}`, `Map {"a": 1}`, insertion-ordered, compared by content, `set + set` is union and `set - set` difference); the `Random` and `File` modules; and `str`, `num`, `type`, `input`. Sets and maps hash keys by content, so a list changed after being used as a key can't be found again.
- `%` (same precedence as `*`) and `^` (right-associative, binds tighter than `*` but looser than unary minus, so `-2 ^ 2` is `-4`).
- Prefix and postfix `++`/`--`, on variables and list items.
- Compound assignment `+= -= *= /= %=` (`CompoundAssignExpr`, whose `Operator` token has the arithmetic type, `PLUS` for `+=`) on variables, fields and index targets. The object and index are evaluated once, and the arithmetic goes through `Interpreter.Apply`, the same code as `BinaryExpr`.
- `cond ? a : b` (`ConditionalExpr`, right-associative) and `a ?? b` (a `LogicalExpr` that takes the right side only when the left is `nil`). Precedence from loose to tight: assignment, `?:`, `??`, `|>`, `or`.
- `for (let x in xs)` over a list, set, map (its keys) or string (its characters), and `range(end)`, `range(start, end)`, `range(start, end, step)`, which return lists. The collection is copied before the loop starts, so changing it inside the loop is safe. Each pass gets a fresh `Environment`, so closures capture that pass's value.
- Default parameter values `fun f(a, b = 2)` for functions, methods and lambdas (`ParameterDefault` per parameter, null when required, with the source text kept for signatures). A default is evaluated at each call in the function's own scope, so it can use earlier parameters. `ISmoltCallable.MinArity` (defaults to `Arity`) is the count of required parameters, and the arity error says "Expected 1 to 2 arguments" when they differ.
- Destructuring: `let [a, b] = pair;` (`LetPatternStmt`) and `for (let [k, v] in m.entries())`. The list's length must match the pattern.
- `throw value;`, and `try { } catch (e) { }` (the name is optional). `ThrownError` is a `RuntimeError` carrying the thrown value; a built-in runtime error is caught too, with its message as the value. A Stop (cancellation) is never caught.
- Static methods `static origin() { }` and getters `area { return ...; }` (`FunctionStmt.IsStatic`, `IsGetter`; a getter is a method with no parameter list). `SmoltClass` keeps statics in their own table (`FindStatic`, inherited like methods), so `Point.origin` and `p.origin` never find each other, and each gives an error naming the other kind. A static method's `self` is the class it was called on (bound through `SmoltFunction.Bind(SmoltObject)`), and `base.x` inside it reaches the superclass's statics. `Interpreter.Member` turns a bound getter into its value, so reading `c.area`, `base.area` or `c.area += 1` runs it. A field hides a getter of the same name, as it hides a method. In tooling, members with `IsStatic` are offered on the class only and the rest on instances only (`LanguageService.MemberCandidates`); a getter's type is its return type.
- Imports: `import "shapes.smolt" as shapes;` (`ImportStmt`, top level only; `as` is matched by its lexeme, so it isn't a keyword). `Interpreter.VisitImport` resolves the path against the importing file's folder (`currentDirectory`, starting at `BaseDirectory`), runs the file once per run with its own `Globals` (cached by full path, read again on the next run), and binds a `SmoltModule` whose members are the file's globals without the built-ins. A cycle is a runtime error naming the files. **Functions, lambdas and methods capture the `Globals` of the file that declared them** and `ExecuteFunctionBody` swaps them in, because global lookups cache their `GlobalCell` on the AST node: the node must only ever be run against its own file's globals. An imported file's tokens carry its path (`Token.File`, via the `Scanner`'s `file` argument), so its errors become `Diagnostic`s with `File` set and print as `[shapes.smolt line 3]`; an imported file with syntax errors raises `ImportError`, which carries them.
  - Tooling: `LanguageService` takes the script's path and an `ImportedFiles`, which analyses each imported file once per text (the editor reads an open tab before the disk). A name from another file is handled by that file's service (`ServiceOf(token)` dispatches on `Token.File`), so type inference, documentation and superclass lookups work across files. Definitions there come back as a `SourceLocation` with `File` set; renaming them is refused. `GetImportDiagnostics` reports imports that can't be found or have errors.
- `match (x) { pattern => statement ... }` (`MatchStmt`): the first arm whose pattern fits runs, and none running is not an error. Patterns (`Ast.Pattern`) are literals, `_`, a name (binds anything), `[p, q]` (a list of exactly that length) and `Circle c` (an instance of the class or a subclass, bound to `c`); `[Circle c, _]` nests. An arm may add `if guard`. Each arm is its own scope, with one runtime `Environment`.
- Other built-ins: `clock()` and `Math`, which exposes `System.Math` by reflection: methods in camelCase (`Math.sqrt`), overloads chosen by argument count (`Math.round(x)`, `Math.round(x, 2)`), and constants under their .NET names (`Math.PI`).

`+` with a string on either side converts the other operand to its printed form (`"n=" + 1` is `"n=1"`); a list on the left appends instead. `==` is exact for numbers (`0.1 + 0.2 == 0.3` is false). Lists print as `[1, "two", nil]`, with strings quoted. Booleans print as `true`/`false`. Numbers parse and print with the invariant culture.

## Architecture

`SmoltLang` (`Smolt/SmoltLang.cs`) is the entry point: `Scanner` → `Parser` → `Resolver` → `Interpreter`.

- **`SmoltLang`** takes output and error `TextWriter`s and records every error as a `Diagnostic`, with kind Syntax, Semantic or Runtime, plus line, column and length. `Run` keeps globals between calls (REPL) and `Reset` clears them. `SmoltLang.Analyze(source)` scans, parses and resolves without running, which is what the editor uses for live errors and the outline. Every run and analysis happens on a dedicated thread with a 512 MB stack, so deep recursion hits `Interpreter.MaxCallDepth` ("Stack overflow." runtime error) instead of crashing the process.
- **AST** (`Smolt/Ast/Ast.cs`) is hand-written classes using the visitor pattern. A new node needs its visitor method implemented in **both visitors**: `Interpreter` and `Resolver`.
- **Resolver writes resolution data onto the AST.** Each scope node (`BlockStmt`, `ForStatement`, `FunctionStmt`, `LambdaExpression`, via `IScopeNode`) gets a `SlotCount`. Each local declaration gets a `Slot`, and each variable reference (`VariableReference` subclasses) gets a `Depth` and `Slot`. Depth −1 means global. **Every scope the resolver pushes must have exactly one matching `Environment` created at runtime**, including the one-slot `base` scope (`Interpreter.VisitClass`) and `self` scope (`SmoltFunction.Bind`), and the `for` loop's own scope. A mismatch shows up as wrong values or null reads, not as an error.
- **Environments** (`Smolt/Runtime/Environment.cs`) are fixed arrays of slots. Globals are a separate name → `GlobalCell` map; a variable reference caches its cell on first use, and redefining a global reuses the cell.
- **Control flow** doesn't use exceptions. Statement visitors return `Interpreter.Completion` (Normal / Break / Continue / Return), and the return value is passed through a field. Only `RuntimeError` (and its `ThrownError` subclass, for `throw`) is thrown.
- **Values**: `SmoltObject` is an immutable tagged value: a type, a `double`, and an object reference. Values are shared between variables, lists and AST literals, so **never mutate one**; operators return new values. `SmoltObject` operators throw `RuntimeError` without a token, and the interpreter attaches the operator or call token (`RuntimeError.WithToken`) so errors report a line. When you add a throw site, pass a token if one is available.
- **Parser recovery** is tuned for code being typed, and editor features depend on it. Never consuming a `}` while skipping a broken statement keeps the enclosing function (and its scope) in the tree. In addition:
  - A missing `;`, `)` or `]` at the end of a line, before `}` or at the end of the file is reported (a `;` is reported *after* the line's last token) and assumed, so the statement is kept.
  - A missing operand becomes an `ErrorExpr`. It is only produced alongside a syntax error, so it never runs (`Interpreter.VisitError` throws if it ever did).
  - Half-written function and class headers are kept, with no body.
  - Before parsing, braces are matched (`FindUnclosedBraces`): a `}` that starts a line closes the innermost `{` whose line is indented no further. A `{` left unmatched is closed at the first line indented no further than its own, and reported at the `{`. A real `}` always closes a block, so this only applies to braces that are actually missing.
  - `Parser.Report` drops a second error at the same token, so one mistake gives one error.
- **Callables** implement `ISmoltCallable` (`Arity`, `MinArity`, `Call(Interpreter, SmoltObject[])`). `ISmoltCallable.Variadic` (-1) skips the arity check.

### Tooling (`Smolt/Tooling/`)

- `SmoltLang.Analyze` also returns the tokens and a `SymbolTable`, built by the `Resolver` when one is passed in (the interpreter's run path passes none, so it costs nothing there). The table holds declarations (`Symbol`), nested `SymbolScope`s with source `SourceSpan`s from the parser, and a map from every identifier token to its symbol; globals are linked by name after resolution so uses before a later declaration still resolve. With syntax errors, the partial tree is still resolved for symbols, but its scope errors are not reported.
- The resolver also records, for tooling: each variable's initializer, function/method parameters and return values, class fields (from `self.x = ...` in methods; the first assignment is the declaration), each class scope's `Owner`, and every `a.b` / `base.b` as a `MemberAccess`. Member access tokens are *not* in the token → symbol map; they are resolved on demand through type inference.
- `//` comments are collected by the `Scanner` (`AnalysisResult.Comments`). Own-line comments directly above a declaration (no blank line between) are its documentation.
- `LanguageService` (a partial class: core, `.Types.cs`, `.Navigation.cs`) answers completions, hover, go-to-definition, signature help, find references and rename for a 1-based line/column.
  - Type inference (`.Types.cs`) is a best guess: it follows variable initializers, constructor calls, `self`, field assignments and function returns to an `InferredType` (instance of a class, class, function, lambda, list, `Math`). Parameters are unknown. Cycles are cut by the `inferring` set. Fields hide methods in lookups, as at runtime.
  - Code being typed often doesn't parse, so the receiver left of a `.` (or the callee before a `(`) is found by walking tokens back (`ChainStart`) and re-parsing just that chain with the real `Parser`. The tokens are the analysis's own objects, so resolved names keep their symbols; unresolved ones are looked up by name in the visible scope.
  - References to a method or field only include accesses whose receiver type is inferred; rename uses the same set.
- `LanguageService.GetOutline()` (`.Outline.cs`) lists classes (fields, then methods), functions (with nested functions), and top-level `let`s with their inferred type (including the names a top-level `let [a, b] = ...` binds); a `let` holding an arrow lambda shows as a function. Each `OutlineItem` has the name's position and the lines its body covers, and `OutlineItem.At` finds the innermost one for a line.
- `SmoltLang.InspectGlobals()` snapshots the script's global variables after a run (also after a runtime error or Stop) as `VariableNode`s: shortened printed values, a type, and children for lists, sets, maps and instances (at most `MaxChildren`; containers already on the path show as "(shown above)"). Functions, classes and untouched built-ins are left out.
- Built-in globals are defined once in `Runtime/Builtins.cs` and shared by the interpreter and tooling. Library methods are `NativeMethod`s grouped into `NativeType`s (`Library.String`, `.List`, `.Set`, `.Map`, `.Random`, `.File`); one definition drives the runtime (`Interpreter.VisitGet`), completion, hover and signature help. A method's signatures (e.g. `slice(start)`, `slice(start, end)`) also set the argument counts it accepts, and its `ResultKind` lets type inference follow results (`s.split(",").` completes list methods). Smolt callbacks are called through `Native.Callback`, which checks their arity.
- `input()` reads `Interpreter.Input` (the `TextReader` given to `SmoltLang`, `Console.In` by default). `File` paths are relative to `SmoltLang.BaseDirectory`: the script's folder in the CLI and the editor, the current directory otherwise. Random state is per interpreter (`Interpreter.Random`).

### SmoltEditor

- MVVM: `MainWindowViewModel` holds documents, output, problems, references, recent scripts, the editor zoom, the outline and the variables of the last run; `MainWindow` implements `IDialogService` (file pickers, unsaved-changes dialog, `PromptDialog`) and connects the AvaloniaEdit `TextEditor`: caret, navigation and `DiagnosticRenderer` squiggles.
- Completion: `MainWindow` opens AvaloniaEdit's `CompletionWindow` on `.`, on the first letter of a word, or on Ctrl+Space; `( . ; , )` accept the selection. Hover uses the text view's `PointerHover`. F12 goes to definition, Shift+F12 fills the References panel, F2 renames (all edits in one `BeginUpdate`/`EndUpdate`, so one undo). Signature help is AvaloniaEdit's `OverloadInsightWindow` fed by `SmoltOverloadProvider`; it opens on `(` or `,` and is refreshed or closed by `MainWindow` as the caret moves. The status bar shows what the name at the caret is. `MainWindowViewModel.CurrentLanguage()` reuses the last analysis if the text is unchanged, otherwise analyses on the spot.
- Full-height panels either side of the script and the Output/Problems/References tabs below it: **Outline** on the left (`OutlineEntry` rows; the selection follows the caret through `CurrentOutlineEntry`, and only a click or Enter navigates, so caret moves don't jump the editor) and **Variables** on the right (`InspectGlobals` taken on the run's own thread at the end of each run, with `VariablesNote` saying when). There is no syntax-tree view any more.
- Editing conveniences live in `Views/MainWindow.Editing.cs`, with the text logic in `Editor/EditorCommands.cs` (pure functions on strings and `TextDocument`, unit-tested without a window):
  - Find and replace (AvaloniaEdit `SearchPanel`, Ctrl+F / Ctrl+H) and toggle comment (Ctrl+/).
  - Auto-closing brackets and quotes. Only single typed characters trigger it, so pasted text isn't changed. Typing a closer steps over the same closer, and Backspace in an empty pair removes both.
  - Indentation via `SmoltIndentationStrategy`; Enter between `{}` opens an indented line.
  - Bracket highlighting (`BracketHighlightRenderer`) and folding. Folding comes from `LanguageService.GetFoldingRanges`, and there is one `FoldingManager` per document, reinstalled on `Editor.DocumentChanged`.
  - Window shortcuts that the text area would otherwise swallow (Ctrl+Tab, zoom, find, comment) are handled in a window-level tunnel `KeyDown`, not XAML `KeyBinding`s. Zoom applies to the script only.
- The workspace also does the following:
  - **Session restore:** the saved scripts that were open are reopened, along with the window size, position and panel sizes (`RememberSession` on close; `WindowLayout`).
  - **Changes on disk:** these are checked when the window is activated. Unedited scripts reload, edited ones ask first (once per change), and a deleted script is marked unsaved.
  - **Clickable errors:** errors in Output that name a line go there when clicked.
  - **Drag and drop:** dropped files open.
- In headless window tests, call `Dispatcher.UIThread.RunJobs()` after `Show()` and focus `editor.TextArea` (not the `TextEditor`) before sending keys, or key presses go nowhere.
- Settings (recent scripts, zoom, session) are saved through `ISettingsStore`. The app uses `JsonSettingsStore.ForCurrentUser()` (`%AppData%/SmoltEditor/settings.json`, copied from the old `%AppData%/LoxEditor` on first run). `MainWindow()` with no arguments, and so every test, uses `MemorySettingsStore`, so tests never touch the real settings. Zoom changes `EditorFontSize`, which is bound to the `TextEditor`; Ctrl+= / Ctrl+- / Ctrl+0 and Ctrl+wheel drive it.
- Edits trigger analysis after a 300 ms debounce. Each run uses a fresh `SmoltLang` on a background thread with a `CancellationToken` (Stop button). Output goes through `BufferedTextWriter`, which is drained on a timer and capped at `MaxOutputLines`. `input()` goes through `ScriptInput`: the script's thread asks the view model (`RequestInput`, on the UI thread) and blocks until the input bar under Output is submitted or the run is stopped. The unfinished output line becomes the bar's prompt.
- The logo lives in `logo/`. `smolt-mark.svg` is the master; `logo/build-icons.py` renders `smolt.ico` (window icon via an `AvaloniaResource` link, and `ApplicationIcon` of both executables) and `smolt-256.png`. The header's `LogoMark` control redraws the same shapes in XAML, so keep it in step with the SVG.
- Highlighting rules are in `SmoltEditor/Assets/Smolt.xshd`; the welcome script is `Assets/welcome.smolt`. Both are embedded resources. Colours and button styles are in `App.axaml` and `Views/Styles.axaml`.
