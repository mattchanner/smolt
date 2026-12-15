using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using CommunityToolkit.Mvvm.Input;
using Smolt.Tooling;

namespace SmoltEditor.Views;

/// <summary>
/// Ctrl+click (Cmd+click on a Mac) on a name goes to where it is declared, with a hand pointer
/// over names that have a declaration while the key is held; and the script's menu (right-click,
/// or the menu key) offers what can be done with the name under it.
/// </summary>
public partial class MainWindow
{
    private Cursor? handCursor;

    private void ConfigureNavigation()
    {
        TextView view = Editor.TextArea.TextView;
        Editor.TextArea.AddHandler(
            PointerPressedEvent,
            OnEditorPointerPressed,
            Avalonia.Interactivity.RoutingStrategies.Tunnel
        );
        view.PointerMoved += (_, e) => ShowLinkCursor(e.KeyModifiers, e.GetPosition(view));
        Editor.TextArea.ContextRequested += OnEditorContextRequested;
    }

    /// <summary>The modifier that makes a click go to a definition: Cmd on a Mac, Ctrl elsewhere.</summary>
    private static bool IsNavigationModifier(KeyModifiers modifiers) =>
        OperatingSystem.IsMacOS()
            ? modifiers.HasFlag(KeyModifiers.Meta)
            : modifiers.HasFlag(KeyModifiers.Control);

    /// <summary>The 1-based line and column of the text at a point in the text view, or null past the text.</summary>
    private (int Line, int Column)? PositionAt(Point inView)
    {
        TextView view = Editor.TextArea.TextView;
        TextViewPosition? position = view.GetPosition(inView + view.ScrollOffset);
        return position == null ? null : (position.Value.Line, position.Value.Column);
    }

    private void OnEditorPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(Editor.TextArea.TextView);
        if (
            point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed
            || !IsNavigationModifier(e.KeyModifiers)
            || PositionAt(point.Position) is not var (line, column)
            || ViewModel.DefinitionAt(line, column) == null
        )
            return;

        // Handled, so the click doesn't also select a word or add a caret.
        e.Handled = true;
        _ = GoToDefinitionAtAsync(line, column);
    }

    /// <summary>Puts the caret at a position and goes to the declaration of the name there.</summary>
    internal async Task GoToDefinitionAtAsync(int line, int column)
    {
        Editor.TextArea.Caret.Position = new TextViewPosition(line, column);
        await ViewModel.GoToDefinitionCommand.ExecuteAsync(null);
    }

    private void ShowLinkCursor(KeyModifiers modifiers, Point inView)
    {
        bool link =
            IsNavigationModifier(modifiers)
            && PositionAt(inView) is var (line, column)
            && ViewModel.DefinitionAt(line, column) != null;
        Editor.TextArea.TextView.Cursor = link
            ? handCursor ??= new Cursor(StandardCursorType.Hand)
            : null;
    }

    // ---- The script's menu ----

    private void OnEditorContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        TextArea area = Editor.TextArea;
        if (
            e.TryGetPosition(area.TextView, out Point point)
            && PositionAt(point) is var (line, column)
        )
        {
            // A right-click outside the selection moves the caret there, so the menu is about
            // what was clicked; one inside keeps the selection to cut or copy.
            int offset = Editor.Document.GetOffset(line, column);
            if (area.Selection.IsEmpty || !area.Selection.Contains(offset))
            {
                area.ClearSelection();
                area.Caret.Position = new TextViewPosition(line, column);
            }
        }

        EditorMenu = EditorContextMenu(area.Caret.Line, area.Caret.Column);
        EditorMenu.Open(area.TextView);
        e.Handled = true;
    }

    /// <summary>The script's menu last opened, for tests.</summary>
    internal ContextMenu? EditorMenu { get; private set; }

    /// <summary>
    /// The script's menu at a position: for a name, going to its declaration, its references and
    /// renaming it; the fixes for a problem there; then editing, and for a script, comments,
    /// formatting and a breakpoint on the line.
    /// </summary>
    internal ContextMenu EditorContextMenu(int line, int column)
    {
        List<Control> items = [];
        bool script = ViewModel.SelectedDocument is { IsScript: true };

        if (ViewModel.NameAt(line, column) is { } name)
        {
            bool declared = ViewModel.DefinitionAt(line, column) != null;
            items.Add(
                Item(
                    "Go to definition",
                    new AsyncRelayCommand(() => GoToDefinitionAtAsync(line, column)),
                    null,
                    "F12",
                    enabled: declared
                )
            );
            items.Add(
                Item(
                    $"Find references to '{name}'",
                    ViewModel.FindReferencesCommand,
                    null,
                    "Shift+F12"
                )
            );
            items.Add(Item("Rename...", ViewModel.RenameCommand, null, "F2"));
        }

        IReadOnlyList<CodeFix> fixes = ViewModel.FixesAt(line, column);
        if (fixes.Count > 0)
        {
            if (items.Count > 0)
                items.Add(new Separator());
            items.AddRange(fixes.Select(f => Item(f.Title, ViewModel.ApplyFixCommand, f)));
        }

        if (items.Count > 0)
            items.Add(new Separator());
        bool selected = !Editor.TextArea.Selection.IsEmpty;
        items.Add(
            Item("Cut", new RelayCommand(() => Editor.Cut()), null, "Ctrl+X", enabled: selected)
        );
        items.Add(
            Item("Copy", new RelayCommand(() => Editor.Copy()), null, "Ctrl+C", enabled: selected)
        );
        items.Add(Item("Paste", new RelayCommand(() => Editor.Paste()), null, "Ctrl+V"));

        if (script)
        {
            items.Add(new Separator());
            items.Add(
                Item("Toggle comment", new RelayCommand(ToggleComment), null, "Ctrl+OemQuestion")
            );
            items.Add(Item("Format document", ViewModel.FormatDocumentCommand, null));
            items.Add(
                Item(
                    ViewModel.SelectedDocument!.HasBreakpoint(line)
                        ? "Remove breakpoint"
                        : "Add breakpoint",
                    ViewModel.ToggleBreakpointCommand,
                    null,
                    "F9"
                )
            );
        }

        return new ContextMenu { ItemsSource = items };
    }
}
