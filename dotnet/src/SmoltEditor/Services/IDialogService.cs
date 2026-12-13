namespace SmoltEditor.Services;

/// <summary>File pickers and confirmations, implemented by the window.</summary>
public interface IDialogService
{
    Task<string?> PickFileToOpenAsync();

    Task<string?> PickFileToSaveAsync(string suggestedName);

    /// <summary>Asks for a folder; null when cancelled.</summary>
    Task<string?> PickFolderAsync();

    /// <summary>Asks whether to save changes to a document before closing it.</summary>
    Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(string documentName);

    /// <summary>Asks a yes/no question; true for the confirm choice.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirm, string cancel);

    /// <summary>Asks for a line of text; null when cancelled.</summary>
    Task<string?> PromptAsync(string title, string message, string defaultValue);

    /// <summary>
    /// Shows the preferences. Changes apply as they are made; true when they are kept,
    /// false when cancelled (the caller then puts them back).
    /// </summary>
    Task<bool> ShowPreferencesAsync(ViewModels.PreferencesViewModel preferences);

    /// <summary>Asks for a VS Code or TextMate theme file to import; null when cancelled.</summary>
    Task<string?> PickThemeFileAsync();
}

public enum UnsavedChangesChoice
{
    Save,
    Discard,
    Cancel,
}
