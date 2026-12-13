using CommunityToolkit.Mvvm.ComponentModel;
using Smolt.Tooling;

namespace SmoltEditor.ViewModels;

/// <summary>
/// A row in the Modules panel. A class rather than a record so that tree selection goes by
/// identity: two methods with the same name in different classes are different rows. Whether it
/// is open is kept by key in <paramref name="expanded"/>, so it stays open or closed when the
/// script is analysed again and the rows are made anew.
/// </summary>
public sealed partial class ModuleEntry : ObservableObject
{
    private readonly Dictionary<string, bool> expanded;

    private ModuleEntry(ModuleItem item, Dictionary<string, bool> expanded)
    {
        Item = item;
        this.expanded = expanded;
        Children = item.Children.Select(c => new ModuleEntry(c, expanded)).ToList();
    }

    public ModuleItem Item { get; }

    public IReadOnlyList<ModuleEntry> Children { get; }

    public string Name => Item.Name;
    public string Detail => Item.Detail;
    public ModuleItemKind Kind => Item.Kind;
    public int Line => Item.Location?.Line ?? 0;

    public bool IsExpanded
    {
        get => expanded.TryGetValue(Item.Key, out bool open) ? open : Item.StartsExpanded;
        set
        {
            if (IsExpanded == value)
                return;

            expanded[Item.Key] = value;
            OnPropertyChanged();
        }
    }

    /// <summary>A one-letter badge for the kind of entry.</summary>
    public string Glyph =>
        Kind switch
        {
            ModuleItemKind.Section => "≡",
            ModuleItemKind.Script => "S",
            ModuleItemKind.Module => "{}",
            ModuleItemKind.Class => "C",
            ModuleItemKind.Method => "M",
            ModuleItemKind.Field => "F",
            ModuleItemKind.Function => "ƒ",
            ModuleItemKind.Value => "v",
            _ => "x",
        };

    public bool IsType => Kind == ModuleItemKind.Class;
    public bool IsModule =>
        Kind is ModuleItemKind.Section or ModuleItemKind.Script or ModuleItemKind.Module;
    public bool IsCallable => Kind is ModuleItemKind.Function or ModuleItemKind.Method;
    public bool IsValue =>
        Kind is ModuleItemKind.Field or ModuleItemKind.Variable or ModuleItemKind.Value;

    // ---- Help, shown under the tree for the selected entry ----

    public bool HasHelp => Item.HasHelp;
    public string Usage => string.Join("\n", Item.Signatures);
    public bool HasUsage => Item.Signatures.Count > 0;
    public string Documentation => Item.Documentation ?? "";
    public bool HasDocumentation => Item.Documentation != null;
    public string Returns => Item.Returns ?? "";
    public bool HasReturns => Item.Returns != null;

    /// <param name="expanded">Which entries are open, by key; shared by every analysis of the window.</param>
    public static IReadOnlyList<ModuleEntry> From(
        IReadOnlyList<ModuleItem> items,
        Dictionary<string, bool> expanded
    ) => items.Select(i => new ModuleEntry(i, expanded)).ToList();

    /// <summary>The innermost of the script's own entries whose lines include a line, or null.</summary>
    public static ModuleEntry? At(IReadOnlyList<ModuleEntry> entries, int line)
    {
        if (entries.FirstOrDefault(e => e.Kind == ModuleItemKind.Script) is not { } script)
            return null;

        ModuleEntry? found = null;
        for (IReadOnlyList<ModuleEntry> level = script.Children; ; )
        {
            ModuleEntry? inner = level.LastOrDefault(e =>
                e.Item.StartLine <= line && line <= e.Item.EndLine
            );
            if (inner == null)
                return found;

            found = inner;
            level = inner.Children;
        }
    }

    public override string ToString() => $"{Kind} {Name}";
}
