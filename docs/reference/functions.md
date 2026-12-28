# Functions and lambdas

[Documentation](../README.md) > Language reference

```js
fun fib(n) {
    if (n < 2) return n
    return fib(n - 1) + fib(n - 2)
}

// an expression body is returned
let square = (x) => x * x
let add = (a, b) => a + b
// one parameter needs no parentheses
let twice = x => x * 2
// a block body uses 'return'
let positive = (n) => {
    if (n < 0) return 0
    return n
}
```

Parameters can have defaults, which are worked out at each call and can use the parameters before them:

```js
fun greet(name, greeting = "Hello") {
    print("${greeting}, ${name}!")
}
greet("Ada")  // Hello, Ada!

let area = (w, h = w) => w * h
print(area(3))  // 9
```

An argument can name its parameter, `name: value`, after any given by position. Parameters left out take their defaults, so a call can skip some of them. Named arguments work for functions, methods, lambdas and classes written in Smolt (not one with a `...` parameter), and for the methods, functions and constructors a host gives from .NET, by their parameters' names in any case, which includes the standard library's modules such as `Math`; not for the methods of strings, lists, sets and maps, or for `print` and the other global functions; naming a parameter that isn't there, giving one twice or leaving out one without a default is an error:

```js
fun fetch(url, timeout = 30, tries = 3) {
    print("${url} ${timeout} ${tries}")
}
// a.dev 30 5
fetch("a.dev", tries: 5)
let box = Box(width: 2, height: 3)
```

The last parameter can start with `...` to collect the arguments left over as a list, which is empty when there are none. `...` in a call spreads a list or a set into the arguments, in a list literal it spreads one list into another, and in a map literal it copies the entries of another map, with later entries winning:

```js
fun log(level, ...parts) {
    print("${level}: ${parts.join(" ")}")
}
log("info", "saved", 3)  // info: saved 3
let words = ["a", "b"]
log("debug", ...words)   // debug: a b
print([...words, "c"])   // ["a", "b", "c"]
let settings = { ...defaults, ...options }
```

A parameter can unpack its argument with a pattern, as [`let`](variables.md) does: `{ ... }` takes a map's keys or an instance's fields, and `[ ... ]` a list's items. The names inside may have defaults, and so may the whole parameter:

```js
fun area({ width, height = width }) {
    return width * height
}
area({ width: 3, height: 4 })
let ages = { ada: 36, grace: 45 }
ages.entries().map(([name, age]) => age)
fun send(text, { retries = 3 } = {}) { }
```

Such a parameter has no name of its own, so a named argument can't give it, and another parameter's default can't use the names it unpacks.

A function declared inside another may call one declared after it in the same block, as functions at the top level may, as long as the call happens once both declarations have run:

```js
fun parity(n) {
    fun isEven(k) {
        return k == 0 or isOdd(k - 1)
    }
    fun isOdd(k) {
        return k != 0 and isEven(k - 1)
    }
    return isEven(n) ? "even" : "odd"
}
```

Functions are values: they can be stored, passed and returned, and they capture the variables around them (closures). A function with no `return` gives `nil`.

Parameters, variables and what a function returns can carry a type hint after a `:`; an arrow function's return hint goes after its parentheses, `(id): string => ...`. A hint is `number`, `string`, `boolean`, `list`, `set`, `map`, `function`, `generator`, `any` or a class, such as `Circle` or `shapes.Circle`. A host's object type can be named too, such as `Order` for the orders a host gives its scripts. The built-in names are those `type()` gives, except that `function` takes anything that can be called, a class included, and `any` takes everything.

```js
fun area(
    c: Circle,
    scale: number = 1
): number {
    return c.area() * scale
}
let names: list = []
let twice = (x: number) => x * 2
let label = (id): string => "#${id}"
```

Hints are checked:

- **In the editor**, as you type. A call whose argument doesn't fit the parameter's hint, a `return` that doesn't fit the function's hint, and a hinted `let` given a value of another type are warnings: `area("big")` shows "area(c: Circle) is given a string." The editor only warns where it is sure of the value's type: a literal, a constructor call, a hinted parameter or function, a variable that is never given another value. Anything it can't tell, such as what an unhinted parameter holds, isn't warned about.
- **When the script runs**, as a function starts: each hinted parameter's value is checked, and one that doesn't fit stops the script there with an error naming the parameter, `area(c: Circle) was given a string.`, which `try` can catch. A function with a return hint is checked as it returns too: `area() should return number, but returned a string.` Functions without hints cost nothing extra. Hints on a `let` and on a class's fields aren't checked when the script runs.

A hint can name several types with `|`, and a value fits when it fits any of them: `fun label(id: number | string)`, `fun area(shape: Circle | Square)`. `| nil` says that nil is expected: `fun find(name: string): Square | nil`. A union whose only other part is one type, as `string | nil`, completes and types as that type in the editor.

A list, set or generator hint can say what its items are, and a map hint its keys' and values' types, in `<>`: `fun total(orders: list<Order>)`, `let ages: map<string, number> = {}`, `list<list<number>>`. The editor uses them: `for (let o in orders) o.` completes `Order`'s members, as does `orders[0].`, and with `map<string, Order>` a loop's key and value are typed. At run time only the outer type is checked, that `orders` is a list, not what is in it, which would mean going through every item at each call.

`function(Order, number): string` says what a function takes and gives: here an `Order` and a number, and a string. What it gives may be left out. The editor uses it to complete an arrow's parameters, as in `report(orders, o => o.`, to check calls of it, and to warn about a function that takes a different number of arguments or gives something else. When the script runs, the value must only be something that can be called. A `|` after the `)` belongs to what the function gives, so write `nil | function(Order)` for a function that may be missing.

A subclass fits its superclass's hint, and `nil` fits every hint whether or not it says so: `fun find(name: string)` can be given `nil`. A `...rest` parameter's hint isn't checked, as it is always a list. A hint that names nothing, or something that isn't a type, is listed under Problems and isn't checked when the script runs. A host can turn the run-time check off with `CheckHints` (see [Embedding](../embedding.md#type-hints)).

## Generators

A function with `yield` in it is a generator. Calling it runs none of its body: it gives a generator, which runs the body a little at a time, up to each `yield`, as values are wanted. So a generator can go on for ever, and only the values used are worked out.

```js
fun naturals() {
    let n = 1
    while (true) {
        yield n
        n++
    }
}

for (let n in naturals()) {
    if (n > 3) break
    print(n) // 1, 2, 3
}

fun walk(tree) {
    if (tree == nil) return
    yield ...walk(tree.left)
    yield tree.value
    yield ...walk(tree.right)
}
```

A `for` loop takes a generator's values one at a time, and a generator has:

| | |
|---|---|
| `g.next()` | The next value, or `nil` when there are no more. |
| `g.done` | Whether there are no more values. To tell, it runs the body on to its next `yield` and keeps that value for `next()`. |
| `g.take(n)` | Up to `n` more values, as a list. |
| `g.toList()` | Every value left, as a list; `[...g]` does the same. |
| `g.close()` | Ends the generator where it stopped: its `finally` blocks run and what it opened with `using` is disposed. |

`yield ...items` hands on each item of a list, set or another generator, in turn. A bare `yield` hands on `nil`, and `return` on its own ends the generator; a generator can't return a value. Methods and lambdas with a body can yield too, and an [`iterate()`](classes.md) method that yields makes a class's instances loop lazily. `yield` is a statement, not part of an expression, and only a function can use it, not top-level code or an `init`.

Each generator keeps its own place, so two made by one function go through their values separately. An error in the body comes out of the `next()` or loop that asked for the value, with the generator's function in its stack trace, and ends the generator. When a `for` loop that made a generator ends early, by `break`, `return` or an error, it closes the generator, as `close()` does: the body leaves from the `yield` it stopped at, so its `finally` blocks run and what it opened with `using` is disposed, but no `catch` in it runs, and a `yield` in a `finally` then is an error. A generator held in a variable or field is left open, since the script may go on with it: `let g = lines(); for (let x in g) { if (x == "") break }` leaves `g` ready for the next line. Call `g.close()` when you are done with one early. Its hint name is `generator`, which is also what `type()` gives.
