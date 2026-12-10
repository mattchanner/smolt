using SmoltEditor.Services;

namespace SmoltEditor.Tests;

internal sealed class FakeDialogs : IDialogService
{
    public string? OpenPath { get; set; }
    public string? SavePath { get; set; }
    public UnsavedChangesChoice UnsavedChoice { get; set; } = UnsavedChangesChoice.Cancel;
    public int UnsavedPrompts { get; private set; }

    public Task<string?> PickFileToOpenAsync() => Task.FromResult(OpenPath);

    public Task<string?> PickFileToSaveAsync(string suggestedName) => Task.FromResult(SavePath);

    public string? FolderPath { get; set; }

    public Task<string?> PickFolderAsync() => Task.FromResult(FolderPath);

    public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(string documentName)
    {
        UnsavedPrompts++;
        return Task.FromResult(UnsavedChoice);
    }

    public string? PromptAnswer { get; set; }
    public string? LastPromptDefault { get; private set; }
    public int Prompts { get; private set; }

    public Task<string?> PromptAsync(string title, string message, string defaultValue)
    {
        Prompts++;
        LastPromptDefault = defaultValue;
        return Task.FromResult(PromptAnswer);
    }

    public bool ConfirmAnswer { get; set; }
    public int Confirmations { get; private set; }

    public Task<bool> ConfirmAsync(string title, string message, string confirm, string cancel)
    {
        Confirmations++;
        return Task.FromResult(ConfirmAnswer);
    }
}
