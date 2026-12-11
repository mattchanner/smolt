namespace SmoltEditor.ViewModels;

/// <summary>A script in the recent scripts list.</summary>
public record RecentFile(string Path)
{
    public string FileName => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}
