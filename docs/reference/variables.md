# Variables and scope

[Documentation](../README.md) > Language reference

```js
// 'let' declares a variable; one without
// a value starts as nil
let count = 0
count = count + 1
// ++ and -- work on variables, list and map
// items, and fields
count++
count += 10  // also -=, *=, /= and %=

// 'const' declares one that can't be
// assigned again
const rate = 0.2

let [x, y] = [3, 4]  // unpacks a list
// takes values from a map, or an instance's
// fields, by key
let { name, email: address } = user
// rest is [2, 3]
let [first, ...rest] = [1, 2, 3]
// others is a map of every key but id
let { id, ...others } = user
// a default when the key is missing or nil
let { retries = 3, timeout = 30 } = options
// and when the list is too short
let [w, h = w] = [5]

// a block makes a new scope
{
    let count = "inner"
}
```

Unpacking a list needs exactly that many items, or at least as many as come before a `...rest`, which takes the items left over as a list. In a map pattern, `...rest` takes the keys (or an instance's fields) not named, as a map. A rest comes last, and is a name or `_`. Unpacking a map gives `nil` for a key it doesn't have, and `{ name: who }` keeps the value under another name; a key that isn't a name is quoted, `{ "full name": who }`. A name in either kind may have a default after `=`, used when the value is `nil` or a list is too short to have it, which suits a map of options: `let { retries = 3 } = options`. A default is worked out only when it is needed, and may use the names before it, `let [w, h = w] = size`; items with defaults come last in a list pattern, so `[a, b = 0]` takes one or two items. Both kinds nest, and work in `for` loops (`for (let { id, name } in users)`) and as `match` patterns, where `{ role: "admin", name }` fits a map whose role is "admin".

Without `let`, `[a, b] = list` assigns items to names, fields and items that already exist: `[a, b] = [b, a]` swaps two variables (the list is worked out first), and `[self.x, self.y] = pair` and `[xs[0], _] = pair` work too. The same rules apply: the list needs exactly that many items, or at least as many before a `...rest`, `_` skips one, and targets nest, `[[a, b], c] = ...`. `{ name, email: e, ...rest } = user` does the same for a map or an instance's fields, as `let { ... }` does: each key's value goes to the name, or to the target after its `:` (a name, a field or an item), a missing key gives `nil`, `_` skips one, and `...rest` takes a map of the rest. A `{` that starts a statement is a block unless its `}` is followed by `=` on the same line.

`const` declares a constant: it needs a value, and assigning it again (with `=`, `+=` or `++`), or declaring a global of the same name again, is an error found before the script starts. It works wherever `let` does: `const [a, b] = pair`, `const { name } = user` and `for (const item in items)`, though not as a counting loop's variable, which the loop assigns. Only the name is fixed: a constant list, map or instance can still be changed, as in `const names = []` then `names.add("Ada")`. A function, block or loop may declare a `let` of the same name, which hides it there.

Scope is lexical, and the resolver checks it before anything runs. Using a local variable in its own initializer, or declaring the same name twice in one scope, is an error found before the script starts.
