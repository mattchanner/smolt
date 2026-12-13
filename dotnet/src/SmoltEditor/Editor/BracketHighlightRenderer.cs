using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace SmoltEditor.Editor;

/// <summary>Outlines the bracket at the caret and its match.</summary>
public sealed class BracketHighlightRenderer : IBackgroundRenderer
{
    public IBrush Fill { get; set; } = new SolidColorBrush(Color.Parse("#2A6FD3C1"));

    public IPen Outline { get; set; } = new Pen(new SolidColorBrush(Color.Parse("#806FD3C1")), 1);

    public BracketPair? Pair { get; set; }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (
            Pair is not { } pair
            || !textView.VisualLinesValid
            || textView.Document is not { } document
        )
            return;

        foreach (int offset in new[] { pair.Open, pair.Close })
        {
            if (offset >= document.TextLength)
                continue;

            BackgroundGeometryBuilder builder = new()
            {
                CornerRadius = 2,
                AlignToWholePixels = true,
            };
            builder.AddSegment(textView, new TextSegment { StartOffset = offset, Length = 1 });
            if (builder.CreateGeometry() is { } geometry)
                drawingContext.DrawGeometry(Fill, Outline, geometry);
        }
    }
}
