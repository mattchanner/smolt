using Avalonia.Controls;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Views;

/// <summary>Colour theme and code font. Closes with true to keep the changes, false to put them back.</summary>
public partial class PreferencesDialog : Window
{
    // Required by the XAML loader and previewer.
    public PreferencesDialog()
    {
        InitializeComponent();
    }

    public PreferencesDialog(PreferencesViewModel preferences)
        : this()
    {
        DataContext = preferences;
        OkButton.Click += (_, _) => Close(true);
        CancelButton.Click += (_, _) => Close(false);
        Opened += (_, _) =>
        {
            ThemeList.Focus();
            if (ThemeList.SelectedItem != null)
                ThemeList.ScrollIntoView(ThemeList.SelectedItem);
        };
    }
}
