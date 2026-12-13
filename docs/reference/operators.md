# Operators

[Documentation](../README.md) > Language reference

From loosest to tightest:

| Operators | |
|---|---|
| `=` `+=` `-=` `*=` `/=` `%=` | assignment (right to left) |
| `? :` | `cond ? a : b`, right to left |
| `??` | `a ?? b` is `b` only when `a` is `nil` |
| `\|>` | pipeline (left to right) |
| `or`, `and` | logical, stopping early |
| `==` `!=` `in` `is` | equality; `x in xs` is true when a list or set holds `x`, a map has the key `x`, or a string contains the text `x`; `x is Shape` is true when `x` is an instance of the class `Shape` or of a class that inherits from it ([Classes](classes.md)) |
| `<` `<=` `>` `>=` | comparison of numbers, or of strings |
| `+` `-` | |
| `*` `/` `%` | `%` is the remainder |
| `-x` `!x` `++x` `--x` | prefix |
| `^` | power, right to left: `2 ^ 3 ^ 2` is `2 ^ 9` |
| `x++` `x--` | postfix |
| `f()` `a.b` `a[i]` `a?.b` `a?.[i]` | calls, properties, indexing; `?.` gives `nil` when `a` is `nil`, skipping the rest of the chain |

`^` binds tighter than a minus sign in front of it, so `-2 ^ 2` is `-4`, as in maths.

`??` differs from `or` in treating `false`, `0` and `""` as values: `settings.volume ?? 5` keeps a volume of `0`. `?.` goes with it for values that may be missing: `response.json()?.user?.name ?? "anonymous"` gives the name, or "anonymous" if the user or the name is missing. When the value left of a `?.` is `nil`, nothing more of the chain runs, not even the arguments of a call in it. A compound assignment works out its target once, so `counts[next()] += 1` calls `next` once.

## The pipeline operator

`x |> f` is `f(x)`, and `x |> f(a, b)` is `f(x, a, b)`: the value on the left becomes the **first argument** of the call on the right. A chain reads in the order things happen:

```js
let square = x => x * x
fun clamp(n, low, high) {
    return Math.min(Math.max(n, low), high)
}

let result = "12"
    |> num            // num("12")
    |> square         // square(12)
    |> clamp(0, 100)  // clamp(144, 0, 100)
print(result)         // 100
```

This is the Elixir style of pipe rather than the F# one. F#'s `x |> f a` relies on every function being curried, which would clash with Smolt's argument-count checks and make errors much harder to understand. Putting the value first needs nothing new at runtime: the parser rewrites each pipe into an ordinary call. Methods already chain with `.`, so pipes are mostly for standalone functions. An arrow lambda on the right needs parentheses, `x |> ((n) => n + 1)`, or its body would take in the rest of the chain.
