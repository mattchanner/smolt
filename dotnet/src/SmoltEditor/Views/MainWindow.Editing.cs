using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.Search;
using Smolt.Tooling;
using SmoltEditor.Editor;
using SmoltEditor.Services;

namespace SmoltEditor.Views;

/// <summary>
/// Editing conveniences: find and replace, comment toggling, auto-closing pairs, smart
/// indentation, bracket highlighting, folding, keyboard shortcuts, zoom (of the script
/// only), tabs, drag and drop, and the session and window layout.
/// </summary>
public partial class MainWindow
{
    /// <summary>Spaces per level, for Tab, Enter and the indentation strategy.</summary>
    private const int IndentSize = 4;

    private readonly BracketHighlightRenderer bracketRenderer = new();
    private FoldingManager? foldingManager;

    /// <summary>The find and replace panel.</summary>
    internal SearchPanel SearchPanel { get; private set; } = null!;

    /// <summary>The folding regions of the current script.</summary>
    internal FoldingManager Foldings => foldingManager!;

    /// <summary>The bracket at the caret and its match, as highlighted.</summary>
    internal BracketPair? HighlightedBrackets => bracketRenderer.Pair;

    private void ConfigureEditing()
    {
        Editor.TextArea.IndentationStrategy = new SmoltIndentationStrategy(IndentSize);
        Editor.TextArea.TextView.BackgroundRenderers.Add(bracketRenderer);
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateBracketHighlight();
        Editor.TextArea.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);

        // Search results and fold markers are coloured by the theme (ApplyTheme).
        SearchPanel = SearchPanel.Install(Editor);

        foldingManager = FoldingManager.Install(Editor.TextArea);
        Editor.DocumentChanged += (_, _) =>
        {
            // Foldings belong to a document, so each tab gets its own manager.
            FoldingManager.Uninstall(foldingManager!);
            foldingManager = FoldingManager.Install(Editor.TextArea);
            UpdateFoldings();
            UpdateBracketHighlight();
        };

        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        OutputList.SelectionChanged += (_, _) =>
            ViewModel.GoToOutputLineCommand.Execute(
                OutputList.SelectedItem as ViewModels.OutputLine
            );

        ConfigureTabs();
        ConfigureDragAndDrop();
        Activated += async (_, _) => await ViewModel.CheckForExternalChangesAsync();
    }

    // ---- Keyboard ----

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (HandleDebugKey(e))
        {
            e.Handled = true;
            return;
        }

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;

        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        switch (e.Key)
        {
            // Panels, with the keys VS Code uses: Ctrl+B the left side, Ctrl+Alt+B the right, Ctrl+J the bottom.
            case Key.B when !shift:
                (alt ? ViewModel.ToggleVariablesCommand : ViewModel.ToggleSidePanelCommand).Execute(
                    null
                );
                break;
            case Key.J when !shift && !alt:
                ViewModel.ToggleOutputCommand.Execute(null);
                break;
            case Key.E when shift && !alt:
                ViewModel.ToggleFilesCommand.Execute(null);
                break;
            case Key.Tab:
                (shift ? ViewModel.PreviousDocumentCommand : ViewModel.NextDocumentCommand).Execute(
                    null
                );
                break;
            // Zoom applies to the script only.
            case Key.OemPlus or Key.Add:
                ViewModel.ZoomInCommand.Execute(null);
                break;
            case Key.OemMinus or Key.Subtract:
                ViewModel.ZoomOutCommand.Execute(null);
                break;
            case Key.D0 or Key.NumPad0:
                ViewModel.ResetZoomCommand.Execute(null);
                break;
            case Key.F when !shift:
                OpenSearch(replace: false);
                break;
            case Key.H when !shift:
                OpenSearch(replace: true);
                break;
            case Key.OemQuestion or Key.Divide when !shift:
                ToggleComment();
                break;
            case Key.OemPeriod when !shift:
                ShowFixesAtCaret();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// The debugging keys, as in Visual Studio. Handled here rather than as key bindings so F10
    /// steps instead of opening the menu.
    /// </summary>
    private bool HandleDebugKey(KeyEventArgs e)
    {
        bool shift = e.KeyModifiers == KeyModifiers.Shift;
        if (e.KeyModifiers != KeyModifiers.None && !shift)
            return false;

        System.Windows.Input.ICommand? command = e.Key switch
        {
            Key.F9 when !shift => ViewModel.ToggleBreakpointCommand,
            Key.F10 when !shift => ViewModel.StepOverCommand,
            Key.F11 => shift ? ViewModel.StepOutCommand : ViewModel.StepIntoCommand,
            _ => null,
        };
        if (command == null)
            return false;

        if (command.CanExecute(null))
            command.Execute(null);
        return true;
    }

    private void OpenSearch(bool replace)
    {
        // Start from the selected text, as most editors do.
        if (Editor.SelectionLength > 0 && !Editor.SelectedText.Contains('\n'))
            SearchPanel.SearchPattern = Editor.SelectedText;

        // The panel's buttons are routed commands that start from the focused control, so focus
        // must be in the editor (not on the toolbar button or menu that opened the panel).
        Editor.TextArea.Focus();
        SearchPanel.IsReplaceMode = replace;
        SearchPanel.Open();
        SearchPanel.Reactivate();
    }

    private void ToggleComment()
    {
        TextDocument document = Editor.Document;
        int first = document.GetLineByOffset(Editor.SelectionStart).LineNumber;
        int last = document
            .GetLineByOffset(Editor.SelectionStart + Editor.SelectionLength)
            .LineNumber;

        // A selection that ends at the start of a line doesn't include that line.
        if (
            last > first
            && document.GetLineByNumber(last).Offset
                == Editor.SelectionStart + Editor.SelectionLength
        )
            last--;

        EditorCommands.ToggleComment(document, first, last);
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (
            e.KeyModifiers != KeyModifiers.None
            || ActiveCompletionWindow != null
            || Editor.SelectionLength > 0
        )
            return;

        TextDocument document = Editor.Document;
        int caret = Editor.CaretOffset;

        if (e.Key == Key.Back && EditorCommands.IsInsideEmptyPair(document.Text, caret))
        {
            document.Remove(caret - 1, 2);
            e.Handled = true;
        }
        else if (
            e.Key == Key.Enter
            && caret > 0
            && caret < document.TextLength
            && document.GetCharAt(caret - 1) == '{'
            && document.GetCharAt(caret) == '}'
        )
        {
            // "{|}" + Enter: the '}' goes on its own line and the caret on an indented line between.
            string indent = EditorCommands.Indentation(
                document.GetText(document.GetLineByOffset(caret))
            );
            string inner = indent + new string(' ', IndentSize);
            document.Insert(caret, "\n" + inner + "\n" + indent);
            Editor.CaretOffset = caret + 1 + inner.Length;
            e.Handled = true;
        }
    }

    /// <summary>Typing a closer just after the same auto-inserted closer steps over it.</summary>
    private bool TryStepOver(TextInputEventArgs e)
    {
        if (
            e.Text is not { Length: 1 } text
            || Editor.SelectionLength > 0
            || !EditorCommands.ShouldStepOver(text[0], Editor.Document.Text, Editor.CaretOffset)
        )
            return false;

        Editor.CaretOffset++;
        e.Handled = true;
        return true;
    }

    /// <summary>After typing: close brackets and quotes, and dedent a '}' typed on its own line.</summary>
    private void AfterTextEntered(TextInputEventArgs e)
    {
        if (e.Text is not { Length: 1 } text)
            return;

        TextDocument document = Editor.Document;
        int caret = Editor.CaretOffset;

        if (EditorCommands.AutoCloseFor(text[0], document.Text, caret) is { } closer)
        {
            document.Insert(caret, closer);
            Editor.CaretOffset = caret;
        }
        else if (text[0] == '}')
        {
            DocumentLine line = document.GetLineByOffset(caret);
            if (document.GetText(line.Offset, caret - line.Offset).Trim() == "}")
                Editor.TextArea.IndentationStrategy!.IndentLine(document, line);
        }
    }

    // ---- Brackets and folding ----

    private void UpdateBracketHighlight()
    {
        BracketPair? pair =
            Editor.Document == null
                ? null
                : EditorCommands.FindMatchingBracket(Editor.Document.Text, Editor.CaretOffset);
        if (pair == bracketRenderer.Pair)
            return;

        bracketRenderer.Pair = pair;
        Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    private void UpdateFoldings()
    {
        TextDocument? document = Editor.Document;
        if (foldingManager == null || document == null)
            return;

        List<NewFolding> foldings = [];
        foreach (FoldingRange range in ViewModel.FoldingRanges)
        {
            if (range.EndLine > document.LineCount)
                continue;

            int start = document.GetOffset(range.StartLine, range.StartColumn);
            int end = document.GetOffset(range.EndLine, range.EndColumn) + 1;
            if (end <= document.TextLength && start < end)
                foldings.Add(new NewFolding(start, end));
        }

        foldingManager.UpdateFoldings(foldings.OrderBy(f => f.StartOffset), -1);
    }

    // ---- Zoom ----

    private void ZoomWithWheel(PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Delta.Y == 0)
            return;

        (e.Delta.Y > 0 ? ViewModel.ZoomInCommand : ViewModel.ZoomOutCommand).Execute(null);
        e.Handled = true;
    }

    // ---- Tabs ----

    private void ConfigureTabs()
    {
        // The mouse wheel scrolls the tab strip sideways when the tabs don't fit.
        DocumentTabs.AddHandler(
            PointerWheelChangedEvent,
            (_, e) =>
            {
                if (
                    DocumentTabs.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()
                    is not { } scroller
                )
                    return;

                double delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
                scroller.Offset = scroller.Offset.WithX(
                    Math.Max(0, scroller.Offset.X - delta * 60)
                );
                e.Handled = true;
            },
            RoutingStrategies.Tunnel
        );
    }

    private void BringSelectedTabIntoView()
    {
        if (ViewModel.SelectedDocument is { } selected)
            Dispatcher.UIThread.Post(
                () => DocumentTabs.ScrollIntoView(selected),
                DispatcherPriority.Loaded
            );
    }

    // ---- Drag and drop ----

    private void ConfigureDragAndDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            IStorageItem[] items = e.DataTransfer.TryGetFiles() ?? [];
            await ViewModel.OpenFilesAsync(items.Select(i => i.TryGetLocalPath()).OfType<string>());
        });
    }

    // ---- Session and layout ----

    /// <summary>Applies the saved window size, position and panel sizes.</summary>
    private void RestoreLayout()
    {
        if (ViewModel.SavedLayout is not { } layout)
            return;

        Width = Math.Max(MinWidth, layout.Width);
        Height = Math.Max(MinHeight, layout.Height);
        outputHeight = Math.Clamp(layout.OutputHeight, 80, 900);
        sideWidth = Math.Clamp(layout.SideWidth, 120, 900);
        variablesWidth = Math.Clamp(layout.VariablesWidth, 120, 900);
        BodyGrid.RowDefinitions[2].Height = new GridLength(outputHeight);
        BodyGrid.ColumnDefinitions[0].Width = new GridLength(sideWidth);
        BodyGrid.ColumnDefinitions[4].Width = new GridLength(variablesWidth);

        Opened += (_, _) =>
        {
            // Only reuse the position if it's still on a screen (a monitor may have gone).
            Avalonia.PixelPoint position = new(layout.X, layout.Y);
            if (Screens.All.Any(s => s.WorkingArea.Contains(position)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = position;
            }

            if (layout.IsMaximized)
                WindowState = WindowState.Maximized;
        };
    }

    private WindowLayout CurrentLayout()
    {
        WindowLayout? saved = ViewModel.SavedLayout;
        bool maximized = WindowState == WindowState.Maximized;

        // While maximized, keep the normal size and position from before.
        return new WindowLayout(
            maximized && saved != null ? saved.Width : Bounds.Width,
            maximized && saved != null ? saved.Height : Bounds.Height,
            maximized && saved != null ? saved.X : Position.X,
            maximized && saved != null ? saved.Y : Position.Y,
            maximized,
            OutputHeightToSave,
            VariablesWidthToSave,
            SideWidthToSave
        );
    }

    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirm,
        string cancel
    ) => await new ConfirmDialog(title, message, confirm, cancel).ShowDialog<bool?>(this) == true;
}
