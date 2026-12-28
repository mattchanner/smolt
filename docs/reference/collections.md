# Lists, sets and maps

[Documentation](../README.md) > Language reference

```js
let xs = [3, 1, 2]
// read and write by index
xs[0] = 10
// a negative index counts from the end:
// the last item
print(xs[-1])
xs.add(4)
// [1, 2, 4, 10]: sort and reverse change
// the list
print(xs.sort())
// map, filter, slice... return new lists
print(xs.map(x => x * 2))
print(xs.reduce((a, b) => a + b, 0))

let seen = Set(["a", "b"])
// false: it was already there
print(seen.add("a"))
// also intersect, difference,
// symmetricDifference, isSubsetOf,
// isSupersetOf, isDisjointFrom;
// a + b, a - b
print(seen.union(Set(["c"])))

// a bare name as a key is that name as a
// string
let ages = { ada: 35, grace: 45 }
ages["ada"] = 36
ages["ada"]++
// nil: a missing key isn't an error
print(ages["nobody"])
// or give a default
print(ages.get("nobody", 0))
// a name alone is its key and its value:
// { name: name, city: "Leeds" }
let name = "Ada"
print({ name, city: "Leeds" })
// other keys: computed in square brackets,
// or quoted
print({ [1 + 1]: "two", "a b": 3 })

let user = { name: "Ada", visits: 1 }
// Ada: '.' reads a key that is a name
print(user.name)
// and sets one
user.email = "ada@example.com"
user.visits++
// none: a missing key is nil here too
print(user.phone ?? "none")
```

### List methods

A list's `count` is a property, `[1, 2].count` is `2`, as is a set's and a map's. Lists have the methods `add`, `at`, `remove`, `pop` (removes the last item and returns it, so `add` and `pop` make a stack), `insert`, `clear`, `isEmpty`, `contains`, `indexOf`, `slice`, `join`, `reverse` and `sort` (`reverse` and `sort` change the list in place and return it; `sort` puts strings in character-code order, so `"Z"` before `"a"`, and takes a key, a function of one item, `people.sort(p => p.age)` or `words.sort(w => w.lower())`, or a comparison of two, `(a, b) => b - a`), `sorted` (as `sort`, but gives a new list and leaves this one alone), and `map`, `filter`, `reduce`, `forEach`, `any`, `all`, `find` and `findIndex`, which take a function.

Lists compare item by item, the first difference deciding, and a list that runs out first is the smaller: `[1, 9] < [2]` and `[1] < [1, 0]`. So a key that is a list sorts by several things, and a minus sign puts a number's largest first:

```js
people.sorted(p => [p.team, -p.age])
```

`sum()` adds up numbers (`0` for an empty list). `min()` and `max()` give the smallest and largest item, or `nil` for an empty list, and take a key to compare by: `words.max(w => w.length)` is the longest word. `unique()` drops repeated items, keeping the first of each. `chunk(size)` splits a list into lists of that size, the last perhaps shorter. `xs.zip(ys)` pairs items up as `[x, y]` lists, as far as the shorter goes. `repeat(count)` repeats the items, so `[0].repeat(8)` is eight zeros; it doesn't copy them, so `[[]].repeat(3)` holds one list three times. Make a grid with `range(rows).map(_ => [0].repeat(columns))`.

`first()` and `last()` give the first and last item, or `nil` for an empty list. `take(n)` and `skip(n)` give the first `n` items and the rest. `flatten()` puts the items of each list in it in its place, one level deep, and `flatMap(f)` does the same with what `f` gives each item: `orders.flatMap(o => o.lines)`. `groupBy(key)` gives a map from each key to the list of items that have it, and `countBy(key)` a map from each key to how many have it, both in the order the keys first appear: `words.groupBy(w => w.length)`. `partition(test)` gives two lists, the items that pass and the rest, ready to unpack: `let [big, small] = orders.partition(o => o.total > 100)`.

A list, map, call, parameter list or pattern may end with a comma, which keeps a list written one item a line tidy:

```js
let sizes = [
    "small",
    "large",
]
```

### Building with `for` and `if`

`for` and `if` can go inside a list or map literal, to build it from another collection. `[for (let x in xs) x * 2]` has an item for each item of `xs`, and an `if` adds its item only when its condition holds, with an optional `else`:

```js
let prices = [4, 12, 7, 30]
// [12, 30]
print([for (let p in prices) if (p > 10) p])
// ["cheap", "dear", "cheap", "dear"]
print([
    for (let p in prices)
        if (p > 10) "dear" else "cheap"
])
// mixed with other items, and nested
print([
    0,
    for (let a in range(1, 3))
        for (let b in range(1, 3)) a * b
])
// a map: each pass adds an entry
print({
    for (let u in users) [u.id]: u.name
})
// an if on its own
print(["post", if (express) "courier"])
```

The `for` loops as a `for` statement does, over a list, set, map's keys, string or an instance with `iterate()`, and takes the same patterns, `[for (let [k, v] in m.entries()) ...]`, and two names for each item's position, or a map's key and value: `{ for (let k, v in prices) if (v > 10) [k]: v }`. Its variables are seen only inside it, and each pass has its own, so a function made inside keeps that pass's value. What follows the `)` is an item (or `...xs`) in a list, and an entry (`key: value`, `[key]: value` or `...map`) in a map. Make a set with `Set([for ...])`.

### Keys with `.`

`map.name` is `map["name"]` for any key that is a name, so maps from `Json.parse` read as they do in JavaScript: `data.user.address?.city`. Setting (`user.email = ...`), compound assignment (`user.visits += 1`), `++` and `--`, and `?.` work the same way.

A map's own members come first: `m.keys` is always the `keys` method, and so are `get`, `set`, `has`, `remove`, `count` (the property), `isEmpty`, `clear`, `values`, `entries` and `forEach`. A key with one of those names is read and set with square brackets, `m["count"]`; setting it with `.` (`m.count = 1`) is an error, a map literal that gives a map such a key, `{ count: 3 }`, is warned about when the script runs as well as in the editor, and the editor also warns about `m["count"] = ...`. Keys that aren't names, such as `"content-type"` or `3`, also need square brackets.

`{}` is an empty map. A `{` at the start of a statement begins a block, as in JavaScript, so a map can't start a statement; `Map()` and `Map(pairs)` make maps too.

Sets and maps keep the order things were added, so printing them is predictable. They compare values by content, so `[1, 2]` can be a set item or map key. If you change a list after using it as a key, though, it can no longer be found, as with mutable keys in other languages.
