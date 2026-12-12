# Values and types

[Documentation](../README.md) > Language reference

| Type | Examples | Notes |
|---|---|---|
| number | `42`, `3.75` | All numbers are 64-bit floating point. |
| string | `"text"`, `"total: ${n}"` | Escapes: `\n \t \r \" \\ \$`. Strings can't be changed. |
| boolean | `true`, `false` | |
| nil | `nil` | The absence of a value. |
| list | `[1, "two", nil]` | Ordered, indexed from 0. |
| set | `Set([1, 2])` | Unique values. |
| map | `{ name: "Ada", "content-type": "json" }` | Keys to values. |
| function | `fun f() {}`, `(x) => x * 2` | Functions are values. |
| class, instance | `class Shape {}`, `Shape()` | |

`type(value)` names a value's type as a string.

**Truthiness.** Only `nil` and `false` are false. `0`, `""` and `[]` are all true. `and` and `or` stop early and return one of their operands, so `name or "anonymous"` gives a default.

**Equality.** `==` compares numbers, strings, booleans and `nil` by value, and lists, sets and maps by their contents (`[1, [2]] == [1, [2]]` is true). Instances, functions and classes are equal only to themselves. Numbers compare exactly, so `0.1 + 0.2 == 0.3` is false, as in most languages.

**Text and `+`.** `+` adds numbers. If either side is a string, the other side is converted to its printed form, so `"total: " + 3` is `"total: 3"`. With a list on the left, `+` joins two lists or appends an item. With two sets, it's their union.

## Strings

Strings have `length`, `upper`, `lower`, `trim`, `contains`, `startsWith`, `endsWith`, `indexOf`, `substring`, `split`, `chars`, `replace`, `repeat`, `matches(pattern)` for a [regular expression](standard-library.md#regular-expressions), and `padStart(width, fill)` and `padEnd(width, fill)` for lining up columns (`"7".padStart(3, "0")` is `"007"`; the fill is a space if not given). `s[i]` gives a one-character string, and `s[-1]` the last. `substring` and a list's `slice` take positions as Python does: a negative one counts from the end and one past either end stops there, so `xs.slice(0, 3)` is at most three items and `xs.slice(-2)` the last two. All of them return new strings, because strings never change.

## String interpolation

`${...}` puts the value of any expression into a string, in its printed form: `"${name} has ${items.count()} items"`. Write `\$` for a dollar sign that doesn't start one.

## Numbers

Numbers have `fixed(digits)`, which gives a string with exactly that many decimals (`3.14159.fixed(2)` is `"3.14"`, `2.fixed(1)` is `"2.0"`), `round()` and `round(digits)`, `floor`, `ceiling`, `abs` and `isWhole`. Halves round away from zero.
