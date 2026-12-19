"""Draws the charts in docs/performance.md from BenchmarkDotNet's CSV reports.

    python charts.py RESULTS [BEFORE] OUT

RESULTS is a BenchmarkDotNet.Artifacts/results folder from a run of this project; BEFORE, if
given, is one from a run of the same project against the previous release, for the
before-and-after chart. OUT is the folder the SVGs are written to (docs/images).

Static images, so no hover: every bar carries its value, and the page has the tables.
"""

import csv
import math
import os
import sys

SURFACE = "#ffffff"
INK = "#191919"
SECONDARY = "#666666"
GRID = "#e7e7e7"
AXIS = "#c2c2c2"
SMOLT = "#257de0"  # categorical slot 1
JINT = "#f47230"  # categorical slot 2
FONT = 'system-ui, -apple-system, "Segoe UI", sans-serif'

UNITS = {"ns": 1, "us": 1e3, "μs": 1e3, "ms": 1e6, "s": 1e9}


def nanoseconds(text):
    number, unit = text.replace(",", "").split()
    return float(number) * UNITS[unit]


def read(folder, name):
    path = os.path.join(folder, f"Smolt.Benchmarks.{name}-report.csv")
    if not os.path.exists(path):
        return []
    with open(path, newline="", encoding="utf-8-sig") as file:
        return list(csv.DictReader(file))


def means(folder, name):
    """{(case or category, method): mean in ns}"""
    found = {}
    for row in read(folder, name):
        key = row.get("Case") or row.get("Categories") or ""
        found[(key, row["Method"])] = nanoseconds(row["Mean"])
    return found


def escape(text):
    return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def text(x, y, content, size=12, fill=INK, anchor="start", weight="normal"):
    return (
        f'<text x="{x:.1f}" y="{y:.1f}" font-size="{size}" fill="{fill}" '
        f'text-anchor="{anchor}" font-weight="{weight}">{escape(content)}</text>'
    )


def bar(x0, x1, y, height, colour):
    """A bar from x0 (the baseline, square) to x1 (the data end, 4px rounded)."""
    r = min(4, abs(x1 - x0) / 2, height / 2)
    top, bottom = y, y + height
    if x1 >= x0:
        d = (
            f"M{x0:.1f},{top:.1f} H{x1 - r:.1f} Q{x1:.1f},{top:.1f} {x1:.1f},{top + r:.1f} "
            f"V{bottom - r:.1f} Q{x1:.1f},{bottom:.1f} {x1 - r:.1f},{bottom:.1f} H{x0:.1f} Z"
        )
    else:
        d = (
            f"M{x0:.1f},{top:.1f} H{x1 + r:.1f} Q{x1:.1f},{top:.1f} {x1:.1f},{top + r:.1f} "
            f"V{bottom - r:.1f} Q{x1:.1f},{bottom:.1f} {x1 + r:.1f},{bottom:.1f} H{x0:.1f} Z"
        )
    return f'<path d="{d}" fill="{colour}"/>'


def svg(width, height, body, title):
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width} {height}" '
        f'width="{width}" height="{height}" font-family=\'{FONT}\' role="img" '
        f'aria-label="{escape(title)}">\n'
        f'<rect width="{width}" height="{height}" rx="8" fill="{SURFACE}"/>\n'
        + "\n".join(body)
        + "\n</svg>\n"
    )


def ratio_chart(title, subtitle, rows, path):
    """rows: (label, Smolt's time / Jint's), on a log scale centred on 1x."""
    width, left, right = 760, 250, 70
    top, row_height, bar_height = 92, 26, 14
    height = top + row_height * len(rows) + 46
    low, high = 1 / 8, 8
    plot = width - left - right

    def x(value):
        value = min(max(value, low), high)
        return left + plot * (math.log2(value) - math.log2(low)) / (math.log2(high) - math.log2(low))

    body = [
        text(20, 30, title, size=16, weight="600"),
        text(20, 50, subtitle, size=12, fill=SECONDARY),
    ]
    # Legend: identity never by colour alone, as each bar also says which engine was faster.
    body.append(f'<rect x="20" y="62" width="12" height="12" rx="2" fill="{SMOLT}"/>')
    body.append(text(38, 72, "Smolt faster", fill=SECONDARY))
    body.append(f'<rect x="130" y="62" width="12" height="12" rx="2" fill="{JINT}"/>')
    body.append(text(148, 72, "Jint faster", fill=SECONDARY))

    bottom = top + row_height * len(rows)
    for tick in [1 / 8, 1 / 4, 1 / 2, 1, 2, 4, 8]:
        body.append(
            f'<line x1="{x(tick):.1f}" y1="{top - 6}" x2="{x(tick):.1f}" y2="{bottom}" '
            f'stroke="{AXIS if tick == 1 else GRID}" stroke-width="1"/>'
        )
        label = f"{tick:g}x" if tick >= 1 else f"1/{round(1 / tick)}"
        body.append(text(x(tick), bottom + 18, label, size=11, fill=SECONDARY, anchor="middle"))
    body.append(
        text(
            x(1),
            bottom + 36,
            "Smolt's time ÷ Jint's (log scale): left of 1x Smolt is faster, right of it Jint is",
            size=11,
            fill=SECONDARY,
            anchor="middle",
        )
    )

    for i, (label, value) in enumerate(rows):
        y = top + i * row_height
        mid = y + row_height / 2
        body.append(text(left - 12, mid + 4, label, anchor="end"))
        colour = SMOLT if value < 1 else JINT
        end = x(value)
        body.append(bar(x(1), end, mid - bar_height / 2, bar_height, colour))
        figure = f"{value:.2f}x"
        if value < 1:
            body.append(text(end - 6, mid + 4, figure, size=11, fill=SECONDARY, anchor="end"))
        else:
            body.append(text(end + 6, mid + 4, figure, size=11, fill=SECONDARY))

    write(path, svg(width, height, body, title))


def before_after_chart(title, subtitle, rows, path):
    """rows: (label, before ns, after ns, unit text), as after's share of before."""
    width, left, right = 760, 250, 150
    top, row_height, bar_height = 70, 26, 14
    height = top + row_height * len(rows) + 46
    plot = width - left - right

    def x(share):
        return left + plot * share

    body = [
        text(20, 30, title, size=16, weight="600"),
        text(20, 50, subtitle, size=12, fill=SECONDARY),
    ]
    bottom = top + row_height * len(rows)
    for tick in [0, 0.25, 0.5, 0.75, 1]:
        body.append(
            f'<line x1="{x(tick):.1f}" y1="{top - 6}" x2="{x(tick):.1f}" y2="{bottom}" '
            f'stroke="{AXIS if tick in (0, 1) else GRID}" stroke-width="1"/>'
        )
        body.append(
            text(x(tick), bottom + 18, f"{tick:.0%}", size=11, fill=SECONDARY, anchor="middle")
        )
    body.append(
        text(
            x(0.5),
            bottom + 36,
            "Time now, as a share of the time in 0.18.1 (100% = no change)",
            size=11,
            fill=SECONDARY,
            anchor="middle",
        )
    )
    for i, (label, before, after, show) in enumerate(rows):
        y = top + i * row_height
        mid = y + row_height / 2
        body.append(text(left - 12, mid + 4, label, anchor="end"))
        share = after / before
        body.append(bar(x(0), x(share), mid - bar_height / 2, bar_height, SMOLT))
        body.append(
            text(x(1) + 8, mid + 4, f"{show(before)} → {show(after)}", size=11, fill=SECONDARY)
        )
        body.append(
            text(x(share) + 6, mid + 4, f"{share:.0%}", size=11, fill=SECONDARY)
            if share < 0.85
            else text(x(share) - 6, mid + 4, f"{share:.0%}", size=11, fill=SURFACE, anchor="end")
        )
    write(path, svg(width, height, body, title))


def write(path, content):
    # newline="" keeps the repository's LF line endings on Windows.
    with open(path, "w", encoding="utf-8", newline="") as file:
        file.write(content)
    print("wrote", path)


def time(ns):
    if ns >= 1e6:
        return f"{ns / 1e6:.1f} ms"
    if ns >= 1e3:
        return f"{ns / 1e3:.2f} µs"
    return f"{ns:.0f} ns"


SCRIPT_LABELS = {
    "fib": "Recursive calls (fib)",
    "loops": "Arithmetic loops",
    "objects": "Classes and methods",
    "strings": "Building and splitting text",
    "words": "Word counting",
    "maps": "Keyed lookups",
    "sort": "Sorting records",
    "lambdas": "map, filter, reduce",
    "mandelbrot": "Fractional arithmetic",
    "json": "JSON parse and write",
}

HOST_ROWS = [
    ("HostBenchmarks", "call empty", "Jint_call_empty", "Smolt_call_empty", "Host calls a function"),
    ("HostBenchmarks", "call empty", "Jint_call_empty", "Smolt_in_place_call_empty", "  …with RunInPlace"),
    ("HostBenchmarks", "call rule", "Jint_call_rule", "Smolt_call_rule", "Host calls a pricing rule"),
    ("HostBenchmarks", "call rule", "Jint_call_rule", "Smolt_in_place_call_rule", "  …with RunInPlace"),
    ("HostBenchmarks", "read property x10k", "Jint_read_property_10k", "Smolt_read_property_10k", "Script reads a .NET property"),
    ("HostBenchmarks", "call host x10k", "Jint_call_host_10k", "Smolt_call_host_10k", "Script calls a .NET delegate"),
    ("HostBenchmarks", "iterate host list", "Jint_iterate_host_list", "Smolt_iterate_host_list", "Script loops over a .NET list"),
    ("StartupBenchmarks", "parse 360 lines", "Jint_parse", "Smolt_parse", "Parse a 360-line script"),
    ("StartupBenchmarks", "fresh engine + run", "Jint_fresh_engine_run", "Smolt_fresh_engine_run", "New limited engine + run"),
    ("StartupBenchmarks", "fresh engine + run", "Jint_fresh_engine_run", "Smolt_pooled_engine_run", "  …Smolt from a pool"),
]


def main():
    if len(sys.argv) not in (3, 4):
        sys.exit(__doc__)
    results, out = sys.argv[1], sys.argv[-1]
    before = sys.argv[2] if len(sys.argv) == 4 else None
    os.makedirs(out, exist_ok=True)

    scripts = means(results, "ScriptBenchmarks")
    rows = [
        (SCRIPT_LABELS.get(case, case), scripts[(case, "Smolt")] / scripts[(case, "Jint")])
        for case in SCRIPT_LABELS
        if (case, "Smolt") in scripts
    ]
    ratio_chart(
        "Work inside the script",
        "Smolt's time relative to Jint's for the same script, one run; the tables give the spread over three",
        rows,
        os.path.join(out, "performance-scripts.svg"),
    )

    tables = {name: means(results, name) for name in ("HostBenchmarks", "StartupBenchmarks")}
    rows = [
        (label, tables[name][(category, smolt)] / tables[name][(category, jint)])
        for name, category, jint, smolt, label in HOST_ROWS
        if (category, smolt) in tables[name]
    ]
    ratio_chart(
        "Where the host and the script meet",
        "Smolt's time relative to Jint's through each engine's hosting API, one run; the tables give the spread",
        rows,
        os.path.join(out, "performance-host.svg"),
    )

    if before:
        old = {name: means(before, name) for name in ("HostBenchmarks", "StartupBenchmarks", "ScriptBenchmarks")}
        new = {**tables, "ScriptBenchmarks": scripts}
        pairs = [
            ("HostBenchmarks", "call empty", "Smolt_call_empty", "Host calls a function"),
            ("HostBenchmarks", "call rule", "Smolt_call_rule", "Host calls a pricing rule"),
            ("StartupBenchmarks", "fresh engine + run", "Smolt_pooled_engine_run", "Pooled engine + run"),
            ("ScriptBenchmarks", "json", "Smolt", "JSON parse and write"),
        ]
        rows = [
            (label, old[name][(key, method)], new[name][(key, method)], time)
            for name, key, method, label in pairs
            if (key, method) in old[name] and (key, method) in new[name]
        ]
        before_after_chart(
            "What this round of work changed",
            "Smolt 0.18.1 against now, the same benchmarks on the same machine",
            rows,
            os.path.join(out, "performance-before-after.svg"),
        )


if __name__ == "__main__":
    main()
