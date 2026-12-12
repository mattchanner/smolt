# Installation

[Documentation](README.md)

Smolt is built from source. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download),
and [Node.js](https://nodejs.org/) as well to build the VS Code extension.

```bash
git clone https://github.com/mattchanner/smolt
cd smolt
```

## The smolt command

The `smolt` command runs scripts, their tests and the REPL, formats scripts, and runs the
language server and debug adapter that editors use. To try it without installing anything, run
it through `dotnet`:

```bash
dotnet run --project dotnet/src/Smolt.Cli -- script.smolt
```

To install it, make it a [.NET tool](https://learn.microsoft.com/dotnet/core/tools/global-tools)
package and install that, which puts `smolt` on your `PATH` on every system:

```bash
dotnet pack dotnet/src/Smolt.Cli -c Release -o packages
dotnet tool install -g Smolt.Cli --add-source packages
```

Check it with `smolt --help`, which lists what it can do. After pulling newer source, pack it
again and run `dotnet tool update -g Smolt.Cli --add-source packages`. It needs .NET 10 or
later.

If you'd rather not use a tool, publish it to a folder of your own and run `Smolt.Cli` (or
`Smolt.Cli.exe`) from there, putting the folder on your `PATH` under the name `smolt`:

```bash
dotnet publish dotnet/src/Smolt.Cli -c Release -o ~/.local/share/smolt
ln -s ~/.local/share/smolt/Smolt.Cli ~/.local/bin/smolt
```

### When running smolt is refused

On some Windows machines, a security policy stops programs it doesn't know from running, and
`smolt` fails with "Access is denied". The tool's `smolt.exe` is one of those, but the tool
itself runs through `dotnet`, which is signed. Add this to your PowerShell profile
(`notepad $PROFILE`) and `smolt` runs the newest installed version that way:

```powershell
# Runs the Smolt.Cli .NET tool through dotnet, because policy here blocks the smolt.exe it installs.
function smolt {
    $store = Join-Path $HOME '.dotnet\tools\.store\smolt.cli'
    $dll = Get-ChildItem $store -Recurse -Filter Smolt.Cli.dll -ErrorAction SilentlyContinue |
        Sort-Object { [version](($_.FullName.Substring($store.Length + 1) -split '\\')[0] -replace '-.*$', '') } |
        Select-Object -Last 1
    if (-not $dll) { Write-Error 'Smolt.Cli is not installed: dotnet tool install -g Smolt.Cli'; return }
    & dotnet $dll.FullName @args
}
```

VS Code does the same by itself; see [When VS Code can't start the server](tools/vscode.md#when-vs-code-cant-start-the-server).

## VS Code

The extension in `editors/vscode/` adds colouring, checks as you type, completion, rename,
formatting and debugging. Build and install it:

```bash
cd editors/vscode
npm install
npm run package
code --install-extension smolt-0.2.0.vsix
```

The extension starts `smolt lsp` for editing and `smolt dap` for debugging, which works as it
is once the tool is installed. If `smolt` isn't on your `PATH`, set **Smolt: Server Path**
(`smolt.server.path`) to the full path of `Smolt.Cli.exe` in the folder you published to. See
[VS Code](tools/vscode.md) for the other settings and for machines that block it.

## The library

To run scripts from your own .NET application, reference the `Smolt` project:

```xml
<ProjectReference Include="..\smolt\dotnet\src\Smolt\Smolt.csproj" />
```

or make a package of it and add that to your feed:

```bash
dotnet pack dotnet/src/Smolt -c Release -o packages
```

It brings `Smolt.Modules`, the attributes for modules written in .NET. See
[Embedding Smolt in an application](embedding.md).

## The Smolt editor

The desktop editor runs from the source:

```bash
dotnet run --project dotnet/src/SmoltEditor
```

See [The Smolt editor](tools/smolt-editor.md).
