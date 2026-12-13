using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>The Files panel: the scripts in a folder, following changes on disk.</summary>
public sealed class FilesPanelTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        $"smolt-files-{Guid.NewGuid():N}"
    );

    public FilesPanelTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Write(string relative, string text = "print(1);")
    {
        string path = Path.GetFullPath(Path.Combine(folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 300 && !condition(); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(condition());
    }

    private static string[] Names(IEnumerable<FileNode> nodes) =>
        nodes.Select(n => n.Name).ToArray();

    [AvaloniaFact]
    public async Task Lists_folders_then_files_leaving_out_hidden_ones()
    {
        Write("zebra.smolt");
        Write("apple.smolt");
        Write("notes.txt", "not a script");
        Write("lib/shapes.smolt");
        Write("data/scores.csv", "1,2");
        Write(".hidden/secret.smolt");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);

        await vm.ShowFolderAsync(folder);

        Assert.Equal(
            ["data", "empty", "lib", "apple.smolt", "notes.txt", "zebra.smolt"],
            Names(vm.Files)
        );
        // A folder's contents are read when it is first opened.
        await vm.Files[2].LoadAsync();
        Assert.Equal(["shapes.smolt"], Names(vm.Files[2].Children));
        Assert.True(vm.Files[3].IsScript);
        Assert.False(vm.Files[4].IsScript);
        Assert.Equal(Path.GetFileName(folder), vm.FolderName);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Opening_an_entry_opens_the_script_and_marks_it()
    {
        string shapes = Write("lib/shapes.smolt", "let sides = 4;");
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        await vm.ShowFolderAsync(folder);
        FileNode lib = vm.Files[0];

        await vm.OpenFileNodeCommand.ExecuteAsync(lib);
        Assert.True(lib.IsExpanded);
        await lib.LoadAsync();

        await vm.OpenFileNodeCommand.ExecuteAsync(lib.Children[0]);

        Assert.Equal(shapes, vm.SelectedDocument!.FilePath);
        Assert.Same(lib.Children[0], vm.CurrentFile);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task The_open_script_is_found_in_a_closed_folder()
    {
        string shapes = Write("lib/shapes.smolt");
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        await vm.OpenFileAsync(shapes);

        await vm.ShowFolderAsync(folder);

        Assert.True(vm.Files[0].IsExpanded);
        Assert.Equal(shapes, vm.CurrentFile?.FullPath);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Follows_scripts_added_and_removed_on_disk_keeping_folders_open()
    {
        Write("lib/shapes.smolt");
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);
        await vm.ShowFolderAsync(folder);
        vm.Files[0].IsExpanded = true;

        Write("lib/colours.smolt");
        await WaitUntil(() => vm.Files.Count == 1 && vm.Files[0].Children.Count == 2);
        Assert.True(vm.Files[0].IsExpanded);

        File.Delete(Path.Combine(folder, "lib", "shapes.smolt"));
        await WaitUntil(() =>
            vm.Files.Count == 1 && Names(vm.Files[0].Children) is ["colours.smolt"]
        );
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task The_folder_is_remembered_and_closing_forgets_it()
    {
        Write("main.smolt");
        MemorySettingsStore settings = new();
        MainWindowViewModel vm = new(
            new FakeDialogs { FolderPath = folder },
            openWelcome: false,
            settings: settings
        );

        await vm.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal(folder, settings.Current.FilesFolder);

        MainWindowViewModel reopened = new(
            new FakeDialogs(),
            openWelcome: false,
            settings: settings
        );
        await WaitUntil(() => reopened.Files.Count == 1);
        Assert.Equal(folder, reopened.FolderPath);

        reopened.CloseFolderCommand.Execute(null);
        Assert.Empty(reopened.Files);
        Assert.Null(settings.Current.FilesFolder);
        Assert.Equal("Open a folder to see its files here.", reopened.FilesPlaceholder);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task The_side_shows_files_above_the_outline_and_each_can_be_hidden()
    {
        Write("lib/shapes.smolt");
        Write("main.smolt");
        MainWindow window = new();
        window.Show();
        await window.ViewModel.ShowFolderAsync(folder);
        await window.ViewModel.OpenFileAsync(Path.Combine(folder, "main.smolt"));
        Dispatcher.UIThread.RunJobs();

        Control files = window.FindControl<Control>("FilesPanel")!;
        Control outline = window.FindControl<Control>("ModulesPanel")!;
        Assert.True(files.IsEffectivelyVisible);
        Assert.True(outline.IsEffectivelyVisible);
        window.SaveScreenshotForReview("files.png");

        window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(window.ViewModel.ShowFiles);
        Assert.False(files.IsEffectivelyVisible);
        Assert.True(outline.IsEffectivelyVisible);

        window.ViewModel.ShowModules = false;
        Assert.False(window.FindControl<Control>("SidePanel")!.IsVisible);

        window.ViewModel.ShowFiles = true;
        Assert.True(files.IsEffectivelyVisible);
        window.ViewModel.CloseFolderCommand.Execute(null);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_big_folder_does_not_hide_the_folders_after_it()
    {
        // Every folder was once read up front against one shared limit, so a big folder early on
        // (Program Files on C:\) used it up and the folders after it were missing or empty.
        string big = Path.Combine(folder, "big");
        Directory.CreateDirectory(big);
        for (int i = 0; i < FileNode.MaxEntries + 10; i++)
            File.WriteAllText(Path.Combine(big, $"f{i:D5}.txt"), "");
        Write("zed/last.smolt");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        MainWindowViewModel vm = new(new FakeDialogs(), openWelcome: false);

        await vm.ShowFolderAsync(folder);

        Assert.Equal(["big", "empty", "zed"], Names(vm.Files));
        // Not read yet: a folder with something in it shows "Loading..." so it has an arrow.
        Assert.True(vm.Files[2].Children is [{ IsPlaceholder: true }]);
        Assert.Empty(vm.Files[1].Children);

        await vm.Files[0].LoadAsync();
        await vm.Files[2].LoadAsync();
        Assert.Equal(FileNode.MaxEntries, vm.Files[0].Children.Count);
        Assert.Equal(["last.smolt"], Names(vm.Files[2].Children));
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task A_folder_row_and_its_entry_stay_in_step_both_ways()
    {
        Write("lib/deep/inner.smolt");
        Write("lib/a.smolt");
        MainWindow window = new();
        window.Show();
        MainWindowViewModel vm = window.ViewModel;
        await vm.ShowFolderAsync(folder);
        Dispatcher.UIThread.RunJobs();
        TreeView tree = window.FindControl<TreeView>("FileTree")!;
        TreeViewItem row = (TreeViewItem)tree.ContainerFromIndex(0)!;
        FileNode lib = vm.Files[0];

        // The row's own arrow opens the folder and reads it.
        row.IsExpanded = true;
        await WaitUntil(() => lib.IsExpanded && lib.IsLoaded);
        Assert.Equal(["deep", "a.smolt"], Names(lib.Children));

        row.IsExpanded = false;
        Assert.False(lib.IsExpanded);

        // And the entry opens the row, which once stopped working after the arrow had been used.
        lib.IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(row.IsExpanded);
        vm.CloseFolderCommand.Execute(null);
        window.Close();
    }
}
