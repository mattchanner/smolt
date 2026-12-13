# Try Smolt in the browser

Status: done. `smolt-lang.org/play/`: `dotnet/src/Smolt.Playground` (the exports and
`PlaygroundService`), `site/play/` (the page, editor and worker), published into the site by
`pages.yml`.

Done: `SmoltLang.RunInPlace` (on in a browser) runs on the caller's thread, and
`SmoltLang.MaxCallDepth` is 250 there: measured in Edge, plain recursion crashed the runtime at
about 980 calls, a getter at 830, inside try/catch at 690, and through five nested statements
at 290, so 250 stops every shape with "Stack overflow.". The download is 2.4 MB Brotli
(7.3 MB uncompressed). The examples menu has the home page's examples that need nothing the
playground withholds, and two of its own (`site/play/examples/`); `PlaygroundTests` runs them
all. A run's error-writer lines aren't shown, as the reply's problems repeat them as links.
Still open: speed (`fib(22)` about 0.23 s), time zones (`InvariantGlobalization` is on), and
whether GitHub Pages compresses the `.wasm` files.

A page on the website, `smolt-lang.org/play/`, where anyone can write Smolt and run it, with
the same checks, completion and hover the editors have, and nothing to install.

## No back end: the interpreter runs in the page

Smolt is a .NET library with no native code, so it runs in the browser on .NET's WebAssembly
runtime. The page is static files, served by GitHub Pages with the rest of the site.

A server running visitors' scripts would work too, but it costs money to keep up, needs the
limits and isolation a hostile script demands on every request, and adds a round trip to every
keystroke's checks. In the browser, each visitor's scripts run on their own machine, can only
hurt their own tab, and the editor help (`LanguageService`) is a function call away.

### What a spike showed (December 2026)

A `Microsoft.NET.Sdk.WebAssembly` project (in the SDK, no workload needed) referencing
`Smolt.csproj`, with one `[JSExport]` method that runs a script and returns its output, built
and ran in Edge:

- **Size:** about 2.5 MB to download (Brotli), of which the runtime is about 1.5 MB and Smolt
  about 0.2 MB. Loaded once, then cached.
- **Threads:** `Run` failed at first with `PlatformNotSupportedException`: the browser runtime is
  single-threaded, and Smolt runs every script on a large-stack thread of its own
  (`ScriptThreads`). Running the work in place when `OperatingSystem.IsBrowser()` fixed it.
- **Input:** `SmoltLang` reads `Console.In` by default, which doesn't exist there; the page
  passes its own reader.
- **Stack depth:** a script recursing 500 deep ran; 1,000 deep crashed the runtime, as the
  browser's stack is far smaller than the 512 MB thread's and `Interpreter.MaxCallDepth`
  (10,000) never fires first.
- Trimming warns about Smolt's reflection (host types, .NET namespaces), none of which the page
  uses; the page keeps Smolt untrimmed (`TrimmerRootAssembly`).

## Design

```text
play/index.html  (CodeMirror 6, examples, share link)
  │  postMessage                     ▲ output lines, problems, results
  ▼                                  │
play/worker.js  (a Web Worker)  ── loads _framework/dotnet.js
  └── Smolt.Playground.dll  [JSExport] Check, Complete, Hover, Signature, Format, Run
        └── Smolt.dll
```

- **A Web Worker runs .NET**, not the page. A script that loops forever then blocks only the
  worker, the page stays responsive, and **Stop terminates the worker** and starts a fresh one
  (a second or so, from cache). This is the hard limit; the library's limits are the soft ones.
- **Limits:** `Builtins.Safe` (no File, Dir, Env, Http, OAuth or input), `ImportPolicy.None`,
  `MaxSteps`, `MaxOutput` and `MaxMemory`. `Timeout` can't fire while the script holds the
  worker's only thread (its timer needs the event loop), so the page enforces time itself by
  terminating the worker after, say, 10 seconds.
- **Output streams:** `print` writes through a `LineWriter` whose function calls a
  `[JSImport]` that `postMessage`s each line, so output appears while a long script runs.
- **Editor help:** the page asks the worker for problems on each change (debounced), and for
  completion, hover and signature help, answered by `SmoltLang.LanguageServiceFor` exactly as
  the shop sample's server does over HTTP. Format calls `Formatter`.
- **The editor:** CodeMirror 6 from esm.sh, as the shop sample's page (`samples/shop/wwwroot/
  editor.js`): its tokenizer, lint, completion, hover and signature help, with a small
  transport in place of `fetch`. Colours from the site's code theme, light and dark.
- **Examples:** a menu of the home page's examples (`site/examples/*.smolt`) and a few more
  (`samples/features/`), the first loaded by default.
- **Share:** the script compressed into the URL's fragment (`#code=...`, deflate and base64url),
  so a link carries the script and no server stores anything.

## Steps

1. **The library runs in a browser.** `ScriptThreads` runs work in place when
   `OperatingSystem.IsBrowser()` (or when a host asks, `SmoltLang.RunInPlace`, which also lets
   tests cover the path on desktop). `SmoltLang.MaxCallDepth` becomes a setting, defaulting to
   10,000 and, in place, to a depth measured to be safe in the browser (the spike suggests
   about 500; measure, and check `wasm` stack size settings first). The default input is an
   empty reader where `Console.In` isn't supported. Tests run scripts in place, including deep
   recursion hitting the lower limit with "Stack overflow.".
2. **`Smolt.Playground`** (`dotnet/src/Smolt.Playground/`, in the solution): the WebAssembly
   project with the `[JSExport]` surface above, returning JSON, and the worker. A test calls
   the exported methods directly on desktop.
3. **The page** (`site/play/`): editor, Run and Stop, output, problems, examples menu, share
   link, in the site's look and both colour schemes, usable on a phone. A Try link in the bar
   and on the home page.
4. **Build and deploy:** `pages.yml` publishes `Smolt.Playground` (Release) into `_site/play/`;
   `npm run serve` does the same locally. CI builds it on every pull request, so a library
   change that breaks the browser is caught. Check the 44-column rule still holds for anything
   the page shows.
5. **Docs:** a "Try it" mention in `README.md` and `docs/getting-started.md`, the site section of
   `docs/contributing.md`, CLAUDE.md, the changelog.

## Open questions

- **Speed.** The browser runtime interprets IL rather than compiling it, so scripts run several
  times slower than on the desktop. Measure `benchmarks/` there; ahead-of-time compilation
  (`RunAOTCompilation`, needs the `wasm-tools` workload in CI) is faster but doubles the
  download. Start without it.
- **Time zones and culture.** Dates should show the visitor's time zone; check the runtime's
  time zone data is included and `Date.local()`/`today()` agree with the browser.
- **`input()`.** Left out at first. It could later read lines typed into the output panel, with
  the worker blocking on `Atomics.wait`, which needs cross-origin isolation headers GitHub Pages
  can't send.
