# Host parameter types: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** the editor completes the keys of a map literal passed to a host method and types the
parameters of a lambda passed where the host expects a delegate; then Smolt 0.18.0 is released
and Delve moves to it with typed definitions.

**Architecture:** a host parameter's or key's .NET type becomes a `HostShape` (keys for a
buildable type, parameter types for a delegate), worked out lazily from `ParameterInfo`s, carried
on `NativeMethod.Parameters`, written to and read from `smolt-host.json`, and used by the
tooling, which finds the call around the caret from tokens as signature help does.

**Tech stack:** C# / .NET 10, xUnit v2 (`dotnet/tests/Smolt.Tests`), `System.Text.Json` nodes in
`HostDescription`, JSON Schema for `smolt-host.json`.

**Spec:** `docs/plans/host-parameter-types.md` (read it first; this plan argues from it).

## Global constraints

- Smolt from NuGet for Delve: Delve moves only to a **published** `Smolt` 0.18.0.
- Description: new fields are optional; `smoltHost` stays `1`; an older description still loads.
- Key names: matched ignoring case, as `Interop.Build`; offered and listed camelCase
  (`NativeModules.CamelCase`).
- Key order everywhere (completion, the error message): required keys first, then the rest; within
  each, constructor parameters in declaration order, then settable/`init` properties in
  declaration order.
- Several constructors: the widest constructor's parameters plus settable/`init` properties.
- Unknown-key message, exact: `"{Type} has no '{key}'. Its keys: {k1}, {k2}, ..."`.
- A hint written in the script always wins over a delegate's parameter type.
- Warnings are errors in the build; run `dotnet csharpier format .` before each commit (the hook
  does staged files).
- Every user-visible change goes under **Unreleased** in `CHANGELOG.md` until Task 7 heads it.

## Review focus

1. **Nullable types:** `int?` keys, `Func<...>?` properties and nullable reference annotations
   unwrap to their underlying shape (Task 1 test `Nullable_delegates_and_records_unwrap`).
2. **Recursive records** (a key whose type is the record itself) don't loop: shapes are lazy
   (Task 1 test `A_record_that_contains_itself_has_a_shape`; Task 5 writes it once).
3. **Not a host argument:** a map literal in `let m = { | }` or passed to a script function
   completes as today (Task 3 test `A_map_that_isnt_a_host_argument_completes_as_before`).
4. **Value position:** after `act: ` the caret completes values, not keys
   (Task 3 test `After_a_keys_colon_values_complete`).
5. **Named and piped arguments:** `monster(id: "g", definition: { | })` and
   `"g" |> monster({ | })` find the right parameter (Task 3 tests
   `A_named_argument_finds_its_parameter`, `A_piped_call_counts_the_piped_value`).

---

### Task 1: Host shapes from .NET types, and the key list in Smolt's error

**Files:**
- Create: `dotnet/src/Smolt/Runtime/Modules/HostShape.cs`
- Modify: `dotnet/src/Smolt/Runtime/Modules/Interop.HostObjects.cs` (`CheckAllTaken`, the message)
- Test: `dotnet/tests/Smolt.Tests/HostShapeTests.cs`, `dotnet/tests/Smolt.Tests/HostObjectTests.cs`

**Interfaces:**
- Produces (public, in `Smolt.Runtime`):
  ```csharp
  public sealed class HostShape
  {
      public string TypeName { get; }                    // "MonsterDefinition", "function"
      public IReadOnlyList<HostKey> Keys { get; }         // empty unless buildable; lazy inside
      public IReadOnlyList<Lazy<NativeType>?>? Callback { get; } // null unless a delegate
      public static HostShape? Of(Type type);             // null for anything else; cached per type
      internal static HostShape Described(string typeName, Func<IReadOnlyList<HostKey>> keys,
          IReadOnlyList<Lazy<NativeType>?>? callback);    // for Task 5's reader
  }
  public sealed record HostKey(string Name, bool Required, string Documentation,
      string TypeText, HostShape? Shape);
  ```
- `Interop.IsBuildable` decides buildable; the keys are what `Build` reads (widest constructor's
  parameters plus public settable/`init` non-indexer properties not already a parameter).
  `Callback` is the delegate's `Invoke` parameters through `NativeModules.ObjectTypeOf`.
  `TypeText`: `type()`-style names for values (`number`, `string`, `boolean`, `list`, `map`,
  `function` for a delegate), else the .NET type's name. `Documentation` from `[Doc]` on the
  property or parameter, as `NativeModules.DocOf`.

- [ ] **Step 1: Write the failing tests** in `HostShapeTests.cs`, with these host types in the
  test class:
  `record MonsterDefinition(string Glyph, int Hp, string Colour = "white", Func<Mob, Arena, object?>? Act = null) { [Doc("How fast.")] public int Speed { get; init; } = 1; }`,
  `class Mob {}`, `class Arena {}`, `record Node(string Name, Node? Next = null)`,
  `delegate bool ItemUse(Mob user, Arena arena);`.
  - `Keys_follow_the_constructor_then_properties_required_first`:
    `HostShape.Of(typeof(MonsterDefinition))!.Keys.Select(k => (k.Name, k.Required))` equals
    `[("glyph", true), ("hp", true), ("colour", false), ("act", false), ("speed", false)]`;
    `TypeText`s `string, number, string, function, number`; speed's `Documentation` is "How fast.".
  - `A_callback_shape_has_the_delegates_parameter_types`: the `act` key's `Shape.Callback` has
    two entries whose `.Value` are `NativeModules.TypeOfObject(typeof(Mob))` and `(typeof(Arena))`;
    `HostShape.Of(typeof(ItemUse))!.Callback!.Count == 2`.
  - `Nullable_delegates_and_records_unwrap`: `HostShape.Of(typeof(Func<Mob, object?>))` and the
    `next` key of `Node` (typed `Node?`) both non-null.
  - `A_record_that_contains_itself_has_a_shape`: `Of(typeof(Node))!.Keys[1].Shape!.Keys[0].Name == "name"`.
  - `Other_types_have_no_shape`: `Of(typeof(string))`, `Of(typeof(int))`,
    `Of(typeof(ScriptValue))`, `Of(typeof(IDictionary<string, object?>))` are null.
  - In `HostObjectTests`, change `A_key_the_type_has_no_place_for_is_an_error` to expect
    `"What f returned isn't a Decision: Decision has no 'percnt'. Its keys: percent, reason, level."`
- [ ] **Step 2: Run** `dotnet test dotnet/tests/Smolt.Tests --filter "FullyQualifiedName~HostShapeTests|FullyQualifiedName~HostObjectTests"`: compile failure on `HostShape`.
- [ ] **Step 3: Implement `HostShape`** (cache in a `ConcurrentDictionary<Type, HostShape?>`; keys
  behind a `Lazy` so self-reference works), and make `CheckAllTaken` build its message from
  `HostShape.Of(target)!.Keys`.
- [ ] **Step 4: Run** the same filter: PASS. Then the whole `Smolt.Tests`: PASS.
- [ ] **Step 5: Commit** "Work out the keys and callback parameters of a host type".

### Task 2: Parameter shapes on host methods

**Files:**
- Modify: `dotnet/src/Smolt/Runtime/Library/NativeMethod.cs`, `dotnet/src/Smolt/Runtime/Modules/NativeModules.cs` (`Method`, `ConstructorOf`, `FunctionOf`)
- Test: `dotnet/tests/Smolt.Tests/HostShapeTests.cs`

**Interfaces:**
- Consumes: `HostShape.Of(Type)`.
- Produces: `public IReadOnlyList<HostShape?> Parameters { get; init; } = [];` on `NativeMethod`,
  by position (the widest signature's length). A position's shape is the one every overload with
  that position agrees on (same `Type`), else null. Wrappers in `ConstructorOf` and `FunctionOf`
  copy it, as they copy `Named`.

- [ ] **Step 1: Failing tests** `Host_methods_carry_their_parameter_shapes`: with a class
  `Registry { public void Monster(string id, MonsterDefinition definition) {} public void On(string evt, ScriptValue handler) {} }`
  read from `NativeModules.TypeOfObject(typeof(Registry))`: `Find("monster")!.Parameters` is
  `[null, shape of MonsterDefinition]` (`TypeName == "MonsterDefinition"`); `Find("on")!.Parameters`
  all null. `A_delegate_function_and_a_constructor_carry_them_too`: `NativeModules.FunctionOf("f",
  (MonsterDefinition d) => 1).Parameters[0]` and `NativeModules.ConstructorOf(typeof(Holder), "Holder")!.Parameters[0]`
  (`record Holder(MonsterDefinition Definition)`) are non-null.
  `Overloads_that_disagree_give_no_shape`: a class with `Add(MonsterDefinition d)` and `Add(Node n)`
  gives `[null]`.
- [ ] **Step 2: Run**: FAIL (no `Parameters`).
- [ ] **Step 3: Implement** in `NativeModules.Method` from the `Overload.Parameters`, lazily (the
  list may hold `HostShape`s whose keys are lazy already; `HostShape.Of` is cached, so computing
  the list eagerly is fine if it costs only the cache look-ups).
- [ ] **Step 4: Run**: PASS; whole `Smolt.Tests` PASS (check `CompiledScriptTests`'
  host-member benchmark isn't slower if you have time; it is opt-in).
- [ ] **Step 5: Commit** "Give host methods their parameters' shapes".

### Task 3: Key completion, key hover and unknown-key warnings

**Files:**
- Create: `dotnet/src/Smolt/Tooling/LanguageService.HostShapes.cs`
- Modify: `dotnet/src/Smolt/Tooling/LanguageService.cs` (`GetCompletions`, hover entry), `dotnet/src/Smolt/Tooling/LanguageService.Fixes.cs` or wherever `GetNameDiagnostics` collects host checks
- Test: `dotnet/tests/Smolt.Tests/HostShapeToolingTests.cs`

**Interfaces:**
- Consumes: `NativeMethod.Parameters`, `HostShape`, `NativeCallee(Expr, out _)`,
  `ParseChain`, `ChainStart`, `NamedArgumentAt`, `ArgumentsOf`.
- Produces (private, used by Task 4):
  `private HostShape? ShapeAt(int braceOrParen)`: for the index of a `{` opening a map literal, or
  of the token after which a lambda starts, the shape expected there: walk out to the enclosing
  call `(` (`IsCallParen`), take the argument index (counting a `|>` before the callee as
  argument 0, and a named argument by its name against the method's signatures), take
  `Parameters[index]`, then for each `{ key:` between that argument and the target take the key's
  `Shape`. Null when anything on the way is unknown.

- [ ] **Step 1: Failing tests**, each through `SmoltLang.LanguageServiceFor` on a `SmoltLang` with
  `SetGlobal("monster", (string id, MonsterDefinition d) => { })`, `SetGlobal("world", new Registry())`
  and `AddType<Node>()` (the Task 1 types):
  - `Keys_complete_in_a_map_passed_to_a_host_function`: in `monster("g", { |})` the labels are
    `glyph, hp, colour, act, speed` in that order, kind `Property`.
  - `Keys_already_written_are_left_out`: `monster("g", { hp: 1, | })` gives `glyph, colour, act, speed`.
  - `Keys_complete_for_methods_and_constructors`: `world.monster("g", { |})` and, with
    `AddType<Holder>()`, `Holder({ |})` both give the MonsterDefinition keys.
  - `Nested_records_complete_their_own_keys`: `Node("a", { |})` with `AddType<Node>` — the
    second argument `next` is a `Node`: labels `name, next`.
  - `A_map_that_isnt_a_host_argument_completes_as_before`: `let m = { |}` and
    `fun f(x) {}\nf({ |})` give the same items as before this change (compare with a
    `LanguageService.Create` of the same text: equal label lists).
  - `After_a_keys_colon_values_complete`: `monster("g", { act: |})` offers scope names
    (contains `monster`), not keys.
  - `A_named_argument_finds_its_parameter`: `monster(id: "g", d: { |})` offers the keys.
  - `A_piped_call_counts_the_piped_value`: `"g" |> monster({ |})` offers the keys.
  - `Hover_on_a_key_shows_its_type_and_doc`: hover on `speed` in `monster("g", { speed: 2 })`
    contains `speed: number` and `How fast.`.
  - `An_unknown_key_is_a_warning`: `monster("g", { glyph: "g", hp: 1, atack: 2 })`:
    `GetNameDiagnostics()` has one warning, message
    `"MonsterDefinition has no 'atack'. Its keys: glyph, hp, colour, act, speed."`, at `atack`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~HostShapeToolingTests`: FAIL.
- [ ] **Step 3: Implement**: in `GetCompletions`, before scope completion, when the caret's word
  is at a key position (the token before it is `{` or `,` inside an unclosed `{` whose
  `ShapeAt` is known), return the shape's keys not yet written in that literal; hover and the
  warning use `ShapeAt` for parsed `MapExpr`s in `SymbolTable.Calls`-reachable calls (or the
  token walk, builder's choice). The warning's message is built by the same function Task 1's
  error uses (share it: `HostShape.UnknownKeyMessage(string key)`).
- [ ] **Step 4: Run**: PASS; whole `Smolt.Tests` PASS.
- [ ] **Step 5: Commit** "Complete and check the keys of a map passed to the host".

### Task 4: Typed lambda parameters

**Files:**
- Modify: `dotnet/src/Smolt/Tooling/LanguageService.Types.cs` (`TypeOfSymbol`), `LanguageService.HostShapes.cs`
- Test: `dotnet/tests/Smolt.Tests/HostShapeToolingTests.cs`

**Interfaces:**
- Consumes: `ShapeAt` (Task 3), `HostShape.Callback`.
- Produces: an unhinted `SymbolKind.Parameter` of a lambda types as
  `new InferredType(TypeKind.Module, Module: callback[i].Value)` when the lambda sits where
  `ShapeAt` gives a shape with `Callback` and `i < Callback.Count`; otherwise as before.

- [ ] **Step 1: Failing tests**:
  - `A_lambda_key_gets_the_delegates_parameter_types`: in
    `monster("g", { act: (me, arena) => arena.| })` member completion lists `Arena`'s members
    (give `Arena` a method `Hit()`; expect label `hit`).
  - `A_lambda_argument_gets_them_too`: with `SetGlobal("each", (Func<Mob, object?> f) => { })`,
    `each(m => m.|)` lists `Mob`'s members.
  - `A_hint_wins`: `monster("g", { act: (me: Arena, arena) => me.| })` lists `Arena`'s members.
  - `Extra_parameters_stay_unknown`: `monster("g", { act: (me, arena, extra) => extra.| })` gives
    no member items.
  - `Hover_shows_the_type`: hover on `arena` in the first example contains `Arena`.
- [ ] **Step 2: Run**: FAIL.
- [ ] **Step 3: Implement** in `TypeOfSymbol`, after the hint check: find the lambda owning the
  parameter (the parameter's declaration token is inside a `LambdaExpression`; walk tokens back to
  its `(` or the single name before `=>`), then `ShapeAt` the token before it.
- [ ] **Step 4: Run**: PASS; whole `Smolt.Tests` PASS.
- [ ] **Step 5: Commit** "Type a lambda's parameters by the delegate the host expects".

### Task 5: Shapes in `smolt-host.json`

**Files:**
- Modify: `dotnet/src/Smolt/Tooling/HostDescription.cs` (writer `Method`, constructor entries, `Types`; reader `Method`, constructors), `editors/vscode/schemas/smolt-host.schema.json`
- Test: `dotnet/tests/Smolt.Tests/HostDescriptionTests.cs`, `HostShapeToolingTests.cs`

**Interfaces:**
- Consumes: `NativeMethod.Parameters`, `HostShape.Described`.
- Produces, in JSON: a method or constructor entry may have `"parameters": [null, {"type": "<id>"}, {"callback": ["<id>", null]}]`
  (by position; `null` for nothing known); a type entry may have
  `"keys": [{"name": "glyph", "required": true, "doc": "...", "text": "string", "type": "<id>"} | {..., "callback": [...]}]`.
  Ids are `types` ids as `returnsType` uses (`Id`); types reached through keys and parameters are
  written as returned types are, framework types excepted; a `callback` written inline needs no
  entry for `Func`/`Action`.

- [ ] **Step 1: Failing tests**:
  - `HostDescriptionTests.Parameter_shapes_are_described`: describe a `SmoltLang` with the Task 3
    set-up; the JSON's `monster` global has `parameters[1].type` naming a type whose `keys` names
    are `glyph, hp, colour, act, speed`, and `act`'s `callback` has two ids.
  - The existing schema-coverage test fails until the schema has `parameters`, `keys`, `callback`.
  - `HostShapeToolingTests.Keys_and_lambdas_work_through_a_description`: write the description,
    `HostDescription.Parse` it, make a `LanguageService` with its natives (as `HostToolingTests`
    does), and repeat `Keys_complete_in_a_map_passed_to_a_host_function`,
    `An_unknown_key_is_a_warning` and `A_lambda_key_gets_the_delegates_parameter_types`.
  - `Old_descriptions_still_load`: a description without the new fields parses and completes as before
    (an existing fixture in `HostDescriptionTests` is enough if one exists).
- [ ] **Step 2: Run**: FAIL.
- [ ] **Step 3: Implement** writer and reader, and the schema.
- [ ] **Step 4: Run** `HostDescriptionTests` and `HostShapeToolingTests`: PASS; then
  `dotnet test dotnet/Smolt.slnx`: PASS (the shop's committed `smolt-host.json` copies are
  checked by a test: regenerate them if its methods gained `parameters`).
- [ ] **Step 5: Commit** "Describe host parameter shapes in smolt-host.json".

### Task 6: Docs and changelog

**Files:**
- Modify: `docs/embedding.md` ("Editor help for the host's scripts": a paragraph and a C# example of a record with a `Func` callback and what completes), `docs/tools/vscode.md` if it lists what a description gives, `CHANGELOG.md` (Unreleased: key completion, typed lambda parameters, the key list in the message), `CLAUDE.md` (a line under Tooling and under Host descriptions for `HostShape`, `NativeMethod.Parameters` and the new description fields)

- [ ] **Step 1:** Write them; code lines in docs at most 44 columns (`DocsCodeWidthTests`).
- [ ] **Step 2: Run** `dotnet test dotnet/tests/Smolt.Tests --filter "FullyQualifiedName~Docs"`: PASS.
- [ ] **Step 3: Commit** "Document editor help from host parameter types".

### Task 7: Release Smolt 0.18.0

- [ ] **Step 1:** Final whole-branch review (fresh reviewer), fix what it finds, `dotnet test
  dotnet/Smolt.slnx` and `dotnet csharpier check .` clean.
- [ ] **Step 2:** Merge `feature/host-parameter-types` (which contains `feature/host-findings`)
  into `main`.
- [ ] **Step 3:** Set the version to `0.18.0` in `dotnet/Directory.Build.props` and
  `editors/vscode/package.json`; head the Unreleased section `## 0.18.0` with a one-line summary
  and a fresh empty `## Unreleased` above; `.github/scripts/version.sh` passes. Commit
  "Release 0.18.0".
- [ ] **Step 4: Ask the user before this step.** Push `main` and the tag `v0.18.0`
  (`release.yml` publishes to nuget.org, the Marketplace and Open VSX). Watch the run until it
  succeeds and `Smolt` 0.18.0 is on nuget.org.

### Task 8: Delve on Smolt 0.18.0 with typed definitions

Repository `C:\Sources\github\delve`, branch `feature/typed-definitions`.

**Files:**
- Modify: `Directory.Build.props` (`SmoltVersion` 0.18.0), `src/Delve.Engine/Mods/Registrar.cs`,
  `src/Delve.Engine/Kinds.cs`, `src/Delve.Engine/Mods/ModRuntime.cs`, `smolt-host.json`,
  `tests/**/RegistrarTests.cs`, `ModRuntimeTests.cs`, `docs/findings.md` (#1, #2, #3, #5, #7, #8
  #9 marked fixed in 0.18.0, and the workarounds that can go), README if it shows the API.

**Interfaces:**
- Produces:
  `public sealed record MonsterDefinition(string Glyph, int Hp, string Colour = "white", int Attack = 0, int Speed = 1, Func<Monster, World, object?>? Act = null);`
  `public sealed record ItemDefinition(string Name, string Glyph, string Colour = "white", Func<Item, Actor, World, bool?>? OnUse = null, Action<Item, Actor, World>? OnPickUp = null);`
  `public sealed record GeneratorDefinition(Func<LevelBuilder, object?> Generate);`
  (use Delve's real type names for monster, item, user and builder); `Registrar.Monster(string id, MonsterDefinition definition)`,
  `Item(string id, ItemDefinition definition)`, `Generator(GeneratorDefinition definition)`;
  `On` unchanged. `MonsterKind.Act` and the item callbacks become the delegates.

- [ ] **Step 1:** Update the tests first: key errors now read Smolt's message
  (`"MonsterDefinition has no 'atack'. Its keys: ..."`, through `ScriptException`); a missing
  required key reads Smolt's "no 'hp' was given for MonsterDefinition."; range and glyph errors
  keep Delve's wording; add `An_inline_act_completes_world_members` (a `LanguageServiceFor` test:
  `monster("x", { glyph: "x", hp: 1, act: (me, world) => world.| })` lists `player`).
  Existing mod-runtime tests (a failing `act` is attributed to its file, limits stop a runaway
  `act`, reload replaces behaviour) must pass unchanged.
- [ ] **Step 2: Run** `dotnet test Delve.slnx`: the new and changed tests FAIL.
- [ ] **Step 3: Implement** the records and the delegate calls inside Delve's existing `Call`
  wrapper (same error attribution and limits); drop `Definition`'s key and type checks; regenerate
  `smolt-host.json` (the test `Smolt_host_json_is_current` says how).
- [ ] **Step 4: Run** `dotnet test Delve.slnx`, `dotnet csharpier check .`, and a Release publish
  in headless Chrome as the README says: the game plays and `act: (me, world) => world.` completes.
- [ ] **Step 5: Commit**, merge to `main`, and push (the user asked for Delve's work to be pushed;
  confirm if in doubt). Pages redeploys.
