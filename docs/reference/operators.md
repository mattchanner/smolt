# Operators

[Documentation](../README.md) > Language reference

From loosest to tightest:

| Operators | |
|---|---|
| `=` `+=` `-=` `*=` `/=` `%=` `**=` `^=` `??=` `&=` `\|=` `<<=` `>>=` | assignment (right to left); `a ??= b` sets `a` to `b` only when `a` is `nil` |
| `? :` | `cond ? a : b`, right to left |
| `??` | `a ?? b` is `b` only when `a` is `nil` |
| `\|>` | pipeline (left to right) |
| `or`, `and` | logical, stopping early |
| `==` `!=` `in` `is` | equality; `x in xs` is true when a list or set holds `x`, a map has the key `x`, or a string contains the text `x`; `x is Shape` is true when `x` is an instance of the class `Shape` or of a class that inherits from it, and `x is number` when it is a number ([Classes](classes.md)) |
| `<` `<=` `>` `>=` | comparison of numbers, of strings, or of instances whose class has `compare(other)` ([Classes](classes.md#ordering)) |
| `\|` | bitwise or |
| `~` | bitwise exclusive or |
| `&` | bitwise and |
| `<<` `>>` | shifts |
| `+` `-` | |
| `*` `/` `%` | `%` is the remainder |
| `-x` `!x` `~x` `++x` `--x` | prefix; `~x` is bitwise not |
| `**` `^` | power, right to left: `2 ** 3 ** 2` is `2 ** 9` |
| `x++` `x--` | postfix |
| `f()` `a.b` `a[i]` `a?.b` `a?.[i]` | calls, properties, indexing; `?.` gives `nil` when `a` is `nil`, skipping the rest of the chain |

`**` and `^` are the same operator: `**` is the spelling to prefer, as in Python and JavaScript, and `^` is kept for the scripts that use it. Either binds tighter than a minus sign in front of it, so `-2 ** 2` is `-4`, as in maths. In C#, Java and JavaScript `^` is exclusive or; in Smolt that is `~` (below).

`??` differs from `or` in treating `false`, `0` and `""` as values: `settings.volume ?? 5` keeps a volume of `0`. `?.` goes with it for values that may be missing: `response.json()?.user?.name ?? "anonymous"` gives the name, or "anonymous" if the user or the name is missing. When the value left of a `?.` is `nil`, nothing more of the chain runs, not even the arguments of a call in it. A compound assignment works out its target once, so `counts[next()] += 1` calls `next` once. `??=` fills in what is missing: `options.retries ??= 3` leaves a retries already set alone, and doesn't even work out the value on the right then.

## Bits

`&`, `|`, `~`, `<<` and `>>` work on whole numbers as 64-bit two's complement integers, as
binary formats, checksums and flags need. `~` between two values is exclusive or, and before one
it is not, as in Lua: `^` was already the power operator before `**` was added. They bind looser than arithmetic and
tighter than comparisons, as in Python, so `x & 1 == 1` is `(x & 1) == 1` and `n >> 8 & 0xff`
is the second byte of `n`.

```js
let flags = 0b0101
print(flags & 0b0100)  // 4
print(flags | 0b0010)  // 7
print(flags ~ 0b1111)  // 10
print(~0)              // -1
print(1 << 10)         // 1024
print(-16 >> 2)        // -4: keeps the sign
let mask = 0xff
mask &= 0x0f
```

An operand that isn't a whole number, or doesn't fit in 64 bits, is an error, as is a `<<` whose
result doesn't fit. A number from 2^63 to 2^64 - 1, such as `0xFFFFFFFFFFFFFFFF`, gives its bits
as an unsigned number would. `>>` rounds down, so a negative number stays negative. Results are
exact numbers. Like `-`, a `~` starting a line starts a new statement.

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
