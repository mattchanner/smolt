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
    [NotifyPropertyChangedFor(nameof(Title))]
    private string? filePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private bool isDirty;

    public string FileName => FilePath is null ? untitledName : Path.GetFileName(FilePath);

    public string Title => IsDirty ? FileName + " •" : FileName;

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
        OnPropertyChanged(nameof(FileName));
    }

    /// <summary>Replaces the text with the file's current contents (one undo step).</summary>
    public void Reload(string text)
    {
        Document.Replace(0, Document.TextLength, text);
        MarkSaved(FilePath!);
    }
}
