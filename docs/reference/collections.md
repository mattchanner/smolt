# Lists, sets and maps

[Documentation](../README.md) > Language reference

```js
let xs = [3, 1, 2]
xs[0] = 10                        // read and write by index
print(xs[-1])                     // a negative index counts from the end: the last item
xs.add(4)
print(xs.sort())                  // [1, 2, 4, 10]: sort and reverse change the list
print(xs.map((x) => x * 2))       // map, filter, slice... return new lists
print(xs.reduce((a, b) => a + b, 0))

let seen = Set(["a", "b"])
print(seen.add("a"))              // false: it was already there
print(seen.union(Set(["c"])))     // also intersect, difference, symmetricDifference,
                                  // isSubsetOf, isSupersetOf, isDisjointFrom; a + b, a - b

let ages = { ada: 35, grace: 45 }  // a bare name as a key is that name as a string
ages["ada"] = 36
ages["ada"]++
print(ages["nobody"])             // nil: a missing key isn't an error
print(ages.get("nobody", 0))      // or give a default
print({ [1 + 1]: "two", "a b": 3 }) // other keys: computed in square brackets, or quoted

let user = { name: "Ada", visits: 1 }
print(user.name)                  // Ada: '.' reads a key that is a name
user.email = "ada@example.com"    // and sets one
user.visits++
print(user.phone ?? "none")       // none: a missing key is nil here too
```

### Keys with `.`

`map.name` is `map["name"]` for any key that is a name, so maps from `Json.parse` read as they do in JavaScript: `data.user.address?.city`. Setting (`user.email = ...`), compound assignment (`user.visits += 1`), `++` and `--`, and `?.` work the same way.

A map's methods come first: `m.keys` is always the `keys` method, and so are `get`, `set`, `has`, `remove`, `count`, `isEmpty`, `clear`, `values`, `entries` and `forEach`. A key with one of those names is read and set with square brackets, `m["count"]`; setting it with `.` (`m.count = 1`) is an error, and the editor warns about a map literal or `m["count"] = ...` that gives a map such a key. Keys that aren't names, such as `"content-type"` or `3`, also need square brackets.

`{}` is an empty map. A `{` at the start of a statement begins a block, as in JavaScript, so a map can't start a statement; `Map()` and `Map(pairs)` make maps too.

Sets and maps keep the order things were added, so printing them is predictable. They compare values by content, so `[1, 2]` can be a set item or map key. If you change a list after using it as a key, though, it can no longer be found, as with mutable keys in other languages.
