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
from a form, and shows the shop's rules files. Or call the API directly:

```bash
curl -X POST localhost:5250/shops/harbour-books/quote \
  -H "content-type: application/json" \
  -d '{"customer":"ada","lines":[{"sku":"BK-DUNE","quantity":5}],"code":"READMORE"}'
```

| Endpoint | Does |
|---|---|
| `GET /shops`, `GET /shops/{shop}` | The shops; one shop's customers, products, orders, notifications, rule problems and rules files. |
| `POST /shops/{shop}/quote` | Prices an order with the shop's `pricing.smolt`. |
| `POST /shops/{shop}/orders` | Places it: prices it, decides it with `approval.smolt`, and records it, which runs the handlers in `events.smolt`. |
| `GET /shops/{shop}/rules/{file}` | A rules file's text, such as `pricing.smolt` or `lib/loyalty.smolt`. |

The tests in `samples/shop.Tests` start the service in memory and run every endpoint, including
rules that loop for ever, recurse without end or print without end:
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
   `orders.on("orderPlaced", e => ...)`, calling `shop.notify` and `shop.tag`.
3. **`ShopModule.cs`**: what the scripts may ask of their shop, given to them as the module
   `shop` (`shop.name`, `shop.codeIsLive(code)`, `shop.notify(to, message)`, `shop.tag(order,
   tag)`, `shop.log(message)`).
4. **`Scripting/ShopScripts.cs`**: everything Smolt. `Create` sets up a `SmoltLang` for a shop:
   `Builtins.Safe`, imports of the shop's own scripts only, the limits, the host's types
   (`AddType`), the `shop` module (`AddModule`) and the shop's orders (`SetGlobal`). Each rules
   file is compiled once (`SmoltLang.Compile`) when the shop's rules load. `PriceAsync`,
   `ApproveAsync` and `PlaceAsync` borrow a `SmoltLang` from the pool, `CallAsync` the rule with
   the request's cancellation token, and fall back (no discount, or Hold) when the rule fails,
   logging where it failed and keeping the problem for the page. `Replace` makes a new version of a
   file live: it compiles the shop's rules again, starts new pools and swaps the event handlers.
5. **`Scripting/SmoltPool.cs`**: the pool, a `ConcurrentBag` of `SmoltLang`s that each ran the file
   once. A request takes one or makes one, and gives it back unless the call failed.
6. **`Scripting/RulesStore.cs`**: the rules files on disk, with the check that no import leaves
   the shop's folder; **`Scripting/LogWriter.cs`** sends what scripts print to the log.
7. **`Program.cs`**: the endpoints; **`Shops.cs`**: the shops, loaded from `data/seed.json`;
   **`wwwroot/`**: the page.

The limits are in `appsettings.json` under `Scripts` (a second, 200,000 steps, 20,000 characters
of output, and eight idle `SmoltLang`s kept per file). The data and rules are read from `data/`
beside the program; set `Data` to use another folder.
