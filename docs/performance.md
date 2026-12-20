# Performance

[Documentation](README.md) > Using Smolt from .NET

Smolt and [Jint](https://github.com/sebastienros/jint), the JavaScript interpreter for .NET,
do the same job: run scripts inside a .NET application. This page compares them on the same
work, with each script written the way its own language is normally written, and says where
each is faster and why, where that is known.

In short:

- **Inside a script the two are close.** On ordinary work (calls, loops, classes, text, keyed
  lookups, sorting) each is within about 1.5 times of the other, sometimes one ahead and
  sometimes the other. Jint is clearly faster only at fractional arithmetic (about 3 times),
  where most of the gap is the cost of interpreting each step rather than Smolt's exact
  decimals.
- **Jint is faster where the host calls in.** A host calling a script function pays about half
  a microsecond more in Smolt, which hands each call to a thread with a large stack. `RunInPlace`
  removes most of that. Scripts reading .NET properties are about 2 times
  slower in Smolt.
- **Smolt is faster to start again and again.** A pooled `SmoltLang` runs a short script in
  about half the time Jint takes with a fresh engine, and Smolt's limits on time, steps and
  memory cost nothing measurable, where Jint's cost 12 to 21 per cent (once 56).
- **Smolt allocates more** in most cases, often 2 to 3 times as much.

Jint is a mature engine for a standard language. Smolt's case rests less on raw speed than on
what comes with it: a standard library with HTTP, OAuth, JSON, CSV and files; limits and
capabilities for untrusted scripts; pooling and snapshots; and editor support for the host's
own types.

## What was measured, and how

The benchmarks are a BenchmarkDotNet project, `dotnet/benchmarks/Smolt.Benchmarks`, with every
script in both languages under `Scripts/` (`fib.smolt` and `fib.js`, and so on). They were
written to these rules, so that neither engine is flattered:

- **Same answer first.** Each benchmark's setup runs both engines and fails unless they give
  the same result, so neither is timed doing less work. `--check` runs only these checks.
- **Each language as it is normally written.** JavaScript uses `class`, `const`, arrays,
  template strings and `for...of`; Smolt its own forms. Where JavaScript has two usual ways
  and Jint is faster with one, Jint gets that one: the keyed-lookup script uses a plain object,
  which Jint ran in 42 ms against 58 ms with a `Map`.
- **Default options.** Both engines are made as a host would start: `new Engine()` and
  `new SmoltLang(...)`, nothing tuned. The limits benchmarks set the same time, step and memory
  limits on both.
- **The ordinary hosting API.** `engine.Invoke` against `smolt.Call`, `Engine.PrepareScript`
  against `SmoltLang.Compile`, and plain .NET objects handed to scripts with `SetValue` and
  `SetGlobal`. Jint sees .NET members by their .NET names (`order.Total`) and Smolt by camelCase
  ones (`order.total`), each engine's default.
- **Cases chosen before the results, all of them reported.** They include the work Smolt was
  expected to lose (fractional arithmetic, host calls, reading .NET properties) and nothing was
  dropped afterwards.
- **Allocations on every thread.** BenchmarkDotNet's memory diagnoser counts the whole process,
  so Smolt's script thread is included.

Everything ran on one laptop: an Intel Core Ultra 7 265H (16 cores, mixed performance and
efficiency cores), Windows 11 25H2, .NET 10.0.16, BenchmarkDotNet 0.15.8 with 5 warm-up and 15
measured iterations, Jint 4.18.2, and Smolt 0.18.1 with the changes listed under
[Unreleased](../CHANGELOG.md). The suite was run three times. Results moved between runs by up
to about 30 per cent for some cases (a laptop's clocks and its mix of core types see to that),
so the tables give each ratio's range over the three runs, and the charts show the last run.
JSON changed after the first two runs, so its range is over the last run and one run of that
case alone.
Ratios are Smolt's time divided by Jint's: below 1, Smolt is faster.

## Work inside the script

Each script defines `run()`, which the host calls once per measurement, so the call itself
(under a microsecond) is lost in milliseconds of work.

![Smolt's time relative to Jint's for ten scripts, on a log scale](images/performance-scripts.svg)

| Script | What it does | Smolt | Jint | Smolt ÷ Jint |
|---|---|--:|--:|--:|
| Recursive calls | `fib(25)`, about 250,000 calls | 18.5 ms | 24.9 ms | 0.69–0.83 |
| Arithmetic loops | 3 million passes of `%`, `*`, `continue`, `break` | 256 ms | 192 ms | 1.34–1.43 |
| Classes and methods | 300,000 instances, field reads, method calls | 94.7 ms | 101.7 ms | 0.86–0.93 |
| Building and splitting text | 50,000 lines made with interpolation, joined, split | 46.2 ms | 42.1 ms | 1.10–1.15 |
| Word counting | lower-case, split and count 40,000 words | 5.58 ms | 4.54 ms | 0.93–1.23 |
| Keyed lookups | 100,000 string keys set and read | 49.1 ms | 59.8 ms | 0.77–0.82 |
| Sorting records | 50,000 records by a field, stable | 75.1 ms | 84.8 ms | 0.85–1.01 |
| `map`, `filter`, `reduce` | lambdas over 100,000 items, five times | 115 ms | 105 ms | 1.04–1.16 |
| Fractional arithmetic | Mandelbrot set, 100 × 100 points | 109 ms | 31.7 ms | 2.93–3.45 |
| JSON | parse 2,000 orders (620 KB), total them, write some back | 14.0 ms | 6.8 ms | 2.07–2.17 |

What explains the larger gaps, as far as it has been looked into:

- **Fractional arithmetic** is only partly the price of exact numbers. In Smolt
  `0.1 + 0.2 == 0.3`, because `2.0` and `0.5` are exact decimals and arithmetic on them stays
  exact; a step in .NET's `decimal` takes about 160 ns where a double takes 2. But the same
  Mandelbrot script with doubles (`Math.double`) takes 82 ms instead of 109, still 2.5 times
  Jint: most of the time goes on walking the syntax tree for each operation, which Jint does
  more cheaply. See [Values and types](reference/values.md).
- **Arithmetic loops**: Jint is about 1.4 times faster, though it allocates 128 MB doing it and
  Smolt allocates nothing.
- **JSON** was 3.4 to 4.3 times slower until this round of work (see
  [below](#what-this-round-of-work-changed)). What is left is mostly memory: each JSON object
  becomes a Smolt map, an ordered dictionary of its own, and Smolt allocates 2.3 times what Jint
  does. Smolt's own loop over the parsed orders is faster than Jint's.

## Where the host and the script meet

An embedded script spends much of its time on the boundary: the host calling script functions,
and scripts reading the host's objects and calling its code.

![Smolt's time relative to Jint's for host calls, .NET objects, parsing and starting engines](images/performance-host.svg)

| Case | Smolt | Jint | Smolt ÷ Jint |
|---|--:|--:|--:|
| Host calls a function that returns its argument | 507 ns | 99 ns | 5.1–7.7 |
| …with `RunInPlace` | 187 ns | | 1.6–1.9 |
| Host calls a pricing rule with a .NET object | 868 ns | 431 ns | 2.0–3.2 |
| …with `RunInPlace` | 600 ns | | 1.4–1.6 |
| Script reads a .NET property, 10,000 times | 957 µs | 481 µs | 2.0–2.5 |
| Script calls a .NET delegate, 10,000 times | 1.27 ms | 1.10 ms | 1.15–1.45 |
| Script loops over a .NET list of 100 records | 20.0 µs | 27.1 µs | 0.74–0.95 |
| Parse a 360-line script | 223 µs | 251 µs | 0.89–1.23 |
| New engine with limits, run a short script | 4.15 µs | 2.37 µs | 1.74–2.16 |
| …Smolt leasing one from a `SmoltPool` instead | 1.18 µs | | 0.50–0.65 |

- **Calls from the host** are where Jint is furthest ahead, and the reason is known. Smolt runs
  scripts on threads with a 512 MB stack, so deep recursion ends in "Stack overflow." rather
  than ending the process, and each call is handed to such a thread and back. That costs about
  0.3 to 0.5 microseconds, which this round of work brought down from about 1
  ([Threads](embedding.md#threads) explains how). `RunInPlace` skips the handoff, running on
  the caller's ordinary stack, where calls (and the levels of nested values) may go 250 deep
  rather than 10,000. It matters only to a host calling a short function very many times; a rule doing real work, or a call
  made once per web request, hardly notices half a microsecond.
- **Reading .NET properties**: a pass of the loop that reads `order.total` takes Smolt about
  96 ns against Jint's 48. The read itself is about 27 ns of that, close to the 22 ns of
  reading a field of a Smolt object; the rest is the loop, the same cost of interpreting each
  step as in the arithmetic loops. (Since 0.19.3 a property holding a number, string, boolean
  or character no longer allocates, and the loop's time fell by about 7%.)
- **A fresh engine per run** is slower to make in Smolt, but Smolt's answer to running
  untrusted scripts one after another is a pool: `SmoltPool` leases a set-up `SmoltLang` and puts
  it back as it was, which costs less than Jint's fresh engine. Jint has no equivalent, so that
  row compares with Jint's fresh engine, the nearest thing.

## Limits

A host running scripts it doesn't trust sets limits. These are the same scripts with a time
limit, a step (statement) limit and a memory limit, against the same engine with none; the
figures are each engine's time with limits divided by its time without, over the three runs.

| Script | Jint | Smolt |
|---|--:|--:|
| Recursive calls | 1.13–1.56 | 0.90–0.98 |
| Arithmetic loops | 1.12–1.21 | 1.02–1.08 |
| Classes and methods | 1.14–1.19 | 0.99–1.04 |

Smolt checks for cancellation at every loop pass and call whether limits are set or not, so
part of their cost is paid in every run. Setting them adds a step counter and a read of the
thread's allocation count to that check, which didn't show above the noise here (a ratio under
1 is that noise). Jint adds its checks only when asked, so it is faster without limits and
pays when they are set.

## Memory

Bytes allocated per operation, in the last run:

| Case | Smolt | Jint |
|---|--:|--:|
| Recursive calls | 23.3 MB | 14 KB |
| Arithmetic loops | 760 B | 128 MB |
| Classes and methods | 214 MB | 108 MB |
| Building and splitting text | 64 MB | 46 MB |
| Word counting | 7.4 MB | 3.5 MB |
| Keyed lookups | 32 MB | 39 MB |
| Sorting records | 74 MB | 24 MB |
| `map`, `filter`, `reduce` | 185 MB | 68 MB |
| Fractional arithmetic | 72 MB | 54 MB |
| JSON | 12.0 MB | 5.3 MB |
| Host calls a function | 872 B | 136 B |
| Host calls a pricing rule | 1,072 B | 208 B |
| New engine with limits, run a short script | 6.3 KB | 14 KB |
| …Smolt from a pool | 1.0 KB | |

Smolt allocates an environment for each call that has parameters or local variables, about 96
bytes a call in `fib`, and a host call allocates its arguments and the handoff. Numbers cost nothing until they
leave the fast path for whole numbers, so the loops allocate nothing.

## What this round of work changed

The comparison found two things worth fixing at once: the handoff on every host call, and JSON.
These are Smolt 0.18.1 against the same benchmarks now, on the same machine.

![Smolt's time now as a share of 0.18.1's for four cases](images/performance-before-after.svg)

| Case | 0.18.1 | Now | Time now |
|---|--:|--:|--:|
| Host calls a function | 1.13 µs | 507 ns | 45% |
| Host calls a pricing rule | 1.58 µs | 868 ns | 55% |
| `SmoltPool` lease and a short run | 1.88 µs | 1.18 µs | 63% |
| JSON parse, total and write | 32.5 ms | 14.0 ms | 43% |

- **The handoff** to a script thread and back cost about 1 microsecond, most of it waking a
  sleeping thread. Now both sides spin for a moment (up to 50 microseconds, and not on a single
  processor) before they sleep, a thread stays with the caller it last ran for so the next call
  skips the shared list of idle threads, and freeing a `SmoltLang` takes a lock only when a
  callback is waiting for it. The spinning costs a little CPU after each call: at most 50
  microseconds on each side.
- **`Json.parse`** built a `JsonDocument` and then walked it, read every whole number as a
  `BigInteger`, made a new string for every key, and grew each map as it went. It now reads the
  text once with `Utf8JsonReader` straight into maps and lists made at their size, shares
  repeated keys and short strings, and reads whole numbers of up to 18 digits as `long`s (which
  speeds up `num()` and number literals too). On its own it went from 18.3 ms to 10.1 ms for
  the 620 KB of orders, and from 15.4 MB allocated to 9.0 MB.
- **`Json.stringify`** turned every value into a .NET one before writing it, wrote each decimal
  out and read it back, and copied the result three times. It now writes Smolt values directly
  into one buffer: 10.6 ms to 6.1 ms, 9.1 MB to 4.8 MB. The output of both is unchanged, which
  a test checks against what 0.18.1 wrote.

After 0.19.2, two more:

- **Lambdas given to list methods** went through the general call path: an array of arguments,
  then copied into the lambda's scope. `map`, `filter`, `reduce`, `sort` and the rest now put
  their one or two arguments straight into the scope, as a call in a script does. Each item
  costs about 28 ns instead of 140, and the `map`, `filter`, `reduce` script went from 232 ms to
  115 ms, level with Jint.
- **.NET methods with overloads**, such as `Math.abs`, sorted their overloads by how well they
  fit the arguments on every call. The order is now worked out once for each pattern of
  arguments (how many, and which are exact numbers or doubles) and kept: a loop calling `Math.abs(i)`
  went from about 336 ns a pass to 118.

## What these numbers don't say

- **One machine.** A laptop with two kinds of core, on Windows. A server, or Linux, may well
  rank some cases differently, and Smolt's second thread is affected more than Jint's single
  one by which core the system puts it on.
- **Small programs.** These are short scripts that each do one thing. A real script mixes them,
  and the part that matters is the one it spends its time on.
- **Defaults only.** Neither engine was tuned. Jint has options (for example how it reaches .NET
  members) that may change its interop numbers, and Smolt has `RunInPlace`, shown separately.
- **Speed is not the whole comparison.** Jint runs standard JavaScript, which many people
  already know, with a large ecosystem around it. Smolt is a smaller language with its own
  library, limits and tooling.

## Running the benchmarks

In Release, from the benchmark project's folder:

```bash
cd dotnet/benchmarks/Smolt.Benchmarks

# Check that both engines give the same
# answers, without timing anything
dotnet run -c Release -- --check

# Everything (about 15 minutes)
dotnet run -c Release -- --filter '*'
# or one class
dotnet run -c Release \
    -- --filter '*HostBenchmarks*'

# Only some of the scripts
SMOLT_BENCHMARK_CASES=json,fib \
    dotnet run -c Release \
    -- --filter '*ScriptBenchmarks*'

# The charts on this page, from a run's
# results; give a second results folder
# before the last to chart the change
# from an earlier version
python charts.py \
    BenchmarkDotNet.Artifacts/results \
    ../../../docs/images
```

The classes are `ScriptBenchmarks` (the scripts above), `HostBenchmarks`, `StartupBenchmarks`
and `LimitsBenchmarks`. To add a script, put a `.smolt` and a `.js` file that each define
`run()` in `Scripts/`, and add its name to `ScriptBenchmarks.AllCases`.
