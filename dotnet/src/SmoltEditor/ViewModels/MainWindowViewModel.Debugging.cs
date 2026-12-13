using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Smolt;
using Smolt.Runtime;

namespace SmoltEditor.ViewModels;

// Breakpoints, pausing and stepping. Every run has a debugger attached, so a breakpoint set or
// Pause pressed while a script runs takes effect at once.
public partial class MainWindowViewModel
{
    private Debugger? debugger;
    private DocumentViewModel? runDocument;
    private TaskCompletionSource<DebugAction>? pendingDebug;
    private IReadOnlyList<VariableNode> pausedGlobals = [];
    private bool pausedThisRun;

    /// <summary>True while a running script is paused at a breakpoint or a step.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(
        nameof(ContinueCommand),
        nameof(StepOverCommand),
        nameof(StepIntoCommand),
        nameof(StepOutCommand),
        nameof(PauseCommand)
    )]
    private bool isPaused;

    /// <summary>The calls in progress where the script paused, innermost first.</summary>
    public BatchCollection<CallStackItem> CallStack { get; } = [];

    /// <summary>The call whose variables are shown and whose line is marked.</summary>
    [ObservableProperty]
    private CallStackItem? selectedFrame;

    /// <summary>The line of the selected call, when it is in the selected document.</summary>
    [ObservableProperty]
    private int? debugLine;

    /// <summary>Raised when a breakpoint is added or removed in any document.</summary>
    public event Action? BreakpointsChanged;

    private void WatchBreakpoints(DocumentViewModel document) =>
        document.BreakpointsChanged += (_, _) =>
        {
            SendBreakpoints(document);
            BreakpointsChanged?.Invoke();
        };

    /// <summary>Adds or removes a breakpoint on the caret's line (F9).</summary>
    [RelayCommand]
    private void ToggleBreakpoint() => SelectedDocument?.ToggleBreakpoint(CaretLine);

    /// <summary>F5: runs the script, or carries on when it is paused.</summary>
    [RelayCommand]
    private async Task RunOrContinue()
    {
        if (IsPaused)
            Resume(DebugAction.Continue);
        else if (CanRun)
            await RunAsync();
    }

    [RelayCommand(CanExecute = nameof(IsPaused))]
    private void Continue() => Resume(DebugAction.Continue);

    [RelayCommand(CanExecute = nameof(IsPaused))]
    private void StepOver() => Resume(DebugAction.StepOver);

    [RelayCommand(CanExecute = nameof(IsPaused))]
    private void StepInto() => Resume(DebugAction.StepInto);

    [RelayCommand(CanExecute = nameof(IsPaused))]
    private void StepOut() => Resume(DebugAction.StepOut);

    private bool CanPause => IsRunning && !IsPaused;

    /// <summary>Pauses the running script at the next line it runs.</summary>
    [RelayCommand(CanExecute = nameof(CanPause))]
    private void Pause()
    {
        debugger?.RequestPause();
        Status = "Pausing";
    }

    /// <summary>Makes the debugger for a run of a document, with every open document's breakpoints.</summary>
    private Debugger StartDebugging(DocumentViewModel document, CancellationToken token)
    {
        runDocument = document;
        pausedThisRun = false;
        debugger = new Debugger(pause => WaitWhilePaused(pause, token));
        foreach (DocumentViewModel open in Documents)
            SendBreakpoints(open);
        return debugger;
    }

    private void EndDebugging()
    {
        ClearPause();
        debugger = null;
        runDocument = null;
    }

    /// <summary>
    /// Breakpoints in the script being run are on its own lines; those in other open files apply
    /// when the script imports them.
    /// </summary>
    private void SendBreakpoints(DocumentViewModel document)
    {
        if (debugger == null)
            return;

        IReadOnlyList<int> lines = document.BreakpointLines;
        if (document == runDocument)
            debugger.SetBreakpoints(null, lines);
        else if (document.FilePath != null)
            debugger.SetBreakpoints(document.FilePath, lines);
    }

    /// <summary>Runs on the script's thread: shows the pause, then waits for what to do next.</summary>
    private DebugAction WaitWhilePaused(PauseInfo pause, CancellationToken token)
    {
        try
        {
            return Dispatcher
                .UIThread.InvokeAsync<DebugAction>(() => ShowPause(pause))
                .WaitAsync(token)
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException)
        {
            return DebugAction.Stop;
        }
    }

    private Task<DebugAction> ShowPause(PauseInfo pause)
    {
        if (runCancellation is not { IsCancellationRequested: false })
            return Task.FromResult(DebugAction.Stop);

        DrainOutput(final: false);
        pendingDebug = new TaskCompletionSource<DebugAction>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        pausedGlobals = pause.Globals;
        CallStack.ReplaceAll(
            pause.Frames.Select(f => new CallStackItem(f, FileNameOf(f.File))).ToList()
        );
        IsPaused = true;
        SelectedFrame = CallStack.FirstOrDefault();

        string where =
            $"line {pause.Line}"
            + (pause.File != null ? $" of {Path.GetFileName(pause.File)}" : "");
        Status =
            pause.Reason == "Breakpoint"
                ? $"Paused at the breakpoint on {where}"
                : $"Paused on {where}";

        // The call stack shows the first time a run pauses; after that the tab is the user's choice.
        if (!pausedThisRun)
            RevealPanel(CallStackPanel);
        pausedThisRun = true;
        return pendingDebug.Task;
    }

    partial void OnSelectedFrameChanged(CallStackItem? value)
    {
        if (value == null)
            return;

        StackFrameInfo frame = value.Frame;
        Variables =
            frame.Locals.Count == 0
                ? pausedGlobals
                : [.. frame.Locals, new VariableNode("Globals", "", "", pausedGlobals)];
        VariablesNote = $"Paused in {frame.Name}";
        UpdateDebugLine();
        _ = GoToFrameAsync(frame);
    }

    private async Task GoToFrameAsync(StackFrameInfo frame)
    {
        if (frame.File == null)
        {
            if (runDocument != null && Documents.Contains(runDocument))
                SelectedDocument = runDocument;
            NavigateRequested?.Invoke(frame.Line, 1);
        }
        else
        {
            await NavigateAsync(frame.File, frame.Line, 1);
        }

        UpdateDebugLine();
    }

    private void UpdateDebugLine()
    {
        DebugLine =
            SelectedFrame is { Frame: var frame }
            && SelectedDocument != null
            && DocumentOf(frame.File) == SelectedDocument
                ? frame.Line
                : null;
    }

    /// <summary>
    /// While paused, the value of the variable (or "variable.field") at a position in the
    /// selected document, as the selected stack frame sees it. Null when not paused, when the
    /// name isn't a variable, or when the code there isn't running in that frame, so a local of
    /// a function that hasn't been called shows no stale value.
    /// </summary>
    public VariableNode? DebugValueAt(int line, int column)
    {
        if (
            !IsPaused
            || SelectedFrame is not { Frame: var frame }
            || SelectedDocument == null
            || DocumentOf(frame.File) != SelectedDocument
        )
            return null;

        if (CurrentLanguage()?.ValueReferenceAt(line, column) is not { } reference)
            return null;

        VariableNode? node;
        if (reference.IsGlobal)
        {
            // The globals are those of the file the script paused in.
            StackFrameInfo innermost = CallStack[0].Frame;
            if (DocumentOf(innermost.File) != SelectedDocument)
                return null;
            node = pausedGlobals.FirstOrDefault(v => v.Name == reference.Path[0]);
        }
        else
        {
            bool inFrame = reference.Function?.Span is { } span
                ? span.StartLine <= frame.Line && frame.Line <= span.EndLine
                : frame.IsFile;
            if (!inFrame)
                return null;
            node = frame.Locals.FirstOrDefault(v => v.Name == reference.Path[0]);
        }

        for (int i = 1; node != null && i < reference.Path.Count; i++)
            node = node.Field(reference.Path[i]);

        return node == null ? null : node with { Name = reference.Text };
    }

    private DocumentViewModel? DocumentOf(string? file) =>
        file == null
            ? runDocument
            : Documents.FirstOrDefault(d =>
                string.Equals(d.FilePath, file, StringComparison.OrdinalIgnoreCase)
            );

    private string FileNameOf(string? file) =>
        file != null ? Path.GetFileName(file) : runDocument?.FileName ?? "";

    /// <summary>Lets the paused script go on as asked.</summary>
    private void Resume(DebugAction action)
    {
        TaskCompletionSource<DebugAction>? pending = pendingDebug;
        if (pending == null)
            return;

        ClearPause();
        if (action != DebugAction.Stop && runDocument != null)
            Status = $"Running {runDocument.FileName}";
        pending.TrySetResult(action);
    }

    private void ClearPause()
    {
        bool wasPaused = IsPaused;
        pendingDebug = null;
        IsPaused = false;
        SelectedFrame = null;
        CallStack.ReplaceAll([]);
        DebugLine = null;
        pausedGlobals = [];
        if (wasPaused)
        {
            // What was shown is out of date as soon as the script moves on.
            Variables = [];
            VariablesNote = "";
        }
    }
}
