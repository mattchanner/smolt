using Avalonia.Controls;
using LoxEditor.Services;

namespace LoxEditor.Views;

public partial class UnsavedChangesDialog : Window
{
    // Required by the XAML loader and previewer.
    public UnsavedChangesDialog() : this("this script")
    {
    }

    public UnsavedChangesDialog(string documentName)
    {
        InitializeComponent();
        Message.Text = $"Save changes to {documentName} before closing it?";
        SaveButton.Click += (_, _) => Close(UnsavedChangesChoice.Save);
        DiscardButton.Click += (_, _) => Close(UnsavedChangesChoice.Discard);
        CancelButton.Click += (_, _) => Close(UnsavedChangesChoice.Cancel);
    }
}
