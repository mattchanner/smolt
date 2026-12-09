using Avalonia.Controls;

namespace SmoltEditor.Views;

/// <summary>Asks for one line of text. Closes with the text, or null when cancelled.</summary>
public partial class PromptDialog : Window
{
    // Required by the XAML loader and previewer.
    public PromptDialog() : this("Rename", "New name:", "", "Rename")
    {
    }

    public PromptDialog(string title, string message, string defaultValue, string action)
    {
        InitializeComponent();
        Title = title;
        Message.Text = message;
        Input.Text = defaultValue;
        OkButton.Content = action;

        OkButton.Click += (_, _) => Close(Input.Text);
        CancelButton.Click += (_, _) => Close(null);
        Opened += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }
}
