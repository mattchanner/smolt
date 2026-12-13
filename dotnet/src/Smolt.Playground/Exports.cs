using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Smolt.Playground;

/// <summary>
/// The methods site/play/worker.js calls, each answering with JSON from <see cref="PlaygroundService"/>.
/// They run on the worker's only thread, so a run blocks it until the script ends; the page stops
/// a script that runs too long by ending the worker.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class Exports
{
    private static readonly PlaygroundService playground = new();

    [JSExport]
    public static string Check(string source) => playground.Check(source);

    [JSExport]
    public static string Complete(string source, int line, int column) =>
        playground.Complete(source, line, column);

    [JSExport]
    public static string Hover(string source, int line, int column) =>
        playground.Hover(source, line, column);

    [JSExport]
    public static string Signature(string source, int line, int column) =>
        playground.Signature(source, line, column);

    [JSExport]
    public static string Format(string source) => playground.Format(source);

    /// <summary>Runs a script, sending each line it prints to the page as it goes (<see cref="Output"/>).</summary>
    [JSExport]
    public static string Run(string source) => playground.Run(source, Output);

    /// <summary>The worker's "output" function, which posts the line to the page.</summary>
    [JSImport("output", "playground")]
    private static partial void Output(string text, bool error);
}
