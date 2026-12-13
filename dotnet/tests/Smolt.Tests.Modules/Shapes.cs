using Smolt.Modules;

namespace Smolt.Tests.Modules;

[SmoltModule("Shapes")]
[Doc("Shapes for the module tests.")]
public static class Shapes
{
    [Doc("The number of sides of a square.")]
    public const int SquareSides = 4;

    [Doc("How many shapes have been made.")]
    public static int Made { get; private set; }

    [Doc("Returns the area of a rectangle, or of a square when only one side is given.")]
    public static double Area(double width, double? height = null) => width * (height ?? width);

    [Doc("Makes a circle.")]
    public static Circle Circle(double radius)
    {
        Made++;
        return new Circle(radius);
    }

    [Doc("Returns the sum of the radii of some circles.")]
    public static double TotalRadius(IList<object?> circles) =>
        circles.Cast<Circle>().Sum(c => c.Radius);

    [Doc("Adds a side count to each entry of a map of shape names.")]
    public static void Label(IDictionary<string, object?> shapes)
    {
        foreach (string name in shapes.Keys.ToList())
            shapes[name] = name.Length;
    }

    [Doc("Adds a value to a list.")]
    public static IList<object?> Push(IList<object?> list, object? value)
    {
        list.Add(value);
        return list;
    }

    [Doc("Returns a list, a map and a set made in .NET.")]
    public static object Made3() =>
        new object[]
        {
            new List<int> { 1, 2 },
            new Dictionary<string, object?> { ["a"] = 1, ["b"] = null },
            new HashSet<string> { "x" },
        };

    [Doc("Returns the full path of a path written in the script.")]
    public static string Where(IScriptContext script, string path) => script.ResolvePath(path);

    [Doc("Always fails.")]
    public static void Fail(string message) => throw new ScriptError(message);

    [Doc("Fails with an unexpected exception.")]
    public static void Crash() => throw new InvalidOperationException("boom");

    [Doc("Returns the name of the kind of value given.")]
    public static string Kind(object? value) => value?.GetType().Name ?? "null";
}

/// <summary>An object a module returns: the script reads its properties and calls its methods.</summary>
public sealed class Circle(double radius)
{
    public double Radius { get; } = radius;

    public double Area() => Math.PI * Radius * Radius;

    public Circle Scale(double by) => new(Radius * by);

    public override string ToString() => $"Circle({Radius})";
}
