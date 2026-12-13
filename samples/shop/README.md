# Shop rules

A web service whose business rules are Smolt scripts. It runs several shops, and each shop
writes its own rules: how orders are priced, which are approved, and what happens when one is
placed. The service is an ASP.NET Core minimal API that keeps its data in memory; Smolt is
what makes the rules something a shop can change without a new release of the service.

Run it from the repository root and open the address it prints (http://localhost:5250):

```bash
dotnet run --project samples/shop
```

The page lists each shop's orders, notifications and rule problems, prices or places an order
from a form, and has an editor for the shop's rules files: problems as you type (the file's own
tests included), completion, hover and signature help, all from Smolt's tooling set up as the
shop's scripts run, and a Save that makes the change live only if it passes its checks. Or call
the API directly:

```bash
shop=localhost:5250/shops/harbour-books
curl -X POST $shop/quote \
  -H "content-type: application/json" \
  -d '{"customer": "ada", "code": "READMORE",
       "lines": [{"sku": "BK-DUNE",
                  "quantity": 5}]}'

curl $shop/rules/pricing.smolt \
  > pricing.smolt
# change it, then:
curl -X PUT $shop/rules/pricing.smolt \
  --data-binary @pricing.smolt
```

A `PUT` that passes answers 200 and the new version is live; one that doesn't answers 422 with
the problems (file, line, column, message and severity) and the tests it ran, and the old version
keeps running. [docs/showcase.md](../../docs/showcase.md) builds the service step by step.

| Endpoint | Does |
|---|---|
| `GET /shops`, `GET /shops/{shop}` | The shops; one shop's customers, products, orders, notifications, rule problems and rules files. |
| `POST /shops/{shop}/quote` | Prices an order with the shop's `pricing.smolt`. |
| `POST /shops/{shop}/orders` | Places it: prices it, decides it with `approval.smolt`, and records it, which runs the handlers in `events.smolt`. |
| `GET /shops/{shop}/rules/{file}` | A rules file's text, such as `pricing.smolt` or `lib/loyalty.smolt`. |
| `PUT /shops/{shop}/rules/{file}` | A new version of a rules file, as the body: checked, and made live only if it passes; otherwise `422` with the problems. |
| `POST /shops/{shop}/rules/check` | The same checks without saving (`{ file, source }`), for the editor. |
| `POST /shops/{shop}/rules/complete`, `hover`, `signature` | Editor help at a place in a file being edited (`{ file, source, line, column }`, counted from 1). |

The tests in `samples/shop.Tests` start the service in memory and run every endpoint, including
rules that loop for ever, recurse without end or print without end, and changes that are refused:
`dotnet test samples/shop.Tests`.

## The shops

| Shop | Pricing | Approval | When an order is placed |
|---|---|---|---|
| Harbour Books (`harbour-books`) | By tier and years with the shop (from `lib/loyalty.smolt`), five or more books, and a promotion code; at most 25% | Rejects over 1,000, holds a first order over 150 | Thanks the customer, or tags a held order and tells the shop; tags computing books |
| Kiln Coffee Roasters (`kiln-coffee`) | By tier, four or more bags of beans, and a code for a first order only; at most 15% | Rejects more than 50 of one item, holds equipment over 100 on a Standard account | Asks the roastery to roast a big order, tags equipment orders, welcomes a first order |

## A tour of the code

Read it in this order:

1. **`Model.cs`**: the shop's own types, `Order`, `Line`, `Customer`, `Product`, the `Tier` and
   `Decision` enums, `Approval`, and `OrderBook` with its `OrderPlaced` event. They are ordinary
   C#, written with no thought for scripts.
2. **`data/rules/`**: each shop's scripts. `discount(order: Order)` returns a percentage and adds
   its reasons to the order's own `reasons` list; `approve(order: Order)` returns an
   `Approval(Decision.Hold, "why")`; `events.smolt` runs once and subscribes with
   `orders.on("orderPlaced", e => ...)`, calling `shop.notify` and `shop.tag`. Each file ends with
   its own tests, `fun test...()`, which make orders as the service does,
   `Order("test", shop.customer("ada"), [Line(shop.product("BK-DUNE"), 2)])`. Each shop's folder
   also has a `smolt-host.json` (below), so VS Code knows the service's names.
3. **`ShopModule.cs`**: what the scripts may ask of their shop, given to them as the module
   `shop` (`shop.name`, `shop.codeIsLive(code)`, `shop.notify(to, message)`, `shop.tag(order,
   tag)`, `shop.log(message)`, `shop.customer(id)` and `shop.product(sku)`).
4. **`Scripting/ShopScripts.cs`**: everything Smolt. `Prepare` sets up a `SmoltLang` for a shop:
   `Builtins.Safe`, imports of the shop's own scripts only, the limits, the host's types
   (`AddType`), the `shop` module (`AddModule`) and the shop's orders (`SetGlobal`); `Create` makes
   one whose output goes to the log a line at a time (`LineWriter`). Each rules file is compiled
   once with its path (`SmoltLang.Compile(source, path)`) when the shop's rules load, and run in a
   `SmoltPool` per file. `PriceAsync`, `ApproveAsync` and `PlaceAsync` call the rule through the
   pool with the request's cancellation token, and fall back (no discount, or Hold) when the rule
   fails, logging where it failed, with the script's stack, and keeping the problem for the page.
   `events.smolt` runs once in a `SmoltLang` of its own, whose `HandlerFailed` reports a failing
   handler without stopping the order or the other handlers. `Replace` makes a new version of a
   file live: it compiles the shop's rules again, starts new pools, and drops the old handlers
   with `Unsubscribe()`. `ToolingFor` gives the editor help a `LanguageService` set up the same
   way, and `Describe` the `smolt-host.json` that `LoadAsync` writes into each shop's folder.
5. **`Scripting/RulesCheck.cs`**: checking a new version before it goes live, without saving
   anything. The draft is read in place of its file through `ScriptSources.Overlay`, given to the
   tooling as `SmoltLang.Sources` and to the tests as `TestOptions.Sources`; then for the file, and
   for every file importing it, it collects the editor's problems, checks that it defines what the
   service calls (`discount(order)`, `approve(order)`, from `AnalysisResult.Functions`), that its
   imports stay in the shop, and runs its tests with `TestRunner.RunAsync`, each set up by
   `Prepare` over a copy of the shop (`Shop.Copy`). `AcceptAsync` calls `Replace` only when all
   pass, one at a time per shop; checks alone run at once.
6. **`Scripting/RulesStore.cs`**: the rules files on disk, with the check that no import leaves
   the shop's folder.
7. **`Program.cs`**: the endpoints; **`Shops.cs`**: the shops, loaded from `data/seed.json`;
   **`wwwroot/`**: the page. `editor.js` is the rules editor, CodeMirror 6 from esm.sh through the
   import map in `index.html` (no front-end build), with a small tokenizer for Smolt's colours.

**`smolt-host.json`.** The service gives scripts names of its own (`Order`, `shop`, `orders`),
which an editor outside it can't know. So at start-up it writes, into each shop's folder, a
description of what it gives them (`SmoltLang.DescribeHost()`), which the Smolt language server
and editor read: open `data/rules` in VS Code and the rules files complete and check as in the
page. The copies in `data/rules` are committed, so they are there before the service has run, and
a test fails when one no longer matches what the service writes.

The limits are in `appsettings.json` under `Scripts` (a second, 200,000 steps, 20,000 characters
of output, and eight idle `SmoltLang`s kept per file). The data and rules are read from `data/`
beside the program; set `Data` to use another folder.
