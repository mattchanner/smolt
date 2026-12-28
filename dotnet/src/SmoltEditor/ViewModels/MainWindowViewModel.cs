using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Smolt;
using Smolt.Tooling;
using SmoltEditor.Services;
using SmoltEditor.Theming;

namespace SmoltEditor.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public const int MaxOutputLines = 5000;
    public const int OutputPanel = 0,
        ProblemsPanel = 1,
        ReferencesPanel = 2,
        CallStackPanel = 3,
        ReplPanel = 4;
    public const int MaxRecentFiles = 10;
    public const double DefaultFontSize = EditorSettings.DefaultFontSize,
        MinFontSize = 8,
        MaxFontSize = 40;
    private static readonly TimeSpan AnalysisDelay = TimeSpan.FromMilliseconds(300);

    private readonly IDialogService dialogs;
    private readonly ISettingsStore settings;
    private EditorSettings savedSettings;
    private bool checkingExternalChanges;
    private readonly DispatcherTimer analysisTimer;
    private readonly DispatcherTimer outputTimer;
    private int untitledCounter;

    private CancellationTokenSource? runCancellation;
    private BufferedTextWriter? runOutput;
    private BufferedTextWriter? runErrors;

    // Runtime errors from the last run, kept while the document is unchanged.
    private DocumentViewModel? runtimeDocument;
    private int runtimeDocumentVersion;
    private IReadOnlyList<Diagnostic> runtimeDiagnostics = [];
    private IReadOnlyList<Diagnostic> staticDiagnostics = [];

    // Language service for the selected document, and the document version it describes.
    private LanguageService? language;

    // Analyses of the files scripts import, shared by every analysis so each file is read and
    // analysed again only when it changes. An open tab's text wins over the file on disk. A script
    // below a smolt-host.json gets that host's built-ins and import policy.
    private readonly HostDescriptions hosts;
    private DocumentViewModel? languageDocument;
    private int languageVersion = -1;

    public MainWindowViewModel(
        IDialogService dialogs,
        bool openWelcome = true,
        ISettingsStore? settings = null,
        ThemeCatalog? themes = null
    )
    {
        this.dialogs = dialogs;
        this.settings = settings ?? new MemorySettingsStore();
        Themes = themes ?? new ThemeCatalog(null);
        hosts = new HostDescriptions(ReadImportedFile);

        EditorSettings saved = savedSettings = this.settings.Load();
        baseFontSize = Math.Clamp(saved.FontSize, MinFontSize, MaxFontSize);
        editorFontSize = Math.Clamp(saved.EditorFontSize, MinFontSize, MaxFontSize);
        codeFontFamily = string.IsNullOrWhiteSpace(saved.FontFamily) ? null : saved.FontFamily;
        themeId = saved.Theme ?? ThemeCatalog.DefaultId;
        palette = new ThemePalette(Themes.Load(themeId));
        showSidePanel = saved.ShowSidePanel;
        showModules = saved.ShowModules;
        modules = BuiltinModuleEntries();
        showFiles = saved.ShowFiles;
        showVariables = saved.ShowVariables;
        showOutput = saved.ShowOutput;
        formatOnSave = saved.FormatOnSave;
        foreach (string path in saved.RecentFiles.Take(MaxRecentFiles))
            RecentFiles.Add(new RecentFile(path));

        analysisTimer = new DispatcherTimer { Interval = AnalysisDelay };
        analysisTimer.Tick += async (_, _) =>
        {
            analysisTimer.Stop();
            await AnalyzeAsync();
        };

        outputTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        outputTimer.Tick += (_, _) => DrainOutput(final: false);

        if (saved.FilesFolder != null && Directory.Exists(saved.FilesFolder))
            _ = ShowFolderAsync(saved.FilesFolder, reveal: false);

        if (RestoreSession(saved))
            return;

        if (openWelcome)
            AddDocument(new DocumentViewModel(LoadWelcomeScript(), null, "welcome.smolt"));
        else
            NewDocument();
    }

    public ObservableCollection<DocumentViewModel> Documents { get; } = [];

    public BatchCollection<OutputLine> Output { get; } = [];

    public BatchCollection<ProblemItem> Problems { get; } = [];

    public BatchCollection<ReferenceItem> References { get; } = [];

    /// <summary>Scripts opened or saved recently, most recent first.</summary>
    public ObservableCollection<RecentFile> RecentFiles { get; } = [];

    /// <summary>The script editor's font size, changed by zooming.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomed), nameof(ZoomText))]
    private double editorFontSize;

    public bool IsZoomed => EditorFontSize != BaseFontSize;

    /// <summary>Whether the left side, holding Files and Modules, is shown (Ctrl+B).</summary>
    [ObservableProperty]
    private bool showSidePanel;

    /// <summary>Whether the Modules is shown in the left side, under Files.</summary>
    [ObservableProperty]
    private bool showModules;

    /// <summary>Whether the Variables panel is shown (Ctrl+Alt+B).</summary>
    [ObservableProperty]
    private bool showVariables;

    /// <summary>Whether the bottom panel with Output, Problems and References is shown (Ctrl+J).</summary>
    [ObservableProperty]
    private bool showOutput;

    partial void OnShowSidePanelChanged(bool value)
    {
        // Bringing back an empty side would show nothing, so it brings back both of its panels.
        if (value && !ShowFiles && !ShowModules)
        {
            ShowFiles = true;
            ShowModules = true;
        }

        SaveSettings();
    }

    partial void OnShowModulesChanged(bool value)
    {
        OnSidePanelPartChanged(value);
        SaveSettings();
    }

    /// <summary>Showing Files or the Modules brings back the side they are in; hiding the last one hides the side.</summary>
    private void OnSidePanelPartChanged(bool shown)
    {
        if (shown)
            ShowSidePanel = true;
        else if (!ShowFiles && !ShowModules)
            ShowSidePanel = false;
    }

    partial void OnShowVariablesChanged(bool value) => SaveSettings();

    partial void OnShowOutputChanged(bool value) => SaveSettings();

    [RelayCommand]
    private void ToggleModules() => ShowModules = !ShowModules;

    /// <summary>Hides or shows the whole left side, keeping which of Files and Modules it holds.</summary>
    [RelayCommand]
    private void ToggleSidePanel() => ShowSidePanel = !ShowSidePanel;

    [RelayCommand]
    private void ToggleVariables() => ShowVariables = !ShowVariables;

    [RelayCommand]
    private void ToggleOutput() => ShowOutput = !ShowOutput;

    /// <summary>Selects a tab of the bottom panel, showing the panel if it was hidden.</summary>
    private void RevealPanel(int panel)
    {
        SelectedPanel = panel;
        ShowOutput = true;
    }

    /// <summary>Opens the Problems tab; the status bar's problem count does this.</summary>
    [RelayCommand]
    private void ShowProblems() => RevealPanel(ProblemsPanel);

    public string ZoomText => $"{Math.Round(EditorFontSize / BaseFontSize * 100)}%";

    /// <summary>Foldable regions of the selected document, from the last analysis.</summary>
    [ObservableProperty]
    private IReadOnlyList<FoldingRange> foldingRanges = [];

    /// <summary>The window layout saved last time, if any.</summary>
    public WindowLayout? SavedLayout => savedSettings.Layout;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle), nameof(SelectedIsScript))]
    [NotifyCanExecuteChangedFor(
        nameof(RunCommand),
        nameof(SaveCommand),
        nameof(SaveAsCommand),
        nameof(FormatDocumentCommand)
    )]
    private DocumentViewModel? selectedDocument;

    /// <summary>
    /// The Modules panel: the selected script's declarations, the modules it imports, and the
    /// built-in modules and functions. Only the built-ins when the selected file isn't a script.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<ModuleEntry> modules = [];

    /// <summary>Which entries of the Modules panel are open, by <see cref="ModuleItem.Key"/>.</summary>
    private readonly Dictionary<string, bool> moduleExpansion = [];

    /// <summary>The script's own declarations in the Modules panel.</summary>
    internal IReadOnlyList<ModuleEntry> ScriptEntries =>
        Modules.FirstOrDefault(m => m.Kind == ModuleItemKind.Script)?.Children ?? [];

    private IReadOnlyList<ModuleEntry> BuiltinModuleEntries() =>
        ModuleEntry.From([LanguageService.BuiltinModules], moduleExpansion);

    /// <summary>The script's own entry the caret is in, if any.</summary>
    [ObservableProperty]
    private ModuleEntry? currentModuleEntry;

    /// <summary>The global variables of the last run, as they were when it ended.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VariablesPlaceholder))]
    private IReadOnlyList<VariableNode> variables = [];

    /// <summary>When the variables were captured, e.g. "After running a.smolt".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VariablesPlaceholder))]
    private string variablesNote = "";

    /// <summary>What the Variables panel says when it has nothing to show.</summary>
    public string VariablesPlaceholder =>
        VariablesNote.Length == 0
            ? "Run the script to see its global variables here, including after an error."
            : "The script has no global variables.";

    /// <summary>Diagnostics to underline in the editor for the selected document.</summary>
    [ObservableProperty]
    private IReadOnlyList<Diagnostic> editorDiagnostics = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand), nameof(PauseCommand))]
    private bool isRunning;

    [ObservableProperty]
    private string status = "Ready";

    /// <summary>True while a running script waits in input() for a line.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitInputCommand))]
    private bool isWaitingForInput;

    /// <summary>The prompt the script printed before asking, shown next to the input box.</summary>
    [ObservableProperty]
    private string inputPrompt = "";

    [ObservableProperty]
    private string inputText = "";

    private TaskCompletionSource<string?>? pendingInput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CaretText))]
    private int caretLine = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CaretText))]
    private int caretColumn = 1;

    /// <summary>What the name or keyword at the caret is, e.g. "fun fib(n)"; empty when nothing.</summary>
    [ObservableProperty]
    private string caretSymbol = "";

    /// <summary><see cref="OutputPanel"/>, <see cref="ProblemsPanel"/>, <see cref="ReferencesPanel"/>, <see cref="CallStackPanel"/> or <see cref="ReplPanel"/>.</summary>
    [ObservableProperty]
    private int selectedPanel;

    public string CaretText => $"Ln {CaretLine}, Col {CaretColumn}";

    public string ReferencesHeader =>
        References.Count == 0 ? "References" : $"References ({References.Count})";

    public string ProblemsHeader =>
        Problems.Count == 0 ? "Problems" : $"Problems ({Problems.Count})";

    /// <summary>Whether any problem is an error; the status bar's count is then in the error colour.</summary>
    public bool HasErrors => Problems.Any(p => !p.IsWarning);

    /// <summary>Whether there are problems and all of them are warnings; the count is then in the warning colour.</summary>
    public bool HasOnlyWarnings => Problems.Count > 0 && !HasErrors;

    /// <summary>False when the selected document is plain text rather than a script.</summary>
    public bool SelectedIsScript => SelectedDocument?.IsScript != false;

    public string WindowTitle =>
        SelectedDocument == null ? "Smolt Editor" : $"{SelectedDocument.FileName} - Smolt Editor";

    /// <summary>Raised to move the editor caret to a 1-based line and column.</summary>
    public event Action<int, int>? NavigateRequested;

    private static string LoadWelcomeScript()
    {
        using Stream stream = Assembly
            .GetExecutingAssembly()
            .GetManifestResourceStream("SmoltEditor.Assets.welcome.smolt")!;
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    // ---- Documents ----

    private void AddDocument(DocumentViewModel document)
    {
        document.TextChanged += (_, _) =>
        {
            if (document == SelectedDocument)
                ScheduleAnalysis();
        };
        document.PropertyChanged += (_, e) =>
        {
            if (
                document == SelectedDocument
                && e.PropertyName == nameof(DocumentViewModel.FileName)
            )
            {
                OnPropertyChanged(nameof(WindowTitle));
                UpdateCurrentFile();
            }

            // Saving under another extension turns a script into plain text, or back.
            if (
                document == SelectedDocument
                && e.PropertyName == nameof(DocumentViewModel.IsScript)
            )
            {
                OnPropertyChanged(nameof(SelectedIsScript));
                RunCommand.NotifyCanExecuteChanged();
                _ = AnalyzeAsync();
            }
        };

        WatchBreakpoints(document);

        Documents.Add(document);
        SelectedDocument = document;
    }

    partial void OnSelectedDocumentChanged(DocumentViewModel? value)
    {
        staticDiagnostics = [];
        Modules = BuiltinModuleEntries();
        CurrentModuleEntry = null;
        UpdateProblems();
        UpdateDebugLine();
        UpdateCurrentFile();
        _ = AnalyzeAsync();
    }

    [RelayCommand]
    private void NewDocument()
    {
        untitledCounter++;
        AddDocument(new DocumentViewModel("", null, $"untitled-{untitledCounter}.smolt"));
    }

    [RelayCommand]
    private async Task OpenAsync()
    {
        string? path = await dialogs.PickFileToOpenAsync();
        if (path == null)
            return;

        await OpenFileAsync(path);
    }

    public async Task OpenFileAsync(string path)
    {
        DocumentViewModel? existing = Documents.FirstOrDefault(d =>
            string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase)
        );
        if (existing != null)
        {
            SelectedDocument = existing;
            AddRecentFile(existing.FilePath!);
            return;
        }

        try
        {
            string text = await File.ReadAllTextAsync(path);
            // A NUL character means an image, program or other binary file, which would only show as noise.
            if (text.Contains('\0'))
            {
                Status = $"{Path.GetFileName(path)} isn't a text file, so it can't be opened here";
                return;
            }

            DocumentViewModel document = new(text, path, Path.GetFileName(path));
            document.MarkSaved(path);

            // A blank untitled script that was never touched is just a placeholder: replace it.
            DocumentViewModel? placeholder = Documents
                is [{ FilePath: null, IsDirty: false, Text.Length: 0 } only]
                ? only
                : null;
            AddDocument(document);
            if (placeholder != null)
                Documents.Remove(placeholder);

            AddRecentFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't open {Path.GetFileName(path)}: {e.Message}";
        }
    }

    private bool HasDocument => SelectedDocument != null;

    [RelayCommand(CanExecute = nameof(HasDocument))]
    private Task<bool> SaveAsync() => SaveDocumentAsync(SelectedDocument!, forceChoosePath: false);

    [RelayCommand(CanExecute = nameof(HasDocument))]
    private Task<bool> SaveAsAsync() => SaveDocumentAsync(SelectedDocument!, forceChoosePath: true);

    private async Task<bool> SaveDocumentAsync(DocumentViewModel document, bool forceChoosePath)
    {
        string? path = document.FilePath;
        if (path == null || forceChoosePath)
        {
            path = await dialogs.PickFileToSaveAsync(document.FileName);
            if (path == null)
                return false;
        }

        // A script with syntax errors is saved as it is.
        if (FormatOnSave && document.IsScript)
            Format(document);

        try
        {
            await File.WriteAllTextAsync(path, document.Text);
            document.MarkSaved(path);
            AddRecentFile(path);
            Status = $"Saved {document.FileName}";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't save {Path.GetFileName(path)}: {e.Message}";
            return false;
        }
    }

    [RelayCommand]
    private async Task CloseDocumentAsync(DocumentViewModel? document)
    {
        document ??= SelectedDocument;
        if (document == null)
            return;

        if (!await ConfirmCloseAsync(document))
            return;

        // The tab strip picks another tab as soon as the selected one goes, so remember it first.
        bool wasSelected = SelectedDocument == document;
        int index = Documents.IndexOf(document);
        Documents.Remove(document);

        if (Documents.Count == 0)
            NewDocument();
        else if (wasSelected || SelectedDocument == null)
            SelectedDocument = Documents[Math.Min(index, Documents.Count - 1)];
    }

    /// <summary>Closes every script but one, asking about unsaved changes; stops if one is cancelled.</summary>
    [RelayCommand]
    private async Task CloseOtherDocumentsAsync(DocumentViewModel? keep)
    {
        keep ??= SelectedDocument;
        foreach (DocumentViewModel document in Documents.Where(d => d != keep).ToList())
        {
            if (!await ConfirmCloseAsync(document))
                return;
            Documents.Remove(document);
            if (SelectedDocument == document)
                SelectedDocument = keep;
        }

        SelectedDocument = keep;
    }

    /// <summary>Closes every script, asking about unsaved changes, and leaves one new script.</summary>
    [RelayCommand]
    private async Task CloseAllDocumentsAsync()
    {
        foreach (DocumentViewModel document in Documents.ToList())
        {
            if (!await ConfirmCloseAsync(document))
                return;
            Documents.Remove(document);
            if (SelectedDocument == document)
                SelectedDocument = Documents.FirstOrDefault();
        }

        NewDocument();
    }

    /// <summary>Asks about unsaved changes; returns false if closing should be cancelled.</summary>
    private async Task<bool> ConfirmCloseAsync(DocumentViewModel document)
    {
        if (!document.IsDirty || document.Text.Length == 0 && document.FilePath == null)
            return true;

        return await dialogs.ConfirmUnsavedChangesAsync(document.FileName) switch
        {
            UnsavedChangesChoice.Save => await SaveDocumentAsync(document, forceChoosePath: false),
            UnsavedChangesChoice.Discard => true,
            _ => false,
        };
    }

    /// <summary>Checks every document before the window closes; false cancels closing.</summary>
    public async Task<bool> ConfirmExitAsync()
    {
        foreach (DocumentViewModel document in Documents.ToList())
        {
            if (!await ConfirmCloseAsync(document))
                return false;
        }

        return true;
    }

    // ---- Recent scripts ----

    private void AddRecentFile(string path)
    {
        RecentFile? existing = RecentFiles.FirstOrDefault(r =>
            string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)
        );
        if (existing != null)
            RecentFiles.Remove(existing);

        RecentFiles.Insert(0, new RecentFile(path));
        while (RecentFiles.Count > MaxRecentFiles)
            RecentFiles.RemoveAt(RecentFiles.Count - 1);

        SaveSettings();
    }

    [RelayCommand]
    private async Task OpenRecentAsync(RecentFile? recent)
    {
        if (recent == null)
            return;

        if (!File.Exists(recent.Path))
        {
            RecentFiles.Remove(recent);
            SaveSettings();
            Status = $"{recent.FileName} no longer exists, so it was removed from recent scripts";
            return;
        }

        await OpenFileAsync(recent.Path);
    }

    [RelayCommand]
    private void ClearRecentFiles()
    {
        RecentFiles.Clear();
        SaveSettings();
    }

    // ---- Zoom ----

    [RelayCommand]
    private void ZoomIn() => EditorFontSize = Math.Min(MaxFontSize, EditorFontSize + 1);

    [RelayCommand]
    private void ZoomOut() => EditorFontSize = Math.Max(MinFontSize, EditorFontSize - 1);

    [RelayCommand]
    private void ResetZoom() => EditorFontSize = BaseFontSize;

    partial void OnEditorFontSizeChanged(double value) => SaveSettings();

    private void SaveSettings()
    {
        savedSettings = savedSettings with
        {
            RecentFiles = RecentFiles.Select(r => r.Path).ToList(),
            EditorFontSize = EditorFontSize,
            FontSize = BaseFontSize,
            FontFamily = CodeFontFamily,
            Theme = ThemeId,
            ShowSidePanel = ShowSidePanel,
            ShowModules = ShowModules,
            ShowFiles = ShowFiles,
            FilesFolder = FolderPath,
            ShowVariables = ShowVariables,
            ShowOutput = ShowOutput,
            FormatOnSave = FormatOnSave,
        };
        settings.Save(savedSettings);
    }

    // ---- Session ----

    /// <summary>Reopens the saved scripts that were open last time. False if there were none to open.</summary>
    private bool RestoreSession(EditorSettings saved)
    {
        foreach (string path in saved.OpenFiles.Where(File.Exists))
        {
            try
            {
                DocumentViewModel document = new(
                    File.ReadAllText(path),
                    path,
                    Path.GetFileName(path)
                );
                document.MarkSaved(path);
                AddDocument(document);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Skip a script that can't be read now; the rest of the session still opens.
            }
        }

        if (Documents.Count == 0)
            return false;

        SelectedDocument = Documents.FirstOrDefault(d =>
            string.Equals(d.FilePath, saved.SelectedFile, StringComparison.OrdinalIgnoreCase)
        ) ?? Documents[0];
        return true;
    }

    /// <summary>Records the open scripts and the window layout, to restore next time. Call on exit.</summary>
    public void RememberSession(WindowLayout? layout)
    {
        savedSettings = savedSettings with
        {
            OpenFiles = Documents.Where(d => d.FilePath != null).Select(d => d.FilePath!).ToList(),
            SelectedFile = SelectedDocument?.FilePath,
            Layout = layout ?? savedSettings.Layout,
        };
        SaveSettings();
    }

    // ---- Tabs ----

    [RelayCommand]
    private void NextDocument() => MoveSelection(+1);

    [RelayCommand]
    private void PreviousDocument() => MoveSelection(-1);

    private void MoveSelection(int step)
    {
        if (Documents.Count == 0)
            return;

        int index = SelectedDocument == null ? 0 : Documents.IndexOf(SelectedDocument);
        SelectedDocument = Documents[(index + step + Documents.Count) % Documents.Count];
    }

    // ---- Dropped files and changes on disk ----

    /// <summary>Opens each path that is a file; folders and missing paths are skipped.</summary>
    public async Task OpenFilesAsync(IEnumerable<string> paths)
    {
        foreach (string path in paths.Where(File.Exists))
            await OpenFileAsync(path);
    }

    /// <summary>
    /// Notices scripts changed or deleted outside the editor. Unedited scripts reload; for
    /// edited ones, asks first (once per change). A deleted script is marked unsaved.
    /// </summary>
    public async Task CheckForExternalChangesAsync()
    {
        if (checkingExternalChanges)
            return;

        checkingExternalChanges = true;
        try
        {
            foreach (
                DocumentViewModel document in Documents.Where(d => d.FilePath != null).ToList()
            )
                await CheckForExternalChangeAsync(document, document.FilePath!);
        }
        finally
        {
            checkingExternalChanges = false;
        }
    }

    private async Task CheckForExternalChangeAsync(DocumentViewModel document, string path)
    {
        if (!File.Exists(path))
        {
            if (!document.IsMissingOnDisk)
            {
                document.IsMissingOnDisk = true;
                document.IsDirty = true;
                Status = $"{document.FileName} was deleted outside the editor; save it to keep it";
            }

            return;
        }

        DateTime written = File.GetLastWriteTimeUtc(path);
        if (written == document.DiskWriteTimeUtc || written == document.IgnoredDiskWriteTimeUtc)
            return;

        if (
            document.IsDirty
            && !await dialogs.ConfirmAsync(
                "Script changed on disk",
                $"{document.FileName} has been changed outside the editor. Reload it and lose your unsaved edits?",
                "Reload",
                "Keep my edits"
            )
        )
        {
            document.IgnoredDiskWriteTimeUtc = written;
            return;
        }

        try
        {
            document.Reload(await File.ReadAllTextAsync(path));
            Status = $"Reloaded {document.FileName}, which changed on disk";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't reload {document.FileName}: {e.Message}";
        }
    }

    // ---- Analysis ----

    private void ScheduleAnalysis()
    {
        analysisTimer.Stop();
        analysisTimer.Start();
    }

    /// <summary>Parses and resolves the selected document and refreshes the tree and problems.</summary>
    public async Task AnalyzeAsync()
    {
        DocumentViewModel? document = SelectedDocument;
        if (document == null)
            return;

        if (!document.IsScript)
        {
            // Plain text: nothing to analyse, so nothing to show.
            language = null;
            languageDocument = null;
            staticDiagnostics = [];
            Modules = BuiltinModuleEntries();
            CurrentModuleEntry = null;
            FoldingRanges = [];
            CaretSymbol = "";
            UpdateProblems();
            return;
        }

        int version = document.Version;
        string text = document.Text;

        AnalysisResult result = await Task.Run(() => SmoltLang.Analyze(text));

        // Drop results if the user has moved on.
        if (document != SelectedDocument || version != document.Version)
            return;

        language = new LanguageService(
            text,
            result,
            document.FilePath,
            hosts.For(document.FilePath).Files
        );
        staticDiagnostics =
        [
            .. result.Diagnostics,
            .. language.GetImportDiagnostics(),
            .. language.GetNameDiagnostics(),
        ];
        languageDocument = document;
        languageVersion = version;
        UpdateCaretSymbol();

        // What has been declared so far is still useful while there are syntax errors.
        Modules = ModuleEntry.From(language.GetModules(), moduleExpansion);
        UpdateCurrentModuleEntry();
        FoldingRanges = language.GetFoldingRanges();
        UpdateProblems();
    }

    private void UpdateProblems()
    {
        bool runtimeStillValid =
            runtimeDocument == SelectedDocument
            && runtimeDocument != null
            && runtimeDocumentVersion == runtimeDocument.Version;

        IReadOnlyList<Diagnostic> all = runtimeStillValid
            ? [.. staticDiagnostics, .. runtimeDiagnostics]
            : staticDiagnostics;

        // Fixes come from the analysis of the text the problems were found in.
        LanguageService? current =
            language != null
            && languageDocument == SelectedDocument
            && languageVersion == SelectedDocument?.Version
                ? language
                : null;
        Problems.ReplaceAll(all.Select(d => new ProblemItem(d, current?.GetFixes(d))));
        // Errors in imported files are listed, but only this file's are underlined.
        EditorDiagnostics = all.Where(d => d.File == null).ToList();
        OnPropertyChanged(nameof(ProblemsHeader));
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasOnlyWarnings));
    }

    // ---- Running ----

    private bool CanRun => !IsRunning && SelectedDocument is { IsScript: true };

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        DocumentViewModel document = SelectedDocument!;
        string source = document.Text;
        int version = document.Version;

        runCancellation = new CancellationTokenSource();
        runOutput = new BufferedTextWriter();
        runErrors = new BufferedTextWriter();
        CancellationToken token = runCancellation.Token;

        IsRunning = true;
        Variables = [];
        VariablesNote = "";
        RevealPanel(OutputPanel);
        Status = $"Running {document.FileName}";
        Output.ReplaceAll([new OutputLine($"Running {document.FileName}", OutputKind.Info)]);
        outputTimer.Start();

        // A fresh interpreter per run, so each run starts with clean globals.
        ScriptInput input = new(() => Dispatcher.UIThread.InvokeAsync(RequestInput), token);
        SmoltLang smolt = new(runOutput, runErrors, input)
        {
            BaseDirectory = document.FilePath is { } path ? Path.GetDirectoryName(path) : null,
            Debugger = StartDebugging(document, token),
            // As on the command line: the editor runs the user's own scripts.
            Imports = Smolt.Runtime.ImportPolicy.DotNet,
            Http = ScriptHttp.Unrestricted,
        };
        Stopwatch stopwatch = Stopwatch.StartNew();
        Exception? crash = null;

        try
        {
            // Variables are read on the run's own thread, before anything else can touch them.
            Variables = await Task.Run(() =>
            {
                smolt.Run(source, token);
                return smolt.InspectGlobals();
            });
        }
        catch (Exception e)
        {
            // An interpreter bug rather than a script error: report it, don't take the editor down.
            crash = e;
        }

        stopwatch.Stop();
        outputTimer.Stop();
        EndInput(null);
        EndDebugging();
        DrainOutput(final: true);
        IsRunning = false;

        runtimeDocument = document;
        runtimeDocumentVersion = version;
        runtimeDiagnostics = smolt
            .Diagnostics.Where(d => d.Kind == DiagnosticKind.Runtime || d.File != null)
            .ToList();
        UpdateProblems();

        VariablesNote =
            crash != null ? ""
            : token.IsCancellationRequested ? "When the script was stopped"
            : runtimeDiagnostics.LastOrDefault() is { Line: > 0, File: null } error
                ? $"When the error on line {error.Line} stopped the script"
            : runtimeDiagnostics.LastOrDefault() is { Line: > 0 } imported
                ? $"When the error in {Path.GetFileName(imported.File)} stopped the script"
            : $"After running {document.FileName}";

        string elapsed = FormatElapsed(stopwatch.Elapsed);
        if (crash != null)
        {
            AppendOutput([
                new OutputLine($"The interpreter failed: {crash.Message}", OutputKind.Error),
            ]);
            Status = "The interpreter failed";
        }
        else if (token.IsCancellationRequested)
        {
            Status = $"Stopped after {elapsed}";
            AppendOutput([new OutputLine($"Stopped after {elapsed}", OutputKind.Info)]);
        }
        else if (smolt.Diagnostics.Count(d => !d.IsWarning) is var count and > 0)
        {
            Status = count == 1 ? "Finished with 1 error" : $"Finished with {count} errors";
            AppendOutput([new OutputLine($"Finished with errors in {elapsed}", OutputKind.Info)]);
        }
        else if (smolt.ExitCode is { } code)
        {
            Status = $"Exited with code {code} after {elapsed}";
            AppendOutput([
                new OutputLine($"Exited with code {code} after {elapsed}", OutputKind.Info),
            ]);
        }
        else
        {
            Status = $"Finished in {elapsed}";
            AppendOutput([new OutputLine($"Finished in {elapsed}", OutputKind.Info)]);
        }

        runCancellation.Dispose();
        runCancellation = null;
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        runCancellation?.Cancel();
        EndInput(null);
        Resume(Smolt.Runtime.DebugAction.Stop);
    }

    /// <summary>Called on the UI thread when the script calls input(): shows the input box and waits.</summary>
    private Task<string?> RequestInput()
    {
        if (runOutput == null || runCancellation is not { IsCancellationRequested: false })
            return Task.FromResult<string?>(null);

        // Whole lines go to the output; an unfinished line is the prompt, shown beside the box.
        DrainOutput(final: false);
        InputPrompt = string.Concat(runOutput.DrainLines(includePartial: true));
        InputText = "";
        pendingInput = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        IsWaitingForInput = true;
        RevealPanel(OutputPanel);
        Status = "Waiting for input";
        return pendingInput.Task;
    }

    /// <summary>Sends the typed line to the script, and shows it in the output after its prompt.</summary>
    [RelayCommand(CanExecute = nameof(IsWaitingForInput))]
    private void SubmitInput()
    {
        string line = InputText;
        AppendOutput([new OutputLine(InputPrompt + line, OutputKind.Program)]);
        Status = SelectedDocument is { } document ? $"Running {document.FileName}" : "Running";
        EndInput(line);
    }

    private void EndInput(string? line)
    {
        TaskCompletionSource<string?>? pending = pendingInput;
        pendingInput = null;
        IsWaitingForInput = false;
        InputPrompt = "";
        InputText = "";
        pending?.TrySetResult(line);
    }

    /// <summary>Clears the Output tab, or the REPL's when that tab is showing.</summary>
    [RelayCommand]
    private void ClearOutput()
    {
        if (SelectedPanel == ReplPanel)
            ReplLines.ReplaceAll([]);
        else
            Output.ReplaceAll([]);
    }

    /// <summary>Opens the REPL tab, as View > REPL does.</summary>
    [RelayCommand]
    private void ShowRepl() => RevealPanel(ReplPanel);

    private void DrainOutput(bool final)
    {
        List<OutputLine> lines = [];
        if (runOutput != null)
            lines.AddRange(
                runOutput.DrainLines(final).Select(l => new OutputLine(l, OutputKind.Program))
            );
        if (runErrors != null)
            lines.AddRange(
                runErrors.DrainLines(final).Select(l => new OutputLine(l, OutputKind.Error))
            );

        AppendOutput(lines);
    }

    private void AppendOutput(IReadOnlyCollection<OutputLine> lines) =>
        Output.AddRange(lines, MaxOutputLines);

    private static string FormatElapsed(TimeSpan elapsed) =>
        elapsed.TotalSeconds < 1
            ? $"{elapsed.TotalMilliseconds:0} ms"
            : $"{elapsed.TotalSeconds:0.0} s";

    // ---- Navigation ----

    [RelayCommand]
    private async Task GoToProblem(ProblemItem? problem)
    {
        if (problem is { Diagnostic.Line: > 0 })
            await NavigateAsync(
                problem.Diagnostic.File,
                problem.Diagnostic.Line,
                Math.Max(1, problem.Diagnostic.Column)
            );
    }

    // ---- Quick fixes ----

    /// <summary>The fixes for the problems at a position: those covering it, else those on its line.</summary>
    public IReadOnlyList<CodeFix> FixesAt(int line, int column)
    {
        List<ProblemItem> onLine = Problems
            .Where(p => p.Diagnostic is { File: null } d && d.Line == line && p.HasFixes)
            .ToList();
        List<ProblemItem> covering = onLine
            .Where(p =>
                column >= p.Diagnostic.Column && column <= p.Diagnostic.Column + p.Diagnostic.Length
            )
            .ToList();

        return (covering.Count > 0 ? covering : onLine).SelectMany(p => p.AvailableFixes).ToList();
    }

    /// <summary>Makes a fix's edits to the script, as one step to undo.</summary>
    [RelayCommand]
    private void ApplyFix(CodeFix? fix)
    {
        if (fix == null || SelectedDocument is not { } document)
            return;

        AvaloniaEdit.Document.TextDocument text = document.Document;
        text.BeginUpdate();
        try
        {
            // From the end backwards, so earlier positions stay where they were.
            foreach (
                TextEdit edit in fix
                    .Edits.OrderByDescending(e => e.Line)
                    .ThenByDescending(e => e.Column)
            )
            {
                if (edit.Line > text.LineCount)
                    continue;

                AvaloniaEdit.Document.DocumentLine line = text.GetLineByNumber(edit.Line);
                int offset = line.Offset + Math.Min(edit.Column - 1, line.Length);
                string newLine = AvaloniaEdit.Document.TextUtilities.GetNewLineFromDocument(
                    text,
                    edit.Line
                );
                text.Replace(
                    offset,
                    Math.Min(edit.Length, line.EndOffset - offset),
                    edit.NewText.Replace("\n", newLine)
                );
            }
        }
        finally
        {
            text.EndUpdate();
        }

        Status = fix.Title;
    }

    /// <summary>Goes to a position, opening the imported file it is in first if it has one.</summary>
    private async Task NavigateAsync(string? file, int line, int column)
    {
        if (
            file != null
            && !string.Equals(file, SelectedDocument?.FilePath, StringComparison.OrdinalIgnoreCase)
        )
        {
            await OpenFileAsync(file);
            if (
                !string.Equals(file, SelectedDocument?.FilePath, StringComparison.OrdinalIgnoreCase)
            )
                return;
        }

        NavigateRequested?.Invoke(line, column);
    }

    /// <summary>Goes to the line an error in the output refers to: its own "[line N]" or the one after it.</summary>
    [RelayCommand]
    private void GoToOutputLine(OutputLine? line)
    {
        if (line is not { IsError: true })
            return;

        int? target = line.SourceLine;
        if (target == null)
        {
            int index = Output.IndexOf(line);
            if (
                index >= 0
                && index + 1 < Output.Count
                && Output[index + 1] is { IsError: true, SourceLine: { } next }
            )
                target = next;
        }

        if (target != null)
            NavigateRequested?.Invoke(target.Value, 1);
    }

    /// <summary>Goes to where an entry is declared, in this script or a script it imports; other entries only show their help.</summary>
    [RelayCommand]
    private async Task GoToModuleEntry(ModuleEntry? entry)
    {
        if (entry?.Item.Location is { Line: > 0 } location)
            await NavigateAsync(location.File, location.Line, Math.Max(1, location.Column));
    }

    // ---- Language features ----

    /// <summary>
    /// A language service for the selected document's current text. Reuses the last
    /// analysis when the text hasn't changed; otherwise analyses now (a few milliseconds).
    /// </summary>
    private LanguageService? CurrentLanguage()
    {
        DocumentViewModel? document = SelectedDocument;
        if (document is not { IsScript: true })
            return null;

        if (language == null || languageDocument != document || languageVersion != document.Version)
        {
            language = LanguageService.Create(
                document.Text,
                document.FilePath,
                hosts.For(document.FilePath).Files
            );
            languageDocument = document;
            languageVersion = document.Version;
        }

        return language;
    }

    public CompletionResult GetCompletions(int line, int column) =>
        CurrentLanguage()?.GetCompletions(line, column) ?? CompletionResult.None(column);

    public HoverInfo? GetHover(int line, int column) => CurrentLanguage()?.GetHover(line, column);

    partial void OnCaretLineChanged(int value)
    {
        UpdateCaretSymbol();
        UpdateCurrentModuleEntry();
    }

    private void UpdateCurrentModuleEntry() =>
        CurrentModuleEntry = ModuleEntry.At(Modules, CaretLine);

    partial void OnCaretColumnChanged(int value) => UpdateCaretSymbol();

    /// <summary>
    /// Describes the token at the caret in the status bar, using the last analysis only
    /// (typing doesn't trigger extra analyses; the text refreshes once analysis catches up).
    /// </summary>
    private void UpdateCaretSymbol()
    {
        if (
            language == null
            || languageDocument != SelectedDocument
            || languageVersion != SelectedDocument?.Version
        )
        {
            CaretSymbol = "";
            return;
        }

        // The caret sits between characters: prefer the token after it, then the one before.
        HoverInfo? info = language.GetHover(CaretLine, CaretColumn)
            ?? (CaretColumn > 1 ? language.GetHover(CaretLine, CaretColumn - 1) : null);
        CaretSymbol = info?.Title.Split('\n')[0] ?? "";
    }

    [RelayCommand]
    private async Task GoToDefinition()
    {
        LanguageService? service = CurrentLanguage();
        SourceLocation? location = service?.GetDefinition(CaretLine, CaretColumn)
            ?? (CaretColumn > 1 ? service?.GetDefinition(CaretLine, CaretColumn - 1) : null);

        if (location != null)
            await NavigateAsync(location.File, location.Line, location.Column);
        else
            Status = "No declaration found at the caret";
    }

    /// <summary>
    /// The name at a position of the script, or just before it (a position sits between
    /// characters), for Ctrl+click and the editor's menu; null when there is none.
    /// </summary>
    public string? NameAt(int line, int column) =>
        At(line, column, (s, l, c) =>
            s.TokenAt(l, c) is { Type: Smolt.Parser.TokenType.IDENTIFIER } t ? t.Lexeme : null
        );

    /// <summary>Where the name at a position is declared, or null.</summary>
    public SourceLocation? DefinitionAt(int line, int column) =>
        At(line, column, (s, l, c) => s.GetDefinition(l, c));

    private T? At<T>(int line, int column, Func<LanguageService, int, int, T?> query)
        where T : class
    {
        LanguageService? service = SelectedDocument is { IsScript: true }
            ? CurrentLanguage()
            : null;
        if (service == null)
            return null;

        return query(service, line, column)
            ?? (column > 1 ? query(service, line, column - 1) : null);
    }

    public SignatureHelp? GetSignatureHelp(int line, int column) =>
        CurrentLanguage()?.GetSignatureHelp(line, column);

    /// <summary>Runs a query at the caret, then just before it, since the caret sits between characters.</summary>
    private T? AtCaret<T>(Func<LanguageService, int, int, T?> query)
        where T : class
    {
        LanguageService? service = CurrentLanguage();
        if (service == null)
            return null;

        return query(service, CaretLine, CaretColumn)
            ?? (CaretColumn > 1 ? query(service, CaretLine, CaretColumn - 1) : null);
    }

    [RelayCommand]
    private void FindReferences()
    {
        Smolt.Parser.Token? name = AtCaret(
            (s, l, c) => s.TokenAt(l, c) is { Type: Smolt.Parser.TokenType.IDENTIFIER } t ? t : null
        );
        IReadOnlyList<SourceLocation> locations =
            name == null
                ? []
                : AtCaret(
                    (s, l, c) => s.FindReferences(l, c) is { Count: > 0 } found ? found : null
                ) ?? [];

        string[] textLines = SelectedDocument?.Text.Replace("\r\n", "\n").Split('\n') ?? [];
        References.ReplaceAll(
            locations
                .Select(l => new ReferenceItem(
                    l.Line,
                    l.Column,
                    l.Length,
                    l.File == null && l.Line <= textLines.Length
                        ? textLines[l.Line - 1].Trim()
                        : "",
                    l.File
                ))
                .ToList()
        );
        OnPropertyChanged(nameof(ReferencesHeader));

        if (name == null)
        {
            Status = "Put the caret on a name to find its references";
            return;
        }

        RevealPanel(ReferencesPanel);
        Status =
            locations.Count == 0
                ? $"No references found for '{name.Lexeme}'"
                : $"{locations.Count} reference{(locations.Count == 1 ? "" : "s")} to '{name.Lexeme}'";
    }

    [RelayCommand]
    private async Task GoToReference(ReferenceItem? reference)
    {
        if (reference != null)
            await NavigateAsync(reference.File, reference.Line, reference.Column);
    }

    /// <summary>An imported file's text: from its tab if it's open, so unsaved changes count, else from disk.</summary>
    private string? ReadImportedFile(string path)
    {
        DocumentViewModel? open = Documents.FirstOrDefault(d =>
            string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase)
        );
        if (open != null)
            return open.Text;

        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [RelayCommand]
    private async Task Rename()
    {
        DocumentViewModel? document = SelectedDocument;
        Smolt.Parser.Token? name = AtCaret(
            (s, l, c) => s.TokenAt(l, c) is { Type: Smolt.Parser.TokenType.IDENTIFIER } t ? t : null
        );
        if (document == null || name == null)
        {
            Status = "Put the caret on a name to rename it";
            return;
        }

        int version = document.Version;
        string? newName = (
            await dialogs.PromptAsync("Rename", $"Rename '{name.Lexeme}' to:", name.Lexeme)
        )?.Trim();
        if (newName == null || newName == name.Lexeme)
            return;

        if (document.Version != version)
        {
            Status = "The script changed while renaming; try again";
            return;
        }

        LanguageService service = CurrentLanguage()!;
        RenameResult result = service.Rename(name.Line, name.Column, newName);
        if (result.Error != null)
        {
            Status = result.Error.TrimEnd('.');
            return;
        }

        // Replace from the end so earlier offsets stay valid; one update is one undo step.
        AvaloniaEdit.Document.TextDocument text = document.Document;
        text.BeginUpdate();
        try
        {
            foreach (
                SourceLocation location in result
                    .Locations.OrderByDescending(l => l.Line)
                    .ThenByDescending(l => l.Column)
            )
                text.Replace(
                    text.GetOffset(location.Line, location.Column),
                    location.Length,
                    location.Prefix + newName
                );
        }
        finally
        {
            text.EndUpdate();
        }

        int count = result.Locations.Count;
        Status =
            $"Renamed {count} occurrence{(count == 1 ? "" : "s")} of '{name.Lexeme}' to '{newName}'";
    }
}
