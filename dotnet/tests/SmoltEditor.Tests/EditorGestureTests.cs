using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Search;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>Keyboard and typing behaviour of the editor window.</summary>
public class EditorGestureTests
{
    private static (MainWindow Window, TextEditor Editor) Open(string text, int? caret = null)
    {
        MainWindow window = new();
        window.Show();
        TextEditor editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Text = text;
        editor.TextArea.Caret.Offset = caret ?? text.Length;
        Dispatcher.UIThread.RunJobs();
        Assert.True(editor.TextArea.Focus(), "the script editor should take keyboard focus");
        return (window, editor);
    }

    /// <summary>Types one character at a time, as a person would (pasted text isn't auto-closed).</summary>
    private static void Type(MainWindow window, TextEditor editor, string text)
    {
        foreach (char c in text)
        {
            editor.TextArea.PerformTextInput(c.ToString());
            window.ActiveCompletionWindow?.Close();
        }
    }

    [AvaloniaFact]
    public void Ctrl_F_opens_find_and_Ctrl_H_opens_replace()
    {
        var (window, editor) = Open("let a = 1;\nprint(a);");

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        SearchPanel search = window.SearchPanel;
        Assert.True(search.IsOpened);
        Assert.False(search.IsReplaceMode);

        window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        Assert.True(search.IsReplaceMode);

        search.SearchPattern = "a";
        search.ReplacePattern = "b";
        search.ReplaceAll();
        Assert.Equal("let b = 1;\nprint(b);", editor.Text);

        window.SaveScreenshotForReview("find-replace.png");
        window.Close();
    }

    [AvaloniaFact]
    public void The_close_button_on_the_find_panel_closes_it()
    {
        var (window, _) = Open("let a = 1;");
        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        SearchPanel search = window.SearchPanel;
        Assert.True(search.IsOpened);

        Click(
            window,
            search
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => (b.Command as AvaloniaEdit.RoutedCommand)?.Name == "CloseSearchPanel")
        );

        Assert.False(search.IsOpened);
        window.Close();
    }

    [AvaloniaFact]
    public void The_close_button_closes_the_find_panel_opened_from_the_toolbar()
    {
        // The panel's buttons are routed commands, found from the focused control: if the
        // toolbar button kept focus, they had nowhere to go and the close button did nothing.
        var (window, _) = Open("let a = 1;");
        Click(window, window.FindControl<Button>("FindButton")!);
        SearchPanel search = window.SearchPanel;
        Assert.True(search.IsOpened);

        Click(
            window,
            search
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => (b.Command as AvaloniaEdit.RoutedCommand)?.Name == "CloseSearchPanel")
        );

        Assert.False(search.IsOpened);
        window.Close();
    }

    /// <summary>Clicks a control as a person would, so focus moves as it would for real.</summary>
    private static void Click(MainWindow window, Control control)
    {
        Avalonia.Point centre = Avalonia
            .VisualExtensions.TranslatePoint(
                control,
                new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
                window
            )!
            .Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Ctrl_slash_toggles_comments_on_the_selected_lines()
    {
        var (window, editor) = Open("a;\nb;\nc;");
        editor.Select(0, 4); // "a;\nb"

        window.KeyPressQwerty(PhysicalKey.Slash, RawInputModifiers.Control);

        Assert.Equal("// a;\n// b;\nc;", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Brackets_and_quotes_close_themselves_and_closers_are_stepped_over()
    {
        var (window, editor) = Open("");

        Type(window, editor, "echo f(");
        Assert.Equal("echo f()", editor.Text);
        Assert.Equal(7, editor.CaretOffset);

        Type(window, editor, "\"hi");
        Type(window, editor, "\"");
        Type(window, editor, ")");
        Assert.Equal("echo f(\"hi\")", editor.Text);
        Assert.Equal(editor.Text.Length, editor.CaretOffset);
        window.Close();
    }

    [AvaloniaFact]
    public void Backspace_in_an_empty_pair_removes_both_halves()
    {
        var (window, editor) = Open("");
        Type(window, editor, "f(");

        window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);

        Assert.Equal("f", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_between_braces_opens_an_indented_line()
    {
        var (window, editor) = Open("");
        Type(window, editor, "fun f() {");
        Assert.Equal("fun f() {}", editor.Text);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Type(window, editor, "print(1);");

        Assert.Equal("fun f() {\n    print(1);\n}", editor.Text.Replace("\r\n", "\n"));
        window.Close();
    }

    [AvaloniaFact]
    public void Typing_a_closing_brace_on_its_own_line_dedents_it()
    {
        var (window, editor) = Open("fun f() {\n  print(1);\n  ");

        Type(window, editor, "}");

        Assert.Equal("fun f() {\n  print(1);\n}", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Functions_and_blocks_can_be_folded()
    {
        var (window, editor) = Open(
            "fun f() {\n  print(1);\n}\nclass C {\n  m() {\n    return 1;\n  }\n}"
        );

        await window.ViewModel.AnalyzeAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, window.Foldings.AllFoldings.Count());

        // Fold the class, and put the caret after a '}' to show its match.
        window.Foldings.AllFoldings.Last().IsFolded = true;
        editor.CaretOffset = editor.Text.IndexOf('}') + 1;
        window.SaveScreenshotForReview("folding.png");
        window.Close();
    }

    [AvaloniaFact]
    public void The_bracket_at_the_caret_and_its_match_are_highlighted()
    {
        var (window, editor) = Open("f(a, [1, 2])");

        editor.CaretOffset = editor.Text.Length;

        Assert.Equal(new Editor.BracketPair(1, 11), window.HighlightedBrackets);
        editor.CaretOffset = 3;
        Assert.Null(window.HighlightedBrackets);
        window.Close();
    }

    [AvaloniaFact]
    public void Ctrl_tab_moves_between_open_scripts()
    {
        var (window, _) = Open("");
        window.ViewModel.NewDocumentCommand.Execute(null);
        Assert.Same(window.ViewModel.Documents[1], window.ViewModel.SelectedDocument);

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);

        Assert.Same(window.ViewModel.Documents[0], window.ViewModel.SelectedDocument);
        window.Close();
    }

    [AvaloniaFact]
    public void Many_tabs_scroll_and_the_selected_one_stays_in_view()
    {
        var (window, _) = Open("");
        for (int i = 0; i < 14; i++)
            window.ViewModel.NewDocumentCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        ListBox tabs = window.FindControl<ListBox>("DocumentTabs")!;
        Control selected = tabs.ContainerFromItem(window.ViewModel.SelectedDocument!)!;
        Avalonia.Point? topLeft = Avalonia.VisualExtensions.TranslatePoint(
            selected,
            new Avalonia.Point(0, 0),
            tabs
        );
        Assert.NotNull(topLeft);
        Assert.InRange(topLeft.Value.X + selected.Bounds.Width, 0, tabs.Bounds.Width + 1);

        window.SaveScreenshotForReview("many-tabs.png");
        window.Close();
    }

    [AvaloniaFact]
    public void Ctrl_click_on_the_selected_tab_keeps_it_and_the_editor_still_takes_clicks()
    {
        MainWindow window = new();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        ListBox tabs = window.FindControl<ListBox>("DocumentTabs")!;
        Avalonia.Point tab = ((Avalonia.Visual)tabs.ContainerFromIndex(0)!)
            .TranslatePoint(new Avalonia.Point(20, 10), window)!
            .Value;

        // Ctrl is often still held from Ctrl+S or Ctrl+N; once this left no script, and the next click in the editor crashed.
        window.MouseDown(tab, MouseButton.Left, RawInputModifiers.Control);
        window.MouseUp(tab, MouseButton.Left, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.ViewModel.SelectedDocument);

        window.MouseDown(new Avalonia.Point(600, 150), MouseButton.Left);
        window.MouseMove(new Avalonia.Point(620, 150));
        window.MouseUp(new Avalonia.Point(620, 150), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.FindControl<TextEditor>("Editor")!.Document);
        window.Close();
    }

    [AvaloniaFact]
    public void The_middle_button_closes_the_tab_it_clicks()
    {
        MainWindow window = new();
        window.Show();
        window.ViewModel.NewDocumentCommand.Execute(null);
        window.ViewModel.NewDocumentCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        ListBox tabs = window.FindControl<ListBox>("DocumentTabs")!;
        var documents = window.ViewModel.Documents.ToList();
        Avalonia.Point TabAt(int index) =>
            ((Avalonia.Visual)tabs.ContainerFromIndex(index)!)
                .TranslatePoint(new Avalonia.Point(20, 10), window)!
                .Value;

        // Pressed on one tab and let go over another: nothing closes.
        window.MouseDown(TabAt(0), MouseButton.Middle);
        window.MouseUp(TabAt(1), MouseButton.Middle);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, window.ViewModel.Documents.Count);

        window.MouseDown(TabAt(0), MouseButton.Middle);
        window.MouseUp(TabAt(0), MouseButton.Middle);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(documents.Skip(1), window.ViewModel.Documents);
        Assert.Same(documents[2], window.ViewModel.SelectedDocument);
        window.Close();
    }
}
