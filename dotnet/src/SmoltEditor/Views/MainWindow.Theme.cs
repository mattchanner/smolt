using Avalonia;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using SmoltEditor.Editor;
using SmoltEditor.Theming;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Views;

/// <summary>The colour theme and code font, and the Preferences dialog that chooses them.</summary>
public partial class MainWindow
{
    private static readonly FilePickerFileType ThemeFiles = new("VS Code and TextMate themes")
    {
        Patterns = ["*.json", "*.tmTheme"],
    };

    /// <summary>
    /// The rules that colour the selected file: Smolt for scripts (saved or not), Markdown or
    /// HTML by extension, and none for other files, which are shown as plain text.
    /// </summary>
    internal ThemedHighlighting? SelectedHighlighting() =>
        ViewModel.SelectedIsScript
            ? ThemedHighlighting.Smolt
            : ThemedHighlighting.ForExtension(
                Path.GetExtension(ViewModel.SelectedDocument?.FilePath)
            );

    /// <summary>Colours the window and the script from the view model's theme, and sets the code font.</summary>
    private void ApplyTheme()
    {
        ThemePalette palette = ViewModel.Palette;
        if (Application.Current is { } app)
        {
            ThemeApplier.Apply(app, palette);
            ThemeApplier.ApplyCodeFont(app, ViewModel.CodeFontFamily);
        }

        Editor.SyntaxHighlighting = SelectedHighlighting()?.For(palette);
        TextView view = Editor.TextArea.TextView;
        view.CurrentLineBackground = new SolidColorBrush(palette.CurrentLine);
        Editor.TextArea.SelectionBrush = new SolidColorBrush(palette.Selection);
        Editor.TextArea.SelectionForeground = null;
        Editor.TextArea.Caret.CaretBrush = new SolidColorBrush(palette.Caret);
        SearchPanel.SetSearchResultsBrush(new SolidColorBrush(palette.FindMatch));

        Editor.SetValue(
            FoldingMargin.FoldingMarkerBrushProperty,
            new SolidColorBrush(palette.Faint)
        );
        Editor.SetValue(
            FoldingMargin.FoldingMarkerBackgroundBrushProperty,
            new SolidColorBrush(palette.Ground)
        );
        Editor.SetValue(
            FoldingMargin.SelectedFoldingMarkerBrushProperty,
            new SolidColorBrush(palette.Accent)
        );
        Editor.SetValue(
            FoldingMargin.SelectedFoldingMarkerBackgroundBrushProperty,
            new SolidColorBrush(ThemePalette.Opaque(palette.CurrentLine, palette.Ground))
        );

        bracketRenderer.Fill = new SolidColorBrush(palette.BracketFill);
        bracketRenderer.Outline = new Pen(new SolidColorBrush(palette.BracketBorder), 1);
        diagnosticRenderer.ErrorPen = new Pen(new SolidColorBrush(palette.Error), 1.4);
        diagnosticRenderer.WarningPen = new Pen(new SolidColorBrush(palette.Warning), 1.4);
        breakpointMargin.BreakpointBrush = new SolidColorBrush(palette.Breakpoint);
        breakpointMargin.ArrowBrush = new SolidColorBrush(palette.PausedArrow);
        pausedLineRenderer.Shade = new SolidColorBrush(palette.PausedLine);

        breakpointMargin.InvalidateVisual();
        view.Redraw();
    }

    public async Task<bool> ShowPreferencesAsync(PreferencesViewModel preferences) =>
        await new PreferencesDialog(preferences).ShowDialog<bool>(this);

    public async Task<string?> PickThemeFileAsync()
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = "Import theme",
                AllowMultiple = false,
                FileTypeFilter = [ThemeFiles, FilePickerFileTypes.All],
            }
        );

        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }
}
