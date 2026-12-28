# The standard library

[Documentation](../README.md) > Language reference

## Built-ins

| | |
|---|---|
| `print(value, ...)` | Print the values on one line, separated by spaces, then a new line; `print()` prints an empty line. Strings print without quotes, other values as `str` writes them. It is a function, so it can be passed along (`xs.forEach(print)`) or piped into (`total \|> print`). Before 0.2 it was a statement, `print value`; that form still runs, with a warning and a quick fix, until the next minor release. |
| `str(x)`, `num(s)`, `type(x)` | Convert to a string; to a number (`nil` if it isn't one); name the type (see [Values](values.md); a host's enum value is `"enum"`). `str(n, base)` and `num(text, base)` write and read whole numbers in a base from 2 to 36: `str(255, 16)` is `"ff"`. |
| `char(code)` | The one-character string for a Unicode code point: `char(65)` is `"A"`. A string's `code()` goes the other way. |
| `input()`, `input(prompt)` | Read a line typed by the user (`nil` at the end of input). |
| `Math` | `abs`, `floor`, `ceiling`, `round(x)` and `round(x, digits)`, `sqrt`, `pow`, `min`, `max`, `clamp`, logarithms, trigonometry, `double(x)` (the number as a double, for matching another language's floating-point results), and `PI`, `E` and `tau`. `abs`, `floor`, `ceiling`, `round`, `truncate`, `sign`, `min`, `max` and `clamp` keep an exact number exact; the rest give doubles (see [Numbers](values.md#numbers)). |
| `Random` | `next()`, `between(min, max)`, `choice(list)`, `shuffle(list)`, and `seed(n)` for repeatable runs. `uuid()` gives a new id such as `"0b5e6d1c-..."`, and `bytes(count)` a list of random bytes for keys and tokens; both come from the system's secure generator, so `seed` doesn't repeat them. |
| `File` | `read`, `lines`, `write`, `append`, `exists`, `copy(from, to)` and `move(from, to)`, which replace a file already there only when given `true` as a third argument, `delete`, `size` in bytes, and `modified` in seconds since 1970, as `clock()` gives. `temp()` makes a new empty file in the temporary folder and returns its path, and `temp(".csv")` gives it that extension. `readBytes`, `writeBytes` and `appendBytes` read and write a file as a list of bytes (see [Binary data](#binary-data)). Relative paths start from the script's folder. |
| `Dir` | `list(path)` gives the names in a folder; `files(path)`, `files(path, "*.json")` and `files(path, "*.json", true)` give full paths of files, the last including the folders below. `create` makes a folder and those above it, `delete(path)` an empty one (`delete(path, true)` everything in it), and `exists` checks. |
| `Path` | `join(a, b)` (up to four parts), `name`, `extension`, `folder` and `full`. These work on the text and don't look at the disk, except that `full` starts from the script's folder. |
| `Env` | `get(name)` reads an environment variable (`nil` if it isn't set), and `get(name, default)` gives the default instead; keep secrets there rather than in scripts. `Env.args` is the list of arguments given after the script's name. `Env.os` is `"windows"`, `"linux"`, `"macos"`, `"browser"` or `"other"`, `Env.home` the user's home folder and `Env.temp` the folder for temporary files. `Env.set(name, value)` sets one for the rest of the script and the programs it runs (`nil` removes it). `Env.stdin()` reads the rest of standard input as one string, so `cat data.csv \| smolt report.smolt` works, and `Env.stdinLines()` as a list of lines. `Env.exit(code)` ends the script at once with that exit code (0 when left out, at most 255), which `smolt` returns to the shell; nothing catches it and `finally` blocks don't run. |
| `Shell` | `run(program, args)` runs a program and `sh(command)` a command line through the system's shell, and each waits for it to finish and returns its `code`, `output`, `errors` and `ok`. See [Running programs](#running-programs). |
| `Json` | `parse(text)` makes maps, lists and `nil` from JSON, with numbers exact where a decimal holds them, and an error names the line and column of a mistake. `stringify(value)` writes compact JSON, and `stringify(value, 2)` indents it by two spaces. An instance of a class is written as its fields, without the private ones, and a date as ISO text. |
| `Csv` | `parse(text)` reads CSV into a list with a map per row, keyed by the first row's names; fields in quotes may hold commas, `""` for a quote, and line breaks. Options: `header: false` gives a list per row instead, `numbers: true` reads fields that are numbers as numbers, and `separator: ";"` (or `"\t"`) reads another separator. `stringify(rows)` writes lists or maps (with a header row of their keys) back, quoting fields that need it; it takes `header` and `separator` too. `Csv.parse(File.read("orders.csv"), { numbers: true })` |
| `Hash` | `sha256(data)`, `sha384`, `sha512`, `sha1` and `md5` hash text (as UTF-8) or a list of bytes, written as hex, or as `"base64"` or `"bytes"` when given as a second argument. `hmac(algorithm, key, data)` signs data with a key, as webhooks and web APIs ask: `Hash.hmac("sha256", secret, body)`. `same(a, b)` compares two signatures without giving away, by how long it takes, where they differ. |
| `Regex` | Regular expressions: `test(pattern, text)`, `find` (the first match, or `nil`), `findAll`, `replace(pattern, text, replacement)`, `split` and `escape`, with flags such as `"i"` as an optional last argument. See [Regular expressions](#regular-expressions). |
| `Bytes` | Binary data as lists of bytes: text in an encoding, whole numbers stored in bytes, hexadecimal, base64, `find` and `crc32`. See [Binary data](#binary-data). |
| `Log` | `debug(message)`, `info`, `warn` and `error`, each with an optional map of fields: `Log.warn("stock is low", { sku: "A1", left: 2 })`. The program running the script decides where they go; `smolt` writes them to standard error as `warn: stock is low sku=A1 left=2`, which also gives a script a way to write there. |
| `Compress` | `compress(bytes, format)` and `decompress(bytes, format)` for `"gzip"` (the default), `"zlib"`, `"deflate"` and `"brotli"`. |
| `Date` | `now()` (UTC), `local()`, `today()`, `of(year, month, day)` with an optional hour, minute, second and time zone, `parse(text)`, or `parse(text, zone)` for text with no offset of its own, and `fromTimestamp(seconds)`. A date has `year`, `month`, `day`, `hour`, `minute`, `second`, `dayOfWeek` and `timestamp`; `format("dd MMM yyyy")` and `iso()` write it; `addDays`, `addHours`, `addMinutes`, `addSeconds` and `addMonths` return a new date; `secondsUntil(other)`, `daysUntil(other)`, `isBefore`, `isAfter` and `isSame` compare two. Dates also take operators: `later - earlier` is the seconds between them, `date + 3600` and `date - 60` move a date by seconds, `<` and the rest put dates in order (so `sort`, `min` and `max` work on them), and `==` is true for the same moment. `date.inZone("Europe/London")` is the same moment on that zone's clocks, and `zone` the zone's name. In a zone, `addDays` and `addMonths` keep the clock's time when the clocks change, while `addHours` and `+` count real time. |
| `range(end)`, `range(start, end)`, `range(start, end, step)` | A list of numbers counting up to, but not including, `end`. |
| `clock()` | Seconds since 1970, for timing code. |
| `sleep(seconds)` | Wait that long (`sleep(0.5)` is half a second). Stopping the script or its time limit ends the wait. |
| `help(x)`, `help()` | Print what `x` is and what it has, with documentation: a module's functions and values, a class's methods (inherited ones marked), an instance's fields, a function's parameters. With nothing, list the built-ins. |
| `dir(x)`, `dir()` | A list of the names you can write after `x.`; with nothing, the global variables. |
| `assert(condition)`, `assert(condition, message)` | Stop with "Assertion failed" and the message when the condition is false or `nil`. With no message, a comparison shows its two values: "Assertion failed: 3 == 4 is false." |
| `assertThrows(function)`, `assertThrows(function, message)` | Call the function and return what it throws, or stop with "Assertion failed" if it throws nothing: `assertThrows(() => parse("x")).kind`. |
| `Error(message)`, `Error(message, kind)`, `Error(message, kind, cause)` | An error to `throw`, with `message`, `kind`, `cause`, `line`, `column`, `file` and `stack`: what a `catch` receives for a runtime error. See [Errors](errors.md#the-error-a-catch-receives). |

The `//` lines directly above a function, class, method or `let` holding a lambda are its documentation, which `help` prints and the editor shows on hover:

```
// Adds a and b; b is 1 if not given.
fun add(a, b = 1) {
    return a + b
}

help(add)
// add(a, b = 1)
//     Adds a and b; b is 1 if not given.

dir(Json) // ["parse", "stringify"]
```

## What a host gives

An application that embeds Smolt can add its own globals, modules and types (see
[Embedding](../embedding.md)). Some things come with them:

| | |
|---|---|
| A type the host added, as `Discount` | `Discount(...)` makes one, `Discount.name` reads a static member, `d is Discount` tests a value. |
| An enum the host added, as `Status` | `Status.Shipped` and the other values, `Status.values()`, and `Status.parse(name)` (`nil` for a name it doesn't have). A flags enum's value has `has(flag)`: `access.has(Access.Write)`. |
| An object with .NET events | `obj.on(event, handler)` calls the handler each time the event happens; `obj.off(event, handler)` stops it and returns whether it was there. |
| A list or dictionary from the host | The host's own, so changes reach it; each item must fit its type. |
| An object that holds items and has methods of its own, such as an `HttpClient`'s `defaultRequestHeaders` | Stays an object, so its methods can be called; `for (let x in obj)` goes through its items and `obj.toList()` copies them. Other sequences, such as LINQ results, a `Queue` or a `HashSet`, come in as lists and sets. |

## Binary data

Files, downloads and network formats are bytes: Smolt holds them as a list of numbers from 0 to 255, which `File.readBytes` and an Http response's `bytes` give and `File.writeBytes` takes. The list methods work on them as on any list, and `Bytes` does the rest:

| | |
|---|---|
| `fromText(text, encoding)`, `toText(bytes, encoding)` | Text to bytes and back, in `"utf-8"` (the default), `"latin1"` (one byte a character, so any bytes can be read as text), `"ascii"`, `"utf-16"`, `"utf-16be"` or `"utf-32"`. |
| `uint(bytes, offset, size, order)`, `int(...)` | The whole number stored in `size` bytes (1 to 8) at `offset`, least significant byte first unless `order` is `"big"`; `int` reads a negative number in two's complement. |
| `fromInt(value, size, order)` | The bytes that store a whole number, for writing a file's header. |
| `hex(bytes, separator)`, `fromHex(text)` | Hexadecimal, two digits a byte: `Bytes.hex([120, 156])` is `"789c"`. |
| `base64(bytes)`, `fromBase64(text)` | Base64, as email attachments and data URLs carry bytes. |
| `find(bytes, pattern, start)` | Where a list of bytes, or text read as latin1, first appears at or after `start`, or `-1`. |
| `crc32(bytes)` | The CRC-32 checksum that zip, gzip and PNG files use. |

```js
let data = File.readBytes("picture.bmp")
print(Bytes.toText(data.slice(0, 2)))  // BM
let width = Bytes.uint(data, 18, 4)
let height = Bytes.int(data, 22, 4)

let packed = Http.get(url).bytes
let text = Bytes.toText(
    Compress.decompress(packed, "zlib"))
```

The [bitwise operators](operators.md#bits), `0x` literals and a string's `code()` with `char(code)` go with them for formats `Bytes` doesn't read.

## Regular expressions

`Regex` matches text against a pattern written in [.NET's regular expression language](https://learn.microsoft.com/dotnet/standard/base-types/regular-expression-language-quick-reference), given as a string. Write patterns as raw strings, `r"\d+"`, which take backslashes as written; in an ordinary string each backslash is doubled, `"\\d+"`.

```js
let month = r"^\d{4}-\d\d$"
print(Regex.test(month, "2024-05")) // true
// true: s.matches is Regex.test
print("Hello".matches("^hello", "i"))

let date = Regex.find(
    r"(?<year>\d{4})-(\d\d)",
    "due 2024-05-31"
)
print(date.value)      // 2024-05
print(date.index)      // 4
print(date.groups)     // ["05", "2024"]
print(date.named.year) // 2024

let found = Regex.findAll(r"\d+", "a1b22")
// ["1", "22"]
print(found.map(m => m.value))

let swapped = Regex.replace(
    r"(\w+)@(\w+)", "ada@home", "$2: $1"
)
print(swapped) // home: ada
let doubled = Regex.replace(
    r"\d+", "3 pears",
    m => str(num(m.value) * 2)
)
print(doubled) // 6 pears

// ["a", "b", "c"]
print(Regex.split(r"\s*,\s*", "a , b,c"))
print(Regex.escape("1+1")) // 1\+1
```

- `test(pattern, text)` is true if the pattern matches anywhere in the text; `s.matches(pattern)` is the same on a string.
- `find(pattern, text)` gives the first match, or `nil`. A match has `value` (the text matched), `index` (where it starts, from 0), `groups` (a list of the numbered groups' text, starting with group 1, so `groups[0]` is `$1`; `nil` for a group that took no part) and `named` (a map of the named groups, `(?<name>...)`). .NET numbers named groups after the unnamed ones, so they come last in `groups`. (`match` is a keyword, which is why these are `find` and `findAll`.)
- `findAll(pattern, text)` gives a list of every match.
- `replace(pattern, text, replacement)` replaces every match. A replacement string uses .NET's references: `$1` for a group, `$0` for the whole match, `$$` for a dollar sign and `\${name}` for a named group. Write that last one with the backslash, because `${` in a Smolt string starts interpolation. The replacement can instead be a function, given each match and returning its replacement.
- `split(pattern, text)` cuts the text at each match; groups in the pattern are kept in the list as pieces of their own.
- `escape(text)` escapes the characters that mean something in a pattern, so a pattern made from it matches the text exactly.

Each function takes optional flags as its last argument, a string of letters in any order: `i` ignores case, `m` makes `^` and `$` match at the start and end of each line, `s` lets `.` match a line break, and `x` ignores spaces and `#` comments in the pattern. `Regex.test("^a.b$", "A\nB", "is")` is true.

A pattern that isn't valid is an error saying what is wrong and where, and a match taking longer than a second is stopped with an error naming the pattern, so a pattern that backtracks without end can't hang a script. Both can be caught with `try`. Patterns are compiled once and kept, so using the same one in a loop is cheap.

## Running programs

`Shell.run(program, args)` starts a program with a list of arguments, which need no quoting, and
waits for it. `Shell.sh(command)` runs a command line through the system's shell (`cmd` on
Windows, `sh` elsewhere), for pipes and redirection. Both return a result with the program's exit
`code`, `ok` (the code is 0), its `output` and `errors` (what it wrote to standard output and
standard error) and `lines()` (the output's lines). A program that fails is not an error, so
check `ok`; one that can't be started is.

```js
let git = ["status", "--short"]
let status = Shell.run("git", git)
if (!status.ok) {
    print(status.errors)
    Env.exit(1)
}
for (let line in status.lines())
    print("changed: ${line}")

let log = "git log --oneline | wc -l"
let count = Shell.sh(log).output.trim()
```

Each takes a map of options last:

| Option | |
|---|---|
| `cwd` | The folder to run in, relative to the script's folder. |
| `input` | Text written to the program's standard input. |
| `env` | A map of environment variables to add for the program; `nil` removes one. |
| `timeout` | Seconds to wait; the program is ended and it is an error after that. |
| `echo` | `true` prints each line of output as it comes, as well as keeping it, for long builds. |

Stopping the script ends the program and anything it started. `Shell` isn't in a host's safe
set of built-ins, so the playground doesn't have it.

## Calling web APIs

`Http` has `get`, `post`, `put`, `patch` and `delete`, each taking a URL and, optionally, a map of options, and `request(method, url, options)` for any other method.

```js
let url = "https://api.example.com/tickets"
let response = Http.get(url, {
    // added to the URL
    query: { status: "open" },
    headers: { Accept: "application/json" },
    // sent as "Authorization: Bearer ..."
    token: Env.get("API_TOKEN")
})
if (response.ok) {
    for (let ticket in response.json()) {
        print(ticket.title)
    }
} else {
    print("Failed with ${response.status}:",
        response.text)
}
```

The options are `headers`, `query`, a body as `json` (any value, sent as JSON), `form` (a map, sent as a form) or `body` (a string), `timeout` in seconds (100 if not given), `token`, and `auth`, a user name and password sent as basic authentication: `{ auth: ["ada", Env.get("PASSWORD")] }`. A response has `status`, `ok` (true for 200 to 299), `headers` (a map by lower case name), `cookies` (the cookies it sets, by name), `text` (decoded with the character set the response names, or as UTF-8), `bytes` (the body as a list of bytes, for pictures, archives and other files that aren't text) and `json()`. A status that isn't a success is returned, not thrown, so a test can check for a 404; a server that can't be reached, or a request that takes longer than its timeout, is an error that `try` can catch.

A script embedded in an application may send only what its host allows: some URLs, GET alone unless other methods are allowed, a few headers (`token` and `auth` need `Authorization` allowed), and responses up to a size. A request the host doesn't allow is an error of kind `"refused"`, and with no policy at all every request is refused. The `smolt` command, the debugger and the Smolt editor allow everything. [Embedding Smolt](../embedding.md#files-and-web-requests-within-limits) has how a host sets this up.

`Http.all(requests)` sends several requests at once and returns their responses in the same order. Each request is a URL, sent as a GET, or a map with `url` and, optionally, `method` and the options above. At most 8 are in flight at a time; `Http.all(requests, { limit: 3 })` changes that. When any fail, the first failure's error is raised after the rest have finished.

```js
let url = "https://api.example.com/tickets"
let pages = Http.all(
    range(1, 6).map(n => "${url}?page=${n}")
)
for (let page in pages) {
    for (let ticket in page.json()) {
        print(ticket.title)
    }
}
```

Every `Http` call waits for its response before the script goes on: Smolt has no `async` or `await`, and a script does one thing at a time. `Http.all` is how a script has several requests in flight; it goes on once they have all finished. To work on responses while others are still coming, a host can give scripts a function that fetches in parallel and calls the script back with each one: [Concurrency inside a script](../embedding.md#concurrency-inside-a-script).

`OAuth` gets access tokens. Each function returns a token to pass to `Http` as `token`; when the access token expires it fetches a new one by itself, with the refresh token if the server gave one, or else by asking again.

```js
let login = "https://login.example.com"
let tokenUrl = "${login}/oauth2/token"

// A service calling an API as itself.
let service = OAuth.clientCredentials(
    tokenUrl, "my-client",
    Env.get("CLIENT_SECRET")
)

// A user, by username and password (the
// resource owner password grant).
let user = OAuth.password(
    tokenUrl, "my-client",
    "ada@example.com",
    Env.get("ADA_PASSWORD")
)

// A user signing in through the browser
// (the authorization code grant, with
// PKCE).
let signedIn = OAuth.authorizationCode(
    "${login}/oauth2/authorize",
    tokenUrl, "my-client",
    { scopes: ["openid", "profile", "api"] }
)

let me = Http.get(
    "https://api.example.com/me",
    { token: signedIn }
)
print(me.json())
```

The last argument of each is an optional map of options: `secret` (the client secret, for `password` and `authorizationCode`), `scopes` (a list or a space-separated string), `params` (extra form fields, such as `audience` or `resource`) and `auth` (`"basic"` to send the client id and secret in a Basic header instead of the form). `authorizationCode` opens the browser at the sign-in page, prints the address in case it doesn't open, and waits for the browser to come back to `http://127.0.0.1` on a free port at `/callback`; set `redirectUri`, such as `"http://localhost:8400/callback"`, if the client only allows ones registered in advance, and `timeout` for how many seconds to wait (300 if not given). A token has `accessToken`, `expiresAt` (in seconds since 1970, or `nil`) and `refresh()`. A refused request is an error naming the server's reason, such as `invalid_client (Bad secret)`.
