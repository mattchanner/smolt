using System.Diagnostics;

namespace SmoltEditor.Services;

/// <summary>Shows a file in the system's file manager.</summary>
public static class FileManager
{
    /// <summary>What the command is called on this system.</summary>
    public static string RevealLabel =>
        OperatingSystem.IsWindows() ? "Reveal in File Explorer"
        : OperatingSystem.IsMacOS() ? "Reveal in Finder"
        : "Open containing folder";

    /// <summary>Opens the file's folder with the file selected where the system allows it.</summary>
    public static void Reveal(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (OperatingSystem.IsMacOS())
                Process.Start("open", ["-R", path]);
            else if (Path.GetDirectoryName(path) is { } folder)
                Process.Start("xdg-open", [folder]);
        }
        catch (Exception e)
            when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No file manager to hand over to: nothing useful to do.
        }
    }
}
