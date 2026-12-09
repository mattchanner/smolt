using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Smolt.Tooling;

namespace SmoltEditor.Editor;

/// <summary>One row in the completion list: a coloured kind marker, the name and its signature.</summary>
public sealed class SmoltCompletionData(CompletionItem item) : ICompletionData
{
    public CompletionItem Item => item;

    public IImage? Image => null;

    public string Text => item.Label;

    public object Content => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        Children =
        {
            new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new Avalonia.CornerRadius(item.Kind == CompletionKind.Keyword ? 1 : 3),
                Background = new SolidColorBrush(KindColor(item.Kind)),
                VerticalAlignment = VerticalAlignment.Center
            },
            new TextBlock { Text = item.Label, VerticalAlignment = VerticalAlignment.Center }
        }
    };

    public object Description => item.Documentation == null || item.Documentation == item.Detail
        ? item.Detail
        : item.Detail + "\n" + item.Documentation;

    /// <summary>Names from the script first, then built-ins, then keywords.</summary>
    public double Priority => item.Kind switch
    {
        CompletionKind.Keyword => 0,
        CompletionKind.Builtin => 1,
        _ => 2
    };

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
        textArea.Document.Replace(completionSegment, item.Label);

    /// <summary>Matches the syntax highlighting colours for each kind.</summary>
    private static Color KindColor(CompletionKind kind) => Color.Parse(kind switch
    {
        CompletionKind.Keyword => "#8DB4FF",
        CompletionKind.Function or CompletionKind.Method => "#E6EDF5",
        CompletionKind.Class => "#B39DF5",
        CompletionKind.Builtin or CompletionKind.Constant => "#7FD1C0",
        CompletionKind.Parameter => "#E3C281",
        _ => "#8696AA"
    });
}
