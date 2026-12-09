using Smolt.Tooling;

namespace SmoltEditor.ViewModels;

/// <summary>
/// A row in the Outline panel. A class rather than a record so that tree selection goes by
/// identity: two methods with the same name in different classes are different rows.
/// </summary>
public sealed class OutlineEntry(OutlineItem item, IReadOnlyList<OutlineEntry> children)
{
    public OutlineItem Item { get; } = item;
    public IReadOnlyList<OutlineEntry> Children { get; } = children;

    public string Name => Item.Name;
    public string Detail => Item.Detail;
    public OutlineKind Kind => Item.Kind;
    public int Line => Item.Line;

    /// <summary>A one-letter badge for the kind of declaration.</summary>
    public string Glyph => Kind switch
    {
        OutlineKind.Class => "C",
        OutlineKind.Method => "M",
        OutlineKind.Field => "F",
        OutlineKind.Function => "ƒ",
        _ => "x"
    };

    public bool IsType => Kind == OutlineKind.Class;
    public bool IsCallable => Kind is OutlineKind.Function or OutlineKind.Method;
    public bool IsValue => Kind is OutlineKind.Field or OutlineKind.Variable;

    public static IReadOnlyList<OutlineEntry> From(IReadOnlyList<OutlineItem> items) =>
        items.Select(i => new OutlineEntry(i, From(i.Children))).ToList();

    /// <summary>The innermost entry whose lines include a line, or null.</summary>
    public static OutlineEntry? At(IReadOnlyList<OutlineEntry> entries, int line)
    {
        OutlineEntry? found = null;
        for (IReadOnlyList<OutlineEntry> level = entries; ;)
        {
            OutlineEntry? inner = level.LastOrDefault(e => e.Item.StartLine <= line && line <= e.Item.EndLine);
            if (inner == null)
                return found;

            found = inner;
            level = inner.Children;
        }
    }

    public override string ToString() => $"{Kind} {Name}";
}
