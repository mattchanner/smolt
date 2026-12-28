# Cheat sheet

[Documentation](README.md) > Cheat sheet

The whole of Smolt on one page, for a quick reminder or for a language model to read before it
writes Smolt. Each part links to its full reference.

Smolt is dynamically typed, with C-like syntax. Files end in `.smolt`. A statement ends at the end
of its line; `;` is only needed between two statements on one line. Comments are `//` and
`/* */`; own-line comments right above a declaration document it.

## Values

```js
let n = 3        // an exact decimal
let x = 0.1 + 0.2    // 0.3 exactly
let big = 2 ** 100   // whole numbers grow
let s = "a ${n} b"   // interpolation
let r = r"C:\raw"    // no escapes
let u = "\u{1F600}"  // any character
let big = 1_000_000
let ok = true
let none = nil
let xs = [1, 2, 3]
let m = { name: "Ada", "a b": 1 }
let set = Set([1, 2])
```

`type(v)` gives `"number"`, `"string"`, `"boolean"`, `"nil"`, `"list"`, `"map"`, `"set"`,
`"function"`, `"class"`, `"instance"`, `"enum"`, `"error"`, `"generator"` or `"object"`. Only
`nil` and `false` are falsy. `==` compares by value; `+` with a string on either side makes a
string. [Values and types](reference/values.md)

## Variables and operators

```js
let a = 1
const LIMIT = 10     // can't be assigned
a += 2; a++
let [p, q] = [1, 2]
let { name, age = 0 } = m
[p, q] = [q, p]      // swap
```

| Operators | |
|---|---|
| Arithmetic | `+ - * / % **` (`**` binds tighter than `*`) |
| Comparison | `== != < <= > >=`, `in`, `is` |
| Logic | `and`, `or`, `!`, `c ? a : b`, `a ?? b`, `a ??= b` |
| Bits | `& \| ~ << >>` (`~` between two values is exclusive or) |
| Access | `a.b`, `a?.b`, `a[i]`, `a?.[i]`, `xs[-1]` (from the end) |
| Pipe | `x \|> f` is `f(x)`; `x \|> f(a)` is `f(x, a)` |

There is no `^`; write `**`. [Operators](reference/operators.md)

## Control flow

```js
if (n > 2) {
    print("big")
} else if (n == 2) {
    print("two")
}

for (let i = 0; i < 3; i++) { }
for (let x in xs) { }
for (let i, x in xs) { }   // with index
for (let k, v in m) { }    // map
for (let i in range(5)) { }
while (cond) { break }
outer: for (let x in xs) {
    for (let y in xs) {
        continue outer
    }
}

let label = match (n) {
    0 => "none",
    1 | 2 => "a few",
    >= 100 => "lots",
    number k if k > 9 => "many",
    _ => "some",
}
```

`match` patterns: literals, `_`, a name, `[a, b]`, `{ key }`, `Circle c`, `number n`,
`Status.Shipped`, `Line(p, q)` for data classes, `p | q` (binding no names), `>= 90`, each with an
optional `if` guard. A `match`
starting a statement has statement arms (`=> { ... }`). [Control flow](reference/control-flow.md)

## Functions

```js
fun area(w: number, h = w): number {
    return w * h
}

let double = x => x * 2
let add = (a, b) => a + b
let both = (a) => {
    return [a, a]
}

fun total(...items) {
    return items.sum()
}

fun size({ w, h = w }) {   // unpacks a map
    return { w, h }        // { w: w, h: h }
}

area(3)
area(w: 2, h: 5)     // named arguments
total(...xs)         // spread
[for (let x in xs) if (x > 1) x * 2]
```

Hints (`: number`, `: list<Order>`, `: string | nil`, `: function(Order): string`, a
class name) are checked when a function
is called and as it returns. Closures capture variables. `print(...)` is a function, not a statement.
[Functions](reference/functions.md)

## Classes, traits, enums

```js
class Account < Base with Comparable {
    balance = 0      // a field
    _secret: string  // private

    init(owner) {
        base.init()
        self.owner = owner
    }

    deposit(amount) {
        self.balance += amount
    }

    // a getter and its setter
    total { return self.balance }
    set total(v) { self.balance = v }
    static open() { return Account("x") }
    toString() { return self.owner }
}

data class Line(sku: string, qty = 1)
let l = Line("A1").with({ qty: 2 })

trait Comparable {
    compare(other)   // required
    less(other) {
        return self.compare(other) < 0
    }
}

enum Status { Pending, Shipped = 5 }
Status.Shipped.name    // "Shipped"
```

`self` and `base`, not `this` and `super`. Methods `equals`, `hash`, `compare`, `toString` and
`iterate` give a class equality, hashing, ordering, printing and `for` loops.
[Classes](reference/classes.md), [Enums](reference/enums.md)

## Errors, resources, generators

```js
try {
    throw Error("bad", "input")
} catch (e: Error if e.kind == "input") {
    print(e.message)
} finally {
    cleanUp()
}

class Timeout < Error {}     // your own
// throw Timeout("slow", cause: e)

using (let f = open()) { }   // disposed

fun evens() {
    let n = 0
    while (true) {
        yield n
        n += 2
    }
}
```

[Errors](reference/errors.md)

## Modules

```js
import "shapes.smolt" as shapes
import "Tools.dll" as tools
import dotnet "System.Text" as text
```

A file's globals are its exports, except names starting with `_`.
[Imports and modules](reference/modules.md)

## Built-ins

| | |
|---|---|
| Functions | `print`, `str`, `num`, `char`, `type`, `range`, `input`, `assert`, `assertThrows`, `help`, `dir`, `clock`, `sleep`, `Set`, `Map`, `Error` |
| Strings | `length`, `upper`, `lower`, `trim`, `split`, `lines`, `replace`, `contains`, `startsWith`, `endsWith`, `indexOf`, `substring`, `slice`, `padStart`, `format`, `matches`, `repeat`, `reverse` |
| Lists | `count`, `add`, `insert`, `remove`, `pop`, `map`, `filter`, `reduce`, `forEach`, `find`, `findIndex`, `any`, `all`, `sort`, `sorted`, `groupBy`, `sum`, `min`, `max`, `unique`, `chunk`, `zip`, `join`, `slice`, `take`, `skip` |
| Maps | `count`, `keys`, `values`, `entries`, `has`, `get`, `set`, `remove`; `m.key` reads a key |
| Sets | `count`, `add`, `contains`, `remove`, `union`, `intersect`, `difference`; `a + b`, `a - b` |
| Modules | `Math`, `Random`, `Date`, `Json`, `Csv`, `Regex`, `Hash`, `Bytes`, `Compress`, `Path`, `File`, `Dir`, `Env`, `Shell`, `Http`, `OAuth`, `Log` |

`help(x)` describes any value and `dir(x)` lists its members.
[The standard library](reference/standard-library.md)

## Tests and tools

```js
fun testTotals() {
    assert(total(1, 2) == 3)
    let e = assertThrows(() => total("a"))
    assert(e.kind == "type")
}
```

`smolt script.smolt` runs a file, `smolt` alone the REPL, `smolt test file.smolt` runs its
`test...` functions, `smolt fmt` formats. [The command line](tools/command-line.md)

## Embedding in .NET

```csharp
var smolt = new SmoltLang(output, errors);
smolt.UseBuiltins(Builtins.Safe);
smolt.Imports = ImportPolicy.Scripts;
smolt.MaxSteps = 1_000_000;
smolt.SetGlobal("shop", shop);
smolt.AddType<Order>();

var rule = SmoltLang.Compile(source, path);
smolt.Run(rule);
var d = smolt.Call<Decision>(
    "discount", order);
```

Scripts see your objects' public members, call your methods with maps for records and lambdas
for delegates, and get exact `decimal` numbers. `ScriptException` carries diagnostics and a
script stack trace. `SmoltPool` reuses set-up interpreters.
[Embedding](embedding.md), [Security](security.md)
