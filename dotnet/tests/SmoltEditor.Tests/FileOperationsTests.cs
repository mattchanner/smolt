using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Making, renaming and deleting files from the Files panel, moving around folders, and plain text files.</summary>
public sealed class FileOperationsTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        $"smolt-fileops-{Guid.NewGuid():N}"
    );
    private readonly FakeDialogs dialogs = new();

    public FileOperationsTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Write(string relative, string text = "print(1);")
    {
        string path = Path.GetFullPath(Path.Combine(folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private async Task<MainWindowViewModel> OpenFolderAsync()
    {
        MainWindowViewModel vm = new(dialogs, openWelcome: false)
        {
            // Tests delete for good rather than fill the Recycle Bin.
            DeletePath = path =>
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else
                    File.Delete(path);
            },
        };
        await vm.ShowFolderAsync(folder);
        return vm;
    }

    private static async Task<FileNode> Node(MainWindowViewModel vm, string path) =>
        (await vm.LocateAsync(path))!;

    [AvaloniaFact]
    public async Task A_new_file_without_an_extension_is_a_script_and_opens()
    {
        Write("lib/shapes.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();
        dialogs.PromptAnswer = "colours";

        // A file chosen in the list puts the new one beside it.
        await vm.NewFileCommand.ExecuteAsync(
            await Node(vm, Path.Combine(folder, "lib", "shapes.smolt"))
        );

        string created = Path.Combine(folder, "lib", "colours.smolt");
        Assert.True(File.Exists(created));
        Assert.Equal(created, vm.SelectedDocument!.FilePath);
        Assert.NotNull(FileNode.Find(vm.Files, created));
        Assert.True(vm.Files[0].IsExpanded);
        Assert.Equal("Made colours.smolt", vm.Status);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task A_name_that_is_taken_or_not_allowed_is_refused()
    {
        Write("main.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();

        dialogs.PromptAnswer = "main.smolt";
        await vm.NewFileCommand.ExecuteAsync(null);
        Assert.Equal("main.smolt is already there", vm.Status);

        dialogs.PromptAnswer = "a/b"; // '/' is refused on every system; '|' only on Windows
        await vm.NewFolderCommand.ExecuteAsync(null);
        Assert.Equal("'a/b' can't be used as a name", vm.Status);
        Assert.Single(vm.Files);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task A_new_folder_is_made_in_the_chosen_folder()
    {
        Write("lib/shapes.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();
        dialogs.PromptAnswer = "maths";

        await vm.NewFolderCommand.ExecuteAsync(vm.Files[0]);

        Assert.True(Directory.Exists(Path.Combine(folder, "lib", "maths")));
        Assert.Equal(["maths", "shapes.smolt"], vm.Files[0].Children.Select(n => n.Name));
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Renaming_moves_open_tabs_with_the_file_or_folder()
    {
        string shapes = Write("lib/shapes.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();
        await vm.OpenFileAsync(shapes);
        vm.SelectedDocument!.Document.Insert(0, "// unsaved\n");

        dialogs.PromptAnswer = "geometry.smolt";
        await vm.RenameFileCommand.ExecuteAsync(await Node(vm, shapes));
        string geometry = Path.Combine(folder, "lib", "geometry.smolt");
        Assert.Equal(geometry, vm.SelectedDocument.FilePath);
        Assert.True(vm.SelectedDocument.IsDirty);

        dialogs.PromptAnswer = "library";
        await vm.RenameFileCommand.ExecuteAsync(await Node(vm, Path.Combine(folder, "lib")));
        Assert.Equal(
            Path.Combine(folder, "library", "geometry.smolt"),
            vm.SelectedDocument.FilePath
        );
        Assert.Equal(["library"], vm.Files.Select(n => n.Name));
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Deleting_asks_first_and_closes_tabs_without_unsaved_changes()
    {
        string clean = Write("lib/clean.smolt");
        string edited = Write("lib/edited.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();
        await vm.OpenFileAsync(clean);
        await vm.OpenFileAsync(edited);
        vm.SelectedDocument!.Document.Insert(0, "// unsaved\n");
        FileNode lib = vm.Files[0];

        dialogs.ConfirmAnswer = false;
        await vm.DeleteFileCommand.ExecuteAsync(lib);
        Assert.True(Directory.Exists(lib.FullPath));

        dialogs.ConfirmAnswer = true;
        await vm.DeleteFileCommand.ExecuteAsync(lib);

        Assert.False(Directory.Exists(lib.FullPath));
        Assert.Empty(vm.Files);
        Assert.Equal(["edited.smolt"], vm.Documents.Select(d => d.FileName));
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Up_shows_the_folder_above_and_a_subfolder_can_be_shown_on_its_own()
    {
        Write("lib/shapes.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();

        await vm.OpenAsRootCommand.ExecuteAsync(vm.Files[0]);
        Assert.Equal(Path.Combine(folder, "lib"), vm.FolderPath);
        Assert.Equal(["shapes.smolt"], vm.Files.Select(n => n.Name));

        await vm.FolderUpCommand.ExecuteAsync(null);
        Assert.Equal(folder, vm.FolderPath);
        Assert.True(vm.Files[0].IsExpanded);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Reveal_finds_the_open_script_or_says_why_not()
    {
        string shapes = Write("lib/shapes.smolt");
        MainWindowViewModel vm = await OpenFolderAsync();
        FileNode? revealed = null;
        vm.RevealFileRequested += node => revealed = node;

        await vm.RevealCurrentFileCommand.ExecuteAsync(null);
        Assert.Null(revealed);
        Assert.Equal("Save the script first to find it in the folder", vm.Status);

        await vm.OpenFileAsync(shapes);
        await vm.RevealCurrentFileCommand.ExecuteAsync(null);
        Assert.Equal(shapes, revealed?.FullPath);
        Assert.True(vm.Files[0].IsExpanded);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task A_text_file_opens_as_plain_text()
    {
        string notes = Write("notes.txt", "this is not ( a script");
        MainWindowViewModel vm = await OpenFolderAsync();

        await vm.OpenFileNodeCommand.ExecuteAsync(await Node(vm, notes));
        await vm.AnalyzeAsync();

        Assert.Equal("notes.txt", vm.SelectedDocument!.FileName);
        Assert.False(vm.SelectedIsScript);
        Assert.Empty(vm.Problems);
        Assert.Equal(["Built-in"], vm.Modules.Select(m => m.Name));
        Assert.False(vm.RunCommand.CanExecute(null));
        vm.SelectedDocument.ToggleBreakpoint(1);
        Assert.Empty(vm.SelectedDocument.BreakpointLines);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task A_binary_file_is_not_opened()
    {
        string image = Path.Combine(folder, "logo.png");
        File.WriteAllBytes(image, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x1A]);
        MainWindowViewModel vm = await OpenFolderAsync();

        await vm.OpenFileNodeCommand.ExecuteAsync(await Node(vm, image));

        Assert.DoesNotContain(vm.Documents, d => d.FileName == "logo.png");
        Assert.Equal("logo.png isn't a text file, so it can't be opened here", vm.Status);
        vm.CloseFolderCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task The_list_opens_with_Enter_goes_up_with_Alt_Up_and_has_a_menu()
    {
        string notes = Write("lib/notes.txt", "plain");
        MainWindow window = new();
        window.Show();
        MainWindowViewModel vm = window.ViewModel;
        await vm.ShowFolderAsync(Path.Combine(folder, "lib"));
        Dispatcher.UIThread.RunJobs();
        TreeView tree = window.FindControl<TreeView>("FileTree")!;
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        Assert.NotNull(editor.SyntaxHighlighting);

        tree.SelectedItem = vm.Files[0];
        Dispatcher.UIThread.RunJobs();
        ((Control)tree.ContainerFromIndex(0)!).Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        for (int i = 0; i < 200 && vm.SelectedDocument?.FilePath != notes; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        // A text file has no Smolt colouring and no breakpoint strip.
        Assert.Equal(notes, vm.SelectedDocument!.FilePath);
        Assert.Null(editor.SyntaxHighlighting);
        window.SaveScreenshotForReview("files-text.png");

        Assert.Equal(
            ["New file", "New folder", "Open", "Rename...", "Delete"],
            window.FileMenu(vm.Files[0]).Items.OfType<MenuItem>().Select(i => (string)i.Header!)
        );
        Assert.Equal(
            ["New file", "New folder"],
            window.FileMenu(null).Items.OfType<MenuItem>().Select(i => (string)i.Header!)
        );

        ((Control)tree.ContainerFromIndex(0)!).Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        for (int i = 0; i < 200 && (vm.FolderPath != folder || vm.Files.Count == 0); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(folder, vm.FolderPath);
        Assert.Equal(
            ["New file", "New folder", "Rename...", "Delete", "Show only this folder"],
            window.FileMenu(vm.Files[0]).Items.OfType<MenuItem>().Select(i => (string)i.Header!)
        );
        window.SaveScreenshotForReview("files-panel.png");
        vm.CloseFolderCommand.Execute(null);
        window.Close();
    }
}
