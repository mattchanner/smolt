# The standard library

[Documentation](../README.md) > Language reference

## Built-ins

| | |
|---|---|
| `print(value, ...)` | Print the values on one line, separated by spaces, then a new line; `print()` prints an empty line. Strings print without quotes, other values as `str` writes them. It is a function, so it can be passed along (`xs.forEach(print)`) or piped into (`total \|> print`). Before 0.2 it was a statement, `print value`; that form still runs, with a warning and a quick fix, until the next minor release. |
| `str(x)`, `num(s)`, `type(x)` | Convert to a string; to a number (`nil` if it isn't one); name the type (see [Values](values.md); a host's enum value is `"enum"`). |
| `input()`, `input(prompt)` | Read a line typed by the user (`nil` at the end of input). |
| `Math` | `abs`, `floor`, `ceiling`, `round(x)` and `round(x, digits)`, `sqrt`, `pow`, `min`, `max`, `clamp`, logarithms, trigonometry, and `PI`, `E` and `tau`. `abs`, `floor`, `ceiling`, `round`, `truncate`, `sign`, `min`, `max` and `clamp` keep an exact number exact; the rest give doubles (see [Numbers](values.md#numbers)). |
| `Random` | `next()`, `between(min, max)`, `choice(list)`, `shuffle(list)`, and `seed(n)` for repeatable runs. |
| `File` | `read`, `lines`, `write`, `append`, `exists`, `copy(from, to)` and `move(from, to)`, which replace a file already there only when given `true` as a third argument, `delete`, `size` in bytes, and `modified` in seconds since 1970, as `clock()` gives. Relative paths start from the script's folder. |
| `Dir` | `list(path)` gives the names in a folder; `files(path)`, `files(path, "*.json")` and `files(path, "*.json", true)` give full paths of files, the last including the folders below. `create` makes a folder and those above it, `delete(path)` an empty one (`delete(path, true)` everything in it), and `exists` checks. |
| `Path` | `join(a, b)` (up to four parts), `name`, `extension`, `folder` and `full`. These work on the text and don't look at the disk, except that `full` starts from the script's folder. |
| `Env` | `get(name)` reads an environment variable (`nil` if it isn't set), and `get(name, default)` gives the default instead; keep secrets there rather than in scripts. `Env.args` is the list of arguments given after the script's name. `Env.set(name, value)` sets one for the rest of the script and the programs it runs (`nil` removes it). `Env.stdin()` reads the rest of standard input as one string, so `cat data.csv \| smolt report.smolt` works, and `Env.stdinLines()` as a list of lines. `Env.exit(code)` ends the script at once with that exit code (0 when left out, at most 255), which `smolt` returns to the shell; nothing catches it and `finally` blocks don't run. |
| `Shell` | `run(program, args)` runs a program and `sh(command)` a command line through the system's shell, and each waits for it to finish and returns its `code`, `output`, `errors` and `ok`. See [Running programs](#running-programs). |
| `Json` | `parse(text)` makes maps, lists and `nil` from JSON, with numbers exact where a decimal holds them, and an error names the line and column of a mistake. `stringify(value)` writes compact JSON, and `stringify(value, 2)` indents it by two spaces. |
| `Regex` | Regular expressions: `test(pattern, text)`, `find` (the first match, or `nil`), `findAll`, `replace(pattern, text, replacement)`, `split` and `escape`, with flags such as `"i"` as an optional last argument. See [Regular expressions](#regular-expressions). |
| `Date` | `now()` (UTC), `local()`, `today()`, `of(year, month, day)` with an optional hour, minute and second, `parse(text)` and `fromTimestamp(seconds)`. A date has `year`, `month`, `day`, `hour`, `minute`, `second`, `dayOfWeek` and `timestamp`; `format("dd MMM yyyy")` and `iso()` write it; `addDays`, `addHours`, `addMinutes`, `addSeconds` and `addMonths` return a new date; `secondsUntil(other)`, `daysUntil(other)`, `isBefore`, `isAfter` and `isSame` compare two. |
| `range(end)`, `range(start, end)`, `range(start, end, step)` | A list of numbers counting up to, but not including, `end`. |
| `clock()` | Seconds since 1970, for timing code. |
| `help(x)`, `help()` | Print what `x` is and what it has, with documentation: a module's functions and values, a class's methods (inherited ones marked), an instance's fields, a function's parameters. With nothing, list the built-ins. |
| `dir(x)`, `dir()` | A list of the names you can write after `x.`; with nothing, the global variables. |
| `assert(condition)`, `assert(condition, message)` | Stop with "Assertion failed" and the message when the condition is false or `nil`. |

The `//` lines directly above a function, class, method or `let` holding a lambda are its documentation, which `help` prints and the editor shows on hover:

```
// Adds a and b; b is 1 if not given.
fun add(a, b = 1) { return a + b }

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

## Regular expressions

`Regex` matches text against a pattern written in [.NET's regular expression language](https://learn.microsoft.com/dotnet/standard/base-types/regular-expression-language-quick-reference), given as a string. A backslash in a Smolt string is written twice, so the pattern `\d+` is `"\\d+"`.

```js
let month = "^\\d{4}-\\d\\d$"
print(Regex.test(month, "2024-05")) // true
// true: s.matches is Regex.test
print("Hello".matches("^hello", "i"))

let date = Regex.find(
    "(?<year>\\d{4})-(\\d\\d)",
    "due 2024-05-31"
)
print(date.value)      // 2024-05
print(date.index)      // 4
print(date.groups)     // ["05", "2024"]
print(date.named.year) // 2024

let found = Regex.findAll("\\d+", "a1b22")
// ["1", "22"]
print(found.map(m => m.value))

let swapped = Regex.replace(
    "(\\w+)@(\\w+)", "ada@home", "$2: $1"
)
print(swapped) // home: ada
let doubled = Regex.replace(
    "\\d+", "3 pears",
    m => str(num(m.value) * 2)
)
print(doubled) // 6 pears

// ["a", "b", "c"]
print(Regex.split("\\s*,\\s*", "a , b,c"))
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

The options are `headers`, `query`, a body as `json` (any value, sent as JSON), `form` (a map, sent as a form) or `body` (a string), `timeout` in seconds (100 if not given) and `token`. A response has `status`, `ok` (true for 200 to 299), `headers` (a map by lower case name), `text` and `json()`. A status that isn't a success is returned, not thrown, so a test can check for a 404; a server that can't be reached, or a request that takes longer than its timeout, is an error that `try` can catch.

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
