using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;
using SmoltEditor.Views;

namespace SmoltEditor.Tests;

/// <summary>The menu bar, toolbar, panel toggles, status bar and tab strip.</summary>
public class ToolbarTests
{
    private static MainWindow Show(ISettingsStore? settings = null)
    {
        MainWindow window = settings == null ? new MainWindow() : new MainWindow(settings);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(MainWindow window, string name)
        where T : Control => window.FindControl<T>(name)!;

    private static IEnumerable<string> Headers(MenuItem menu) =>
        menu.Items.OfType<MenuItem>().Select(i => i.Header as string ?? "");

    [AvaloniaFact]
    public void The_menu_bar_lists_every_command_with_its_shortcut()
    {
        MainWindow window = Show();
        Menu menu = Named<Menu>(window, "MainMenu");
        MenuItem[] top = menu.Items.OfType<MenuItem>().ToArray();

        Assert.Equal(["_File", "_Edit", "_Go", "_Run", "_View"], top.Select(m => m.Header));
        Assert.Contains("Save _as...", Headers(top[0]));
        Assert.Contains("Toggle co_mment", Headers(top[1]));
        Assert.Contains("Find _references", Headers(top[2]));
        Assert.Contains("_Stop", Headers(top[3]));
        Assert.Contains("Output _panel", Headers(top[4]));

        MenuItem goToDefinition = top[2].Items.OfType<MenuItem>().First();
        Assert.Equal(new KeyGesture(Key.F12), goToDefinition.InputGesture);
        Assert.NotNull(goToDefinition.Command);

        top[1].Open();
        window.SaveScreenshotForReview("edit-menu.png");
        top[1].Close();
        top[4].Open();
        window.SaveScreenshotForReview("view-menu.png");
        top[4].Close();
        window.Close();
    }

    [AvaloniaFact]
    public void Every_edit_menu_item_has_a_command()
    {
        MainWindow window = Show();
        MenuItem edit = Named<Menu>(window, "MainMenu").Items.OfType<MenuItem>().ElementAt(1);

        Assert.All(edit.Items.OfType<MenuItem>(), item => Assert.NotNull(item.Command));
        window.Close();
    }

    [AvaloniaFact]
    public void Hiding_a_side_panel_gives_its_width_to_the_script_and_showing_it_brings_the_width_back()
    {
        MainWindow window = Show();
        Grid body = Named<Grid>(window, "BodyGrid");
        body.ColumnDefinitions[0].Width = new GridLength(250);

        // The left side holds Files above Modules; it goes when both are hidden.
        window.ViewModel.ShowFiles = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(250, body.ColumnDefinitions[0].Width.Value);
        window.ViewModel.ShowModules = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, body.ColumnDefinitions[0].Width.Value);
        Assert.Equal(0, body.ColumnDefinitions[1].Width.Value);
        Assert.False(Named<Control>(window, "ModulesPanel").IsVisible);
        Assert.False(Named<ToggleButton>(window, "SidePanelToggle").IsChecked);

        window.ViewModel.ShowModules = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(250, body.ColumnDefinitions[0].Width.Value);
        Assert.True(Named<Control>(window, "ModulesPanel").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_left_side_toggle_hides_files_and_the_outline_together_and_brings_both_back()
    {
        MainWindow window = Show();
        Grid body = Named<Grid>(window, "BodyGrid");
        body.ColumnDefinitions[0].Width = new GridLength(250);
        ToggleButton toggle = Named<ToggleButton>(window, "SidePanelToggle");
        Assert.True(window.ViewModel.ShowFiles);
        Assert.True(window.ViewModel.ShowModules);

        toggle.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, body.ColumnDefinitions[0].Width.Value);
        Assert.False(Named<Control>(window, "SidePanel").IsVisible);
        // Which panels the side holds is kept for when it comes back.
        Assert.True(window.ViewModel.ShowFiles);
        Assert.True(window.ViewModel.ShowModules);

        toggle.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(250, body.ColumnDefinitions[0].Width.Value);
        Assert.True(Named<Control>(window, "FilesPanel").IsVisible);
        Assert.True(Named<Control>(window, "ModulesPanel").IsVisible);

        // Showing one panel while the side is hidden brings the side back with it.
        window.ViewModel.ShowSidePanel = false;
        window.ViewModel.ShowFiles = false;
        window.ViewModel.ShowFiles = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.ViewModel.ShowSidePanel);
        Assert.True(Named<Control>(window, "SidePanel").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_view_menu_and_the_toolbar_toggle_the_panels()
    {
        MainWindow window = Show();
        MenuItem view = Named<Menu>(window, "MainMenu").Items.OfType<MenuItem>().Last();
        MenuItem variables = view
            .Items.OfType<MenuItem>()
            .Single(i => (string?)i.Header == "_Variables");

        Assert.True(variables.IsChecked);
        variables.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.ViewModel.ShowVariables);
        Assert.False(Named<Control>(window, "VariablesPanel").IsVisible);
        Assert.False(variables.IsChecked);

        Named<ToggleButton>(window, "OutputToggle").IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.ViewModel.ShowOutput);
        Assert.Equal(0, Named<Grid>(window, "BodyGrid").RowDefinitions[2].Height.Value);

        window.SaveScreenshotForReview("panels-hidden.png");
        window.Close();
    }

    [AvaloniaFact]
    public void Ctrl_B_Ctrl_Alt_B_and_Ctrl_J_toggle_the_left_side_variables_and_output()
    {
        MainWindow window = Show();
        Named<TextEditor>(window, "Editor").TextArea.Focus();

        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control | RawInputModifiers.Alt);
        window.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.Control);

        Assert.False(window.ViewModel.ShowSidePanel);
        Assert.False(Named<Control>(window, "SidePanel").IsVisible);
        Assert.False(window.ViewModel.ShowVariables);
        Assert.False(window.ViewModel.ShowOutput);
        window.Close();
    }

    [AvaloniaFact]
    public void Hidden_panels_stay_hidden_next_time_and_keep_their_size()
    {
        MemorySettingsStore settings = new();
        MainWindow first = Show(settings);
        Named<Grid>(first, "BodyGrid").ColumnDefinitions[4].Width = new GridLength(320);
        Dispatcher.UIThread.RunJobs();
        first.ViewModel.ShowVariables = false;
        first.Close();

        Assert.False(settings.Current.ShowVariables);
        Assert.Equal(320, settings.Current.Layout!.VariablesWidth);

        MainWindow second = Show(settings);
        Assert.False(Named<Control>(second, "VariablesPanel").IsVisible);
        second.ViewModel.ShowVariables = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(320, Named<Grid>(second, "BodyGrid").ColumnDefinitions[4].Width.Value);
        second.Close();
    }

    [AvaloniaFact]
    public async Task The_problem_count_in_the_status_bar_opens_the_problems_tab_even_when_the_panel_is_hidden()
    {
        MainWindow window = Show();
        window.ViewModel.SelectedDocument!.Document.Text = "let = 1;";
        await window.ViewModel.AnalyzeAsync();
        window.ViewModel.ShowOutput = false;
        Dispatcher.UIThread.RunJobs();

        Button problems = Named<Button>(window, "ProblemsStatusButton");
        Assert.Contains("hasProblems", problems.Classes);
        problems.Command!.Execute(null);

        Assert.True(window.ViewModel.ShowOutput);
        Assert.Equal(MainWindowViewModel.ProblemsPanel, window.ViewModel.SelectedPanel);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Warnings_are_shown_in_the_warning_colour_and_errors_take_over_the_count()
    {
        MainWindow window = Show();
        // A map key named like a Map method is a warning, not an error.
        window.ViewModel.SelectedDocument!.Document.Text = "let m = { count: 1 }\nprint(m)";
        await window.ViewModel.AnalyzeAsync();
        Dispatcher.UIThread.RunJobs();

        ProblemItem warning = Assert.Single(window.ViewModel.Problems);
        Assert.True(warning.IsWarning);
        Assert.Equal("Warning", warning.Source);
        Button problems = Named<Button>(window, "ProblemsStatusButton");
        Assert.Contains("hasWarnings", problems.Classes);
        Assert.DoesNotContain("hasProblems", problems.Classes);

        window.ViewModel.SelectedDocument.Document.Text = "let m = { count: 1 }\nlet = 2";
        await window.ViewModel.AnalyzeAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("hasProblems", problems.Classes);
        Assert.DoesNotContain("hasWarnings", problems.Classes);
        window.Close();
    }

    [AvaloniaFact]
    public void The_status_bar_is_coloured_while_a_script_runs()
    {
        MainWindow window = Show();
        Border bar = Named<Border>(window, "StatusBar");
        Assert.DoesNotContain("running", bar.Classes);

        window.ViewModel.IsRunning = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("running", bar.Classes);
        window.SaveScreenshotForReview("running.png");

        window.ViewModel.IsRunning = false;
        window.Close();
    }

    [AvaloniaFact]
    public void An_unsaved_tab_shows_a_dot_in_place_of_its_close_button()
    {
        MainWindow window = Show();
        ListBox tabs = Named<ListBox>(window, "DocumentTabs");
        DocumentViewModel document = window.ViewModel.SelectedDocument!;
        Control tab = tabs.ContainerFromItem(document)!;
        Ellipse dot = tab.GetVisualDescendants()
            .OfType<Ellipse>()
            .Single(e => e.Classes.Contains("dirtyDot"));
        Button close = tab.GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.Classes.Contains("tabClose"));

        Assert.False(dot.IsVisible);
        Assert.Equal(1, close.Opacity);

        document.Document.Insert(0, "// edited\n");
        Dispatcher.UIThread.RunJobs();
        Assert.True(dot.IsVisible);
        Assert.Equal(0, close.Opacity);
        window.SaveScreenshotForReview("dirty-tab.png");
        window.Close();
    }

    [AvaloniaFact]
    public void The_tab_strip_scrolls_without_showing_a_scroll_bar()
    {
        MainWindow window = Show();
        Assert.Equal(
            ScrollBarVisibility.Hidden,
            ScrollViewer.GetHorizontalScrollBarVisibility(Named<ListBox>(window, "DocumentTabs"))
        );
        window.Close();
    }

    [AvaloniaFact]
    public void A_tab_menu_offers_closing_and_the_file_location_only_for_saved_scripts()
    {
        MainWindow window = Show();
        window.ViewModel.NewDocumentCommand.Execute(null);
        DocumentViewModel untitled = window.ViewModel.SelectedDocument!;

        MenuItem[] items = window.TabContextMenu(untitled).Items.OfType<MenuItem>().ToArray();

        Assert.Equal(
            ["Close", "Close others", "Close all", "Copy path", FileManager.RevealLabel],
            items.Select(i => (string?)i.Header)
        );
        Assert.True(items[1].IsEnabled);
        Assert.False(items[3].IsEnabled);
        Assert.False(items[4].IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Undo_is_available_after_an_edit_and_undoes_it()
    {
        MainWindow window = Show();
        TextEditor editor = Named<TextEditor>(window, "Editor");
        window.ViewModel.NewDocumentCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.UndoCommand.CanExecute(null));

        editor.Document.Insert(0, "print(1);");
        Assert.True(window.UndoCommand.CanExecute(null));
        Assert.Same(window.UndoCommand, Named<Button>(window, "UndoButton").Command);

        window.UndoCommand.Execute(null);
        Assert.Equal("", editor.Text);
        Assert.True(window.RedoCommand.CanExecute(null));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Close_others_keeps_one_script_and_stops_at_a_cancelled_unsaved_one()
    {
        FakeDialogs dialogs = new() { UnsavedChoice = UnsavedChangesChoice.Cancel };
        MainWindowViewModel vm = new(dialogs, openWelcome: false);
        vm.NewDocumentCommand.Execute(null);
        vm.NewDocumentCommand.Execute(null);
        DocumentViewModel first = vm.Documents[0],
            edited = vm.Documents[1],
            keep = vm.Documents[2];
        edited.Document.Text = "print(1);";

        await vm.CloseOtherDocumentsCommand.ExecuteAsync(keep);
        Assert.Equal([edited, keep], vm.Documents);
        Assert.DoesNotContain(first, vm.Documents);

        dialogs.UnsavedChoice = UnsavedChangesChoice.Discard;
        await vm.CloseOtherDocumentsCommand.ExecuteAsync(keep);
        Assert.Equal([keep], vm.Documents);
        Assert.Same(keep, vm.SelectedDocument);
    }

    [AvaloniaFact]
    public async Task Close_all_leaves_a_single_new_script()
    {
        FakeDialogs dialogs = new() { UnsavedChoice = UnsavedChangesChoice.Discard };
        MainWindowViewModel vm = new(dialogs, openWelcome: true);
        vm.NewDocumentCommand.Execute(null);

        await vm.CloseAllDocumentsCommand.ExecuteAsync(null);

        DocumentViewModel only = Assert.Single(vm.Documents);
        Assert.Same(only, vm.SelectedDocument);
        Assert.Null(only.FilePath);
        Assert.Equal("", only.Text);
    }
}
