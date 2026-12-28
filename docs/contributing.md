# Working on Smolt

[Documentation](README.md)

Everyone taking part follows the [code of conduct](../CODE_OF_CONDUCT.md). Report bugs and
ideas through the issue forms, and security problems privately, as [SECURITY.md](../SECURITY.md)
describes.

## Building and testing

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). From the repository root:

```bash
dotnet build dotnet/Smolt.slnx
dotnet test dotnet/Smolt.slnx
# benchmarks, always in Release
dotnet run -c Release \
    --project dotnet/src/Smolt.Cli \
    -- benchmarks/fib.smolt
# Smolt against Jint (see Performance);
# --check only compares the answers
dotnet run -c Release \
    --project \
    dotnet/benchmarks/Smolt.Benchmarks \
    -- --filter '*'
```

The [`architecture/`](../architecture/) folder describes how each part works in depth, and `CLAUDE.md`
lists the rules that span them.

### Formatting C#

C# and the MSBuild files are formatted with [CSharpier](https://csharpier.com/), a local tool
in `dotnet-tools.json`. The first restore or build installs a pre-commit hook with
[Husky.Net](https://alirezanet.github.io/Husky.Net/) (`.husky/`) that formats the staged files
and stages them again, so a commit is always formatted. CI checks it too.

```bash
dotnet tool restore
# format everything
dotnet csharpier format .
# what CI runs
dotnet csharpier check .
```

Set `HUSKY=0` to restore without installing the hook. To skip it for one commit, use
`git commit --no-verify`. `.git-blame-ignore-revs` lists the commit that first formatted
everything; `git config blame.ignoreRevsFile .git-blame-ignore-revs` makes `git blame` look past
it.

The VS Code extension needs [Node.js](https://nodejs.org/) too. From `editors/vscode`:

```bash
npm install
# TypeScript to out/
npm run compile
# the tests of finding the smolt command
npm test
# bundles with esbuild and makes
# smolt-<version>.vsix
npm run package
code --install-extension \
    smolt-<version>.vsix --force
```

Its `README.md` is the extension's page on the Marketplace, so write it for people installing
the extension, not for building it.

## Layout

| Folder | |
|---|---|
| `dotnet/src/Smolt/` | The language as a library: scanner, parser, resolver, interpreter, standard library (`Runtime/Library/` and the modules in `StandardLibrary/`), the REPL and test runner, and the editor tooling (`Tooling/`): symbols, type inference, completion, hover, navigation and the outline. |
| `dotnet/src/Smolt.Cli/` | The `smolt` command, which runs scripts, their tests and the REPL, formats scripts, and runs the language server and the debug adapter. |
| `dotnet/src/Smolt.LanguageServer/` | The language server that `smolt lsp` runs. |
| `dotnet/src/Smolt.DebugAdapter/` | The debug adapter that `smolt dap` runs. |
| `dotnet/src/Smolt.Modules/` | The contract for modules written in .NET. |
| `dotnet/src/SmoltEditor/` | The Avalonia editor. |
| `dotnet/tests/Smolt.Tests/` | Tests that run Smolt source end to end, plus tests of the tooling. `dotnet/tests/Smolt.Tests.Modules/` is a module assembly they import. |
| `dotnet/tests/SmoltEditor.Tests/` | Headless UI tests of the editor. |
| `editors/vscode/` | The VS Code extension: a grammar for colouring, and clients for the language server and the debug adapter. |
| `benchmarks/` | Scripts that print their own timings. Run them with `-c Release`. |
| `dotnet/benchmarks/Smolt.Benchmarks/` | Smolt against Jint under BenchmarkDotNet, with each script in both languages in `Scripts/`. See [Performance](performance.md). |
| `samples/` | Larger programs that do a real job: a spending report from a CSV export, an on-call rota planner with a JSON reader and writer, a critical path project schedule, a maze maker and solver, a calculator, a weather forecast and an OAuth API client over HTTP, a folder size and duplicate report, and a command-line to-do list, plus `samples/features/` with a short file for each newer language feature and `samples/host/`, an application that embeds Smolt. See `samples/README.md`. |
| `docs/` | This documentation, and `plans/`, the plans features were built from. |
| `site/` | The website, which publishes this documentation with a home page and the playground. See [The website](#the-website). |

## Releasing

The `Smolt`, `Smolt.Modules` and `Smolt.Cli` packages and the VS Code extension are released
together, under the one version in `dotnet/Directory.Build.props`, which
`editors/vscode/package.json` repeats (CI fails if they differ). To release:

1. Set both to the new version, and in `CHANGELOG.md` move what is under **Unreleased** to a
   section headed with the version alone, such as `## 0.2.0`.
2. Merge that to `main`, then tag the merge and push the tag:

   ```bash
   git tag v0.2.0
   git push origin v0.2.0
   ```

The Release workflow (`.github/workflows/release.yml`) builds and tests the tagged commit, packs
everything, and publishes it: the packages and their symbols to nuget.org, the extension to the
VS Code Marketplace and Open VSX, and a GitHub Release with the files and the changelog's
section. All three trust it
through trusted publishing, so no key of theirs is stored: a
[policy on nuget.org](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) names this
repository, `release.yml` and the `release` environment, and the `smolt` publisher on the
[Marketplace](https://marketplace.visualstudio.com/manage) and the `smolt` namespace on
[Open VSX](https://open-vsx.org) each list this repository and `release.yml` as a trusted
publisher. The workflow reads the nuget.org account name from the secret `NUGET_USER`, and
skips the packages (with a warning) without it. An Open VSX namespace must be
[claimed](https://github.com/EclipseFdn/open-vsx.org/wiki/Managing-Namespaces) before it can
have a trusted publisher, and an extension that is also on the Marketplace can only be published
to an owned namespace. So Open VSX is the last step: until the claim is approved it fails, and
afterwards running the publishing job again publishes there, skipping everything already out. Its publishing job runs in the
`release` environment, so a required reviewer there makes it wait for approval. Running the
workflow by hand from the Actions tab builds and packs without publishing, to try it.

A version on nuget.org can be unlisted but never replaced, so a mistake is fixed by releasing
the next version.

## The website

[smolt-lang.org](https://smolt-lang.org/) is built from `docs/` by
`site/build.mjs`, and the `Website` workflow publishes it whenever `main` changes it. The home
page is `site/home.html`. The language examples in its hero, which turn by themselves, are
the scripts in `site/examples/` (titles and captions in `build.mjs`); the tests run them, so
they stay correct. A `<div data-pager>` of `<div data-slide>`s in `home.html`, like the
embedding steps, becomes the same kind of pager. The site follows the reader's light or dark
setting. Docs pages take their sidebar from
the sections of `docs/README.md`, and code is coloured with the VS Code extension's grammar.
Links between docs pages become links between the site's pages, and links to anything else in
the repository go to GitHub.

The playground, [smolt-lang.org/play/](https://smolt-lang.org/play/), runs Smolt in the
browser on .NET's WebAssembly runtime, so the site stays static files. Its page is
`site/play/index.html` (the body; `build.mjs` puts it in the site's page with the import map
for CodeMirror, from esm.sh), `play.js` (toolbar, output, problems, examples and share links)
and `editor.js` (CodeMirror, adapted from the shop sample's editor). Scripts run in
`site/play/worker.js`, a Web Worker that starts .NET and calls `Smolt.Playground`
(`dotnet/src/Smolt.Playground/`), so Stop, and the 10-second limit, end the worker and start
another. `npm run playground` publishes that project into `site/.playground/` (not committed),
and the build copies its `_framework` folder to `_site/play/_framework/`; without it the page
is still built, but says Smolt couldn't start. The `Website` workflow publishes the playground
before building the site. Its examples are the home page's that can run there (`play` in
`build.mjs`'s `examples`: not files, the web or .NET namespaces) and the scripts in
`site/play/examples/`, embedded in the page, at most 44 columns like the docs' code.

To build it and look at it locally (Node 22 or later):

```bash
cd site
npm install
# publishes the playground, builds into
# site/_site and serves it on
# http://127.0.0.1:8321/
npm run serve
```

## The logo

A smolt is a young salmon at the stage where it leaves the river for the sea; lox is smoked
salmon. The mascot is a cheerful young salmon blowing bubbles. The artwork is in `logo/`:

- `smolt-mascot.svg` is the mascot on its tile, and `smolt-mascot-no-tile.svg` the same without
  the tile, for pages (the README's header).
- `smolt-mark.svg` is the icon: the mascot simplified to its head, top fin and tail, so it still
  reads at 16 pixels.
- `smolt-logo-dark.svg` and `smolt-logo-light.svg` put the mascot beside the name.
- `python logo/build-icons.py` (Edge and Pillow) renders `smolt.ico` (the icon of the editor
  window and of both executables) and `smolt-256.png`. Sizes from 128 up are the full mascot,
  smaller ones the mark.
