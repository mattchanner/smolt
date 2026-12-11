# Smolt for VS Code

Colouring for Smolt scripts (`.smolt`), and, from the Smolt language server:

- Problems as you type, and quick fixes for them.
- Completion, hover and signature help.
- Go to definition, find references and rename.
- The outline, folding and Format Document.

## Setting up

The extension runs `smolt lsp`. Build the command line from the repository root with
`dotnet build Smolt.Cli`, then set **Smolt: Server Path** (`smolt.server.path`) to the
`Smolt.Cli` executable it builds, or put that folder on your `PATH` as `smolt`. **Smolt:
Restart language server** in the Command Palette starts it again after a rebuild.

## Building the extension

```bash
npm install
npm run compile
npm run package   # makes smolt-0.1.0.vsix; install it with "Extensions: Install from VSIX..."
```
