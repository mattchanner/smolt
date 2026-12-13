# A host showcase

Status: proposed, not started.

Smolt's pitch is now "the scripting language for your .NET application", and 0.2.0 and 0.3.0
built what a host needs: its own types, enums, collections and events used directly, compiling
once and running many times, capabilities and limits, and editor tooling that knows the host.
But the only application that shows it is `samples/host`, a console program that prices four
orders. Nobody can see from it what embedding Smolt looks like in a real service, and we can't
see what is still missing until something real is built on it.

This plan builds that application, and treats what it finds as the input for the next plan.

Decision: one realistic sample, a web service whose business rules are Smolt scripts that each
customer of the service (a tenant) writes and changes themselves, in a browser, without a
deployment. It is a .NET developer's first question about an embedded language ("could my users
change this without us shipping?"), and it exercises everything at once: per-tenant scripts,
untrusted code under limits, compile-once caching, host types, events, validation before a
change goes live, and editor help in a page.

`samples/host` stays as it is: the smallest complete example, which `docs/embedding.md` walks
through. The showcase is the big one.

## The application

**Shop rules**, `samples/shop/` (an ASP.NET Core minimal API, `net10.0`, in `Smolt.slnx`). A shop
platform with several shops (tenants). Each shop has rules scripts:

- `pricing.smolt`: `discount(order)` returns a percentage, and adds to `order.reasons`.
- `approval.smolt`: `approve(order)` returns `Decision.Approve`, `Decision.Hold` or
  `Decision.Reject`, a host enum, with a reason.
- `events.smolt`: handlers for the host's events (`orders.on("orderPlaced", e => ...)`, where
  `orders` is the host's `OrderBook`), which call host functions such as `notify(...)` and
  `tag(order, "...")`.
- `lib/*.smolt`: the shop's own helpers, imported by the three above (`ImportPolicy.Scripts`).

Data lives in memory, seeded from JSON at start-up: shops, customers, products and orders.
There is no database, authentication or deployment story; those aren't what the sample is
about. The host's types are ordinary C# records, enums and classes, written as a .NET developer
would write them without Smolt in mind. Where Smolt forces something unnatural on them, that is
a finding (see **What we expect to find**).

Endpoints:

| Endpoint | Does |
|---|---|
| `POST /shops/{shop}/quote` | Prices an order with the shop's `pricing.smolt`. |
| `POST /shops/{shop}/orders` | Places it: prices, runs `approve`, raises `OrderPlaced`. |
| `GET /shops/{shop}/rules/{file}` | Returns a rules file. |
| `PUT /shops/{shop}/rules/{file}` | Checks a new version (step 4) and, if it passes, makes it live. |
| `POST /shops/{shop}/rules/check` | Checks without saving, for the editor. |
| `POST /shops/{shop}/rules/complete`, `hover`, `signature` | Editor help (step 5). |
| `GET /` | The page: orders, a quote form and the rules editor. |

## 1. The host and its types

The records (`Order`, `Line`, `Customer`, `Product`), the enums (`Tier`, `Decision`) and a
`Shop` module object with the shop's own data (`shop.name`, `shop.codeIsLive(code)`,
`notify(...)`, logging through `ILogger`), as `AddModule` gives it. One `ShopScripts` service
owns everything Smolt.

Decision: the scripts see the host through `AddType`, `AddModule` and `SetGlobal` only, with no
adapter types written for Smolt's sake. Hints (`order: Order`) are checked.

## 2. Compiled once, run per request

Each rules file is compiled once (`SmoltLang.Compile`) and cached by shop and file, replaced
only when a new version is accepted (step 4). A `SmoltLang` runs one thing at a time and keeps
its globals, so each shop gets a small pool of `SmoltLang`s, each set up once (types, module,
limits), with the scripts run once into it. A request borrows one, `CallAsync`s the function
with `HttpContext.RequestAborted`, and gives it back.

Decision: build the pool in the sample first, in about a page of code. If it is general (it
probably is: every web host needs one), the next plan moves it into the library as something
like `SmoltPool`, with the sample as its first user.

## 3. Untrusted scripts, safely

`Builtins.Safe`, `ImportPolicy.Scripts` (the shop's own `lib/` only; check that a path can't
leave the shop's folder), `Timeout`, `MaxSteps` and `MaxOutput` per call. A rule that fails or
hits a limit doesn't fail the request: pricing falls back to no discount, approval to `Hold`,
and the failure is logged with the file, line and message, and shown on the page. A test fires
a script that loops for ever, one that recurses without end and one that prints without end,
and checks that the service carries on.

## 4. Checking a change before it goes live

`PUT` a rules file and the host:

1. compiles it and collects the editor's problems through `LanguageServiceFor` (syntax, scope,
   undeclared names, hint mismatches) for the shop's real setup;
2. checks that it defines what the host calls (`discount`, with one parameter);
3. runs the file's own tests (`fun test...()`), set up as the host sets up a real run;
4. makes it live only if all of these pass. Otherwise it answers `422` with the problems
   (file, line, column, message), and the old version keeps running.

Item 3 is the first expected gap: `TestRunner` makes its own `SmoltLang` with no way for a host
to add its types and modules. The sample shows what it needs, and the fix is a library change
in this plan (a `TestOptions` hook that configures each test's `SmoltLang`, or `RunTestAsync`
taking one), made with tests and docs.

Done: `TestOptions.Prepare` (an `Action<SmoltLang>`) sets up each test's fresh `SmoltLang`, and
`TestRunner.RunAsync(source, baseDirectory, options)` runs a script's tests from its text and
returns a `TestResults` (the compile `Diagnostics`, and a `TestOutcome` per test: `Name`,
`Passed`, `Error`, `Duration`, `Output`), for the sample's step 4 to use.

## 5. Editing in the browser

The page has an editor (CodeMirror 6, loaded from a CDN so the sample needs no front-end
build) for a shop's rules, with:

- problems as you type, from the check endpoint (debounced);
- completion that knows `order.` is an `Order`, `Tier.` is the host's enum, and `shop.`'s
  members;
- hover and signature help.

All of this comes from `LanguageServiceFor` over plain JSON endpoints, with no LSP in the
browser. This is the step that best shows something other embeddable languages don't have, so
the walkthrough gives it the most room.

## 6. Events

The host raises `OrderPlaced` (a normal .NET event on an `OrderBook` service). `events.smolt`
subscribes with `on` when the shop's scripts load, and a handler runs for each placed order,
calling `notify` and `tag`. This shows a script reacting to the host, not only being called by
it, and tests that a handler throwing or hitting a limit doesn't break placing the order.

## 7. Documentation and the website

- `samples/shop/README.md`: how to run it, and a tour of the code in the order a reader should
  read it.
- A walkthrough page, `docs/showcase.md` (in the sidebar under the embedding guide): building
  the service step by step, with each step's code. Code blocks follow the 44-column rule.
- `docs/embedding.md` links to it from "The sample host".
- The website's "Inside your application" section gets a link to the walkthrough, and perhaps
  a screenshot of the browser editor.
- `samples/README.md` lists it. CLAUDE.md describes it.

## 8. Tests

A test project for the sample (`samples/shop.Tests`, or in `Smolt.Tests` through
`WebApplicationFactory`, since that already references ASP.NET Core) covering:

- quoting and placing orders for two shops with different rules;
- each limit tripping without failing the request;
- a bad `PUT` being refused with its problems while the old rules keep running;
- the completion and check endpoints;
- events.

CI builds and tests it with the rest.

## What we expect to find

The point of building this is to learn. Each of these is a guess to confirm or rule out while
building, and to list in the plan's notes as found or not found, with what it would take. Fix
one in this plan only when the sample can't be written sensibly without it (as with the
`TestRunner` hook). The rest go into the next plan.

- **Pooling:** a general `SmoltPool` (or a `SmoltLang.Clone()` that copies a set-up host) in the
  library.
- **Errors for APIs:** `ScriptException` should be easy to turn into a problem response:
  file, line, column, message and a script stack trace.
- **Logging:** a script's output, warnings and failures going to `ILogger` without the host
  writing a `TextWriter` adapter.
- **Editor help outside the host:** a shop's developer editing rules in VS Code gets none of
  the host's types, because the language server only knows the built-ins. A host could write a
  description of what it gives scripts (globals, modules, types, enums, as JSON) that `smolt lsp`
  reads from the rules folder. This may be the most valuable finding.
- **Cost per request:** measure a quote's time with a warm pool, and what dominates it
  (borrowing, `Call`, interop, the rule itself). It's a baseline for any speed work.
- **Memory:** a script that builds a huge list isn't stopped by any limit today.
- **Host type friction:** anything about ordinary C# records or collections that scripts can't
  use naturally (read-only collections are copied, for example).

## Not in this plan

- Authentication, persistence and multi-server deployment. The sample is about embedding.
- Publishing the sample as a hosted demo. Possible later, but running untrusted scripts on a
  public server needs the memory limit first.
- Fixing the findings, apart from the `TestRunner` hook.
