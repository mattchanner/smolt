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

To install it, publish it to a folder of its own and put that folder on your `PATH` under the
name `smolt`.

On Windows:

```powershell
dotnet publish dotnet/src/Smolt.Cli -c Release -o C:\Tools\Smolt
Set-Content C:\Tools\Smolt\smolt.cmd '@"%~dp0Smolt.Cli.exe" %*'
```

Then add `C:\Tools\Smolt` to your `PATH`.

On macOS and Linux:

```bash
dotnet publish dotnet/src/Smolt.Cli -c Release -o ~/.local/share/smolt
ln -s ~/.local/share/smolt/Smolt.Cli ~/.local/bin/smolt
```

Check it with `smolt --help`, which lists what it can do.

## VS Code

The extension in `editors/vscode/` adds colouring, checks as you type, completion, rename,
formatting and debugging. Build and install it:

```bash
cd editors/vscode
npm install
npm run package
code --install-extension smolt-0.2.0.vsix
```

The extension starts `smolt lsp` for editing and `smolt dap` for debugging. If `smolt` isn't on
your `PATH`, or on Windows, where VS Code can't start a `.cmd` file, set **Smolt: Server Path**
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
