# Functions and lambdas

[Documentation](../README.md) > Language reference

```js
fun fib(n) {
  if (n < 2) return n
  return fib(n - 1) + fib(n - 2)
}

let square = (x) => x * x              // an expression body is returned
let add = (a, b) => a + b
let twice = x => x * 2                 // one parameter needs no parentheses
let positive = (n) => {                // a block body uses 'return'
  if (n < 0) return 0
  return n
}
```

Parameters can have defaults, which are worked out at each call and can use the parameters before them:

```js
fun greet(name, greeting = "Hello") { print "${greeting}, ${name}!" }
greet("Ada")                           // Hello, Ada!
let area = (w, h = w) => w * h         // area(3) is 9
```

The last parameter can start with `...` to collect the arguments left over as a list, which is empty when there are none. `...` in a call spreads a list or a set into the arguments, in a list literal it spreads one list into another, and in a map literal it copies the entries of another map, with later entries winning:

```js
fun log(level, ...parts) { print "${level}: ${parts.join(" ")}" }
log("info", "saved", 3, "files")       // info: saved 3 files
let words = ["a", "b"]
log("debug", ...words)                 // debug: a b
let all = [...words, "c"]              // ["a", "b", "c"]
let settings = { ...defaults, ...options }
```

Functions are values: they can be stored, passed and returned, and they capture the variables around them (closures). A function with no `return` gives `nil`. The older `lambda (x) { return x }` form from the original dialect still works.

Parameters, variables and what a function returns can carry a type hint after a `:`. A hint is `number`, `string`, `boolean`, `list`, `set`, `map`, `function`, `any` or a class, such as `Circle` or `shapes.Circle`. Hints are for the editor, which completes, describes and checks with them; the script runs the same with or without them, and a value of another type isn't an error.

```js
fun area(c: Circle, scale: number = 1): number { return c.area() * scale }
let names: list = []
let twice = (x: number) => x * 2
```
