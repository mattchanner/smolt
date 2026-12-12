# The standard library

[Documentation](../README.md) > Language reference

## Built-ins

| | |
|---|---|
| `print value` | A statement, not a function: prints the value and a new line. |
| `str(x)`, `num(s)`, `type(x)` | Convert to a string; to a number (`nil` if it isn't one); name the type. |
| `input()`, `input(prompt)` | Read a line typed by the user (`nil` at the end of input). |
| `Math` | `abs`, `floor`, `ceiling`, `round(x)` and `round(x, digits)`, `sqrt`, `pow`, `min`, `max`, `clamp`, logarithms, trigonometry, and `PI`, `E` and `tau`. `abs`, `floor`, `ceiling`, `round`, `truncate`, `sign`, `min`, `max` and `clamp` keep an exact number exact; the rest give doubles (see [Numbers](values.md#numbers)). |
| `Random` | `next()`, `between(min, max)`, `choice(list)`, `shuffle(list)`, and `seed(n)` for repeatable runs. |
| `File` | `read`, `lines`, `write`, `append`, `exists`, `copy(from, to)` and `move(from, to)`, which replace a file already there only when given `true` as a third argument, `delete`, `size` in bytes, and `modified` in seconds since 1970, as `clock()` gives. Relative paths start from the script's folder. |
| `Dir` | `list(path)` gives the names in a folder; `files(path)`, `files(path, "*.json")` and `files(path, "*.json", true)` give full paths of files, the last including the folders below. `create` makes a folder and those above it, `delete(path)` an empty one (`delete(path, true)` everything in it), and `exists` checks. |
| `Path` | `join(a, b)` (up to four parts), `name`, `extension`, `folder` and `full`. These work on the text and don't look at the disk, except that `full` starts from the script's folder. |
| `Env` | `get(name)` reads an environment variable (`nil` if it isn't set), and `get(name, default)` gives the default instead; keep secrets there rather than in scripts. `Env.args` is the list of arguments given after the script's name. |
| `Json` | `parse(text)` makes maps, lists and `nil` from JSON, with numbers exact where a decimal holds them, and an error names the line and column of a mistake. `stringify(value)` writes compact JSON, and `stringify(value, 2)` indents it by two spaces. |
| `Date` | `now()` (UTC), `local()`, `today()`, `of(year, month, day)` with an optional hour, minute and second, `parse(text)` and `fromTimestamp(seconds)`. A date has `year`, `month`, `day`, `hour`, `minute`, `second`, `dayOfWeek` and `timestamp`; `format("dd MMM yyyy")` and `iso()` write it; `addDays`, `addHours`, `addMinutes`, `addSeconds` and `addMonths` return a new date; `secondsUntil(other)`, `daysUntil(other)`, `isBefore`, `isAfter` and `isSame` compare two. |
| `range(end)`, `range(start, end)`, `range(start, end, step)` | A list of numbers counting up to, but not including, `end`. |
| `clock()` | Seconds since 1970, for timing code. |
| `help(x)`, `help()` | Print what `x` is and what it has, with documentation: a module's functions and values, a class's methods (inherited ones marked), an instance's fields, a function's parameters. With nothing, list the built-ins. |
| `dir(x)`, `dir()` | A list of the names you can write after `x.`; with nothing, the global variables. |
| `assert(condition)`, `assert(condition, message)` | Stop with "Assertion failed" and the message when the condition is false or `nil`. |

The `//` lines directly above a function, class, method or `let` holding a lambda are its documentation, which `help` prints and the editor shows on hover:

```
// Adds two numbers, the second 1 if not given.
fun add(a, b = 1) { return a + b; }

help(add)   // add(a, b = 1)
            //     Adds two numbers, the second 1 if not given.
dir(Http)   // ["all", "delete", "get", "patch", "post", "put", "request"]
```

## Calling web APIs

`Http` has `get`, `post`, `put`, `patch` and `delete`, each taking a URL and, optionally, a map of options, and `request(method, url, options)` for any other method.

```js
let response = Http.get("https://api.example.com/tickets", {
  query: { status: "open" },                  // added to the URL
  headers: { Accept: "application/json" },
  token: Env.get("API_TOKEN")                 // sent as "Authorization: Bearer ..."
})
if (response.ok) {
  for (let ticket in response.json()) print ticket["title"]
} else {
  print "Failed with ${response.status}: ${response.text}"
}
```

The options are `headers`, `query`, a body as `json` (any value, sent as JSON), `form` (a map, sent as a form) or `body` (a string), `timeout` in seconds (100 if not given) and `token`. A response has `status`, `ok` (true for 200 to 299), `headers` (a map by lower case name), `text` and `json()`. A status that isn't a success is returned, not thrown, so a test can check for a 404; a server that can't be reached, or a request that takes longer than its timeout, is an error that `try` can catch.

`Http.all(requests)` sends several requests at once and returns their responses in the same order. Each request is a URL, sent as a GET, or a map with `url` and, optionally, `method` and the options above. At most 8 are in flight at a time; `Http.all(requests, { limit: 3 })` changes that. When any fail, the first failure's error is raised after the rest have finished.

```js
let pages = Http.all(range(1, 6).map((n) => "https://api.example.com/tickets?page=${n}"))
for (let page in pages) {
  for (let ticket in page.json()) print ticket["title"]
}
```

`OAuth` gets access tokens. Each function returns a token to pass to `Http` as `token`; when the access token expires it fetches a new one by itself, with the refresh token if the server gave one, or else by asking again.

```js
let tokenUrl = "https://login.example.com/oauth2/token"

// A service calling an API as itself.
let service = OAuth.clientCredentials(tokenUrl, "my-client", Env.get("CLIENT_SECRET"))

// A user, by username and password (the resource owner password grant).
let user = OAuth.password(tokenUrl, "my-client", "ada@example.com", Env.get("ADA_PASSWORD"))

// A user signing in through the browser (the authorization code grant, with PKCE).
let signedIn = OAuth.authorizationCode("https://login.example.com/oauth2/authorize", tokenUrl, "my-client",
  { scopes: ["openid", "profile", "api"] })

print Http.get("https://api.example.com/me", { token: signedIn }).json()
```

The last argument of each is an optional map of options: `secret` (the client secret, for `password` and `authorizationCode`), `scopes` (a list or a space-separated string), `params` (extra form fields, such as `audience` or `resource`) and `auth` (`"basic"` to send the client id and secret in a Basic header instead of the form). `authorizationCode` opens the browser at the sign-in page, prints the address in case it doesn't open, and waits for the browser to come back to `http://127.0.0.1` on a free port at `/callback`; set `redirectUri`, such as `"http://localhost:8400/callback"`, if the client only allows ones registered in advance, and `timeout` for how many seconds to wait (300 if not given). A token has `accessToken`, `expiresAt` (in seconds since 1970, or `nil`) and `refresh()`. A refused request is an error naming the server's reason, such as `invalid_client (Bad secret)`.
