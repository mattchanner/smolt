# smolt

The command for [Smolt](https://github.com/mattchanner/smolt), a small scripting language for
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

The [VS Code extension](https://github.com/mattchanner/smolt/blob/main/docs/tools/vscode.md)
uses `smolt lsp` and `smolt dap`, so installing this tool is all it needs. See the
[documentation](https://github.com/mattchanner/smolt/blob/main/docs/README.md) for the language.
