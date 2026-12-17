using System.Runtime.InteropServices;
using System.Text;

namespace Smolt;

/// <summary>
/// What the terminal can show, worked out once as the command starts: whether standard output
/// and standard error take colour (ANSI escapes). Colour is off where the stream is redirected,
/// NO_COLOR is set, TERM is "dumb" or missing (outside Windows), or a Windows console won't turn
/// on virtual terminal processing. On Windows the console modes are put back on
/// <see cref="Dispose"/>.
/// </summary>
internal sealed class Terminal : IDisposable
{
    private readonly List<(nint Handle, uint Mode)> restore = [];

    public bool ColorOutput { get; }
    public bool ColorErrors { get; }

    /// <summary>Whether the REPL can read keys itself, to colour what is typed: input and output are both the console.</summary>
    public bool CanEdit => ColorOutput && !Console.IsInputRedirected;

    public Terminal()
    {
        ColorOutput = Takes(Console.IsOutputRedirected, StandardOutput);
        ColorErrors = Takes(Console.IsErrorRedirected, StandardError);
    }

    private bool Takes(bool redirected, int which)
    {
        if (redirected || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")))
            return false;

        if (OperatingSystem.IsWindows())
        {
            nint handle = GetStdHandle(which);
            if (!GetConsoleMode(handle, out uint mode))
                return false;
            if ((mode & VirtualTerminalProcessing) != 0)
                return true;
            if (!SetConsoleMode(handle, mode | VirtualTerminalProcessing))
                return false;
            restore.Add((handle, mode));
            return true;
        }

        string? term = Environment.GetEnvironmentVariable("TERM");
        return !string.IsNullOrEmpty(term) && term != "dumb";
    }

    public void Dispose()
    {
        Console.Out.Flush();
        Console.Error.Flush();
        if (!OperatingSystem.IsWindows())
            return;
        foreach ((nint handle, uint mode) in restore)
            SetConsoleMode(handle, mode);
        restore.Clear();
    }

    /// <summary>The REPL's banner: the mascot in colour where the terminal can show it, else as plain text.</summary>
    public void WriteBanner()
    {
        if (!ColorOutput || !CanShow("▀▄"))
        {
            Console.Write(Repl.Banner);
            return;
        }

        bool trueColor =
            OperatingSystem.IsWindows()
            || Environment.GetEnvironmentVariable("COLORTERM") is "truecolor" or "24bit";
        Console.Write(Repl.ColorBanner(trueColor));
    }

    /// <summary>Whether the console's encoding has these characters (a code page might not).</summary>
    private static bool CanShow(string characters)
    {
        Encoding encoding = (Encoding)Console.OutputEncoding.Clone();
        encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        try
        {
            encoding.GetBytes(characters);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private const int StandardOutput = -11;
    private const int StandardError = -12;
    private const uint VirtualTerminalProcessing = 0x0004;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GetStdHandle(int handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetConsoleMode(nint handle, out uint mode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleMode(nint handle, uint mode);
}
