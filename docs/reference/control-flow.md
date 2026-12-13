# Control flow

[Documentation](../README.md) > Language reference

```js
if (score > 90) print("great"); else print("ok")

while (n < 100) n = n * 2

for (let i = 0; i < 10; i++) {
  if (i % 2 == 0) continue
  if (i > 7) break
  print(i)
}

for (let name in ["ada", "grace"]) print(name)   // lists, sets, strings, and a map's keys
for (let i in range(3)) print(i)                 // 0, 1, 2; also range(start, end, step)
for (let [key, value] in ages.entries()) print(key + ": " + value)

match (shape) {
  0 => print("zero")
  [a, b] => print("a pair")                      // a list of exactly two items
  Circle c if c.radius > 10 => print("a big circle")
  Circle c => print("a circle")                  // an instance of Circle or a subclass
  _ => print("something else")
}

let size = match (n) {                           // where a value is expected, match gives one
  0 => "none"
  1 => "one"
  _ => "many"
}
let sign = match (n) { 0 => "zero", _ if n < 0 => "negative", _ => "positive" }
```

A `for ... in` loop walks a copy of the collection, so changing it inside the loop doesn't change the passes. A `match` at the start of a statement runs the first arm that fits, and nothing if none do. Anywhere else, such as after `=` or `return` or as an argument, it is an expression: each arm gives a value, and the match is the value of the first arm that fits. Arms end at the end of their line or at a `,`. When no arm fits a match expression it is an error, so end with `_ =>` to give a default. A pattern is a literal, `_` (anything), a name (anything, kept under that name), `[p, q]` (with `[p, ...rest]` for a list of at least one item), `{ key, other: p, ...rest }`, `ClassName name` (`shapes.Circle c` for a class from an imported module, and the name of a .NET type the host added, as `Discount d`; it fits as `is` does), or a dotted name with nothing after it, such as `Status.Shipped` or `orders.Status.Shipped`, which fits a value equal to it (see [Enums](enums.md#matching-members)), and patterns nest: `[Circle c, _]`.
