using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Math")]
[Doc("Maths functions and constants, such as Math.sqrt(2) and Math.PI.")]
// abs, ceiling, floor, round, truncate, sign, min, max and clamp have decimal overloads, which an
// exact number picks, so they keep it exact. The rest give doubles.
public static class MathModule
{
    [Doc("The ratio of a circle's circumference to its diameter, 3.14159…")]
    public const double PI = Math.PI;

    [Doc("The base of natural logarithms, 2.71828…")]
    public const double E = Math.E;

    [Doc("The number of radians in a full turn, 2 × PI.")]
    public const double Tau = Math.Tau;

    [Doc("Returns the number without its sign: Math.abs(-3) is 3.")]
    public static double Abs(double x) => Math.Abs(x);

    public static decimal Abs(decimal x) => Math.Abs(x);

    [Doc("Returns the smallest whole number that is not less than x: Math.ceiling(2.1) is 3.")]
    public static double Ceiling(double x) => Math.Ceiling(x);

    public static decimal Ceiling(decimal x) => Math.Ceiling(x);

    [Doc("Returns the largest whole number that is not more than x: Math.floor(2.9) is 2.")]
    public static double Floor(double x) => Math.Floor(x);

    public static decimal Floor(decimal x) => Math.Floor(x);

    [Doc(
        "Rounds to the nearest whole number, or to a number of decimal places. A half rounds to the even neighbour: Math.round(2.5) is 2."
    )]
    public static double Round(double x) => Math.Round(x);

    public static decimal Round(decimal x) => Math.Round(x);

    [Doc(
        "Rounds to the nearest whole number, or to a number of decimal places. A half rounds to the even neighbour: Math.round(2.5) is 2."
    )]
    public static double Round(double x, int digits) => Math.Round(x, digits);

    public static decimal Round(decimal x, int digits) => Math.Round(x, digits);

    [Doc("Drops the fractional part: Math.truncate(-2.7) is -2.")]
    public static double Truncate(double x) => Math.Truncate(x);

    public static decimal Truncate(decimal x) => Math.Truncate(x);

    [Doc("Returns -1, 0 or 1 for a negative number, zero or a positive number.")]
    public static int Sign(double x) => Math.Sign(x);

    public static int Sign(decimal x) => Math.Sign(x);

    [Doc(
        "Returns the number as a double (64-bit floating point), which arithmetic then rounds as most languages do: Math.double(0.1) + 0.2 is 0.30000000000000004. For matching another program's floating-point results."
    )]
    public static double Double(double x) => x;

    [Doc("Returns the square root.")]
    public static double Sqrt(double x) => Math.Sqrt(x);

    [Doc("Returns the cube root.")]
    public static double Cbrt(double x) => Math.Cbrt(x);

    [Doc("Returns x raised to the power y, the same as x ** y.")]
    public static double Pow(double x, double y) => Math.Pow(x, y);

    [Doc("Returns E raised to the power x.")]
    public static double Exp(double x) => Math.Exp(x);

    [Doc("Returns the natural logarithm of x, or its logarithm in another base.")]
    public static double Log(double x) => Math.Log(x);

    [Doc("Returns the natural logarithm of x, or its logarithm in another base.")]
    public static double Log(double x, double @base) => Math.Log(x, @base);

    [Doc("Returns the base 10 logarithm.")]
    public static double Log10(double x) => Math.Log10(x);

    [Doc("Returns the base 2 logarithm.")]
    public static double Log2(double x) => Math.Log2(x);

    [Doc("Returns the sine of an angle in radians.")]
    public static double Sin(double x) => Math.Sin(x);

    [Doc("Returns the cosine of an angle in radians.")]
    public static double Cos(double x) => Math.Cos(x);

    [Doc("Returns the tangent of an angle in radians.")]
    public static double Tan(double x) => Math.Tan(x);

    [Doc("Returns the angle in radians whose sine is x.")]
    public static double Asin(double x) => Math.Asin(x);

    [Doc("Returns the angle in radians whose cosine is x.")]
    public static double Acos(double x) => Math.Acos(x);

    [Doc("Returns the angle in radians whose tangent is x.")]
    public static double Atan(double x) => Math.Atan(x);

    [Doc("Returns the angle in radians from the x axis to the point (x, y).")]
    public static double Atan2(double y, double x) => Math.Atan2(y, x);

    [Doc("Returns the hyperbolic sine.")]
    public static double Sinh(double x) => Math.Sinh(x);

    [Doc("Returns the hyperbolic cosine.")]
    public static double Cosh(double x) => Math.Cosh(x);

    [Doc("Returns the hyperbolic tangent.")]
    public static double Tanh(double x) => Math.Tanh(x);

    [Doc("Returns the smaller of two numbers.")]
    public static double Min(double a, double b) => Math.Min(a, b);

    public static decimal Min(decimal a, decimal b) => Math.Min(a, b);

    [Doc("Returns the larger of two numbers.")]
    public static double Max(double a, double b) => Math.Max(a, b);

    public static decimal Max(decimal a, decimal b) => Math.Max(a, b);

    [Doc("Returns the value, raised to min or lowered to max if it is outside them.")]
    public static double Clamp(double value, double min, double max) =>
        max < min
            ? throw new ScriptError($"The max {max} is less than the min {min}.")
            : Math.Clamp(value, min, max);

    public static decimal Clamp(decimal value, decimal min, decimal max) =>
        max < min
            ? throw new ScriptError($"The max {max} is less than the min {min}.")
            : Math.Clamp(value, min, max);
}
