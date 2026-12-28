# Control flow

[Documentation](../README.md) > Language reference

```js
if (score > 90) print("great")
else print("ok")
// or on one line
let grade = 0
if (score > 50) grade = 1 else grade = 2

while (n < 100) n = n * 2

for (let i = 0; i < 10; i++) {
    if (i % 2 == 0) continue
    if (i > 7) break
    print(i)
}

// labels name an outer loop
search: for (let row in grid) {
    for (let cell in row) {
        if (cell == target) break search
    }
}

let names = ["ada", "grace"]
// lists, sets, strings, and a map's keys
for (let name in names) print(name)
// 0, 1, 2; also range(start, end, step)
for (let i in range(3)) print(i)
// with position, or key and value
for (let i, name in names) print(i, name)
for (let key, value in ages)
    print("${key}: ${value}")

match (shape) {
    0 => print("zero")
    // a list of exactly two items
    [a, b] => print("a pair")
    Circle c if c.radius > 10 =>
        print("a big circle")
    // an instance of Circle or a subclass
    Circle c => print("a circle")
    // any one of these
    "none" | nil => print("nothing")
    // a number below zero
    < 0 => print("negative")
    _ => print("something else")
}

// used as a value, a match gives one
let size = match (n) {
    0 => "none"
    1 => "one"
    _ => "many"
}
let sign = match (n) {
    0 => "zero", _ if n < 0 => "negative"
    _ => "positive"
}
```

`break` and `continue` act on the innermost loop. A loop written with a label, `search: for (...)` or `outer: while (...)`, can be named by one inside it, in the same function: `break search` leaves that loop, and `continue outer` goes on with its next pass. With two names, `for (let i, x in xs)` gives each item's position from 0 as well (for a list, set, string or generator), and `for (let key, value in m)` gives each key of a map with its value; the first is a name or `_`, and the second may be any pattern. A `for ... in` loop walks a copy of the collection, so changing it inside the loop doesn't change the passes. A loop over `range(...)` counts without making the list, however long it is. Over a [generator](functions.md#generators) it takes one value at a time instead, so `break` can leave one that never ends. A `match` at the start of a statement runs the first arm that fits, and nothing if none do. Anywhere else, such as after `=` or `return` or as an argument, it is an expression: each arm gives a value, and the match is the value of the first arm that fits. Arms end at the end of their line or at a `,`. When no arm fits a match expression it is an error, so end with `_ =>` to give a default. A pattern is a literal, `_` (anything), a name (anything, kept under that name), `[p, q]` (with `[p, ...rest]` for a list of at least one item), `{ key, other: p, ...rest }`, `ClassName name` (`shapes.Circle c` for a class from an imported module, the name of a .NET type the host added, as `Discount d`, or a built-in type, as `number n` or `list xs`; it fits as `is` does), or a dotted name with nothing after it, such as `Status.Shipped` or `orders.Status.Shipped`, which fits a value equal to it (see [Enums](enums.md#matching-members)), or `Point(x, 0)`, which fits an instance of the [data class](classes.md#data-classes) `Point` whose fields fit the patterns in order (it may be followed by a name for the whole instance, `Point(_, y) p`), and patterns nest: `[Circle c, _]`.

Patterns joined with `|` fit when any of them does: `1 | 2 | 3 =>`, `Day.Sat | Day.Sun =>`, `Circle _ | Square _ =>`. They can't name what they match, as only one of them would have. `<`, `<=`, `>` or `>=` before a number or string fits a value that compares that way, `>= 90 =>`; a value of another type doesn't fit, rather than being an error. As the first arm that fits runs, ranges read from the top down:

```js
let grade = match (score) {
    >= 90 => "A"
    >= 75 => "B"
    _ => "C"
}
```
