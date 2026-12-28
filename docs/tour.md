# A tour of the language

[Documentation](README.md)

This tour shows each part of Smolt with a short example. If you have written JavaScript, Python,
C# or Java, most of it will look familiar. Each section links to the reference page with the
details.

## Values

```js
// A comment runs to the end of the line,
/* and a block comment
   over as many lines as it needs */
print(0.1 + 0.2)       // 0.3: exact
print(2 ** 100)        // no overflow
print("text")          // strings: immutable
print(true and nil)    // booleans and nil
print([1, "two", 3])   // lists
print({ name: "Ada" }) // maps
print(Set([1, 1, 2]))  // sets: Set {1, 2}
print(type(3.5))       // number
```

Only `nil` and `false` are false, so `0`, `""` and `[]` count as true. `==` compares lists, sets
and maps by what they hold. [Values and types](reference/values.md)

## Variables

```js
let count = 0
count += 1
count++
const rate = 0.2  // can't be assigned again

// unpack a list by position
let [x, y] = [3, 4]
// or a map by key
let user = {
    name: "Ada",
    email: "ada@example.com"
}
let { name, email: address } = user
print("${name} <${address}> at ${x},${y}")
```

A line ends a statement; `;` is only needed to put two on one line. Scope is checked before the
script runs, so a typo in a local name is found at once. [Variables and scope](reference/variables.md)
and [Syntax](reference/syntax.md)

## Strings

```js
let item = "kettle"
let price = 12.5 * 1.2
// KETTLE: 15.00
print("${item.upper()}: ${price.fixed(2)}")
// a | b | c
print("a,b,c".split(",").join(" | "))
print("7".padStart(3, "0")) // 007
print(item[0] + item[-1])   // ke
```

[Strings and numbers](reference/values.md#strings)

## Lists, maps and sets

```js
let scores = [72, 95, 88]
scores.add(60)
let high = scores.filter(s => s > 70)
print(high.map(s => s / 10))
// [7.2, 9.5, 8.8]
print(scores.reduce((a, b) => a + b, 0))
// 315

let ages = { ada: 36, grace: 45 }
ages["alan"] = 41
// a missing key is nil
print(ages["nobody"] ?? "unknown")
for (let person, age in ages) {
    print("${person}: ${age}")
}

let user = {
    name: "Ada",
    address: { city: "London" }
}
// London: '.' reads a key too
print(user.address.city)

let tags = Set(["new", "sale"])
print("sale" in tags)  // true

// for and if inside [ ] or { } build one
// [95, 88]
print([for (let s in scores) if (s > 80) s])
let older = {
    for (let [p, a] in ages.entries())
        [p]: a + 1
}
```

[Lists, sets and maps](reference/collections.md)

## Control flow

```js
let n = 7
if (n % 2 == 0) print("even")
else print("odd")

for (let i in range(3)) print(i)
for (let i = 10; i > 0; i -= 4) print(i)

let size = match (n) {
    0 => "none"
    1 => "one"
    _ if n < 10 => "a few"
    _ => "many"
}
print(size)  // a few
```

`match` also takes apart lists and maps and tells classes apart:
`[a, b] => ...`, `[first, ...rest] => ...`, `{ role: "admin", name } => ...`, `Circle c => ...`, `number n => ...`.

A label lets `break` and `continue` reach an outer loop:

```js
outer: for (let row in [[1, 2], [3, 4]]) {
    for (let x in row) {
        if (x == 3) break outer
        print(x)
    }
}
```
[Control flow](reference/control-flow.md)

## Functions

```js
fun greet(name, greeting = "Hello") {
    return "${greeting}, ${name}!"
}
print(greet("Ada"))    // Hello, Ada!
// an argument can name its parameter
print(greet(greeting: "Hi", name: "Al"))

let square = x => x * x  // a lambda
fun total(...nums) {
    return nums.reduce((a, b) => a + b, 0)
}
print(total(1, 2, 3))  // 6

fun counter() {
    let count = 0
    // a closure keeps count
    return () => ++count
}
let next = counter()
next()
print(next())          // 2
```

The pipeline `|>` passes a value as the first argument of the next call, so a chain reads in
the order things happen:

```js
fun clamp(n, low, high) {
    return Math.min(Math.max(n, low), high)
}
print("12.5" |> num |> clamp(0, 10)) // 10
```

`print` is a function too: it prints its values separated by spaces, so it can be passed along or
end a pipeline:

```js
print("total:", 3 * 4)    // total: 12
["a", "b"].forEach(print) // a, then b
3 * 4 |> print            // 12
```

Type hints, such as `fun area(c: Circle): number`, help the editor check and complete, and a
function checks its hinted parameters as it starts: `area("big")` stops with "area(c: Circle)
was given a string." A hint can say what a function takes and gives, `function(Order): string`, or allow several types, `id: number | string`,
and say what a collection holds, `orders: list<Order>`, so the editor completes `o.` in
`for (let o in orders)`.

A function with `yield` in it is a generator: it hands out values one at a time, as a `for` loop
or `next()` asks for them, so it can go on for ever.

```js
fun fibonacci() {
    let [a, b] = [0, 1]
    while (true) {
        yield a
        [a, b] = [b, a + b]
    }
}
// [0, 1, 1, 2, 3, 5, 8, 13]
print(fibonacci().take(8))
```

[Functions and lambdas](reference/functions.md) and [Operators](reference/operators.md)

## Classes

```js
class Shape {
    init(name) {
        self.name = name
    }

    describe() {
        let a = self.area().fixed(1)
        return "${self.name} with area ${a}"
    }
}

class Circle < Shape {
    init(radius) {
        base.init("circle")
        self.radius = radius
    }

    area() {
        return Math.PI * self.radius ** 2
    }
    // a getter and its setter
    diameter {
        return self.radius * 2
    }

    set diameter(d) {
        self.radius = d / 2
    }

    static unit() {
        return self(1)
    }
}

let c = Circle(2)
print(c.describe()) // circle with area 12.6
print(c.diameter)   // 4
c.diameter = 10     // runs the setter
print(c.radius)     // 5
print(Circle.unit().area())
```

A getter with no setter is read-only: assigning it is an error.
Fields can be declared in the class body, `balance = 0`, and each instance gets them before `init`.
A `toString()` method gives an instance its printed form, for `print`, `str` and `"${c}"`.
Members whose names start with `_` are private to the class and its subclasses.
`equals(other)` and `hash()` make instances compare by value, in `==`, sets and maps.
`compare(other)` puts instances in order for `<`, `>`, `sort`, `min` and `max`.

A data class is a value made of named fields, with its `init`, `==`, hashing and printing made
for it. Its instances can't change: `with` makes a changed copy, and `match` takes one apart.

```js
data class Point(x: number, y: number)

let p = Point(3, 4)
print(p)               // Point(x: 3, y: 4)
print(p == Point(3, 4)) // true
let q = p.with({ y: 0 })
let place = match (q) {
    Point(0, 0) => "origin",
    Point(x, 0) => "x axis at ${x}",
    _ => "elsewhere"
}
```

A trait gives methods to classes that don't inherit from each other. A method with no body is
one each class taking the trait must have; the rest are given to it.

```js
trait Shout {
    text(): string

    shout() {
        return self.text().upper()
    }
}

class Note with Shout {
    init(t) {
        self.t = t
    }

    text() {
        return self.t
    }
}

print(Note("hi").shout()) // HI
print(Note("hi") is Shout) // true
```

[Classes](reference/classes.md)

## Enums

```js
enum Status { Pending, Shipped, Delivered }

let s = Status.Shipped
print(s)              // Shipped
// false: members aren't strings
print(s == "Shipped")
// 1 [Pending, Shipped, Delivered]
print(s.value, Status.values())

let label = match (s) {
    Status.Pending => "waiting",
    Status.Shipped => "on its way",
    Status.Delivered => "here"
}
```

A misspelt member, `Status.Shiped`, is an error, and the editor offers the right name.

[Enums](reference/enums.md)

## Errors

```js
fun parse(text) {
    let n = num(text)
    if (n == nil) {
        throw "not a number: ${text}"
    }
    return n
}

try {
    print(parse("12") + parse("abc"))
} catch (problem) {
    print(problem)  // not a number: abc
} finally {
    print("done")
}
```

Runtime errors, such as indexing past the end of a list, are caught the same way, as an `Error`
that prints as its message and has a `kind`, `line` and `stack`. Throw one of your own with
`throw Error("No name given", "input")` and check `e.kind` in the catch. A catch can choose
what it takes, and a `try` can have several: `catch (e: Timeout)`, then
`catch (e: Error if e.kind == "index")`; an error none of them takes carries on.
`class Timeout < Error {}` makes an error type of your own.
[Errors](reference/errors.md)

## Files and modules

```js
// shapes.smolt
fun square(n) {
    return n * n
}
// a leading _ keeps it private
fun _helper() {}

// main.smolt
import "shapes" as shapes
print(shapes.square(3))
```

A module can also be a .NET assembly, whose static methods become functions the script calls.
Where the host allows it (the `smolt` command does), a script can import a .NET namespace and use
its types directly:

```js
import dotnet "System.Text" as text
let sb = text.StringBuilder("Hello")
sb.append(", world")
print(str(sb))  // Hello, world
```

[Imports and modules](reference/modules.md)

## The standard library

```js
let json = File.read("orders.json")
let data = Json.parse(json)
print(data.count)

let response = Http.get(
    "https://api.example.com/tickets",
    { query: { status: "open" } }
)
if (response.ok) {
    print(response.json().count)
}

let week = Date.today().addDays(7)
print(week.format("dd MMM yyyy"))
let swapped = Regex.replace(
    "(\\w+)@(\\w+)", "ada@home", "$2: $1"
)
print(swapped)  // home: ada
```

Also `Math`, `Random`, `Regex` for regular expressions, `Dir`, `Path`, `Env` for environment variables, arguments and standard input, and `OAuth`
for access tokens. [The standard library](reference/standard-library.md)

## Scripts in the shell

```js
#!/usr/bin/env smolt
let git = ["status", "--short"]
let status = Shell.run("git", git)
if (!status.ok) Env.exit(1)
print("${status.lines().count} changed")

// read what was piped in
let rows = Env.stdinLines()
```

A `#!` line lets a script run on its own, `Shell` runs other programs, and `Env.exit` sets the
exit code. [Running programs](reference/standard-library.md#running-programs)

## Where next

- [The command line](tools/command-line.md): tests, the REPL and formatting.
- [VS Code](tools/vscode.md): editing and debugging.
- [Embedding Smolt in an application](embedding.md): running scripts from .NET, safely.
