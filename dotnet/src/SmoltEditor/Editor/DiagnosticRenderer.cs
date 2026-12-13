using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Smolt;

namespace SmoltEditor.Editor;

/// <summary>Draws a wavy underline beneath each diagnostic's source range, in the warning colour for a warning.</summary>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    public IPen ErrorPen { get; set; } = new Pen(new SolidColorBrush(Color.Parse("#F0716A")), 1.4);

    public IPen WarningPen { get; set; } =
        new Pen(new SolidColorBrush(Color.Parse("#CCA700")), 1.4);

    public IReadOnlyList<Diagnostic> Diagnostics { get; set; } = [];

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Diagnostics.Count == 0 || !textView.VisualLinesValid)
            return;

        TextDocument? document = textView.Document;
        if (document == null)
            return;

        // Errors last, so where a warning and an error share text the error's line shows.
        foreach (Diagnostic diagnostic in Diagnostics.OrderBy(d => d.IsWarning ? 0 : 1))
        {
            if (diagnostic.Line < 1 || diagnostic.Line > document.LineCount)
                continue;

            DocumentLine line = document.GetLineByNumber(diagnostic.Line);
            int start,
                length;
            if (diagnostic.Column > 0)
            {
                start = line.Offset + Math.Min(diagnostic.Column - 1, line.Length);
                length = Math.Max(1, diagnostic.Length);
            }
            else
            {
                // No column: underline the whole line.
                start = line.Offset;
                length = Math.Max(1, line.Length);
            }

            // At end of a line (e.g. "Expect ';'") there is nothing to underline; use a stub.
            length = Math.Min(length, Math.Max(1, document.TextLength - start));

            TextSegment segment = new() { StartOffset = start, Length = length };
            foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                DrawWave(drawingContext, rect, diagnostic.IsWarning ? WarningPen : ErrorPen);
        }
    }

    private static void DrawWave(DrawingContext context, Rect rect, IPen pen)
    {
        const double amplitude = 2;
        const double step = 3;

        double width = Math.Max(rect.Width, 6);
        double y = rect.Bottom - 1;
        StreamGeometry geometry = new();
        using (StreamGeometryContext g = geometry.Open())
        {
            g.BeginFigure(new Point(rect.Left, y), false);
            bool up = true;
            for (double x = rect.Left + step; x <= rect.Left + width; x += step)
            {
                g.LineTo(new Point(x, up ? y - amplitude : y));
                up = !up;
            }

            g.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}
