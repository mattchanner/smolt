using Avalonia.Controls;

namespace SmoltEditor.Views;

/// <summary>A yes/no question. Closes with true for the confirm button.</summary>
public partial class ConfirmDialog : Window
{
    // Required by the XAML loader and previewer.
    public ConfirmDialog() : this("Confirm", "Are you sure?", "OK", "Cancel")
    {
    }

    public ConfirmDialog(string title, string message, string confirm, string cancel)
    {
        InitializeComponent();
        Title = title;
        Message.Text = message;
        ConfirmButton.Content = confirm;
        CancelButton.Content = cancel;
        ConfirmButton.Click += (_, _) => Close(true);
        CancelButton.Click += (_, _) => Close(false);
    }
}
