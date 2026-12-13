using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Smolt.Tooling;

namespace SmoltEditor.ViewModels;

/// <summary>Edit > Format document, and formatting each script as it is saved.</summary>
public partial class MainWindowViewModel
{
    /// <summary>Whether a script is formatted each time it is saved; set in Preferences.</summary>
    [ObservableProperty]
    private bool formatOnSave;

    partial void OnFormatOnSaveChanged(bool value) => SaveSettings();

    private bool CanFormatDocument() => SelectedDocument is { IsScript: true };

    [RelayCommand(CanExecute = nameof(CanFormatDocument))]
    private void FormatDocument()
    {
        if (SelectedDocument is not { IsScript: true } document)
            return;

        Status = Format(document) switch
        {
            null => $"Can't format {document.FileName} until its syntax errors are fixed.",
            false => $"{document.FileName} is already formatted.",
            true => $"Formatted {document.FileName}.",
        };
    }

    /// <summary>
    /// Formats a script as one undoable edit, keeping the caret by the same token. True when it
    /// changed, false when it was already formatted, null when syntax errors stop it.
    /// </summary>
    private bool? Format(DocumentViewModel document)
    {
        string before = document.Text;
        if (Formatter.TryFormat(before) is not { } after)
            return null;
        if (after == before)
            return false;

        TextDocument text = document.Document;
        bool selected = document == SelectedDocument;
        int caret = selected ? text.GetOffset(Math.Min(CaretLine, text.LineCount), CaretColumn) : 0;

        // Replace only what changed, in one edit, so undo takes it back in one step.
        int prefix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix])
            prefix++;
        int suffix = 0;
        while (
            suffix < before.Length - prefix
            && suffix < after.Length - prefix
            && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]
        )
            suffix++;
        text.Replace(
            prefix,
            before.Length - prefix - suffix,
            after.Substring(prefix, after.Length - prefix - suffix)
        );

        if (selected)
        {
            TextLocation location = text.GetLocation(CaretAfterFormatting(before, caret, after));
            NavigateRequested?.Invoke(location.Line, location.Column);
        }

        return true;
    }

    /// <summary>
    /// Where a caret goes once a script is formatted. Formatting changes only spaces and line
    /// breaks, so the caret stays after the same characters: straight after a token if it was,
    /// otherwise at the start of the token that followed it.
    /// </summary>
    internal static int CaretAfterFormatting(string before, int offset, string after)
    {
        offset = Math.Clamp(offset, 0, before.Length);
        int characters = before.Take(offset).Count(c => !char.IsWhiteSpace(c));
        bool afterToken = offset > 0 && !char.IsWhiteSpace(before[offset - 1]);

        int position = 0;
        for (int seen = 0; position < after.Length; position++)
        {
            if (char.IsWhiteSpace(after[position]))
                continue;
            if (seen == characters)
                break;
            seen++;
            if (seen == characters && afterToken)
                return position + 1;
        }

        return afterToken && characters == 0 ? 0 : position;
    }
}
