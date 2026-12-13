using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SmoltEditor.Views;

namespace SmoltEditor;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MainWindow window = new(
                Services.JsonSettingsStore.ForCurrentUser(),
                Theming.ThemeCatalog.ForCurrentUser()
            );
            desktop.MainWindow = window;

            // Open any scripts named on the command line.
            foreach (string path in desktop.Args ?? [])
            {
                if (File.Exists(path))
                    _ = window.ViewModel.OpenFileAsync(Path.GetFullPath(path));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
