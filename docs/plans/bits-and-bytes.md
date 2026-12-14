# Bits and bytes

Status: built on `feature/bits-bytes-encoding`.

Solving levels 0 to 21 of the [Python Challenge](http://www.pythonchallenge.com/) in Smolt showed
where the language runs short. Each level's `lib/` folder held the code that had to be written by
hand, and most of it fell into two groups: puzzles that really are specific (image formats,
archives, serialisation formats), and general gaps that any script handling files or network data
would hit. This plan fills the second group.

What the puzzles needed and Smolt lacked:

- **Bits.** No bitwise operators or hexadecimal literals, so a CRC, a bit mask or a pixel's
  colour was arithmetic with `%` and `/ 2`, and decoding a byte meant a loop.
- **Bytes.** Text and files were strings only. Reading a picture, an archive or a download meant
  importing .NET (`System.IO.File`, `System.Text.Encoding`, `System.BitConverter`) and copying
  the result into a list. Character codes needed .NET too.
- **Http.** A response gave text only, so a binary download was mangled; basic authentication
  had to be built by hand with a base64 header, and cookies parsed from `set-cookie`.
- **Encodings.** Base64, hexadecimal and Latin-1 were each a .NET import.
- **Lists.** `sum`, `min`, `max`, `findIndex`, `zip`, `chunk` and `unique` were written again in
  most levels.
- **Interop.** A .NET object that is also a collection, such as `HttpHeaders`, was copied into a
  list and lost its methods, and there was no way to dispose of what a script opened.

## Steps

1. **Bitwise operators and literals**: `&`, `|`, `~` (exclusive or; not as a prefix), `<<`,
   `>>`, their compound assignments, `0x` and `0b` literals, and `str`/`num` with a base.
   Whole numbers within 64 bits; a number up to 2^64 - 1 is read as its bit pattern, so a 64-bit
   mask written in hexadecimal works.
2. **Character codes and bytes**: `char(code)`, `code(index)` and `reverse()` on strings;
   `File.readBytes`, `writeBytes` and `appendBytes`; a `Bytes` module.
3. **Http**: `bytes` and `cookies` on a response, text decoded by its charset, an `auth` option.
4. **Encodings**: in `Bytes` (`hex`, `base64`, `fromText`/`toText` in an encoding), plus a
   `Compress` module over .NET's gzip, zlib, deflate and Brotli streams, which costs little.
5. **List helpers**: `findIndex`, `sum`, `min`/`max` with a key, `unique`, `chunk`, `zip`,
   `repeat`.
6. **Interop**: an enumerable .NET type with methods of its own stays an object (with `for` and
   `toList()`), and `using (let x = ...) { }` disposes of it.

## Decisions

- **Bytes are a list of numbers, not a new type.** A byte type would need a new `SmoltObject`
  kind, printing, tooling, snapshots and conversions; a list already works with every list method
  and with `Interop`'s `byte[]` conversions. `Bytes` is a module of functions over such lists.
  Memory limits count each byte as a value (`Interpreter.BytesPerItem`).
- **`Math.min` and `Math.max` stay at two arguments.** Module functions have no rest parameters,
  and `[a, b, c].max()` does more (a key, any number of items).
- **No URL decoding or `Encoding` module.** Hexadecimal and base64 sit in `Bytes`; Latin-1
  decoding covers what URL-encoded bytes were needed for.
- **`using` is a contextual word**, matched before `(` and `let`, so existing names `using` still
  work.
- **A line starting with `~` or `-` starts a new statement**, like `(` and `[`, as either can
  start one.

## Left out

These were specific to the puzzles, and a script needing them can import .NET or a module
assembly: image decoding (PNG, GIF, BMP pixel access), bzip2, ZipCrypto archives, Python's pickle,
XML-RPC and text diffs.
