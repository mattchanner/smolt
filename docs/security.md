# Security

Smolt is built to run scripts that someone other than the host's developers wrote: rules a
customer edits, steps in an ETL pipeline, a game's mods. Everything such a script can reach is
something the host chose to give it. This page sets out what a script can reach, how to
lock it down, and where the boundaries are. [Embedding Smolt](embedding.md) has the details of
each setting.

**A new `SmoltLang` trusts its scripts.** By default a script gets every built-in, including
`File`, `Shell` and `Env`, and may import .NET assemblies, as the `smolt` command gives the
scripts you write yourself. Nothing is locked down until the host says so. The exception is the
network: `Http` and `OAuth` send nothing until the host sets a [policy](#web-requests). For
scripts you didn't write, start from the setup below.

## A locked-down setup

```csharp
var smolt = new SmoltLang(output, errors);

// Only built-ins that reach nothing
// outside the script.
smolt.UseBuiltins(Builtins.Safe);

// Other scripts in the tenant's own
// folder, and nothing else.
smolt.Imports = ImportPolicy.Scripts;
smolt.Locator = ModuleLocator.Within(dir);

// Stop a script that runs away.
smolt.Timeout = TimeSpan.FromSeconds(2);
smolt.MaxSteps = 1_000_000;
smolt.MaxMemory = 64 * 1024 * 1024;
smolt.MaxOutput = 100_000;
```

Then give the script only what it needs: values, records and narrow objects of your own (see
[The host's objects are part of the sandbox](#the-hosts-objects-are-part-of-the-sandbox)). Use
`ImportPolicy.None` if scripts don't need to import anything.

The [playground](https://smolt-lang.org/play/) runs every script this way: `Builtins.Safe`,
`ImportPolicy.None`, 50,000,000 steps, 1,000,000 characters of output and 256 MB.

## What a script can reach

A script has no access to anything outside itself except through four routes. Each one is
opt-in for a locked-down host:

| Route | Default | Locked down |
|---|---|---|
| Built-ins | every one | `UseBuiltins(Builtins.Safe)`, or any list of names |
| Imports | scripts and .NET assemblies, from the script's folder, a `modules` folder, the user's modules folder and `SMOLT_PATH` | `ImportPolicy.Scripts` or `None`, and `ModuleLocator.Within(root)` |
| What the host adds | nothing | only what `SetGlobal`, `AddType`, `AddModule`, `AddNative` and `AddScript` give |
| Resources | unlimited time, steps, memory and output | `Timeout`, `MaxSteps`, `MaxMemory`, `MaxOutput` |

A script can't declare a .NET type, call into .NET by name, or reach the process in any way not
on this list. The standard library has no `eval` of .NET code, no reflection, and no way to read
a host object's private members, and a reflection object the host hands over by mistake is
refused (see [No reflection](#no-reflection)).

## Threats and the settings that stop them

| A script that tries to | Is stopped by |
|---|---|
| read environment variables (secrets, connection strings) | leaving out `Env`, as `Builtins.Safe` does |
| read or write files | leaving out `File` and `Dir`, or `ScriptFiles.Within(root, readOnly: true)` |
| run another program | leaving out `Shell`, which can't be confined |
| call the network or exfiltrate data | leaving out `Http` and `OAuth`, or setting no `SmoltLang.Http` (every request is refused), or a `ScriptHttp` allowing only the URLs, methods and headers scripts need (see [Web requests](#web-requests)) |
| send a large upload, or fetch a huge download | `MaxRequestBytes` and `MaxResponseBytes` on the `ScriptHttp` |
| read the host's console | leaving out `input`, or giving `SmoltLang` an input of your own |
| load .NET code | `ImportPolicy.Scripts` or `None`; never `ImportPolicy.DotNet` |
| reach .NET reflection through a host object | nothing to set: a `Type`, `MethodInfo`, `Assembly` or other reflection object is refused unless `ImportPolicy.DotNet` |
| import another tenant's scripts | `ModuleLocator.Within(root)`, which refuses `..`, full paths and links that lead out |
| loop forever | `MaxSteps` (the same on every machine) or `Timeout` |
| recurse without end | `MaxCallDepth`, on by default: "Stack overflow." is a script error, not a crashed process |
| crash the process with a value nested very deep, or holding itself | nothing to set: printing, comparing, hashing, JSON and handing values to .NET count each level towards `MaxCallDepth`, and a value inside itself prints as `[...]` |
| allocate without end, or unpack a zip bomb | `MaxMemory`, checked before large values are built |
| flood the output | `MaxOutput`, which counts what `print` and modules write |
| flood the log | `SmoltLang.Log`: `Log` entries go to the handler the host sets, which can drop or count them; `MaxOutput` doesn't count them |
| catch the limit and carry on | nothing to set: a limit's error can't be caught, and `finally` blocks don't run after it |
| hang on a regular expression | nothing to set: every match has a one-second timeout |

`Builtins.Safe` is `print`, `clock`, `str`, `num`, `char`, `type`, `Set`, `Map`, `range`,
`help`, `dir`, `assert`, `sleep`, `Error`, `Math`, `Random`, `Path`, `Json`, `Csv`, `Hash`,
`Regex`, `Date`, `Bytes`, `Compress` and `Log`. `Path` works on text and reads nothing from disk,
though `Path.full` shows a script the full path of its base folder. A script that uses a name left out stops with "'Env' isn't available to this script.",
and the editor reports the same as the script is written.

## Web requests

`Http` and `OAuth` are refused until the host sets `SmoltLang.Http`: a script with `Http` in its
built-ins and no policy stops with "Http isn't set up for this script: the host must set
SmoltLang.Http to allow requests." A `ScriptHttp` allows only what it names:

```csharp
smolt.UseBuiltins(
    [.. Builtins.Safe, "Http"]);
smolt.Http = new ScriptHttp
{
    // Prefixes: this host, under /v2.
    Urls = ["https://api.example.com/v2"],
    // GET unless others are named.
    Methods = ["GET"],
    // Accept, Content-Type and a few more
    // unless others are named.
    Headers = ScriptHttp.DefaultHeaders,
    MaxRequestBytes = 16 * 1024,
    MaxResponseBytes = 1024 * 1024,
};
```

A URL must match a prefix on scheme, exact host, port and whole path segments, so
`https://api.example.com/v2` allows neither `https://api.example.com.evil.test/` nor `/v2-admin`.
A host written with a trailing dot (`api.example.com.`) is refused, and so is a path cased
differently from the prefix (`/V2`). Every URL, method or header takes an explicit
`ScriptHttp.Any`.

A path prefix depends on the server reading the path as Smolt does. Under one, Smolt refuses a
path with an encoded separator or escape (`%2f`, `%5c`, `%25`) or a `;`, which some servers turn
into a path outside the prefix (`/v2/..%2fadmin`, `/v2/..;/admin`), but a server, proxy or
framework with rules of its own may still differ. A separate host for what scripts may reach is
the dependable boundary.

A header name or value with a line break or other control character is refused whatever the
policy, as it would add headers, or a whole request, of the script's own. Smolt's own client keeps
no cookies, so one script's never go out with another's requests. `Authorization` and `Cookie`
must be named, so a script can't sign a request in with `token` or `auth` unless the host lets
it. `OAuth`'s token requests are checked the same way. [Embedding
Smolt](embedding.md#files-and-web-requests-within-limits) has every setting.

An allow-list limits where data can go, not what is in it. A script may send whatever it can
read to a URL it is allowed, in a body, a query or an allowed header, and an allowed host may
pass it on. Allow only the hosts and methods scripts need, keep `MaxRequestBytes` small when
they only fetch (it counts about what is sent: the URL, the headers and the body), and keep
secrets they shouldn't send out of their reach.

Redirects: when the URLs are limited and the host gives no client, Smolt's own client doesn't
follow them, so a request only ever goes where the policy allows. A client of the host's
follows redirects as its handler is set to, and Smolt sees only the URL the response finally
came from, after the request went there: it refuses the response, but the request was sent. Set
`AllowAutoRedirect = false` on the handler for the same guarantee as Smolt's own client.

`OAuth.authorizationCode` opens the sign-in page in the user's browser only when it is a full
`http` or `https` URL the policy allows as a GET (and the token URL as a POST); nothing else is
ever handed to the system to open.

## The host's objects are part of the sandbox

Whatever the host gives a script, the script can use all of it: every public method and property
of an object, the public statics and constructors of a type added with `AddType`, and every
object those return, in turn. Each returned object is wrapped the same way, so a script's reach
is everything that can be got to through public members from what it was given.

Smolt leaves out `object`'s own methods (`GetType`, `Equals`, `GetHashCode`, `ToString`), so a
script can't ask an object for its type. But a member that *returns* something powerful hands
that power over: a `DbContext` returned by a property gives the script the database.

So design what you give scripts the way you would design a public API:

- **Give data, not services.** Records, strings, numbers, lists and maps are safe. An
  `IServiceProvider`, a `DbContext`, an `HttpClient`, a `Stream`, a logger or a repository gives
  the script everything they can do.
- **Write a narrow façade.** A class with the three methods a rule needs, rather than the
  domain object that has thirty.
- **Never return** a delegate the script didn't make or a `Process`. Reflection objects are
  refused for you (see [No reflection](#no-reflection)).
- **Make properties read-only** where scripts shouldn't change them: a script can set any public
  property with a public, non-`init` setter. Use `get` or `init`.
- **Check what comes back.** A script's result is converted to the type you ask for, and a map
  with keys your record has no place for is refused, but values are whatever the script chose:
  validate them as you would any input.

Callbacks a script passes to the host (an event handler, a `Func<...>` argument) run as script
code, with the same built-ins and limits as the rest of the script.

### No reflection

A `System.Type` would give a script .NET reflection, and through it any public method in the
process: a script limited to `Builtins.Safe`, with no imports, could call `System.IO.File.Exists`
from a property declared as `public Type Kind => typeof(File)`. So Smolt refuses any value that
reaches reflection on its way to a script: a `Type`, anything in `System.Reflection` or below
(`Assembly`, `MethodInfo`, `PropertyInfo`, `Module`, `System.Reflection.Emit`, ...), an
`AssemblyLoadContext`, an `AppDomain`, or a runtime handle (`RuntimeTypeHandle` and the like).
Reading such a member is an error of kind `"refused"`: "A script can't be given a System.Type:
it would reach .NET reflection, which only ImportPolicy.DotNet allows." The same goes for an item
of a list, an argument to a script's callback or function, `SetGlobal` (which throws), and
`AddType` and `AddModule` of such a type.

`ImportPolicy.DotNet` allows them, as a script that may import .NET namespaces can reach
anything already.

The list is by type, so it stops the usual routes, not every one: other objects can do
reflection's work, such as a `PropertyDescriptor`, an expression from `System.Linq.Expressions`
or an `ObjectHandle`. The objects a host exposes remain the boundary. A delegate the host gives
as a value becomes a function the script can call, never an object showing its target.

`SetGlobal`, `AddType` and `AddModule` check `Imports` when they are called, so set `Imports`
first.

## Limits are not a process boundary

The limits stop a script, not host code it calls: a host method that never returns can't be
interrupted. `MaxMemory` counts what the run allocates on its thread, not what it holds. And a
script runs in the host's process, sharing its memory, so a fault in Smolt or in .NET is a fault
in the host.

For scripts from people you don't trust at all, such as anonymous users on the internet, run them
in a separate process or container, with memory, CPU and network limits from the operating system
as well as Smolt's own.

## Tools run scripts as their author

The `smolt` command, `smolt test`, the debugger and the Smolt editor give scripts every built-in,
`ScriptHttp.Unrestricted` (any URL, method and header) and `ImportPolicy.DotNet`, since the
scripts they run are the user's own. Don't run a
script you haven't read with them, any more than you would a program.

The editor's checks (in VS Code, other editors and the Smolt editor) don't run scripts. A
`smolt-host.json` only describes a host's names and never runs its code. An import of a .NET
assembly is loaded to read its types, so treat a folder that contains assemblies as you would
any folder of programs.

## Reporting a vulnerability

A way for a script to get past what its host allowed is a security problem. How to report one
privately, and what Smolt promises a host, are in
[SECURITY.md](https://github.com/mattchanner/smolt/blob/main/SECURITY.md).
