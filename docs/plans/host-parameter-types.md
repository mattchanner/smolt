# Editor help from the host's parameter types

Status: designed, not started. It answers findings #2 and #7 of Delve
(`github.com/mattchanner/delve`, `docs/findings.md`).

## Why

A host that takes a definition from a script, as Delve's `monster("goblin", { ... })` does, gets
no help from the editor while the script is written: nothing completes inside the `{ }`, and in
`act: (me, world) => world.` nothing completes after `world.`, because the editor doesn't know what
the host will pass. Everything else about a host's API completes, so these are the gaps a mod
author meets first.

The editor knows nothing because it is told nothing. A `NativeMethod` carries its signatures as
text (`spawnAt(kind, pos)`) and what it returns (`ReturnsObject`), but not its parameters' types,
and neither does `smolt-host.json`. Delve also gives nothing to read: it takes
`IDictionary<string, object?>` and `ScriptValue`.

## Decision

The shapes come from **.NET types**. A host that wants this help writes its API with typed
parameters: a record (or class) for a definition, and a delegate type for a callback. Smolt
already converts a map to such a record and a function to such a delegate at run time (and, since
0.18, refuses a map key the record has no place for), so the types the editor reads are the ones
the run uses. Delve changes its API to match.

Approaches considered:

- **A. From .NET types (chosen).** No new concept in `Smolt.Modules`; the editor and the run agree
  because they read the same types; this is how an outside .NET developer writes it anyway. Costs
  Delve an API change.
- **B. From an attribute** (`[Shape(typeof(MonsterDef))]` on an `IDictionary` parameter). Works for
  loosely typed APIs, but adds to the module contract and can drift from what the code accepts.

## Goals

1. **Key completion.** In a map literal that is an argument of a call to a host method, function
   or constructor (`AddType`), and whose parameter is a record or class that `Interop.Build` would
   build (`IsBuildable`), completing a key offers the keys the type takes: its constructor's
   parameters and settable or `init` properties, as `Build` reads them, camelCase as scripts write
   them, leaving out keys already written in that literal. Required keys (a constructor parameter
   without a default, a `required` property) first. Nested: a key whose type is itself buildable
   completes the same way inside its own map literal.
2. **Typed callback parameters.** A lambda (arrow, or old-form `lambda`) that is such an argument,
   or the value of such a key, whose type is a delegate, has its unhinted parameters typed by the
   delegate's parameters, in order: `(me, world) => world.` completes `World`'s members, and hover
   shows the type. A hint written in the script wins.
3. **Both editors.** It works in-process (`SmoltLang.LanguageServiceFor`, which Delve's page and
   the shop use) and through `smolt-host.json` (VS Code and the language server), so the
   description carries the new information.
4. **Delve uses it.** Delve's `monster`, `item` and `generator` take records whose callbacks are
   typed delegates, and its mod editor completes their keys and callback parameters.

## My calls, for checking

- **Hover on a key** in such a map literal shows its type and the property's `[Doc]`, as hover on
  a host property does. It falls out of the same lookup.
- **Unknown keys warn in the editor** (`GetNameDiagnostics`, a warning): "MonsterDef has no
  'atack'." with the run's wording. The run already refuses them, and the same lookup finds them.
  No quick fix.
- **Key names** are matched without regard to case, as `Build` does, and offered camelCase.
- **`Func<...>` and `Action<...>` work** as callback types, as well as a host's own delegate
  types: an outside developer reaches for them first. As .NET's own types get no entry in the
  description's `types`, a callback's parameter types are written where the parameter is listed
  (see **The description**), not in a type entry.
- **A type with several public constructors** offers the keys of its widest constructor plus its
  settable and `init` properties. A record has one constructor, so for records this is exact.

## Decided

- **Smolt's message lists the keys.** A map key a host type has no place for is refused as
  "MonsterDefinition has no 'atack'. Its keys: glyph, colour, hp, attack, speed, act." (the
  type's keys as the editor offers them, in that order). Delve's own wording for keys goes, since
  Smolt refuses the map before Delve's code runs; its tests change to Smolt's messages.
- **Smolt is released first.** The Smolt work, including the fixes already on
  `feature/host-findings`, is released as 0.18.0; Delve then moves to `Smolt` 0.18.0 from NuGet,
  so its `main`, CI and live game keep building from a published package throughout.

## Non-goals

- `on(event, handler)`-style APIs, where what a handler receives depends on another argument. They
  stay `ScriptValue` and untyped.
- Functions passed by name (`act: act`): they are typed by their own hints, as today.
- Signature help for a delegate parameter, or for keys; inlay hints for lambda parameters.
- Checking a lambda's arity or argument types against the delegate in the editor.
- Script functions as the callee: only host methods, functions and constructors.
- Collections of records (`IReadOnlyList<Line>` keys completing inside `[{ ... }]`) and dictionary
  parameters. A later step if wanted.

## Anti-goals (it fails if...)

- The editor offers a key the run refuses, or refuses one the run takes.
- The editor gets slower to type in: shapes are worked out lazily, once per .NET type, like
  `TypeOfObject`.
- A description written by an older Smolt stops loading, or one written by this Smolt can't be read
  by an older one (new fields only; `smoltHost` stays 1, as readers ignore fields they don't know).

## The how

### What Smolt learns about a host member

`NativeModules` already builds each host method from its `Overload`s, whose `ParameterInfo`s carry
the types. Add to `NativeMethod` the parameter types per signature, lazily, in a form that a
description can also supply (it has no CLR types):

- for a buildable type, its **keys**: name, the key's own type (so nesting and delegates work),
  documentation, and whether it is required;
- for a delegate type, its **callback parameters**: each parameter's type as a `NativeType`
  (`ObjectTypeOf`, as `ReturnsObject` does), or unknown.

A parameter of any other type (string, number, `object`, `ScriptValue`, an interface) adds
nothing. Overloads that disagree about a position's type: that position adds nothing.

### The description

New, optional fields, written by `HostDescription.Write` and read by `Parse`:

- a method's (and constructor's) `parameters`: per signature position, either the parameter's
  type id in `types` when it is buildable, or `callback`, the delegate's parameter type ids
  (each a `types` id, or null when unknown), written inline;
- a type entry's `keys` (name, `required`, `doc`, and the key's type as a parameter's is: a type
  id or an inline `callback`) for a buildable type.

Types reached this way are followed as `returnsType` ones are, framework types excepted. The
schema (`editors/vscode/schemas/smolt-host.schema.json`) gains them, which `HostDescriptionTests`
checks.

### The tooling

- **Where the caret is.** Completion and hover find the map literal (or lambda) around the caret
  from tokens, since code being typed doesn't parse: walk out through enclosing `{` and `(` to the
  call paren (`IsCallParen`, `ArgumentsOf`), take the argument's position, and for each enclosing
  map the key it sits under. The callee is found as signature help finds it (`SignaturesOf`).
- **Lambda parameters.** `TypeOfSymbol` for an unhinted parameter of a lambda asks for the
  delegate's parameter at that position, found by the same walk from the lambda's tokens. The
  resolver may record where each lambda appears if that is simpler; the builder decides.
- **Unknown keys.** `GetNameDiagnostics` checks map literals in host calls when the script parses,
  as it does other host checks.

### Delve

After Smolt 0.18.0 is on NuGet: `Registrar.Monster(string id, MonsterDefinition definition)` and
likewise `Item`, `Generator`, with records whose callbacks are delegates matching what Delve
passes today: `act(monster, world)`, `onUse(item, user, world)` returning whether it was used
(`bool?`, so a missing or nil result is still "not used"), `onPickUp(item, user, world)`,
`generate(builder)`. Range and glyph checks stay in Delve, on the record. Its callback calls go
through the delegates; per-mod error handling, limits and the "which file" bookkeeping stay as
they are, wrapped around the delegate call. `on(event, handler)` keeps `ScriptValue`. Its
`smolt-host.json` is written again.

## Left to the builder

- The exact types and names in `NativeMethod` and the description's field names, within the shape
  above.
- Whether lambda positions come from a token walk or a resolver record.
- How Delve's delegate calls keep today's per-mod behaviour (errors attributed to the right file,
  limits per call); tests in Delve must show it unchanged.
