using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SmoltEditor.ViewModels;

/// <summary>
/// A folder or file in the Files panel. A folder's contents are read when it is first opened, so
/// a folder as big as a whole drive lists at once; until then it holds one "Loading..." entry if
/// it has anything in it, which gives it its arrow.
/// </summary>
public sealed partial class FileNode : ObservableObject
{
    /// <summary>The most entries one folder lists, so a huge folder can't stall the editor.</summary>
    public const int MaxEntries = 5000;

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip =
            FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    private Task? loading;

    private FileNode(string path, bool isFolder, bool hasChildren, bool isPlaceholder = false)
    {
        FullPath = path;
        IsFolder = isFolder;
        IsPlaceholder = isPlaceholder;
        if (hasChildren)
            Children.Add(Placeholder(path));
    }

    /// <summary>The folder the panel shows. Its <see cref="Children"/> are the panel's rows once <see cref="LoadAsync"/> has run.</summary>
    public static FileNode Root(string path) => new(path, isFolder: true, hasChildren: false);

    private static FileNode Placeholder(string folder) =>
        new(folder, isFolder: false, hasChildren: false, isPlaceholder: true);

    public string FullPath { get; }

    public string Name => IsPlaceholder ? "Loading..." : Path.GetFileName(FullPath);

    public bool IsFolder { get; }

    /// <summary>The entry standing in for a folder's contents until they are read.</summary>
    public bool IsPlaceholder { get; }

    /// <summary>A real file: not a folder and not the "Loading..." entry.</summary>
    public bool IsFile => !IsFolder && !IsPlaceholder;

    /// <summary>True for a Smolt script, which the panel marks in the accent colour.</summary>
    public bool IsScript =>
        IsFile && FullPath.EndsWith(".smolt", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder new files go in when this entry is chosen: itself, or the folder it is in.</summary>
    public string Folder => IsFolder || IsPlaceholder ? FullPath : Path.GetDirectoryName(FullPath)!;

    public ObservableCollection<FileNode> Children { get; } = [];

    /// <summary>True once the folder's contents have been read.</summary>
    public bool IsLoaded { get; private set; }

    [ObservableProperty]
    private bool isExpanded;

    // Opening a folder reads it.
    partial void OnIsExpandedChanged(bool value)
    {
        if (value && IsFolder && !IsLoaded)
            _ = LoadAsync();
    }

    /// <summary>Reads the folder's contents the first time; later calls wait for that or return at once.</summary>
    public Task LoadAsync()
    {
        if (IsLoaded || !IsFolder)
            return Task.CompletedTask;

        return loading ??= LoadOnceAsync();
    }

    private async Task LoadOnceAsync()
    {
        try
        {
            await ReloadAsync();
        }
        finally
        {
            loading = null;
        }
    }

    /// <summary>
    /// Reads the folder again. Entries still there are kept as they are, so open folders stay
    /// open and their contents loaded; new ones are added and gone ones removed.
    /// </summary>
    public async Task ReloadAsync()
    {
        string folder = FullPath;
        List<Entry> entries = await Task.Run(() => List(folder));

        Dictionary<string, FileNode> existing = Children
            .Where(c => !c.IsPlaceholder)
            .ToDictionary(c => c.FullPath, StringComparer.OrdinalIgnoreCase);
        List<FileNode> wanted = entries
            .Select(e =>
            {
                if (existing.TryGetValue(e.Path, out FileNode? node) && node.IsFolder == e.IsFolder)
                {
                    node.SetHasChildren(e.HasChildren);
                    return node;
                }

                return new FileNode(e.Path, e.IsFolder, e.HasChildren);
            })
            .ToList();

        Replace(Children, wanted);
        IsLoaded = true;
    }

    /// <summary>Checks again whether a folder not read yet has anything in it, to show or hide its arrow.</summary>
    public async Task RecheckAsync()
    {
        if (IsLoaded || !IsFolder)
            return;

        string folder = FullPath;
        SetHasChildren(await Task.Run(() => HasEntries(folder)));
    }

    private void SetHasChildren(bool hasChildren)
    {
        if (IsLoaded)
            return;

        if (hasChildren && Children.Count == 0)
            Children.Add(Placeholder(FullPath));
        else if (!hasChildren && Children.Count > 0)
            Children.Clear();
    }

    /// <summary>Changes a list in place, so the tree only redraws what changed.</summary>
    private static void Replace(ObservableCollection<FileNode> list, List<FileNode> wanted)
    {
        HashSet<FileNode> keep = [.. wanted];
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(list[i]))
                list.RemoveAt(i);
        }

        for (int i = 0; i < wanted.Count; i++)
        {
            int at = list.IndexOf(wanted[i]);
            if (at == i)
                continue;
            if (at > i)
                list.Move(at, i);
            else
                list.Insert(i, wanted[i]);
        }
    }

    private readonly record struct Entry(string Path, bool IsFolder, bool HasChildren);

    // Folders first, then files, each by name; hidden entries and names starting with a dot are left out.
    private static List<Entry> List(string folder)
    {
        List<FileSystemInfo> found;
        try
        {
            found = new DirectoryInfo(folder)
                .EnumerateFileSystemInfos("*", Options)
                .Where(e => !e.Name.StartsWith('.'))
                .Take(MaxEntries)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return found
            .OfType<DirectoryInfo>()
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d => new Entry(d.FullName, true, HasEntries(d.FullName)))
            .Concat(
                found
                    .OfType<FileInfo>()
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(f => new Entry(f.FullName, false, false))
            )
            .ToList();
    }

    private static bool HasEntries(string folder)
    {
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateFileSystemInfos("*", Options)
                .Any(e => !e.Name.StartsWith('.'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Finds the entry for a path among the folders read so far, or null.</summary>
    public static FileNode? Find(IEnumerable<FileNode> nodes, string path)
    {
        foreach (FileNode node in nodes)
        {
            if (node.IsPlaceholder)
                continue;
            if (string.Equals(node.FullPath, path, StringComparison.OrdinalIgnoreCase))
                return node;
            if (node.IsFolder && IsInside(path, node.FullPath))
                return Find(node.Children, path);
        }

        return null;
    }

    /// <summary>Finds the entry for a path inside this folder, reading the folders on the way as needed.</summary>
    /// <param name="open">Open the folders on the way, so the entry shows.</param>
    public async Task<FileNode?> LocateAsync(string path, bool open)
    {
        FileNode folder = this;
        while (true)
        {
            await folder.LoadAsync();
            FileNode? next = folder.Children.FirstOrDefault(c =>
                !c.IsPlaceholder
                && (
                    string.Equals(c.FullPath, path, StringComparison.OrdinalIgnoreCase)
                    || c.IsFolder && IsInside(path, c.FullPath)
                )
            );
            if (
                next == null
                || string.Equals(next.FullPath, path, StringComparison.OrdinalIgnoreCase)
            )
                return next;

            if (open)
                next.IsExpanded = true;
            folder = next;
        }
    }

    /// <summary>The folders read so far, this one first.</summary>
    public IEnumerable<FileNode> LoadedFolders() =>
        IsLoaded
            ? [this, .. Children.Where(c => c.IsFolder).SelectMany(c => c.LoadedFolders())]
            : [];

    public static bool IsInside(string path, string folder)
    {
        // A drive's root, such as C:\, already ends with the separator.
        string prefix = Path.EndsInDirectorySeparator(folder)
            ? folder
            : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length
            && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
