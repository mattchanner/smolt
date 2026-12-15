using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Smolt;
using Smolt.Tooling;
using SmoltEditor.Editor;
using SmoltEditor.Services;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Views;

public partial class MainWindow : Window, IDialogService
{
    private static readonly FilePickerFileType SmoltScripts = new("Smolt scripts")
    {
        Patterns = ["*.smolt"],
    };

    // Opening also accepts scripts from before the rename.
    private static readonly FilePickerFileType AnyScripts = new("Smolt and Lox scripts")
    {
        Patterns = ["*.smolt", "*.lox"],
    };

    private readonly DiagnosticRenderer diagnosticRenderer = new();
    private readonly BreakpointMargin breakpointMargin = new();
    private readonly PausedLineRenderer pausedLineRenderer = new();
    private bool closeConfirmed;
    private CompletionWindow? completionWindow;
    private OverloadInsightWindow? signatureWindow;
    private SmoltOverloadProvider? signatureProvider;

    // Required by the XAML loader and previewer; remembers nothing between sessions.
    public MainWindow()
        : this(new MemorySettingsStore()) { }

    public MainWindow(ISettingsStore settings, Theming.ThemeCatalog? themes = null)
    {
        InitializeComponent();

        ViewModel = new MainWindowViewModel(this, settings: settings, themes: themes);
        DataContext = ViewModel;

        ConfigureEditor();
        ConfigureEditing();
        ApplyTheme();
        ConfigureCommands();
        ConfigureRepl();
        RestoreLayout();
        ApplyPanelVisibility();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        // The restored session may have opened on a plain text file.
        OnViewModelPropertyChanged(
            ViewModel,
            new PropertyChangedEventArgs(nameof(MainWindowViewModel.SelectedIsScript))
        );
        ViewModel.PropertyChanged += OnPanelVisibilityChanged;
        ViewModel.NavigateRequested += NavigateTo;
        ViewModel.Output.CollectionChanged += OnOutputChanged;

        ReferenceList.SelectionChanged += (_, _) =>
            ViewModel.GoToReferenceCommand.Execute(ReferenceList.SelectedItem as ReferenceItem);
        // Only a click or Enter goes to a declaration; the selection also follows the caret.
        ModulesTree.Tapped += (_, e) => GoToModuleEntry(e.Source);
        // A click opens a script; the selection also follows the selected tab.
        FileTree.Tapped += (_, e) => OpenFileEntry(e.Source);
        // A single click already opens or closes a folder, so a double click mustn't toggle it again.
        FileTree.AddHandler(
            DoubleTappedEvent,
            (_, e) => e.Handled = true,
            RoutingStrategies.Tunnel
        );
        FileTree.KeyDown += OnFileTreeKeyDown;
        SyncFolderRows(FileTree);
        FileTree.ContextRequested += OnFileTreeContextRequested;
        ViewModel.RevealFileRequested += RevealFile;
        ModulesTree.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                GoToModuleEntry(ModulesTree.ContainerFromItem(ModulesTree.SelectedItem!));
        };
        ProblemList.SelectionChanged += (_, _) =>
            ViewModel.GoToProblemCommand.Execute(ProblemList.SelectedItem as ProblemItem);
        CopyOutputButton.Click += async (_, _) => await CopyOutputAsync();
    }

    public MainWindowViewModel ViewModel { get; }

    private void ConfigureEditor()
    {
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = IndentSize;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableHyperlinks = false;
        Editor.TextArea.TextView.BackgroundRenderers.Add(diagnosticRenderer);
        Editor.TextArea.TextView.BackgroundRenderers.Add(pausedLineRenderer);

        // Breakpoints sit left of the line numbers, as in most editors.
        Editor.TextArea.LeftMargins.Insert(0, breakpointMargin);
        breakpointMargin.HasBreakpoint = line =>
            ViewModel.SelectedDocument?.HasBreakpoint(line) == true;
        breakpointMargin.LineClicked += line => ViewModel.SelectedDocument?.ToggleBreakpoint(line);
        ViewModel.BreakpointsChanged += breakpointMargin.InvalidateVisual;

        // Breathing room between the line numbers and the code, and a current-line band with no
        // border. The colours come from the theme (ApplyTheme).
        Editor.TextArea.TextView.Margin = new Thickness(14, 0, 0, 0);
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        Editor.TextArea.SelectionCornerRadius = 2;
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            ViewModel.CaretLine = Editor.TextArea.Caret.Line;
            ViewModel.CaretColumn = Editor.TextArea.Caret.Column;
            if (signatureWindow != null)
                UpdateSignatureHelp();
        };
        Opened += (_, _) => Editor.Focus();

        ConfigureCompletion();
        ConfigureHover();
        ConfigureNavigation();

        // Ctrl+mouse wheel zooms, as in browsers and most editors.
        Editor.AddHandler(
            PointerWheelChangedEvent,
            (_, e) => ZoomWithWheel(e),
            RoutingStrategies.Tunnel
        );
    }

    // ---- Completion ----

    /// <summary>The open completion list, if any.</summary>
    internal CompletionWindow? ActiveCompletionWindow => completionWindow;

    private void ConfigureCompletion()
    {
        Editor.TextArea.TextEntering += OnTextEntering;
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (e.Key == Key.Space && e.KeyModifiers.HasFlag(KeyModifiers.Control))
                {
                    ShowCompletion();
                    e.Handled = true;
                }
            },
            RoutingStrategies.Tunnel
        );
    }

    private static bool IsIdentifierChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text))
            return;

        AfterTextEntered(e);

        if (e.Text.Contains('(') || e.Text.Contains(','))
            UpdateSignatureHelp();

        if (completionWindow != null)
            return;

        char typed = e.Text[^1];
        if (typed == '.')
        {
            ShowCompletion();
            return;
        }

        // Open when a new word starts, not on every letter of one already being typed.
        // (Input is usually one character, but pasted or IME text can be longer.)
        int inputStart = Editor.TextArea.Caret.Offset - e.Text.Length;
        bool startsWord =
            (char.IsAsciiLetter(e.Text[0]) || e.Text[0] == '_')
            && e.Text.All(IsIdentifierChar)
            && (inputStart < 1 || !IsIdentifierChar(Editor.Document.GetCharAt(inputStart - 1)));
        if (startsWord)
            ShowCompletion();
    }

    private void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (completionWindow == null && TryStepOver(e))
            return;

        if (completionWindow == null || string.IsNullOrEmpty(e.Text) || IsIdentifierChar(e.Text[0]))
            return;

        // Punctuation that usually follows a name accepts the selection; anything else dismisses the list.
        if (e.Text[0] is '(' or '.' or ';' or ',' or ')')
            completionWindow.CompletionList.RequestInsertion(e);
        else
            completionWindow.Close();
    }

    internal void ShowCompletion()
    {
        TextArea textArea = Editor.TextArea;
        CompletionResult result = ViewModel.GetCompletions(
            textArea.Caret.Line,
            textArea.Caret.Column
        );
        if (result.Items.Count == 0)
            return;

        completionWindow?.Close();

        DocumentLine line = Editor.Document.GetLineByNumber(textArea.Caret.Line);
        CompletionWindow window = new(textArea)
        {
            StartOffset = line.Offset + result.ReplaceStartColumn - 1,
            CloseWhenCaretAtBeginning =
                !result.IsMemberCompletion && result.ReplaceStartColumn < textArea.Caret.Column,
            MinWidth = 280,
        };
        foreach (CompletionItem item in result.Items)
            window.CompletionList.CompletionData.Add(
                new SmoltCompletionData(item, ViewModel.Palette)
            );
        window.Closed += (_, _) =>
        {
            if (completionWindow == window)
                completionWindow = null;
        };

        completionWindow = window;
        window.Show();

        // Filter by whatever of the word is already typed. The list only exists after the
        // popup's first layout pass, so do it once that has happened.
        string typed = Editor.Document.GetText(
            window.StartOffset,
            textArea.Caret.Offset - window.StartOffset
        );
        if (typed.Length > 0)
            Dispatcher.UIThread.Post(
                () => window.CompletionList.SelectItem(typed),
                DispatcherPriority.Loaded
            );
    }

    // ---- Signature help ----

    /// <summary>The signature help on show, if any.</summary>
    internal SmoltOverloadProvider? ActiveSignatureProvider =>
        signatureWindow == null ? null : signatureProvider;

    /// <summary>Shows, refreshes or closes signature help for the call around the caret.</summary>
    private void UpdateSignatureHelp()
    {
        TextArea textArea = Editor.TextArea;
        Smolt.Tooling.SignatureHelp? help = ViewModel.GetSignatureHelp(
            textArea.Caret.Line,
            textArea.Caret.Column
        );
        if (help == null)
        {
            signatureWindow?.Close();
            return;
        }

        if (signatureWindow != null && signatureProvider != null)
        {
            signatureProvider.Update(help);
            return;
        }

        signatureProvider = new SmoltOverloadProvider(
            help,
            (FontFamily)this.FindResource("CodeFont")!,
            (IBrush)this.FindResource("AccentBrush")!,
            (IBrush)this.FindResource("MutedBrush")!
        );

        // Closing is managed here, as the caret moves, rather than by the window's own offset range.
        OverloadInsightWindow window = new(textArea)
        {
            Provider = signatureProvider,
            CloseAutomatically = false,
        };
        window.Closed += (_, _) =>
        {
            if (signatureWindow == window)
                signatureWindow = null;
        };

        signatureWindow = window;
        window.Show();
    }

    // ---- Hover ----

    private void ConfigureHover()
    {
        TextView textView = Editor.TextArea.TextView;
        textView.PointerHover += (_, e) =>
        {
            TextViewPosition? position = textView.GetPositionFloor(
                e.GetPosition(textView) + textView.ScrollOffset
            );
            Control? content =
                position == null
                    ? null
                    : HoverContentAt(position.Value.Line, position.Value.Column);
            if (content == null)
                return;

            ToolTip.SetTip(textView, content);
            ToolTip.SetIsOpen(textView, true);
            e.Handled = true;
        };
        textView.PointerHoverStopped += (_, _) => ToolTip.SetIsOpen(textView, false);
    }

    /// <summary>
    /// What hovering a position shows: while paused, the value of a variable there; otherwise
    /// what the name is and its documentation. Null when there is nothing to show.
    /// </summary>
    internal Control? HoverContentAt(int line, int column)
    {
        if (ViewModel.DebugValueAt(line, column) is { } value)
            return ValueContent(value);

        return ViewModel.GetHover(line, column) is { } info ? HoverContent(info) : null;
    }

    /// <summary>The most fields or items a value tooltip lists; the Variables panel shows the rest.</summary>
    internal const int MaxHoverChildren = 12;

    private Control ValueContent(VariableNode value)
    {
        FontFamily code = (FontFamily)this.FindResource("CodeFont")!;
        IBrush muted = (IBrush)this.FindResource("MutedBrush")!;

        StackPanel panel = new() { Spacing = 2, MaxWidth = 460 };
        panel.Children.Add(
            new TextBlock
            {
                Text = $"{value.Name} = {value.Value}",
                FontFamily = code,
                TextWrapping = TextWrapping.Wrap,
            }
        );
        if (value.Type != value.Value)
            panel.Children.Add(new TextBlock { Text = value.Type, Foreground = muted });

        if (value.Children.Count > 0)
        {
            StackPanel children = new() { Spacing = 1, Margin = new Thickness(10, 4, 0, 0) };
            foreach (VariableNode child in value.Children.Take(MaxHoverChildren))
            {
                children.Children.Add(
                    new TextBlock
                    {
                        Text = $"{child.Name} = {child.Value}",
                        FontFamily = code,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
            }

            if (value.Children.Count > MaxHoverChildren)
            {
                children.Children.Add(
                    new TextBlock
                    {
                        Text = $"and {value.Children.Count - MaxHoverChildren} more in Variables",
                        Foreground = muted,
                    }
                );
            }

            panel.Children.Add(children);
        }

        return panel;
    }

    private Control HoverContent(HoverInfo info)
    {
        StackPanel panel = new() { Spacing = 4, MaxWidth = 460 };
        panel.Children.Add(
            new TextBlock
            {
                Text = info.Title,
                FontFamily = (FontFamily)this.FindResource("CodeFont")!,
                TextWrapping = TextWrapping.Wrap,
            }
        );

        if (info.Documentation != null)
        {
            panel.Children.Add(
                new TextBlock
                {
                    Text = info.Documentation,
                    Foreground = (IBrush)this.FindResource("MutedBrush")!,
                    TextWrapping = TextWrapping.Wrap,
                }
            );
        }

        return panel;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.EditorDiagnostics):
                diagnosticRenderer.Diagnostics = ViewModel.EditorDiagnostics;
                Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
                break;
            case nameof(MainWindowViewModel.DebugLine):
                breakpointMargin.PausedLine = ViewModel.DebugLine;
                pausedLineRenderer.Line = ViewModel.DebugLine;
                Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
                break;
            case nameof(MainWindowViewModel.SelectedIsScript):
                Editor.SyntaxHighlighting = SelectedHighlighting()?.For(ViewModel.Palette);
                breakpointMargin.IsVisible = ViewModel.SelectedIsScript;
                break;
            case nameof(MainWindowViewModel.WindowTitle):
                // Saving under another name can change which rules colour the file.
                Editor.SyntaxHighlighting = SelectedHighlighting()?.For(ViewModel.Palette);
                break;
            case nameof(MainWindowViewModel.SelectedDocument):
                breakpointMargin.InvalidateVisual();
                Editor.Focus();
                BringSelectedTabIntoView();
                break;
            case nameof(MainWindowViewModel.Palette):
            case nameof(MainWindowViewModel.CodeFontFamily):
                ApplyTheme();
                break;
            case nameof(MainWindowViewModel.FoldingRanges):
                UpdateFoldings();
                break;
            case nameof(MainWindowViewModel.SelectedPanel)
                when ViewModel.SelectedPanel == MainWindowViewModel.ReplPanel:
                FocusRepl();
                break;
            case nameof(MainWindowViewModel.IsWaitingForInput):
                // Put the caret in the input box when a script asks, and back in the script after.
                Dispatcher.UIThread.Post(() =>
                {
                    if (ViewModel.IsWaitingForInput)
                        InputBox.Focus();
                    else if (InputBox.IsFocused)
                        Editor.TextArea.Focus();
                });
                break;
        }
    }

    private void OpenFileEntry(object? source)
    {
        // Clicking a folder's arrow opens it already; only a click on the row itself counts.
        if (
            source is not Visual visual
            || visual.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>(
                includeSelf: true
            ) != null
        )
            return;

        if (
            visual.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext is FileNode node
        )
            ViewModel.OpenFileNodeCommand.Execute(node);
    }

    private void GoToModuleEntry(object? source)
    {
        if (
            source is Visual visual
            && visual.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext
                is ModuleEntry entry
        )
        {
            ViewModel.GoToModuleEntryCommand.Execute(entry);
            Editor.TextArea.Focus();
        }
    }

    private void NavigateTo(int line, int column)
    {
        Editor.TextArea.Caret.Line = line;
        Editor.TextArea.Caret.Column = column;
        Editor.ScrollTo(line, column);
        Editor.TextArea.Caret.BringCaretToView();
        Editor.Focus();
    }

    private void OnOutputChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (ViewModel.Output.Count > 0)
            OutputList.ScrollIntoView(ViewModel.Output.Count - 1);
    }

    private async Task CopyOutputAsync()
    {
        IClipboard? clipboard = Clipboard;
        if (clipboard == null)
            return;

        // The button sits over every tab; it copies the REPL's lines when that tab is showing.
        var lines =
            ViewModel.SelectedPanel == MainWindowViewModel.ReplPanel
                ? ViewModel.ReplLines
                : ViewModel.Output;
        string text = string.Join(System.Environment.NewLine, lines.Select(l => l.Text));
        await clipboard.SetTextAsync(text);
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (closeConfirmed)
            return;

        e.Cancel = true;
        if (await ViewModel.ConfirmExitAsync())
        {
            ViewModel.RememberSession(CurrentLayout());
            closeConfirmed = true;
            Close();
        }
    }

    // ---- IDialogService ----

    public async Task<string?> PickFileToOpenAsync()
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = "Open script",
                AllowMultiple = false,
                FileTypeFilter = [AnyScripts, FilePickerFileTypes.All],
            }
        );

        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync()
    {
        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Open folder", AllowMultiple = false }
        );

        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public async Task<string?> PickFileToSaveAsync(string suggestedName)
    {
        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = "Save script",
                SuggestedFileName = suggestedName,
                DefaultExtension = "smolt",
                FileTypeChoices = [SmoltScripts],
            }
        );

        return file?.TryGetLocalPath();
    }

    public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(string documentName) =>
        new UnsavedChangesDialog(documentName).ShowDialog<UnsavedChangesChoice>(this);

    public Task<string?> PromptAsync(string title, string message, string defaultValue) =>
        new PromptDialog(title, message, defaultValue, title).ShowDialog<string?>(this);
}
