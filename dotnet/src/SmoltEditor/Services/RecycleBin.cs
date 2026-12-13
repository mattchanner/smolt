using System.Runtime.InteropServices;

namespace SmoltEditor.Services;

/// <summary>Deletes files and folders, to the Recycle Bin where the system has one the editor can use.</summary>
public static class RecycleBin
{
    /// <summary>True when <see cref="Delete"/> can be undone from the Recycle Bin.</summary>
    public static bool IsAvailable => OperatingSystem.IsWindows();

    /// <summary>Deletes a file or a folder with everything in it.</summary>
    /// <exception cref="IOException">The system couldn't delete it.</exception>
    public static void Delete(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            DeleteToRecycleBin(path);
            return;
        }

        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        else
            File.Delete(path);
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004,
        FOF_NOCONFIRMATION = 0x0010,
        FOF_ALLOWUNDO = 0x0040,
        FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref ShFileOpStruct operation);

    private static void DeleteToRecycleBin(string path)
    {
        // The list of paths ends with an empty one, so the path is followed by two nulls.
        ShFileOpStruct operation = new()
        {
            Function = FO_DELETE,
            From = Path.GetFullPath(path) + "\0\0",
            Flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };

        int result = SHFileOperation(ref operation);
        if (result != 0 || operation.AnyOperationsAborted != 0)
            throw new IOException($"Windows couldn't delete it (error {result}).");
    }
}
