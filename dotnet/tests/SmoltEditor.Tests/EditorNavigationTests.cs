using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Ctrl+click to go to a declaration, and the script's right-click menu.</summary>
public class EditorNavigationTests
{
    private const string Script = "let total = 1\nfun add(n) { return total + n }\nprint(add(2))\n";

    private static (MainWindow Window, TextEditor Editor) Open(string text)
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text = text;
        editor.TextArea.Caret.Offset = 0;
        Dispatcher.UIThread.RunJobs();
        editor.TextArea.Focus();
        return (window, editor);
    }

    /// <summary>The middle of a character of the script, in the window's coordinates.</summary>
    private static Point PointOf(MainWindow window, TextEditor editor, int line, int column)
    {
        TextView view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        Point inDocument = view.GetVisualPosition(
            new TextViewPosition(line, column),
            VisualYPosition.LineMiddle
        );
        Point inView = inDocument - view.ScrollOffset + new Vector(3, 0);
        return view.TranslatePoint(inView, window)!.Value;
    }

    // The key held to go to a definition: Cmd on macOS, as the editor expects there, else Ctrl.
    private static RawInputModifiers NavigationModifier =>
        OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static void Click(MainWindow window, Point at, RawInputModifiers modifiers)
    {
        window.MouseDown(at, MouseButton.Left, modifiers);
        window.MouseUp(at, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static string[] Headers(ContextMenu menu) =>
        menu.ItemsSource!.OfType<MenuItem>().Select(i => (string)i.Header!).ToArray();

    private static MenuItem ItemNamed(ContextMenu menu, string header) =>
        menu.ItemsSource!.OfType<MenuItem>().Single(i => (string)i.Header! == header);

    [AvaloniaFact]
    public void Ctrl_click_on_a_name_goes_to_its_declaration()
    {
        var (window, editor) = Open(Script);

        // "total" in "return total + n" on line 2, declared on line 1.
        Click(window, PointOf(window, editor, 2, 22), NavigationModifier);

        Assert.Equal((1, 5), (editor.TextArea.Caret.Line, editor.TextArea.Caret.Column));
        window.Close();
    }

    [AvaloniaFact]
    public void A_plain_click_only_moves_the_caret()
    {
        var (window, editor) = Open(Script);

        Click(window, PointOf(window, editor, 2, 22), RawInputModifiers.None);

        Assert.Equal(2, editor.TextArea.Caret.Line);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Going_to_a_definition_from_a_position_moves_the_caret_there()
    {
        var (window, editor) = Open(Script);

        await window.GoToDefinitionAtAsync(3, 8);

        Assert.Equal((2, 5), (editor.TextArea.Caret.Line, editor.TextArea.Caret.Column));
        window.Close();
    }

    [AvaloniaFact]
    public void The_menu_on_a_name_offers_its_declaration_references_and_rename()
    {
        var (window, _) = Open(Script);

        ContextMenu menu = window.EditorContextMenu(3, 8);

        Assert.Equal(
            [
                "Go to definition",
                "Find references to 'add'",
                "Rename...",
                "Cut",
                "Copy",
                "Paste",
                "Toggle comment",
                "Format document",
                "Add breakpoint",
            ],
            Headers(menu)
        );
        Assert.True(ItemNamed(menu, "Go to definition").IsEnabled);
        Assert.False(ItemNamed(menu, "Copy").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void A_built_in_name_has_no_declaration_to_go_to()
    {
        var (window, _) = Open(Script);

        ContextMenu menu = window.EditorContextMenu(3, 2);

        Assert.False(ItemNamed(menu, "Go to definition").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void The_menu_away_from_a_name_offers_editing_only()
    {
        var (window, _) = Open(Script);

        ContextMenu menu = window.EditorContextMenu(4, 1);

        Assert.DoesNotContain("Rename...", Headers(menu));
        Assert.Contains("Paste", Headers(menu));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_menu_offers_the_fixes_for_a_problem_there()
    {
        var (window, _) = Open("let count = 1\nprint(cuont)\n");
        await window.ViewModel.AnalyzeAsync();

        ContextMenu menu = window.EditorContextMenu(2, 8);

        Assert.Contains("Change to 'count'", Headers(menu));
        window.Close();
    }

    [AvaloniaFact]
    public void A_right_click_moves_the_caret_there_and_opens_the_menu()
    {
        var (window, editor) = Open(Script);
        Point at = PointOf(window, editor, 3, 8);

        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, editor.TextArea.Caret.Line);
        Assert.True(window.EditorMenu?.IsOpen);
        Assert.Contains("Find references to 'add'", Headers(window.EditorMenu!));
        window.Close();
    }

    [AvaloniaFact]
    public void The_breakpoint_item_says_what_it_will_do()
    {
        var (window, editor) = Open(Script);
        editor.TextArea.Caret.Position = new TextViewPosition(2, 1);
        window.ViewModel.SelectedDocument!.ToggleBreakpoint(2);

        Assert.Contains("Remove breakpoint", Headers(window.EditorContextMenu(2, 1)));
        window.Close();
    }
}
