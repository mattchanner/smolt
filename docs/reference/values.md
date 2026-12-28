# Values and types

[Documentation](../README.md) > Language reference

| Type | Examples | Notes |
|---|---|---|
| number | `42`, `3.75`, `6.02e23` | Exact decimals, so `0.1 + 0.2` is `0.3`, and whole numbers of any size. See [Numbers](#numbers). |
| string | `"text"`, `"total: ${n}"`, `r"\d+"` | Escapes: `\n \t \r \" \\ \$`. Strings can't be changed. See [Strings](#strings). |
| boolean | `true`, `false` | |
| nil | `nil` | The absence of a value. |
| list | `[1, "two", nil]` | Ordered, indexed from 0. |
| set | `Set([1, 2])` | Unique values. |
| map | `{ name: "Ada", "content-type": "json" }` | Keys to values. |
| function | `fun f() {}`, `(x) => x * 2` | Functions are values. |
| class, instance | `class Shape {}`, `Shape()` | |
| enum | `Status.Shipped` | A member of an enum the script declares, `enum Status { Pending, Shipped }`, or of a .NET enum a host gives it. See [Enums](enums.md). |
| object | `order` | A .NET object, given by a host application. See [Embedding](../embedding.md). |

`type(value)` names a value's type as a string: `"number"`, `"string"`, `"boolean"`, `"nil"`, `"list"`, `"set"`, `"map"`, `"function"`, `"class"`, `"instance"`, `"module"`, `"object"`, `"enum"`, `"error"` (an [Error](errors.md#the-error-a-catch-receives)) or `"generator"` (see [Generators](functions.md#generators)). Error messages use the same names: "Cannot apply operator '*' to a string and a number". To test for a class, use [`is`](classes.md): `shape is Circle`.

**Truthiness.** Only `nil` and `false` are false. `0`, `""` and `[]` are all true. `and` and `or` stop early and return one of their operands, so `name or "anonymous"` gives a default.

**Equality.** `==` compares numbers, strings, booleans and `nil` by value, and lists, sets and maps by their contents (`[1, [2]] == [1, [2]]` is true). Instances, functions and classes are equal only to themselves. An enum member is equal only to the same member of the same enum, never to a string. Numbers compare by value, so `0.1 + 0.2 == 0.3` is true and `Math.sqrt(4) == 2` is true.

**Values that hold themselves.** A list, set or map can hold itself (`xs.add(xs)`). It prints `[...]`, `Set {...}` or `Map {...}` where it would repeat, so `[1, [...]]`, and it can still be a set item or a map key. Each level of a list, set or map counts as a call does, so comparing two different values that hold themselves, or printing or comparing a value nested deeper than calls may go (10,000 levels, 250 in a browser), is an error: "The value is nested too deeply to compare." `Json.stringify` writes at most 1,000 levels.

**Text and `+`.** `+` adds numbers. If either side is a string, the other side is converted to its printed form, so `"total: " + 3` is `"total: 3"`. With a list on the left, `+` joins two lists or appends an item. With two sets, it's their union.

## Numbers

Numbers are exact: a number written in a script is a decimal with up to 28 significant digits,
and arithmetic on exact numbers stays exact, so money adds up to the cent. `19.99 * 3` is
`59.97`, and adding `0.1` ten times gives exactly `1`. Division keeps 28 significant digits
(`1 / 3` is `0.3333333333333333333333333333`), and `**` with a whole exponent stays exact.

Whole numbers have no limit: `2 ** 100` is `1267650600228229401496703205376`, a factorial of 30
is exact, and a long run of digits in a script, `num` or JSON is read exactly. Adding,
subtracting, multiplying, `%`, and dividing when the division comes out whole keep them exact;
a power too big to work out quickly (more than 4,194,304 bits) is an error.

A number becomes a double (64-bit floating point, as in most languages) only when something
inexact touches it: a `Math` function such as `Math.sqrt` or `Math.sin`, `Math.PI`, a `double`
from .NET, or a result that isn't whole and is too large or too small for a decimal, such as
`2 ** 100 / 3` or `1 / 10 ** 30`. Arithmetic
with a double gives a double, so `Math.sqrt(2) * Math.sqrt(2)` is `2.0000000000000004`.
`Math.double(x)` makes a double on purpose, for arithmetic that must round as another language's
does: `Math.double(0.1) + 0.2` is `0.30000000000000004`.
Dividing by zero gives `Infinity` or `NaN`, as a double does. `Math.abs`, `floor`, `ceiling`,
`round`, `truncate`, `sign`, `min`, `max` and `clamp` keep an exact number exact.

Both forms are the same type, `number`, and print the same way: `2.50` prints `2.5`, and very
small numbers print in exponent form (`1E-05`), which reads back as the same number: a number
may be written with an exponent, `6.02e23`, `2.5e-3` or `1E-05`. An exact number and a double are compared as
doubles, and a set or map finds either form of an equal value, so `Set([2, Math.sqrt(4)])` holds
one item. Numbers' methods (`fixed`, `round`, `floor`, `ceiling`, `abs`, `isWhole`) work on both, and `isExact()` tells them apart: `(0.1 + 0.2).isExact()` is true, `Math.sqrt(2).isExact()` false. Nothing warns when a number becomes a double, so where exactness matters, as for money, `assert(total.isExact())` catches a double that has crept in.

A host can instead choose `NumberMode.Double` (scientific and statistical programs), which makes
numbers behave as in JavaScript: (1) a number written in a script is a double; (2) arithmetic on
numbers gives doubles, so `0.1 + 0.2` is `0.30000000000000004` and `1 / 3` is
`0.3333333333333333`; (3) numbers read from text (`num`, `Json.parse`, `Csv.parse` with
`numbers: true`) are doubles; (4) decimals and whole numbers passed in from .NET are doubles;
(5) the exception: whole numbers that built-ins make (counts, lengths, indexes, `range` items
and the like: `list.count`, `str.length`, `indexOf`) may stay exact and still report
`isExact()`, but any arithmetic on them gives a double. Whole numbers a double holds exactly (up to 2^53) print without a decimal point, as in
JavaScript.

A `_` may separate the digits of any number, `1_000_000`.
Whole numbers can also be written in hexadecimal, `0xff`, or binary, `0b1010`, up to 64 bits;
both are exact. `str(n, base)` writes a whole number in a base from 2 to 36 (`str(255, 16)` is
`"ff"`, `str(5, 2)` is `"101"`) and `num(text, base)` reads one back (`num("ff", 16)` is `255`;
a `0x` or `0b` prefix matching the base is allowed), giving `nil` if the text isn't a number in
that base. The [bitwise operators](operators.md#bits) work on whole numbers.

## Strings

A string's `length` is a property, `"hello".length` is `5`, with no brackets. Strings have the methods `upper`, `lower`, `trim`, `trimStart`, `trimEnd`, `isEmpty`, `contains`, `startsWith`, `endsWith`, `indexOf`, `lastIndexOf`, `at`, `lines` (the lines, without a last empty one), `substring` and `slice` (the same), `split`, `chars`, `replace`, `repeat`, `reverse`, `format` (below), `matches(pattern)` for a [regular expression](standard-library.md#regular-expressions), and `padStart(width, fill)` and `padEnd(width, fill)` for lining up columns (`"7".padStart(3, "0")` is `"007"`; the fill is a space if not given). `s[i]` gives a one-character string, and `s[-1]` the last. `substring`, `slice` and a list's `slice` take positions as Python does: a negative one counts from the end and one past either end stops there, so `xs.slice(0, 3)` is at most three items and `xs.slice(-2)` the last two. All of them return new strings, because strings never change.

`length` and positions count UTF-16 units, as .NET and JavaScript do, so most emoji count as two: `"👍".length` is `2`. A `for` loop over a string, `chars()`, `split("")` and `reverse()` keep each one whole, so `s.chars().count` is the number of characters.

`format` fills in values: `{}` takes the next value, `{0}` the first, and `{name}` a key of a map given as the only value, so `"{} has {} items".format(name, n)` and `"{name}: {total}".format(order)` both work; write `{{` and `}}` for braces. After a colon comes a [.NET format](https://learn.microsoft.com/dotnet/standard/base-types/formatting-types) for a number or date: `{0:N2}` is `1,234.50`, `{0:0.000}` three decimals, `{0:X}` hexadecimal and `{0:yyyy-MM-dd}` a date. A width after a comma pads the value, `{0,8}` on the left and `{0,-8}` on the right, which lines up columns.

In a string, `\n`, `\t` and `\r` are a new line, a tab and a carriage return, and `\"`, `\\` and `\$` those characters. `\u00e9` is a character by its number, as four hexadecimal digits, and `\u{1F600}` one by up to six, which reaches every character.

A raw string, `r"..."`, takes its text exactly as written: no escapes and no `${}`, so a backslash is a backslash. Use one for [regular expressions](standard-library.md#regular-expressions), `r"\d+\.\d+"`, and Windows paths, `r"C:\data\new"`. It may span lines, and can't hold a `"`. Any string may span lines; `dedent()` takes off the indent its lines share, and an empty first line, so text written indented inside a function comes out flush.

`s.code()` gives the Unicode code point of the first character, or of the one at an index with `s.code(i)`, and `char(code)` turns a code point back into a string: `"A".code()` is `65` and `char(97)` is `"a"`. For turning many characters into bytes and back, see [`Bytes`](standard-library.md#binary-data).

## String interpolation

`${...}` puts the value of any expression into a string, in its printed form: `"${name} has ${items.count} items"`. Write `\$` for a dollar sign that doesn't start one.

## Numbers

Numbers have `fixed(digits)`, which gives a string with exactly that many decimals (`3.14159.fixed(2)` is `"3.14"`, `2.fixed(1)` is `"2.0"`), `round()` and `round(digits)`, `floor`, `ceiling`, `abs`, `isWhole` and `isExact`. Halves round away from zero.
