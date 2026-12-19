# Security

Smolt is built to run scripts that other people write inside your application, so a way for a
script to get past what its host allowed is a security problem, and we want to hear about it.

## Reporting a vulnerability

Please report it privately, not in a public issue: use **Report a vulnerability** on the
[Security tab](https://github.com/mattchanner/smolt/security/advisories/new) of this repository.
Include a script (and, if it matters, the host setup) that shows the problem, the version, and
what you expected to happen.

You should hear back within a week. Once a fix is ready it is released, and the advisory is
published with credit to you unless you'd rather not be named.

## Supported versions

Only the latest release gets security fixes. While Smolt's version starts with 0, a fix is a
new minor or patch release of the newest version; upgrade to get it.

## What Smolt promises a host

These are the boundaries a host can rely on, and so what counts as a vulnerability:

- **Built-ins a host withholds stay withheld.** With `UseBuiltins(Builtins.Safe)` a script can't
  reach files, folders, the environment, other programs, the network or the console, by any
  route through the standard library.
- **Imports follow `Imports`.** `ImportPolicy.None` imports nothing and `ImportPolicy.Scripts`
  only scripts, and a locator made with `ModuleLocator.Within(root)` refuses any file outside the
  root, through `..` or links.
- **Http sends only what its policy allows.** With no `SmoltLang.Http`, `Http` and `OAuth` send
  no request at all; with a `ScriptHttp`, only to its URLs, with its methods and headers, and
  within its sizes. Under a URL list, Smolt's own client doesn't follow redirects, so no request
  goes anywhere else. A host's own client that follows redirects has sent the request before
  Smolt sees where it ended; Smolt then refuses the response, and the host should set
  `AllowAutoRedirect = false` for the same guarantee. A header can't carry a line break, and
  Smolt's clients keep no cookies between requests.
- **A script can only touch what it was given**: the host's values, types and modules, and their
  public members. Private members, and types reached only through reflection, are out of reach:
  a `Type`, anything in `System.Reflection`, an `AssemblyLoadContext`, an `AppDomain` or a
  runtime handle is refused on its way to a script, unless the host turned on
  `ImportPolicy.DotNet`.
- **Limits stop a script.** `Timeout`, `MaxSteps`, `MaxOutput` and `MaxMemory` stop a script
  that goes past them, and a script can't catch the error or run `finally` code after it.
- **A script can't crash the host process**: deep recursion is a "Stack overflow." error, not a
  .NET stack overflow, and other failures are script errors.

A script that gets around any of these, or makes the interpreter itself misbehave (corrupt
another script's state, or hang in a way no limit stops), is a vulnerability.

## What it doesn't promise

These are by design, and are the host's to decide:

- **What the host hands over runs with the host's rights.** A module, object or type given to
  scripts is as safe as its own members. `ImportPolicy.All` lets a script load a .NET assembly,
  and `ImportPolicy.DotNet` lets it use any public .NET type: both are the host's full rights,
  whatever built-ins were withheld.
- **The standard library's own reach.** `File`, `Dir`, `Shell`, `Env`, `Http` and `OAuth` do what
  they say. Leave them out (`Builtins.Safe` does) for scripts you don't trust.
- **What a script sends where it is allowed to.** An Http policy limits where requests go, not
  what is in them: a script may send anything it can read to a URL the host allowed.
- **Limits are counted, not exact.** `MaxMemory` counts what the run allocates on its thread,
  not what it holds; a limit stops a script, not host code it calls that never returns; and a
  script can use up to a limit's worth of time, steps or memory before it stops. Run scripts
  you don't trust at all in a separate process, with limits of its own from the operating system.
- **Denial of service within the limits**, such as a regular expression that takes the full
  one-second match timeout each time.
- **The playground** at smolt-lang.org runs scripts in your own browser, with no server behind
  it.

See [Security](docs/security.md) for a locked-down setup and what to give scripts, and
[Choosing what scripts may use](docs/embedding.md#choosing-what-scripts-may-use) and
[Limits](docs/embedding.md#limits) for how to set these up.
