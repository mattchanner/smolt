using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using AvaloniaEdit;
using LoxEditor.Views;

namespace LoxEditor.Tests;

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
        Assert.NotEmpty(window.ViewModel.SyntaxTree);

        // Saved for visual review; set LOX_SCREENSHOT_DIR to choose where.
        WriteableBitmap? frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string directory = Environment.GetEnvironmentVariable("LOX_SCREENSHOT_DIR") ?? AppContext.BaseDirectory;
        using FileStream file = File.Create(Path.Combine(directory, "main-window.png"));
        frame.Save(file, PngBitmapEncoderOptions.Default);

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

        editor.TextArea.PerformTextInput("print Math");
        window.ActiveCompletionWindow?.Close();
        editor.TextArea.PerformTextInput(".");

        Assert.NotNull(window.ActiveCompletionWindow);
        Assert.Contains(window.ActiveCompletionWindow.CompletionList.CompletionData, d => d.Text == "sqrt");

        SaveScreenshot(window, "completion.png");
        window.Close();
    }

    [AvaloniaFact]
    public void Typing_an_open_paren_shows_the_signature_and_tracks_the_argument()
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text = "// Area of a rectangle.\nfun area(width, height) { return width * height; }\n";
        editor.TextArea.Caret.Offset = editor.Document.TextLength;

        editor.TextArea.PerformTextInput("print area");
        window.ActiveCompletionWindow?.Close();
        editor.TextArea.PerformTextInput("(");

        Assert.NotNull(window.ActiveSignatureProvider);
        Assert.Equal("area(width, height)", window.ActiveSignatureProvider.Help.Signatures[0].Label);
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

        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Equal, Avalonia.Input.RawInputModifiers.Control);
        Assert.Equal(start + 1, editor.FontSize);

        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Minus, Avalonia.Input.RawInputModifiers.Control);
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Minus, Avalonia.Input.RawInputModifiers.Control);
        Assert.Equal(start - 1, editor.FontSize);

        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Digit0, Avalonia.Input.RawInputModifiers.Control);
        Assert.Equal(start, editor.FontSize);

        Avalonia.Point middle = Avalonia.VisualExtensions.TranslatePoint(editor, new Avalonia.Point(200, 100), window)!.Value;
        window.MouseWheel(middle, new Avalonia.Vector(0, 1), Avalonia.Input.RawInputModifiers.Control);
        Assert.Equal(start + 1, editor.FontSize);

        window.Close();
    }

    [AvaloniaFact]
    public async Task Recent_scripts_menu_lists_opened_scripts()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "recent-ui", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            MainWindow window = new();
            window.Show();
            foreach (string name in new[] { "shapes.lox", "fib.lox" })
            {
                string path = Path.Combine(folder, name);
                await File.WriteAllTextAsync(path, "print 1;");
                await window.ViewModel.OpenFileAsync(path);
            }

            Button recent = window.FindControl<Button>("RecentButton")!;
            recent.Flyout!.ShowAt(recent);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal(["fib.lox", "shapes.lox"], window.ViewModel.RecentFiles.Select(r => r.FileName));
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
        window.ViewModel.SelectedDocument!.Document.Text = "print \"Guess a number\";\nlet guess = input(\"Your guess: \");\nprint \"You said \" + guess;";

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

    /// <summary>Renders the window, including open popups, for visual review.</summary>
    private static void SaveScreenshot(Window window, string fileName) => window.SaveScreenshotForReview(fileName);
}
