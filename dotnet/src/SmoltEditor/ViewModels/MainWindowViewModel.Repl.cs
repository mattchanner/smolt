using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Smolt;
using SmoltEditor.Services;

namespace SmoltEditor.ViewModels;

// The REPL tab: Smolt typed a line or a few at a time, run in one interpreter that keeps its
// globals between entries, as the command-line REPL does. It is separate from running a script,
// so the two can't disturb each other's variables or output.
public partial class MainWindowViewModel
{
    public const string ReplPrompt = "> ",
        ReplMorePrompt = "... ";
    private const int MaxReplHistory = 200;

    private SmoltLang? repl;
    private BufferedTextWriter? replOutput;
    private BufferedTextWriter? replErrors;
    private CancellationTokenSource? replCancellation;
    private TaskCompletionSource<string?>? pendingReplInput;
    private DispatcherTimer? replTimer;
    private readonly List<string> replHistory = [];
    private int replHistoryIndex;

    /// <summary>What the REPL has shown: each entry after its prompt, then what it printed or the error.</summary>
    public BatchCollection<OutputLine> ReplLines { get; } = [];

    /// <summary>The entry being typed, which may run over several lines.</summary>
    [ObservableProperty]
    private string replText = "";

    /// <summary>True while an entry runs.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopReplCommand), nameof(ResetReplCommand))]
    [NotifyPropertyChangedFor(nameof(ReplPlaceholder))]
    private bool isReplRunning;

    /// <summary>True while a running entry waits in input() for the next line typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReplPlaceholder))]
    private bool isReplWaitingForInput;

    public string ReplPlaceholder =>
        IsReplWaitingForInput ? "Type a line for input() and press Enter"
        : IsReplRunning ? "Running... (Stop to end it)"
        : "Type Smolt: Enter runs it, Shift+Enter adds a line, Up recalls earlier entries";

    /// <summary>
    /// Whether Enter should run what has been typed rather than start a new line: it is a whole
    /// entry, or it ends in a blank line, which runs it anyway, as in the command-line REPL.
    /// While input() waits, Enter always sends the line.
    /// </summary>
    public bool ReplEntryIsReady(string text) =>
        IsReplWaitingForInput
        || text.Trim().Length > 0
            && (SmoltLang.IsComplete(text) || text.Replace("\r\n", "\n").EndsWith('\n'));

    /// <summary>Runs the typed entry, or hands the line to input() if the running entry is waiting for one.</summary>
    // Concurrent, so a line typed for input() can be sent while the entry that asked for it runs.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SubmitReplAsync()
    {
        string text = ReplText.Replace("\r\n", "\n").TrimEnd('\n');
        if (IsReplWaitingForInput)
        {
            ReplLines.AddRange([new OutputLine(text, OutputKind.Program)], MaxOutputLines);
            ReplText = "";
            EndReplInput(text);
            return;
        }

        if (IsReplRunning || text.Trim().Length == 0)
            return;

        ReplText = "";
        Remember(text);
        string[] lines = text.Split('\n');
        ReplLines.AddRange(
            lines
                .Select(
                    (line, i) =>
                        new OutputLine(
                            (i == 0 ? ReplPrompt : ReplMorePrompt) + line,
                            OutputKind.Entry
                        )
                )
                .ToList(),
            MaxOutputLines
        );

        await RunReplEntryAsync(text);
    }

    private async Task RunReplEntryAsync(string text)
    {
        replCancellation = new CancellationTokenSource();
        CancellationToken token = replCancellation.Token;
        SmoltLang smolt = repl ??= StartRepl();

        // Relative paths start from the script being edited, else the open folder.
        smolt.BaseDirectory = SelectedDocument?.FilePath is { } path
            ? Path.GetDirectoryName(path)
            : FolderPath;

        IsReplRunning = true;
        replTimer!.Start();
        try
        {
            await Task.Run(() => smolt.Run(text, token));
        }
        catch (Exception e)
        {
            ReplLines.AddRange(
                [new OutputLine($"The interpreter failed: {e.Message}", OutputKind.Error)],
                MaxOutputLines
            );
        }

        replTimer.Stop();
        EndReplInput(null);
        DrainRepl(final: true);
        if (token.IsCancellationRequested)
            ReplLines.AddRange([new OutputLine("Stopped", OutputKind.Info)], MaxOutputLines);

        IsReplRunning = false;
        replCancellation.Dispose();
        replCancellation = null;
    }

    private SmoltLang StartRepl()
    {
        replOutput = new BufferedTextWriter();
        replErrors = new BufferedTextWriter();
        replTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(50),
            DispatcherPriority.Background,
            (_, _) => DrainRepl(final: false)
        );
        replTimer.Stop();

        ScriptInput input = new(
            () => Dispatcher.UIThread.InvokeAsync(RequestReplInput),
            CancellationToken.None
        );
        return new SmoltLang(replOutput, replErrors, input)
        {
            ShowExpressionValues = true,
            Imports = Smolt.Runtime.ImportPolicy.DotNet,
            Http = ScriptHttp.Unrestricted,
        };
    }

    /// <summary>Called on the UI thread when an entry calls input(): the next line typed goes to it.</summary>
    private Task<string?> RequestReplInput()
    {
        if (replCancellation is not { IsCancellationRequested: false })
            return Task.FromResult<string?>(null);

        DrainRepl(final: false);
        // An unfinished line, such as input()'s prompt, is shown now rather than after the answer.
        foreach (string partial in replOutput!.DrainLines(includePartial: true))
            ReplLines.AddRange([new OutputLine(partial, OutputKind.Program)], MaxOutputLines);

        pendingReplInput = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        IsReplWaitingForInput = true;
        return pendingReplInput.Task;
    }

    private void EndReplInput(string? line)
    {
        TaskCompletionSource<string?>? pending = pendingReplInput;
        pendingReplInput = null;
        IsReplWaitingForInput = false;
        pending?.TrySetResult(line);
    }

    [RelayCommand(CanExecute = nameof(IsReplRunning))]
    private void StopRepl()
    {
        replCancellation?.Cancel();
        EndReplInput(null);
    }

    /// <summary>Forgets every variable, function and class the REPL has been given.</summary>
    [RelayCommand(CanExecute = nameof(CanResetRepl))]
    private void ResetRepl()
    {
        repl?.Reset();
        ReplLines.ReplaceAll([
            new OutputLine(
                "The REPL was reset: everything defined in it is gone.",
                OutputKind.Info
            ),
        ]);
    }

    private bool CanResetRepl => !IsReplRunning;

    private void DrainRepl(bool final)
    {
        List<OutputLine> lines = [];
        if (replOutput != null)
            lines.AddRange(
                replOutput.DrainLines(final).Select(l => new OutputLine(l, OutputKind.Program))
            );
        if (replErrors != null)
            lines.AddRange(
                replErrors.DrainLines(final).Select(l => new OutputLine(l, OutputKind.Error))
            );

        ReplLines.AddRange(lines, MaxOutputLines);
    }

    // ---- History ----

    private void Remember(string entry)
    {
        if (replHistory.Count == 0 || replHistory[^1] != entry)
            replHistory.Add(entry);
        if (replHistory.Count > MaxReplHistory)
            replHistory.RemoveAt(0);

        replHistoryIndex = replHistory.Count;
    }

    /// <summary>
    /// Steps back (-1) or forward (+1) through earlier entries and puts the one reached in the box.
    /// Stepping forward past the newest empties the box. Returns false when there is nowhere to go.
    /// </summary>
    public bool StepReplHistory(int direction)
    {
        int next = replHistoryIndex + direction;
        if (next < 0 || next > replHistory.Count || IsReplWaitingForInput)
            return false;

        replHistoryIndex = next;
        ReplText = next == replHistory.Count ? "" : replHistory[next];
        return true;
    }
}
