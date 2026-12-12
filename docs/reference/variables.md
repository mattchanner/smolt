# Variables and scope

[Documentation](../README.md) > Language reference

```js
let count = 0            // 'let' declares; a variable without a value starts as nil
count = count + 1
count++                  // ++ and -- work on variables, list and map items, and fields
count += 10              // also -=, *=, /= and %=

let [x, y] = [3, 4]      // unpacks a list into variables
let { name, email: address } = user   // takes values from a map, or an instance's fields, by key
let [first, ...rest] = [1, 2, 3]      // rest is [2, 3]
let { id, ...others } = user          // others is a map of every key but id

{
  let count = "inner"    // a block makes a new scope
}
```

Unpacking a list needs exactly that many items, or at least as many as come before a `...rest`, which takes the items left over as a list. In a map pattern, `...rest` takes the keys (or an instance's fields) not named, as a map. A rest comes last, and is a name or `_`. Unpacking a map gives `nil` for a key it doesn't have, and `{ name: who }` keeps the value under another name; a key that isn't a name is quoted, `{ "full name": who }`. Both kinds nest, and work in `for` loops (`for (let { id, name } in users)`) and as `match` patterns, where `{ role: "admin", name }` fits a map whose role is "admin".

Scope is lexical, and the resolver checks it before anything runs. Using a local variable in its own initializer, or declaring the same name twice in one scope, is an error found before the script starts.
