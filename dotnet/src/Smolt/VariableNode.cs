using System.Globalization;
using System.Text;
using Smolt.Runtime;

namespace Smolt;

/// <summary>
/// A variable and its value as the editor's Variables panel shows it: a short printed value, a
/// type, and, for lists, sets, maps and instances, their contents. Built once after a run, so
/// it doesn't change as the values would.
/// </summary>
/// <param name="Value">The value as code would write it (strings quoted), shortened if long.</param>
public sealed record VariableNode(
    string Name,
    string Value,
    string Type,
    IReadOnlyList<VariableNode> Children
)
{
    public const int MaxValueLength = 120;
    public const int MaxChildren = 100;

    /// <summary>
    /// How many levels of lists, maps, sets and instances get children. A value nested deeper
    /// shows only its printed form there, so a snapshot of one nested thousands deep is quick
    /// and stays within any thread's stack.
    /// </summary>
    public const int MaxDepth = 100;

    /// <summary>
    /// The child that 'value.name' reads: a field of an instance, or the key "name" of a map,
    /// whose children are named as keys are printed (quoted).
    /// </summary>
    public VariableNode? Field(string name) =>
        Children.FirstOrDefault(c => c.Name == name)
        ?? (
            Type.StartsWith("map ", StringComparison.Ordinal)
                ? Children.FirstOrDefault(c => c.Name == $"\"{name}\"")
                : null
        );

    /// <summary>Snapshots named values, following their contents.</summary>
    public static IReadOnlyList<VariableNode> Inspect(
        IEnumerable<(string Name, SmoltObject Value)> values
    ) => values.Select(v => Of(v.Name, v.Value, [])).ToList();

    private static VariableNode Of(string name, SmoltObject value, HashSet<object> path)
    {
        object? container = value.AsList()
            ?? value.AsSet()
            ?? value.AsMap()
            ?? (object?)value.AsSmoltInstance()
            ?? value.AsModule();
        if (container != null && path.Contains(container))
            return new VariableNode(name, "(shown above)", TypeOf(value), []);

        if (container != null)
            path.Add(container);

        try
        {
            return new VariableNode(
                name,
                Preview(value),
                TypeOf(value),
                path.Count > MaxDepth ? [] : ChildrenOf(value, path)
            );
        }
        finally
        {
            if (container != null)
                path.Remove(container);
        }
    }

    private static string TypeOf(SmoltObject value) =>
        value.AsList() is { } list ? $"list ({list.Items.Count})"
        : value.AsSet() is { } set ? $"set ({set.Count})"
        : value.AsMap() is { } map ? $"map ({map.Count})"
        : value.AsSmoltInstance() is { } instance ? $"{instance.Class.Name} instance"
        : value.EnumTypeName ?? value.TypeName;

    private static IReadOnlyList<VariableNode> ChildrenOf(SmoltObject value, HashSet<object> path)
    {
        IEnumerable<(string Name, SmoltObject Value)> entries =
            value.AsList() is { } list
                ? list.Items.Select(
                    (item, i) => ($"[{i.ToString(CultureInfo.InvariantCulture)}]", item)
                )
            : value.AsSet() is { } set ? set.Items.Select(item => (Preview(item), item))
            : value.AsMap() is { } map ? map.Entries.Select(e => (Preview(e.Key), e.Value))
            : value.AsSmoltInstance() is { } instance
                ? instance.Fields.Select(f => (f.Key, f.Value))
            : value.AsModule() is { } module ? module.Members.Where(m => !m.Value.IsCallable)
            : [];

        List<VariableNode> children = [];
        int count = 0;
        foreach (var entry in entries)
        {
            if (count++ < MaxChildren)
                children.Add(Of(entry.Name, entry.Value, path));
        }

        if (count > MaxChildren)
            children.Add(new VariableNode("…", $"{count - MaxChildren} more", "", []));

        return children;
    }

    /// <summary>The printed value, stopping early once it is too long to show.</summary>
    private static string Preview(SmoltObject value)
    {
        StringBuilder text = new();
        Write(text, value, depth: 0);
        return text.Length > MaxValueLength
            ? text.ToString(0, MaxValueLength) + "…"
            : text.ToString();
    }

    private static void Write(StringBuilder text, SmoltObject value, int depth)
    {
        if (text.Length > MaxValueLength)
            return;

        IEnumerable<SmoltObject>? items = value.AsList()?.Items ?? value.AsSet()?.Items;
        if (items != null && depth < 8)
        {
            bool isSet = value.AsSet() != null;
            text.Append(isSet ? "Set {" : "[");
            WriteJoined(text, items, item => Write(text, item, depth + 1));
            text.Append(isSet ? "}" : "]");
        }
        else if (value.AsMap() is { } map && depth < 8)
        {
            text.Append("Map {");
            WriteJoined(text, map.Entries, e =>
            {
                Write(text, e.Key, depth + 1);
                text.Append(": ");
                Write(text, e.Value, depth + 1);
            });
            text.Append('}');
        }
        else if (items != null || value.AsMap() != null)
        {
            text.Append('…');
        }
        else if (value.AsScriptEnumMember() is { } member)
        {
            // "Status.Shipped", which says which enum as well as which member.
            text.Append(member.Enum.Name).Append('.').Append(member.Name);
        }
        else if (value.AsSmoltInstance() is { } instance)
        {
            // Not its toString(): the debugger mustn't run script code while it shows a pause.
            text.Append(instance.PlainText);
        }
        else
        {
            text.Append(value.Repr());
        }
    }

    private static void WriteJoined<T>(StringBuilder text, IEnumerable<T> items, Action<T> write)
    {
        bool first = true;
        foreach (T item in items)
        {
            if (text.Length > MaxValueLength)
                return;

            if (!first)
                text.Append(", ");

            write(item);
            first = false;
        }
    }
}
