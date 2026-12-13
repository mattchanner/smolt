using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace SmoltEditor.Editor;

/// <summary>
/// The strip left of the line numbers: a red dot on each line with a breakpoint, and an arrow on
/// the line a paused script is on. Clicking a line adds or removes its breakpoint.
/// </summary>
public sealed class BreakpointMargin : AbstractMargin
{
    public const double MarginWidth = 18;

    public IBrush BreakpointBrush { get; set; } = new SolidColorBrush(Color.Parse("#E5534B"));

    public IBrush ArrowBrush { get; set; } = new SolidColorBrush(Color.Parse("#E8C35A"));

    private Func<int, bool> hasBreakpoint = _ => false;
    private int? pausedLine;

    /// <summary>Raised with the line number when a line is clicked.</summary>
    public event Action<int>? LineClicked;

    /// <summary>Tells the margin which lines have a breakpoint.</summary>
    public Func<int, bool> HasBreakpoint
    {
        get => hasBreakpoint;
        set
        {
            hasBreakpoint = value;
            InvalidateVisual();
        }
    }

    /// <summary>The line the paused script is on, if it is in this document.</summary>
    public int? PausedLine
    {
        get => pausedLine;
        set
        {
            pausedLine = value;
            InvalidateVisual();
        }
    }

    public BreakpointMargin()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    protected override Size MeasureOverride(Size availableSize) => new(MarginWidth, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null)
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null)
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        // A transparent fill so the whole strip takes clicks, not only the dots.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        TextView? view = TextView;
        if (view is not { VisualLinesValid: true })
            return;

        foreach (VisualLine line in view.VisualLines)
        {
            int number = line.FirstDocumentLine.LineNumber;
            double top =
                line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.LineTop)
                - view.VerticalOffset;
            double height = line.TextLines[0].Height;
            Point centre = new(MarginWidth / 2 + 1, top + height / 2);

            if (hasBreakpoint(number))
            {
                double radius = Math.Min(5, height / 2 - 1);
                context.DrawEllipse(BreakpointBrush, null, centre, radius, radius);
            }

            if (pausedLine == number)
                context.DrawGeometry(ArrowBrush, null, Arrow(centre, Math.Min(6, height / 2)));
        }
    }

    private static StreamGeometry Arrow(Point centre, double size)
    {
        StreamGeometry geometry = new();
        using StreamGeometryContext g = geometry.Open();
        g.BeginFigure(new Point(centre.X - size * 0.8, centre.Y - size * 0.6), true);
        g.LineTo(new Point(centre.X, centre.Y - size * 0.6));
        g.LineTo(new Point(centre.X + size * 0.9, centre.Y));
        g.LineTo(new Point(centre.X, centre.Y + size * 0.6));
        g.LineTo(new Point(centre.X - size * 0.8, centre.Y + size * 0.6));
        g.EndFigure(true);
        return geometry;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        TextView? view = TextView;
        if (
            view is not { VisualLinesValid: true }
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
        )
            return;

        VisualLine? line = view.GetVisualLineFromVisualTop(
            e.GetPosition(view).Y + view.VerticalOffset
        );
        if (line == null)
            return;

        LineClicked?.Invoke(line.FirstDocumentLine.LineNumber);
        e.Handled = true;
    }
}

/// <summary>Shades the line a paused script is on.</summary>
public sealed class PausedLineRenderer : IBackgroundRenderer
{
    public IBrush Shade { get; set; } = new SolidColorBrush(Color.Parse("#3A3420"));

    public int? Line { get; set; }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (
            Line is not { } number
            || textView.Document == null
            || number > textView.Document.LineCount
            || !textView.VisualLinesValid
        )
            return;

        AvaloniaEdit.Document.DocumentLine line = textView.Document.GetLineByNumber(number);
        foreach (
            Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(
                textView,
                line,
                extendToFullWidthAtLineEnd: true
            )
        )
            drawingContext.FillRectangle(
                Shade,
                new Rect(0, rect.Top, textView.Bounds.Width, rect.Height)
            );
    }
}
