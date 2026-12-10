using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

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
    [NotifyCanExecuteChangedFor(nameof(CloseFolderCommand))]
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
        : "There are no .smolt scripts in this folder.";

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

    private void StopWatchingFolder()
    {
        folderRefreshTimer?.Stop();
        folderWatcher?.Dispose();
        folderWatcher = null;
    }
}
