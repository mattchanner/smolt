using CommunityToolkit.Mvvm.ComponentModel;

namespace SmoltEditor.ViewModels;

/// <summary>A folder or script in the Files panel.</summary>
public sealed partial class FileNode : ObservableObject
{
    /// <summary>The most entries a folder scan looks at, so a huge folder can't stall the editor.</summary>
    public const int MaxEntries = 20000;

    private FileNode(string path, bool isFolder, IReadOnlyList<FileNode> children)
    {
        FullPath = path;
        IsFolder = isFolder;
        Children = children;
    }

    public string FullPath { get; }

    public string Name => Path.GetFileName(FullPath);

    public bool IsFolder { get; }

    public IReadOnlyList<FileNode> Children { get; }

    [ObservableProperty]
    private bool isExpanded;

    /// <summary>
    /// The files in a folder and its subfolders, folders first, each sorted by name. Hidden
    /// entries, and names starting with a dot, are left out.
    /// </summary>
    public static IReadOnlyList<FileNode> Scan(string folder)
    {
        int budget = MaxEntries;
        return ScanFolder(folder, ref budget);
    }

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
    };

    private static List<FileNode> ScanFolder(string folder, ref int budget)
    {
        List<FileNode> folders = [];
        List<FileNode> files = [];

        IEnumerable<FileSystemInfo> entries;
        try
        {
            entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Options)
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        foreach (FileSystemInfo entry in entries)
        {
            if (--budget < 0)
                break;

            if (entry.Name.StartsWith('.'))
                continue;

            if (entry is DirectoryInfo)
                folders.Add(new FileNode(entry.FullName, true, ScanFolder(entry.FullName, ref budget)));
            else
                files.Add(new FileNode(entry.FullName, false, []));
        }

        return [.. folders, .. files];
    }

    /// <summary>True for a Smolt script, which the panel marks in the accent colour.</summary>
    public bool IsScript => !IsFolder && FullPath.EndsWith(".smolt", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder new files go in when this entry is chosen: itself, or the folder it is in.</summary>
    public string Folder => IsFolder ? FullPath : Path.GetDirectoryName(FullPath)!;

    /// <summary>Finds the node for a path, or null.</summary>
    public static FileNode? Find(IEnumerable<FileNode> nodes, string path)
    {
        foreach (FileNode node in nodes)
        {
            if (string.Equals(node.FullPath, path, StringComparison.OrdinalIgnoreCase))
                return node;
            if (node.IsFolder && path.StartsWith(node.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return Find(node.Children, path);
        }

        return null;
    }

    /// <summary>Every node, depth first.</summary>
    public static IEnumerable<FileNode> All(IEnumerable<FileNode> nodes) =>
        nodes.SelectMany(n => (IEnumerable<FileNode>)[n, .. All(n.Children)]);
}
