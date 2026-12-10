using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SmoltEditor.ViewModels;

/// <summary>An open script: its text, where it lives on disk, and whether it has unsaved changes.</summary>
public partial class DocumentViewModel : ObservableObject
{
    private readonly string untitledName;

    public DocumentViewModel(string text, string? filePath, string untitledName)
    {
        this.untitledName = untitledName;
        Document = new TextDocument(text);
        FilePath = filePath;
        Document.TextChanged += (_, _) =>
        {
            Version++;
            IsDirty = true;
            TextChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public TextDocument Document { get; }

    /// <summary>Incremented on every edit; used to tell whether results are stale.</summary>
    public int Version { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName), nameof(IsScript))]
    private string? filePath;

    /// <summary>
    /// True for a Smolt script: a .smolt (or older .lox) file, or one not saved yet. Any other file
    /// is plain text: no highlighting, analysis, breakpoints or Run.
    /// </summary>
    public bool IsScript => FilePath == null
                            || FilePath.EndsWith(".smolt", StringComparison.OrdinalIgnoreCase)
                            || FilePath.EndsWith(".lox", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when there are unsaved changes; the tab shows a dot.</summary>
    [ObservableProperty]
    private bool isDirty;

    public string FileName => FilePath is null ? untitledName : Path.GetFileName(FilePath);

    // Each breakpoint is anchored to the start of its line, so it moves with the text around it.
    private readonly List<TextAnchor> breakpoints = [];

    /// <summary>The lines with a breakpoint, in order.</summary>
    public IReadOnlyList<int> BreakpointLines
    {
        get
        {
            breakpoints.RemoveAll(a => a.IsDeleted);
            return breakpoints.Select(a => a.Line).Distinct().Order().ToList();
        }
    }

    public bool HasBreakpoint(int line) => breakpoints.Any(a => !a.IsDeleted && a.Line == line);

    /// <summary>Adds a breakpoint on a line, or removes the one that is there.</summary>
    public void ToggleBreakpoint(int line)
    {
        if (line < 1 || line > Document.LineCount || !IsScript)
            return;

        breakpoints.RemoveAll(a => a.IsDeleted);
        if (breakpoints.RemoveAll(a => a.Line == line) == 0)
        {
            TextAnchor anchor = Document.CreateAnchor(Document.GetLineByNumber(line).Offset);
            anchor.SurviveDeletion = false;
            // Text typed at the start of the line, such as a new line above it, keeps it on its line.
            anchor.MovementType = AnchorMovementType.AfterInsertion;
            breakpoints.Add(anchor);
        }

        BreakpointsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when a breakpoint is added or removed.</summary>
    public event EventHandler? BreakpointsChanged;

    public event EventHandler? TextChanged;

    public string Text => Document.Text;

    /// <summary>The file's last-write time when it was last opened or saved, to notice changes made elsewhere.</summary>
    public DateTime? DiskWriteTimeUtc { get; private set; }

    /// <summary>A change on disk the user chose not to reload, so it isn't asked about again.</summary>
    public DateTime? IgnoredDiskWriteTimeUtc { get; set; }

    /// <summary>True once the file has been noticed missing from disk.</summary>
    public bool IsMissingOnDisk { get; set; }

    public void MarkSaved(string path)
    {
        FilePath = path;
        IsDirty = false;
        IsMissingOnDisk = false;
        DiskWriteTimeUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
    }

    /// <summary>Follows the file to a new path after it was renamed or moved, keeping any unsaved changes.</summary>
    public void MovedTo(string path)
    {
        FilePath = path;
        IsMissingOnDisk = false;
        DiskWriteTimeUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
    }

    /// <summary>Replaces the text with the file's current contents (one undo step).</summary>
    public void Reload(string text)
    {
        Document.Replace(0, Document.TextLength, text);
        MarkSaved(FilePath!);
    }
}
