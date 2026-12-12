# smolt

The command for [Smolt](https://smolt-lang.org/), a small scripting language for
.NET.

```bash
dotnet tool install -g Smolt.Cli
```

```
smolt                      start the REPL
smolt script.smolt [args]  run a script
smolt test script.smolt    run the script's test functions
smolt fmt [--check] path   format scripts
smolt lsp                  the language server, for editors
smolt dap                  the debug adapter, for editors
```

The [VS Code extension](https://smolt-lang.org/docs/tools/vscode.html)
uses `smolt lsp` and `smolt dap`, so installing this tool is all it needs. See the
[documentation](https://smolt-lang.org/docs/) for the language.
