# Installation

[Documentation](README.md)

Smolt needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) (or a later one).

## The smolt command

The `smolt` command runs scripts, their tests and the REPL, formats scripts, and runs the
language server and debug adapter that editors use. It is a
[.NET tool](https://learn.microsoft.com/dotnet/core/tools/global-tools), which puts `smolt` on
your `PATH` on every system:

```bash
dotnet tool install -g Smolt.Cli
```

Check it with `smolt --version`, which says which version you have, or `smolt --help`, which
lists what it can do. Update it with `dotnet tool update -g Smolt.Cli`.

## When running smolt is refused

On some Windows machines, a security policy stops programs it doesn't know from running, and
`smolt` fails with "Access is denied". The tool's `smolt.exe` is one of those, but the tool
itself runs through `dotnet`, which is signed. Add this to your PowerShell profile
(`notepad $PROFILE`) and `smolt` runs the newest installed version that way:

```powershell
# Runs the Smolt.Cli .NET tool through
# dotnet, because policy here blocks the
# smolt.exe it installs.
function smolt {
    $store = Join-Path $HOME `
        '.dotnet\tools\.store\smolt.cli'
    $n = $store.Length + 1
    $dll = Get-ChildItem $store -Recurse `
        -Filter Smolt.Cli.dll `
        -ErrorAction SilentlyContinue |
        Sort-Object {
            $v = $_.FullName.Substring($n)
            $v = ($v -split '\\')[0]
            [version]($v -replace '-.*', '')
        } |
        Select-Object -Last 1
    if (-not $dll) {
        Write-Error ('Smolt.Cli is not ' +
            'installed: dotnet tool ' +
            'install -g Smolt.Cli')
        return
    }
    & dotnet $dll.FullName @args
}
```

VS Code does the same by itself; see [When VS Code can't start the server](tools/vscode.md#when-vs-code-cant-start-the-server).

## VS Code

Install **Smolt** from the Extensions view (its id is `smolt.smolt`), or from the command line:

```bash
code --install-extension smolt.smolt
```

It is also on [Open VSX](https://open-vsx.org/), for VSCodium and other editors built on VS
Code. It adds colouring, checks as you type, completion, rename, formatting, debugging and the
Test Explorer, using the `smolt` command: install that first. See [VS Code](tools/vscode.md) for
its settings and for machines that block programs.

## The library

To run scripts from your own .NET application, add the `Smolt` package:

```bash
dotnet add package Smolt
```

It brings `Smolt.Modules`, the attributes for modules written in .NET; a module on its own needs
only `dotnet add package Smolt.Modules`. See [Embedding Smolt in an application](embedding.md).

## The Smolt editor

The desktop editor isn't released yet; run it from the source (below):

```bash
dotnet run --project dotnet/src/SmoltEditor
```

See [The Smolt editor](tools/smolt-editor.md).

## From the source

To use the latest changes, clone the repository. You need [Node.js](https://nodejs.org/) as well
to build the VS Code extension.

```bash
git clone \
    https://github.com/mattchanner/smolt
cd smolt
```

Run the command line without installing anything:

```bash
dotnet run --project dotnet/src/Smolt.Cli \
    -- script.smolt
```

or install it as a tool from a package you make:

```bash
dotnet pack dotnet/src/Smolt.Cli \
    -c Release -o packages
dotnet tool install -g Smolt.Cli \
    --add-source packages
```

Build and install the extension:

```bash
cd editors/vscode
npm install
npm run package
code --install-extension smolt-*.vsix
```

Reference the library from a project of your own:

```bash
dotnet add reference \
    ../smolt/dotnet/src/Smolt/Smolt.csproj
```
