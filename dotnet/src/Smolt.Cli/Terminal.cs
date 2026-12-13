using System.Runtime.InteropServices;
using System.Text;

namespace Smolt;

/// <summary>Writes the REPL's banner in colour when standard output is a terminal that can show it.</summary>
internal static class Terminal
{
    public static void WriteBanner()
    {
        if (
            Console.IsOutputRedirected
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"))
            || !CanShow("▀▄")
        )
        {
            Console.Write(Repl.Banner);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            // The console reads escapes only with virtual terminal processing on; put the mode
            // back afterwards, as scripts' output was never written for it.
            nint handle = GetStdHandle(StandardOutput);
            if (
                !GetConsoleMode(handle, out uint mode)
                || !SetConsoleMode(handle, mode | VirtualTerminalProcessing)
            )
            {
                Console.Write(Repl.Banner);
                return;
            }
            Console.Write(Repl.ColorBanner(trueColor: true));
            Console.Out.Flush();
            SetConsoleMode(handle, mode);
            return;
        }

        string? term = Environment.GetEnvironmentVariable("TERM");
        if (string.IsNullOrEmpty(term) || term == "dumb")
        {
            Console.Write(Repl.Banner);
            return;
        }
        bool trueColor = Environment.GetEnvironmentVariable("COLORTERM") is "truecolor" or "24bit";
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
