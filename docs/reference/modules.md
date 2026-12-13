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

A path with a folder in it, such as `"lib/shapes.smolt"`, is relative to the file doing the importing. A bare name is looked for in the importing script's folder, then a `modules` folder beside it, then your own modules folder (`%AppData%\Smolt\modules` on Windows, `~/.config/Smolt/modules` elsewhere), then each folder on the `SMOLT_PATH` environment variable, separated as `PATH` is. Leave off the extension and both are tried, `.smolt` first: `import "geometry" as geo` finds `geometry.smolt` or `geometry.dll`. Each file runs once, however many times it is imported, and keeps its own globals, so two files can use the same names without clashing. Imports go at the top level of a script, not inside functions or blocks. A global whose name starts with `_`, such as `fun _round(n)`, is private to its file: `shapes._round` is an error, and `help`, `dir` and the editor leave it out. Files that import each other in a loop are an error. The editor follows imports for completion, hover and go to definition, and lists errors in imported files in Problems with the file's name.

## Modules written in .NET

A module can also be a .NET assembly. Reference `Smolt.Modules` (the contract, which has nothing else of Smolt's in it), mark a class with `[SmoltModule]`, and its public static methods become the module's functions and its public static properties and fields its values, named in camelCase. `[Doc]` gives the text the editor shows on hover and in completion.

```csharp
using Smolt.Modules;

[SmoltModule("Geometry")]
[Doc("Shapes and their sizes.")]
public static class Geometry
{
    [Doc("Returns the area of a rectangle, or of a square when only one side is given.")]
    public static double Area(double width, double? height = null) => width * (height ?? width);

    [Doc("Makes a circle.")]
    public static Circle Circle(double radius) => new(radius);
}

public sealed class Circle(double radius)
{
    public double Radius { get; } = radius;
    public double Area() => Math.PI * Radius * Radius;
}
```

```js
import "Geometry.dll" as geo
print(geo.area(3, 4))             // 12
let c = geo.circle(2)
print(c.radius)                   // 2: an object's properties and methods are in camelCase too
```

Parameters and results are plain .NET values: the number types (a `decimal` parameter or result keeps a number exact, a `double` makes it a double; see [Numbers](values.md#numbers)), `string`, `bool`, and `null` for `nil`. `IList<object?>` takes a list and `IDictionary<string, object?>` a map; these are the script's own, so a change made to them is seen by the script. `object?` takes any value. A result that is a list, array, dictionary or set becomes a list, map or set, and anything else becomes an object whose properties and methods the script can use and pass back. Optional parameters can be left out, overloads are picked by the number and kinds of arguments, and a first parameter of type `IScriptContext` is filled in by Smolt: it resolves paths from the script's folder and holds the script's arguments, the random numbers and the stop signal. `[Value]` on a static method that takes only the `IScriptContext` reads it as a value, as `Env.args` is. Throw `ScriptError` to report a problem the script can catch; any other exception is reported as `Geometry.area failed: ...`. An assembly with several modules is imported as one module that holds them, such as `lib.Geometry.area(2)`. Assemblies are read into memory, not opened in place, so you can rebuild one while the editor has it imported. What it depends on is loaded from its own folder.

Smolt's own `Math`, `Random` and `File` are written this way (`dotnet/src/Smolt/StandardLibrary/`).
