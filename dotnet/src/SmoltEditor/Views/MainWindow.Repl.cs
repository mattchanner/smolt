using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SmoltEditor.ViewModels;

namespace SmoltEditor.Views;

/// <summary>
/// The REPL tab's keys: Enter runs a whole entry (a half-typed one gets a new line instead),
/// Shift+Enter always starts a new line, and Up and Down on the first or last line step
/// through earlier entries.
/// </summary>
public partial class MainWindow
{
    private void ConfigureRepl()
    {
        ReplBox.AddHandler(KeyDownEvent, OnReplKeyDown, RoutingStrategies.Tunnel);
        ViewModel.ReplLines.CollectionChanged += (_, _) =>
        {
            if (ViewModel.ReplLines.Count > 0)
                ReplList.ScrollIntoView(ViewModel.ReplLines.Count - 1);
        };
    }

    private void OnReplKeyDown(object? sender, KeyEventArgs e)
    {
        string text = ReplBox.Text ?? "";
        int caret = ReplBox.CaretIndex;

        switch (e.Key)
        {
            case Key.Enter
                when e.KeyModifiers == KeyModifiers.None && ViewModel.ReplEntryIsReady(text):
                e.Handled = true;
                ViewModel.SubmitReplCommand.Execute(null);
                break;

            case Key.Up when e.KeyModifiers == KeyModifiers.None && !text[..caret].Contains('\n'):
            case Key.Down when e.KeyModifiers == KeyModifiers.None && !text[caret..].Contains('\n'):
                if (ViewModel.StepReplHistory(e.Key == Key.Up ? -1 : 1))
                {
                    e.Handled = true;
                    ReplBox.CaretIndex = ViewModel.ReplText.Length;
                }

                break;
        }
    }

    /// <summary>Puts the caret in the REPL's box, once the tab has been shown.</summary>
    private void FocusRepl() =>
        Dispatcher.UIThread.Post(() => ReplBox.Focus(), DispatcherPriority.Background);
}
