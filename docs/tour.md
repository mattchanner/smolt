# A tour of the language

[Documentation](README.md)

This tour shows each part of Smolt with a short example. If you have written JavaScript, Python,
C# or Java, most of it will look familiar. Each section links to the reference page with the
details.

## Values

```js
print(42)             // numbers are exact: 0.1 + 0.2 is 0.3
print("text")         // strings, which never change
print(true and nil)   // booleans and nil
print([1, "two", 3])  // lists
print({ name: "Ada" }) // maps
print(Set([1, 1, 2])) // sets: Set {1, 2}
print(type(3.5))      // number
```

Only `nil` and `false` are false, so `0`, `""` and `[]` count as true. `==` compares lists, sets
and maps by what they hold. [Values and types](reference/values.md)

## Variables

```js
let count = 0
count += 1
count++

let [x, y] = [3, 4]                       // unpack a list by position
let { name, email: address } = { name: "Ada", email: "ada@example.com" }   // or a map by key
print("${name} <${address}> at ${x},${y}")
```

A line ends a statement; `;` is only needed to put two on one line. Scope is checked before the
script runs, so a typo in a local name is found at once. [Variables and scope](reference/variables.md)
and [Syntax](reference/syntax.md)

## Strings

```js
let item = "kettle"
print("${item.upper()} costs ${(12.5 * 1.2).fixed(2)}")  // KETTLE costs 15.00
print("a,b,c".split(",").join(" | "))                  // a | b | c
print("7".padStart(3, "0"))                            // 007
print(item[0] + item[-1])                              // ke
```

[Strings and numbers](reference/values.md#strings)

## Lists, maps and sets

```js
let scores = [72, 95, 88]
scores.add(60)
print(scores.filter((s) => s > 70).map((s) => s / 10))  // [7.2, 9.5, 8.8]
print(scores.reduce((a, b) => a + b, 0))               // 315

let ages = { ada: 36, grace: 45 }
ages["alan"] = 41
print(ages["nobody"] ?? "unknown")                     // a missing key is nil
for (let [person, age] in ages.entries()) print("${person}: ${age}")

let user = { name: "Ada", address: { city: "London" } }
print(user.address.city)                               // London: '.' reads a key too

let tags = Set(["new", "sale"])
print("sale" in tags)                                  // true
```

[Lists, sets and maps](reference/collections.md)

## Control flow

```js
let n = 7
if (n % 2 == 0) print("even"); else print("odd")

for (let i in range(3)) print(i)
for (let i = 10; i > 0; i -= 4) print(i)

let size = match (n) {
  0 => "none"
  1 => "one"
  _ if n < 10 => "a few"
  _ => "many"
}
print(size)                                            // a few
```

`match` also takes apart lists and maps and tells classes apart:
`[a, b] => ...`, `[first, ...rest] => ...`, `{ role: "admin", name } => ...`, `Circle c => ...`.
[Control flow](reference/control-flow.md)

## Functions

```js
fun greet(name, greeting = "Hello") {
  return "${greeting}, ${name}!"
}
print(greet("Ada"))                                    // Hello, Ada!

let square = (x) => x * x                              // a lambda
fun total(...amounts) { return amounts.reduce((a, b) => a + b, 0) }
print(total(1, 2, 3))                                  // 6

fun counter() {
  let count = 0
  return () => { count++; return count }               // a closure keeps count
}
let next = counter()
next()
print(next())                                          // 2
```

The pipeline `|>` passes a value as the first argument of the next call, so a chain reads in
the order things happen:

```js
fun clamp(n, low, high) { return Math.min(Math.max(n, low), high) }
print("12.5" |> num |> clamp(0, 10))                   // 10
```

`print` is a function too: it prints its values separated by spaces, so it can be passed along or
end a pipeline:

```js
print("total:", 3 * 4)                                 // total: 12
["a", "b"].forEach(print)                              // a, then b
3 * 4 |> print                                         // 12
```

Type hints, such as `fun area(c: Circle): number`, help the editor check and complete, and a
function checks its hinted parameters as it starts: `area("big")` stops with "area(c: Circle)
was given a string." [Functions and lambdas](reference/functions.md) and
[Operators](reference/operators.md)

## Classes

```js
class Shape {
  init(name) { self.name = name }
  describe() { return "${self.name} with area ${self.area().fixed(1)}" }
}

class Circle < Shape {
  init(radius) {
    base.init("circle")
    self.radius = radius
  }

  area() { return Math.PI * self.radius ^ 2 }
  diameter { return self.radius * 2 }                  // a getter
  set diameter(d) { self.radius = d / 2 }              // and its setter
  static unit() { return self(1) }
}

let c = Circle(2)
print(c.describe())                                    // circle with area 12.6
print(c.diameter)                                      // 4
c.diameter = 10                                        // runs the setter
print(c.radius)                                        // 5
print(Circle.unit().area())
```

A getter with no setter is read-only: assigning it is an error.

[Classes](reference/classes.md)

## Enums

```js
enum Status { Pending, Shipped, Delivered }

let s = Status.Shipped
print(s)                                               // Shipped
print(s == "Shipped")                                  // false: members aren't strings
print(s.value, Status.values())                        // 1 [Pending, Shipped, Delivered]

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
  if (n == nil) throw "not a number: " + text
  return n
}

try {
  print(parse("12") + parse("abc"))
} catch (problem) {
  print(problem)                                       // not a number: abc
} finally {
  print("done")
}
```

Runtime errors, such as indexing past the end of a list, are caught the same way.
[Errors](reference/errors.md)

## Files and modules

```js
// shapes.smolt
fun square(n) { return n * n }
fun _helper() {}                                       // a leading _ keeps it private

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
print(str(sb))                                         // Hello, world
```

[Imports and modules](reference/modules.md)

## The standard library

```js
let data = Json.parse(File.read("orders.json"))
print(data.count())

let response = Http.get("https://api.example.com/tickets", { query: { status: "open" } })
if (response.ok) print(response.json().count())

print(Date.today().addDays(7).format("dd MMM yyyy"))
print(Regex.replace("(\\w+)@(\\w+)", "ada@home", "$2: $1"))     // home: ada
```

Also `Math`, `Random`, `Regex` for regular expressions, `Dir`, `Path`, `Env` for environment variables and arguments, and `OAuth`
for access tokens. [The standard library](reference/standard-library.md)

## Where next

- [The command line](tools/command-line.md): tests, the REPL and formatting.
- [VS Code](tools/vscode.md): editing and debugging.
- [Embedding Smolt in an application](embedding.md): running scripts from .NET, safely.
