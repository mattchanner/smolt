using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SmoltEditor.Services;

namespace SmoltEditor.ViewModels;

// The Files panel: the scripts in a chosen folder, kept up to date as files come and go.
public partial class MainWindowViewModel
{
    private static readonly TimeSpan FolderRefreshDelay = TimeSpan.FromMilliseconds(250);

    private FileSystemWatcher? folderWatcher;
    private DispatcherTimer? folderRefreshTimer;
    private int folderScan;

    /// <summary>The folder the Files panel shows, if one is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderName), nameof(HasFolder))]
    [NotifyCanExecuteChangedFor(nameof(CloseFolderCommand), nameof(FolderUpCommand), nameof(NewFileCommand),
        nameof(NewFolderCommand), nameof(RevealCurrentFileCommand))]
    private string? folderPath;

    /// <summary>The scripts and folders in <see cref="FolderPath"/>.</summary>
    [ObservableProperty]
    private IReadOnlyList<FileNode> files = [];

    /// <summary>The selected script's entry in the Files panel, if it is in the folder.</summary>
    [ObservableProperty]
    private FileNode? currentFile;

    /// <summary>Whether the Files panel is shown (Ctrl+Shift+E).</summary>
    [ObservableProperty]
    private bool showFiles;

    public bool HasFolder => FolderPath != null;

    public string FolderName => FolderPath == null ? "" : Path.GetFileName(Path.TrimEndingDirectorySeparator(FolderPath)) is { Length: > 0 } name
        ? name
        : FolderPath;

    /// <summary>What the Files panel says when it lists nothing.</summary>
    public string FilesPlaceholder => FolderPath == null
        ? "Open a folder to see its scripts here."
        : "This folder is empty.";

    partial void OnShowFilesChanged(bool value) => SaveSettings();

    [RelayCommand]
    private void ToggleFiles() => ShowFiles = !ShowFiles;

    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        string? folder = await dialogs.PickFolderAsync();
        if (folder != null)
            await ShowFolderAsync(folder);
    }

    [RelayCommand(CanExecute = nameof(HasFolder))]
    private void CloseFolder()
    {
        StopWatchingFolder();
        FolderPath = null;
        Files = [];
        CurrentFile = null;
        OnPropertyChanged(nameof(FilesPlaceholder));
        SaveSettings();
    }

    /// <summary>Shows a folder in the Files panel and watches it for changes.</summary>
    /// <param name="reveal">Show the Files panel if it is hidden.</param>
    public async Task ShowFolderAsync(string folder, bool reveal = true)
    {
        if (!Directory.Exists(folder))
        {
            Status = $"Couldn't find the folder {folder}";
            return;
        }

        StopWatchingFolder();
        FolderPath = Path.GetFullPath(folder);
        Files = [];
        if (reveal)
            ShowFiles = true;
        SaveSettings();
        await RefreshFilesAsync();
        WatchFolder(FolderPath);
    }

    /// <summary>Opens the script a Files entry stands for; a folder opens or closes instead.</summary>
    [RelayCommand]
    private async Task OpenFileNode(FileNode? node)
    {
        if (node == null)
            return;

        if (node.IsFolder)
            node.IsExpanded = !node.IsExpanded;
        else
            await OpenFileAsync(node.FullPath);
    }

    /// <summary>Scans the folder again, keeping open folders open.</summary>
    public async Task RefreshFilesAsync()
    {
        if (FolderPath is not { } folder)
            return;

        int scan = ++folderScan;
        HashSet<string> expanded = FileNode.All(Files).Where(n => n.IsExpanded)
            .Select(n => n.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<FileNode> scanned = await Task.Run(() => FileNode.Scan(folder));

        // A later scan, or a different folder, wins.
        if (scan != folderScan || FolderPath != folder)
            return;

        foreach (FileNode node in FileNode.All(scanned))
            node.IsExpanded = expanded.Contains(node.FullPath);

        Files = scanned;
        OnPropertyChanged(nameof(FilesPlaceholder));
        UpdateCurrentFile();
    }

    /// <summary>Marks the selected script in the Files panel, opening the folders above it.</summary>
    private void UpdateCurrentFile()
    {
        string? path = SelectedDocument?.FilePath is { } file ? Path.GetFullPath(file) : null;
        FileNode? node = path == null ? null : FileNode.Find(Files, path);
        if (node != null)
        {
            foreach (FileNode folder in FileNode.All(Files).Where(n => n.IsFolder
                         && path!.StartsWith(n.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                folder.IsExpanded = true;
        }

        CurrentFile = node;
    }

    private void WatchFolder(string folder)
    {
        try
        {
            folderWatcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
            };
            folderWatcher.Created += OnFolderChanged;
            folderWatcher.Deleted += OnFolderChanged;
            folderWatcher.Renamed += OnFolderChanged;
            folderWatcher.Error += (sender, _) => OnFolderChanged(sender, null);
            folderWatcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
        {
            // The list still shows; it just won't follow changes made elsewhere.
            folderWatcher = null;
        }
    }

    private void OnFolderChanged(object? sender, FileSystemEventArgs? e) =>
        Dispatcher.UIThread.Post(() =>
        {
            // Changes reported by a watcher that has since been closed are of no interest.
            if (sender == folderWatcher)
                ScheduleFolderRefresh();
        });

    /// <summary>Waits for a burst of changes, such as a folder being copied in, to end before scanning.</summary>
    private void ScheduleFolderRefresh()
    {
        if (folderRefreshTimer == null)
        {
            folderRefreshTimer = new DispatcherTimer { Interval = FolderRefreshDelay };
            folderRefreshTimer.Tick += async (_, _) =>
            {
                folderRefreshTimer.Stop();
                await RefreshFilesAsync();
            };
        }

        folderRefreshTimer.Stop();
        folderRefreshTimer.Start();
    }

    /// <summary>How files are deleted: to the Recycle Bin where there is one. Tests delete for good instead.</summary>
    internal Action<string> DeletePath { get; set; } = RecycleBin.Delete;

    /// <summary>Raised to scroll the Files panel to an entry and put the keyboard focus on it.</summary>
    public event Action<FileNode>? RevealFileRequested;

    private bool CanGoUp => FolderPath != null && Directory.GetParent(FolderPath) != null;

    /// <summary>Shows the folder the open one is in.</summary>
    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private async Task FolderUpAsync()
    {
        string folder = FolderPath!;
        if (Directory.GetParent(folder)?.FullName is not { } parent)
            return;

        await ShowFolderAsync(parent);
        // Leave the folder that was open showing open, so it is easy to see where you came from.
        if (FileNode.Find(Files, folder) is { } previous)
        {
            previous.IsExpanded = true;
            RevealFileRequested?.Invoke(previous);
        }
    }

    /// <summary>Makes a subfolder the folder the panel shows.</summary>
    [RelayCommand]
    private async Task OpenAsRootAsync(FileNode? node)
    {
        if (node is { IsFolder: true })
            await ShowFolderAsync(node.FullPath);
    }

    /// <summary>Finds the selected script in the panel, opening the folders above it.</summary>
    [RelayCommand(CanExecute = nameof(HasFolder))]
    private void RevealCurrentFile()
    {
        UpdateCurrentFile();
        if (CurrentFile == null)
        {
            Status = SelectedDocument?.FilePath == null
                ? "Save the script first to find it in the folder"
                : $"{SelectedDocument.FileName} isn't in {FolderName}";
            return;
        }

        ShowFiles = true;
        RevealFileRequested?.Invoke(CurrentFile);
    }

    /// <summary>Asks for a name, then makes an empty file in the chosen folder (or the one a chosen file is in) and opens it.</summary>
    [RelayCommand(CanExecute = nameof(HasFolder))]
    private async Task NewFileAsync(FileNode? at)
    {
        string folder = at?.Folder ?? FolderPath!;
        string? name = await dialogs.PromptAsync("New file",
            $"Name of the new file in {Path.GetFileName(folder)}. Without an extension it is a .smolt script.", "untitled.smolt");
        if (string.IsNullOrWhiteSpace(name))
            return;

        name = name.Trim();
        if (Path.GetExtension(name).Length == 0)
            name += ".smolt";

        if (NewPath(folder, name) is not { } path)
            return;

        try
        {
            await File.WriteAllTextAsync(path, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't make {name}: {e.Message}";
            return;
        }

        await RefreshFilesAsync();
        await OpenFileAsync(path);
        Status = $"Made {name}";
    }

    /// <summary>Asks for a name, then makes a folder in the chosen folder (or the one a chosen file is in).</summary>
    [RelayCommand(CanExecute = nameof(HasFolder))]
    private async Task NewFolderAsync(FileNode? at)
    {
        string folder = at?.Folder ?? FolderPath!;
        string? name = await dialogs.PromptAsync("New folder", $"Name of the new folder in {Path.GetFileName(folder)}.", "new folder");
        if (string.IsNullOrWhiteSpace(name) || NewPath(folder, name.Trim()) is not { } path)
            return;

        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't make {name.Trim()}: {e.Message}";
            return;
        }

        await RefreshFilesAsync();
        if (FileNode.Find(Files, path) is { } created)
            RevealFileRequested?.Invoke(created);
        Status = $"Made {name.Trim()}";
    }

    /// <summary>Asks for a new name for a file or folder; open scripts in it follow it.</summary>
    [RelayCommand]
    private async Task RenameFileAsync(FileNode? node)
    {
        if (node == null)
            return;

        string? name = await dialogs.PromptAsync(node.IsFolder ? "Rename folder" : "Rename file", $"New name for {node.Name}.", node.Name);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == node.Name)
            return;

        string folder = Path.GetDirectoryName(node.FullPath)!;
        // A change of case alone is the same name to Windows, so it isn't "already there".
        bool caseOnly = string.Equals(name.Trim(), node.Name, StringComparison.OrdinalIgnoreCase);
        string? path = caseOnly ? Path.Combine(folder, name.Trim()) : NewPath(folder, name.Trim());
        if (path == null)
            return;

        try
        {
            if (node.IsFolder)
                Directory.Move(node.FullPath, path);
            else
                File.Move(node.FullPath, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't rename {node.Name}: {e.Message}";
            return;
        }

        foreach (DocumentViewModel document in Documents)
        {
            if (MovedPath(document.FilePath, node.FullPath, path) is { } moved)
                document.MovedTo(moved);
        }

        bool wasExpanded = node.IsExpanded;
        await RefreshFilesAsync();
        if (FileNode.Find(Files, path) is { } renamed)
        {
            renamed.IsExpanded = wasExpanded;
            RevealFileRequested?.Invoke(renamed);
        }

        Status = $"Renamed {node.Name} to {Path.GetFileName(path)}";
    }

    /// <summary>Deletes a file or folder after asking; tabs of files in it close unless they have unsaved changes.</summary>
    [RelayCommand]
    private async Task DeleteFileAsync(FileNode? node)
    {
        if (node == null)
            return;

        string what = node.IsFolder ? $"the folder {node.Name} and everything in it" : node.Name;
        string where = RecycleBin.IsAvailable ? "It goes to the Recycle Bin." : "This can't be undone.";
        if (!await dialogs.ConfirmAsync("Delete", $"Delete {what}? {where}", "Delete", "Cancel"))
            return;

        try
        {
            DeletePath(node.FullPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't delete {node.Name}: {e.Message}";
            return;
        }

        // Unsaved changes stay open, so they can still be saved somewhere.
        foreach (DocumentViewModel document in Documents
                     .Where(d => !d.IsDirty && MovedPath(d.FilePath, node.FullPath, node.FullPath) != null).ToList())
            await CloseDocumentAsync(document);

        await RefreshFilesAsync();
        Status = $"Deleted {node.Name}";
    }

    /// <summary>A new file or folder's path, or null (with the reason in the status bar) if the name won't do.</summary>
    private string? NewPath(string folder, string name)
    {
        if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            Status = $"'{name}' can't be used as a name";
            return null;
        }

        string path = Path.Combine(folder, name);
        if (File.Exists(path) || Directory.Exists(path))
        {
            Status = $"{name} is already there";
            return null;
        }

        return path;
    }

    /// <summary>Where a path ends up when a file or folder moves from one place to another; null if it isn't affected.</summary>
    private static string? MovedPath(string? path, string from, string to)
    {
        if (path == null)
            return null;
        if (string.Equals(path, from, StringComparison.OrdinalIgnoreCase))
            return to;

        string prefix = from + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? Path.Combine(to, path[prefix.Length..]) : null;
    }

    private void StopWatchingFolder()
    {
        folderRefreshTimer?.Stop();
        folderWatcher?.Dispose();
        folderWatcher = null;
    }
}
