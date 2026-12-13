using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using AvaloniaEdit;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

public class MainWindowTests
{
    [AvaloniaFact]
    public async Task Window_shows_the_welcome_script_and_renders()
    {
        MainWindow window = new();
        window.Show();

        await window.ViewModel.AnalyzeAsync();
        await window.ViewModel.RunCommand.ExecuteAsync(null);
        window.ViewModel.SelectedDocument!.Document.Insert(0, "let = 1;\n");
        await window.ViewModel.AnalyzeAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        Assert.Contains("class Circle", editor.Text);
        Assert.NotEmpty(window.ViewModel.ScriptEntries);

        // Saved for visual review; set SMOLT_SCREENSHOT_DIR to choose where.
        WriteableBitmap? frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string directory = Environment.GetEnvironmentVariable("SMOLT_SCREENSHOT_DIR")
            ?? AppContext.BaseDirectory;
        using FileStream file = File.Create(Path.Combine(directory, "main-window.png"));
        frame.Save(file, PngBitmapEncoderOptions.Default);

        window.Close();
    }

    [AvaloniaFact]
    public void Window_has_the_logo_as_its_icon_and_in_its_status_bar()
    {
        MainWindow window = new();
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.Icon);
        LogoMark logo = window.FindControl<LogoMark>("StatusLogo")!;
        Assert.True(logo.IsVisible);
        Assert.True(logo.Bounds.Width > 0);

        window.Close();
    }

    [AvaloniaFact]
    public void Typing_a_dot_after_Math_opens_member_completion()
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text = "";
        editor.TextArea.Caret.Offset = 0;

        editor.TextArea.PerformTextInput("let r = Math");
        window.ActiveCompletionWindow?.Close();
        editor.TextArea.PerformTextInput(".");

        Assert.NotNull(window.ActiveCompletionWindow);
        Assert.Contains(window.ActiveCompletionWindow.CompletionList.CompletionData, d =>
            d.Text == "sqrt"
        );

        SaveScreenshot(window, "completion.png");
        window.Close();
    }

    [AvaloniaFact]
    public void Typing_an_open_paren_shows_the_signature_and_tracks_the_argument()
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text =
            "// Area of a rectangle.\nfun area(width, height) { return width * height; }\n";
        editor.TextArea.Caret.Offset = editor.Document.TextLength;

        editor.TextArea.PerformTextInput("let a = area");
        window.ActiveCompletionWindow?.Close();
        editor.TextArea.PerformTextInput("(");

        Assert.NotNull(window.ActiveSignatureProvider);
        Assert.Equal(
            "area(width, height)",
            window.ActiveSignatureProvider.Help.Signatures[0].Label
        );
        Assert.Equal(0, window.ActiveSignatureProvider.Help.ActiveParameter);

        editor.TextArea.PerformTextInput("2, ");
        window.ActiveCompletionWindow?.Close();
        Assert.Equal(1, window.ActiveSignatureProvider?.Help.ActiveParameter);
        SaveScreenshot(window, "signature-help.png");

        editor.TextArea.PerformTextInput("3)");
        Assert.Null(window.ActiveSignatureProvider);
        window.Close();
    }

    [AvaloniaFact]
    public void Ctrl_plus_minus_zero_and_ctrl_wheel_zoom_the_editor()
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Focus();
        double start = editor.FontSize;

        window.KeyPressQwerty(
            Avalonia.Input.PhysicalKey.Equal,
            Avalonia.Input.RawInputModifiers.Control
        );
        Assert.Equal(start + 1, editor.FontSize);

        window.KeyPressQwerty(
            Avalonia.Input.PhysicalKey.Minus,
            Avalonia.Input.RawInputModifiers.Control
        );
        window.KeyPressQwerty(
            Avalonia.Input.PhysicalKey.Minus,
            Avalonia.Input.RawInputModifiers.Control
        );
        Assert.Equal(start - 1, editor.FontSize);

        window.KeyPressQwerty(
            Avalonia.Input.PhysicalKey.Digit0,
            Avalonia.Input.RawInputModifiers.Control
        );
        Assert.Equal(start, editor.FontSize);

        Avalonia.Point middle = Avalonia
            .VisualExtensions.TranslatePoint(editor, new Avalonia.Point(200, 100), window)!
            .Value;
        window.MouseWheel(
            middle,
            new Avalonia.Vector(0, 1),
            Avalonia.Input.RawInputModifiers.Control
        );
        Assert.Equal(start + 1, editor.FontSize);

        window.Close();
    }

    [AvaloniaFact]
    public async Task Recent_scripts_menu_lists_opened_scripts()
    {
        string folder = Path.Combine(
            AppContext.BaseDirectory,
            "recent-ui",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            MainWindow window = new();
            window.Show();
            foreach (string name in new[] { "shapes.smolt", "fib.smolt" })
            {
                string path = Path.Combine(folder, name);
                await File.WriteAllTextAsync(path, "print(1);");
                await window.ViewModel.OpenFileAsync(path);
            }

            Button recent = window.FindControl<Button>("RecentButton")!;
            recent.Flyout!.ShowAt(recent);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal(
                ["fib.smolt", "shapes.smolt"],
                window.ViewModel.RecentFiles.Select(r => r.FileName)
            );
            SaveScreenshot(window, "recent.png");
            window.Close();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Choosing_a_completion_replaces_the_typed_prefix()
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text = "let counter = 1;\n";
        editor.TextArea.Caret.Offset = editor.Document.TextLength;

        editor.TextArea.PerformTextInput("cou");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.ActiveCompletionWindow);

        // The typed prefix pre-selects the match without further input.
        Assert.Equal("counter", window.ActiveCompletionWindow.CompletionList.SelectedItem?.Text);
        window.ActiveCompletionWindow.CompletionList.RequestInsertion(EventArgs.Empty);

        Assert.Equal("let counter = 1;\ncounter", editor.Document.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Ctrl_space_is_not_needed_inside_a_word()
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text = "";

        editor.TextArea.PerformTextInput("pr");
        window.ActiveCompletionWindow?.Close();
        editor.TextArea.PerformTextInput("i");

        // Only the first letter of a word opens the list.
        Assert.Null(window.ActiveCompletionWindow);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Input_box_appears_with_focus_while_a_script_asks()
    {
        MainWindow window = new();
        window.Show();
        window.ViewModel.SelectedDocument!.Document.Text =
            "print(\"Guess a number\");\nlet guess = input(\"Your guess: \");\nprint(\"You said \" + guess);";

        Task run = window.ViewModel.RunCommand.ExecuteAsync(null);
        for (int i = 0; i < 500 && !window.ViewModel.IsWaitingForInput; i++)
            await Task.Delay(10);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        TextBox box = window.FindControl<TextBox>("InputBox")!;
        Assert.True(box.IsEffectivelyVisible);
        Assert.True(box.IsFocused);
        box.Text = "42";
        SaveScreenshot(window, "input-bar.png");

        window.ViewModel.SubmitInputCommand.Execute(null);
        await run;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.False(box.IsEffectivelyVisible);
        Assert.Contains(window.ViewModel.Output, l => l.Text == "Your guess: 42");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Side_panel_shows_the_outline_and_the_variables_of_a_run()
    {
        MainWindow window = new();
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;

        await window.ViewModel.AnalyzeAsync();
        editor.TextArea.Caret.Line =
            editor.Document.Text.Split('\n').ToList().FindIndex(l => l.Contains("area() {")) + 2;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        TreeView outline = window.FindControl<TreeView>("ModulesTree")!;
        Assert.Equal("area", (outline.SelectedItem as SmoltEditor.ViewModels.ModuleEntry)?.Name);
        TreeViewItem selected = outline
            .GetVisualDescendants()
            .OfType<TreeViewItem>()
            .Single(i => i.IsSelected);
        TextBlock detail = selected
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .First(t => t.Classes.Contains("symbolDetail"));
        Assert.Equal(
            Avalonia.Application.Current!.FindResource("ListSelectionDetailBrush"),
            detail.Foreground
        );
        SaveScreenshot(window, "outline.png");

        await window.ViewModel.RunCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.ViewModel.Variables, v => v.Name == "shapes");
        SaveScreenshot(window, "variables.png");

        window.Close();
    }

    [AvaloniaFact]
    public async Task Picking_a_built_in_function_shows_its_help()
    {
        MainWindow window = new();
        window.Show();
        await window.ViewModel.AnalyzeAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        SmoltEditor.ViewModels.ModuleEntry http = window
            .ViewModel.Modules.Single(m => m.Kind == Smolt.Tooling.ModuleItemKind.Section)
            .Children.Single(m => m.Name == "Http");
        http.IsExpanded = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        TreeView tree = window.FindControl<TreeView>("ModulesTree")!;
        tree.SelectedItem = http.Children.Single(m => m.Name == "get");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Border help = window.FindControl<Border>("ModuleHelp")!;
        Assert.True(help.IsVisible);
        string[] shown = help.GetVisualDescendants()
            .OfType<SelectableTextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text!)
            .ToArray();
        Assert.Equal("Http.get(url)\nHttp.get(url, options)", shown[0]);
        Assert.Equal("Sends a GET request and returns the response.", shown[1]);
        Assert.StartsWith("Returns a HttpResponse:", shown[2]);
        SaveScreenshot(window, "modules-help.png");

        window.Close();
    }

    /// <summary>Renders the window, including open popups, for visual review.</summary>
    private static void SaveScreenshot(Window window, string fileName) =>
        window.SaveScreenshotForReview(fileName);
}
