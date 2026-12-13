# Imports and modules

[Documentation](../README.md) > Language reference

## Imports

A script can use the functions, classes and variables of another file:

```js
// shapes.smolt
fun square(n) { return n * n }
class Circle { init(r) { self.r = r } }

// main.smolt
import "shapes.smolt" as shapes
print(shapes.square(3))
let c = shapes.Circle(2)
```

A path with a folder in it, such as `"lib/shapes.smolt"`, is relative to the file doing the importing. A bare name is looked for in the importing script's folder, then a `modules` folder beside it, then your own modules folder (`%AppData%\Smolt\modules` on Windows, `~/.config/Smolt/modules` elsewhere), then each folder on the `SMOLT_PATH` environment variable, separated as `PATH` is. Leave off the extension and both are tried, `.smolt` first: `import "geometry" as geo` finds `geometry.smolt` or `geometry.dll`. Each file runs once, however many times it is imported, and keeps its own globals, so two files can use the same names without clashing. Imports go at the top level of a script, not inside functions or blocks. A global whose name starts with `_`, such as `fun _round(n)`, is private to its file: `shapes._round` is an error, and `help`, `dir` and the editor leave it out. Files that import each other in a loop are an error. A program that runs Smolt scripts may confine imports to a folder, and then an import leading out of it (such as `"../other/rules.smolt"`) is an error. The editor follows imports for completion, hover and go to definition, and lists errors in imported files in Problems with the file's name.

## Modules written in .NET

A module can also be a .NET assembly. Reference `Smolt.Modules` (the contract, which has nothing else of Smolt's in it), mark a class with `[SmoltModule]`, and its public static methods become the module's functions and its public static properties and fields its values, named in camelCase. `[Doc]` gives the text the editor shows on hover and in completion.

```csharp
using Smolt.Modules;

[SmoltModule("Geometry")]
[Doc("Shapes and their sizes.")]
public static class Geometry
{
    [Doc("The area of a rectangle, or " +
        "of a square when given one side.")]
    public static double Area(
        double width, double? height = null)
        => width * (height ?? width);

    [Doc("Makes a circle.")]
    public static Circle Circle(
        double radius) => new(radius);
}

public sealed class Circle(double radius)
{
    public double Radius { get; } = radius;
    public double Area() =>
        Math.PI * Radius * Radius;
}
```

```js
import "Geometry.dll" as geo
print(geo.area(3, 4)) // 12
let c = geo.circle(2)
// 2: an object's properties and methods
// are in camelCase too
print(c.radius)
```

Parameters and results are plain .NET values: the number types (a `decimal` parameter or result keeps a number exact, a `double` makes it a double; see [Numbers](values.md#numbers)), `string`, `bool`, and `null` for `nil`. `IList<object?>` takes a list and `IDictionary<string, object?>` a map; these are the script's own, so a change made to them is seen by the script. A typed collection, such as `List<int>`, `string[]`, `IReadOnlyList<Line>` or `Dictionary<string, decimal>`, takes a copy, each item converted in turn. `DateOnly`, `DateTime` and `DateTimeOffset` parameters take a `Date`, and results of those types are one. `object?` takes any value. A result that is a list, array, dictionary or set becomes a list, map or set, and anything else becomes an object whose properties and methods the script can use and pass back. Optional parameters can be left out, overloads are picked by the number and kinds of arguments, and a first parameter of type `IScriptContext` is filled in by Smolt: it resolves paths from the script's folder and holds the script's arguments, the random numbers and the stop signal. `[Value]` on a static method that takes only the `IScriptContext` reads it as a value, as `Env.args` is. Throw `ScriptError` to report a problem the script can catch; any other exception is reported as `Geometry.area failed: ...`. An assembly with several modules is imported as one module that holds them, such as `lib.Geometry.area(2)`. Assemblies are read into memory, not opened in place, so you can rebuild one while the editor has it imported. What it depends on is loaded from its own folder.

Smolt's own `Math`, `Random` and `File` are written this way (`dotnet/src/Smolt/StandardLibrary/`).

## .NET namespaces

Where the host allows it, a script can use the types of a .NET namespace directly. The `smolt`
command, the debugger and the Smolt editor allow it; an application that embeds Smolt has to opt
in (see [Embedding](../embedding.md#net-namespaces)), and otherwise the import stops
with "This script can't import .NET namespaces such as 'System.Text': its host doesn't allow it."

```js
import dotnet "System.Text" as text
import dotnet "System" as sys

// calls a public constructor, picked by the
// arguments
let sb = text.StringBuilder("Hello")
// members are in camelCase, as for any
// .NET object
sb.append(", world")
print(str(sb))            // Hello, world
// a static member, read through the type
print(sys.Math.max(3, 7))
// an enum's value
print(sys.DayOfWeek.Friday)
// is, match patterns and type hints can
// name the type
if (sb is text.StringBuilder) { ... }
fun shout(b: text.StringBuilder) {
    return str(b).upper()
}
```

The alias's members are the namespace's public types, by their .NET names, each used as a type
the host added with `AddType` is (see [Types scripts can create](../embedding.md#types-scripts-can-create)):
constructors are picked by the arguments, statics are read through the type, enums are values,
writable lists and dictionaries stay the .NET object's, and events are handled with `on` and `off`.
`dotnet` is only a keyword right after `import`, so it is still free as a name.

- **A namespace, not a type.** `import dotnet "System.Text.StringBuilder" as sb` is an error that
  says to import `"System.Text"` and use its `StringBuilder`; to give a type a short name, write
  `let StringBuilder = text.StringBuilder`.
- **Where types are found.** In the assemblies already loaded into the process and in the shared
  framework it runs on (`System.*`), whose assemblies are loaded only when one of their
  namespaces is imported. Other frameworks, such as ASP.NET Core's, and the application's own
  assemblies count once they are loaded. A namespace with no public type in any of them is "There's
  no .NET namespace 'System.Nope'."
- **Not generic types.** Scripts don't write type arguments, so `List<T>` and the like are left
  out ("System.Collections.Generic.List is generic, and scripts can't give type arguments"). A
  host can add one with the arguments fixed: `smolt.AddType<List<int>>("Numbers")`. Nested types,
  ref structs such as `Span<T>`, and members that take or return them are left out too.

The editor completes a namespace's types after the alias, then each type's constructors and
statics, and an instance's members after a constructor call; hover shows a type's constructors,
and an import of a namespace that doesn't exist is marked on the import.
