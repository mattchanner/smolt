using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using CommunityToolkit.Mvvm.Input;
using Smolt.Tooling;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Views;

/// <summary>
/// The menu bar and toolbar commands that act on the editor control itself (undo, clipboard,
/// find, comment), showing and hiding the side and bottom panels, and the tabs' context menu.
/// </summary>
public partial class MainWindow
{
    private const double DefaultSideWidth = 220,
        DefaultVariablesWidth = 270,
        DefaultOutputHeight = 230;

    // A hidden panel's size, to give it back when it is shown again.
    private double sideWidth = DefaultSideWidth,
        variablesWidth = DefaultVariablesWidth,
        outputHeight = DefaultOutputHeight;

    internal RelayCommand UndoCommand { get; private set; } = null!;

    internal RelayCommand RedoCommand { get; private set; } = null!;

    private void ConfigureCommands()
    {
        UndoCommand = new RelayCommand(() => Editor.Undo(), () => Editor.CanUndo);
        RedoCommand = new RelayCommand(() => Editor.Redo(), () => Editor.CanRedo);
        RelayCommand find = new(() => OpenSearch(replace: false));

        UndoButton.Command = UndoMenuItem.Command = UndoCommand;
        RedoButton.Command = RedoMenuItem.Command = RedoCommand;
        FindButton.Command = FindMenuItem.Command = find;
        ReplaceMenuItem.Command = new RelayCommand(() => OpenSearch(replace: true));
        CommentMenuItem.Command = new RelayCommand(ToggleComment);
        CutMenuItem.Command = new RelayCommand(() => Editor.Cut());
        CopyMenuItem.Command = new RelayCommand(() => Editor.Copy());
        PasteMenuItem.Command = new RelayCommand(() => Editor.Paste());
        ExitMenuItem.Command = new RelayCommand(Close);
        QuickFixMenuItem.Command = new RelayCommand(ShowFixesAtCaret);

        // Undo and redo depend on the document's history, which changes with the text or the tab.
        Editor.TextChanged += (_, _) => RefreshUndoState();
        Editor.DocumentChanged += (_, _) => RefreshUndoState();

        DocumentTabs.ContextRequested += OnTabContextRequested;
        DocumentTabs.AddHandler(PointerPressedEvent, OnTabPointerPressed, RoutingStrategies.Tunnel);
        DocumentTabs.AddHandler(
            PointerReleasedEvent,
            OnTabPointerReleased,
            RoutingStrategies.Tunnel
        );
    }

    private void RefreshUndoState()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    // ---- Panels ----

    private void OnPanelVisibilityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName
            is nameof(MainWindowViewModel.ShowSidePanel)
                or nameof(MainWindowViewModel.ShowModules)
                or nameof(MainWindowViewModel.ShowFiles)
                or nameof(MainWindowViewModel.ShowVariables)
                or nameof(MainWindowViewModel.ShowOutput)
        )
            ApplyPanelVisibility();
    }

    /// <summary>
    /// Collapses hidden panels to nothing, with their splitters, and gives shown ones back the
    /// size they had. Called once at start-up, after the saved layout is applied.
    /// </summary>
    private void ApplyPanelVisibility()
    {
        ColumnDefinitions columns = BodyGrid.ColumnDefinitions;
        RowDefinitions rows = BodyGrid.RowDefinitions;

        sideWidth = ShowOrHide(
            columns[0],
            columns[1],
            SidePanel,
            SideSplitter,
            ShowSidePanel,
            sideWidth
        );
        ArrangeSidePanel();
        variablesWidth = ShowOrHide(
            columns[4],
            columns[3],
            VariablesPanel,
            VariablesSplitter,
            ViewModel.ShowVariables,
            variablesWidth
        );

        if (ViewModel.ShowOutput)
        {
            if (rows[2].Height.Value == 0)
                rows[2].Height = new GridLength(outputHeight);
            rows[1].Height = new GridLength(1);
        }
        else
        {
            if (rows[2].Height.Value > 0)
                outputHeight = rows[2].Height.Value;
            rows[2].Height = new GridLength(0);
            rows[1].Height = new GridLength(0);
        }

        OutputPanel.IsVisible = OutputSplitter.IsVisible = ViewModel.ShowOutput;
    }

    private bool ShowSidePanel =>
        ViewModel.ShowSidePanel && (ViewModel.ShowFiles || ViewModel.ShowModules);

    // The share of the left side the Files panel had when Modules was last shown below it.
    private GridLength filesShare = new(2, GridUnitType.Star),
        modulesShare = new(3, GridUnitType.Star);

    /// <summary>Files above Modules on the left; either one fills the side when it is alone.</summary>
    private void ArrangeSidePanel()
    {
        RowDefinitions rows = SidePanel.RowDefinitions;
        bool both = ViewModel.ShowFiles && ViewModel.ShowModules;
        if (rows[1].Height.Value > 0)
        {
            filesShare = rows[0].Height;
            modulesShare = rows[2].Height;
        }

        rows[0].Height = ViewModel.ShowFiles
            ? both
                ? filesShare
                : GridLength.Star
            : new GridLength(0);
        rows[1].Height = new GridLength(both ? 1 : 0);
        rows[2].Height = ViewModel.ShowModules
            ? both
                ? modulesShare
                : GridLength.Star
            : new GridLength(0);
        FilesPanel.IsVisible = ViewModel.ShowFiles;
        ModulesPanel.IsVisible = ViewModel.ShowModules;
        FilesSplitter.IsVisible = both;
    }

    /// <summary>Shows or hides a side panel; returns the size to remember for it.</summary>
    private static double ShowOrHide(
        ColumnDefinition column,
        ColumnDefinition splitterColumn,
        Control panel,
        Control splitter,
        bool show,
        double remembered
    )
    {
        if (show)
        {
            if (column.Width.Value == 0)
                column.Width = new GridLength(remembered);
            splitterColumn.Width = new GridLength(1);
        }
        else
        {
            if (column.Width.Value > 0)
                remembered = column.Width.Value;
            column.Width = new GridLength(0);
            splitterColumn.Width = new GridLength(0);
        }

        panel.IsVisible = splitter.IsVisible = show;
        return remembered;
    }

    // Sizes to save: a hidden panel keeps the size it will come back at.
    private double SideWidthToSave =>
        ShowSidePanel ? BodyGrid.ColumnDefinitions[0].ActualWidth : sideWidth;

    private double VariablesWidthToSave =>
        ViewModel.ShowVariables ? BodyGrid.ColumnDefinitions[4].ActualWidth : variablesWidth;

    private double OutputHeightToSave =>
        ViewModel.ShowOutput ? BodyGrid.RowDefinitions[2].ActualHeight : outputHeight;

    // ---- Quick fixes ----

    /// <summary>Shows the fixes for the problem at the caret in a menu under it (Ctrl+.).</summary>
    internal void ShowFixesAtCaret()
    {
        IReadOnlyList<CodeFix> fixes = ViewModel.FixesAt(
            ViewModel.CaretLine,
            ViewModel.CaretColumn
        );
        if (fixes.Count == 0)
        {
            ViewModel.Status = "No fixes at the caret";
            return;
        }

        TextView view = Editor.TextArea.TextView;
        Rect caret = Editor.TextArea.Caret.CalculateCaretRectangle();
        Rect inView = caret.Translate(new Vector(-view.ScrollOffset.X, -view.ScrollOffset.Y));

        ContextMenu menu = FixMenu(fixes);
        menu.PlacementTarget = view;
        menu.Placement = PlacementMode.AnchorAndGravity;
        menu.PlacementRect = inView;
        menu.PlacementAnchor = PopupAnchor.BottomLeft;
        menu.PlacementGravity = PopupGravity.BottomRight;
        menu.Open(view);
    }

    private void OnFixButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ProblemItem { HasFixes: true } problem } button)
            FixMenu(problem.AvailableFixes).Open(button);
    }

    /// <summary>A menu with one item per fix; choosing one makes its edits.</summary>
    internal ContextMenu FixMenu(IReadOnlyList<CodeFix> fixes) =>
        new()
        {
            ItemsSource = fixes.Select(f => Item(f.Title, ViewModel.ApplyFixCommand, f)).ToArray(),
        };

    // ---- Closing a tab with the middle button ----

    private static DocumentViewModel? TabDocumentAt(object? source) =>
        (source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext
        as DocumentViewModel;

    /// <summary>The tab the middle button went down on, closed if it comes up on the same one.</summary>
    private DocumentViewModel? middlePressedTab;

    private void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (
            e.GetCurrentPoint(DocumentTabs).Properties.PointerUpdateKind
            != PointerUpdateKind.MiddleButtonPressed
        )
            return;

        // Handled, so the middle button doesn't also select the tab.
        middlePressedTab = TabDocumentAt(e.Source);
        e.Handled = middlePressedTab != null;
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Middle)
            return;

        DocumentViewModel? pressed = middlePressedTab;
        middlePressedTab = null;
        // The pressed tab holds the pointer, so ask what is under it now rather than e.Source.
        if (
            pressed != null
            && TabDocumentAt(DocumentTabs.InputHitTest(e.GetPosition(DocumentTabs))) == pressed
        )
        {
            ViewModel.CloseDocumentCommand.Execute(pressed);
            e.Handled = true;
        }
    }

    // ---- Tab context menu ----

    private void OnTabContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (
            e.Source is not Control source
            || source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext
                is not DocumentViewModel document
        )
            return;

        ContextMenu menu = TabContextMenu(document);
        menu.Open(source);
        e.Handled = true;
    }

    /// <summary>The menu for a tab: closing it or the others, and its file's path and folder.</summary>
    internal ContextMenu TabContextMenu(DocumentViewModel document)
    {
        bool saved = document.FilePath != null;
        return new ContextMenu
        {
            ItemsSource = new Control[]
            {
                Item("Close", ViewModel.CloseDocumentCommand, document, "Ctrl+W"),
                Item(
                    "Close others",
                    ViewModel.CloseOtherDocumentsCommand,
                    document,
                    enabled: ViewModel.Documents.Count > 1
                ),
                Item("Close all", ViewModel.CloseAllDocumentsCommand, null),
                new Separator(),
                Item(
                    "Copy path",
                    new AsyncRelayCommand(() => CopyPathAsync(document)),
                    null,
                    enabled: saved
                ),
                Item(
                    FileManager.RevealLabel,
                    new RelayCommand(() => FileManager.Reveal(document.FilePath!)),
                    null,
                    enabled: saved
                ),
            },
        };
    }

    private static MenuItem Item(
        string header,
        System.Windows.Input.ICommand command,
        object? parameter,
        string? gesture = null,
        bool enabled = true
    ) =>
        new()
        {
            Header = header,
            Command = command,
            CommandParameter = parameter,
            InputGesture = gesture == null ? null : KeyGesture.Parse(gesture),
            IsEnabled = enabled,
        };

    private async Task CopyPathAsync(DocumentViewModel document)
    {
        if (Clipboard is { } clipboard && document.FilePath is { } path)
            await clipboard.SetTextAsync(path);
    }
}
