namespace Smolt.Runtime;

/// <summary>
/// An interpreter's script state at one moment, for putting it back later: the globals of the
/// script and of each file it imported (the cells and their values), the imported files, and a
/// copy of every list, map, set, instance and closure scope those globals reach, so changes made
/// inside them since are undone too. What the host owns (its objects, and lists and dictionaries
/// it gave in place) isn't copied: it is the host's to keep.
/// </summary>
internal sealed class ScriptState
{
    private readonly List<(
        Globals Globals,
        (string Name, GlobalCell Cell, SmoltObject Value)[] Cells
    )> globals = [];
    private readonly List<(List<SmoltObject> List, SmoltObject[] Items)> lists = [];
    private readonly List<(SmoltMap Map, KeyValuePair<SmoltObject, SmoltObject>[] Entries)> maps =
    [];
    private readonly List<(SmoltSet Set, SmoltObject[] Items)> sets = [];
    private readonly List<(
        SmoltInstance Instance,
        KeyValuePair<string, SmoltObject>[] Fields
    )> instances = [];
    private readonly List<(Environment Environment, SmoltObject?[] Values)> environments = [];
    private readonly List<GlobalBinding> bindings = [];
    private readonly KeyValuePair<string, SmoltModule>[] modules;
    private readonly long subscriptionMark;
    private readonly int subscriptionsKept;

    private ScriptState(
        Globals root,
        Dictionary<string, SmoltModule> modules,
        ScriptSubscriptions subscriptions
    )
    {
        this.modules = [.. modules];
        (subscriptionMark, subscriptionsKept) = subscriptions.Mark();

        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        Stack<object> pending = new();
        pending.Push(root);
        foreach (SmoltModule module in modules.Values)
        {
            if (module.Globals != null)
                pending.Push(module.Globals);
        }

        while (pending.Count > 0)
        {
            object next = pending.Pop();
            if (seen.Add(next))
                Copy(next, pending);
        }
    }

    /// <summary>How many globals, across the script and the files it imported, the state holds.</summary>
    public int GlobalCount => globals.Sum(g => g.Cells.Length);

    /// <summary>How many lists, maps, sets, instances and closure scopes it holds a copy of.</summary>
    public int ValueCount =>
        lists.Count + maps.Count + sets.Count + instances.Count + environments.Count;

    public static ScriptState Take(
        Globals root,
        Dictionary<string, SmoltModule> modules,
        ScriptSubscriptions subscriptions
    ) => new(root, modules, subscriptions);

    /// <summary>Copies one object's contents and queues what it holds.</summary>
    private void Copy(object item, Stack<object> pending)
    {
        switch (item)
        {
            case Globals file:
                (string Name, GlobalCell Cell, SmoltObject Value)[] cells = file.CopyCells();
                globals.Add((file, cells));
                foreach ((_, _, SmoltObject value) in cells)
                    Queue(value, pending);
                break;

            case SmoltList list:
                // A host's list given in place is the host's, and so is what it holds.
                if (list.Host == null && list.Items is List<SmoltObject> items)
                {
                    lists.Add((items, [.. items]));
                    foreach (SmoltObject value in items)
                        Queue(value, pending);
                }

                break;

            case SmoltMap map:
                if (map.CopyEntries() is { } entries)
                {
                    maps.Add((map, entries));
                    foreach ((SmoltObject key, SmoltObject value) in entries)
                    {
                        Queue(key, pending);
                        Queue(value, pending);
                    }
                }

                break;

            case SmoltSet set:
                SmoltObject[] members = [.. set.Items];
                sets.Add((set, members));
                foreach (SmoltObject value in members)
                    Queue(value, pending);
                break;

            case SmoltInstance instance:
                KeyValuePair<string, SmoltObject>[] fields = instance.CopyFields();
                instances.Add((instance, fields));
                pending.Push(instance.Class);
                foreach ((_, SmoltObject value) in fields)
                    Queue(value, pending);
                break;

            case SmoltClass type:
                if (type.Superclass != null)
                    pending.Push(type.Superclass);
                foreach (
                    SmoltFunction method in type
                        .Methods.Values.Concat(type.Statics.Values)
                        .Concat(type.Setters.Values)
                        .Concat(type.StaticSetters.Values)
                )
                    pending.Push(method);
                break;

            case SmoltFunction function:
                Closure(function.Closure, function.Globals, pending);
                break;

            case LambdaFunction lambda:
                Closure(lambda.Closure, lambda.Globals, pending);
                break;

            case NativeMethod.Bound bound:
                Queue(bound.Self, pending);
                break;

            case SmoltModule module:
                if (module.Globals != null)
                    pending.Push(module.Globals);
                break;

            case Environment environment:
                environments.Add((environment, [.. environment.Values]));
                if (environment.Enclosing != null)
                    pending.Push(environment.Enclosing);
                foreach (SmoltObject? value in environment.Values)
                {
                    if (value != null)
                        Queue(value, pending);
                }

                break;

            case GlobalBinding binding:
                bindings.Add(binding);
                pending.Push(binding.Globals);
                break;
        }
    }

    private static void Closure(Environment? closure, GlobalBinding? binding, Stack<object> pending)
    {
        if (closure != null)
            pending.Push(closure);
        if (binding != null)
            pending.Push(binding);
    }

    // Strings, numbers, enums, host types and the host's objects hold nothing of the script's to put back.
    private static void Queue(SmoltObject value, Stack<object> pending)
    {
        if (
            value.Reference
            is SmoltList
                or SmoltMap
                or SmoltSet
                or SmoltInstance
                or SmoltClass
                or SmoltFunction
                or LambdaFunction
                or NativeMethod.Bound
                or SmoltModule
        )
            pending.Push(value.Reference);
    }

    /// <summary>
    /// Whether the state can be put back: not when a subscription made before it was taken has
    /// since been removed (by Unsubscribe, Reset or the script's off), since it can't be made again.
    /// </summary>
    public bool CanRestore(ScriptSubscriptions subscriptions) =>
        subscriptions.CountUpTo(subscriptionMark) == subscriptionsKept;

    /// <summary>Puts everything back as it was when the state was taken; see <see cref="CanRestore"/> first.</summary>
    public void Restore(Dictionary<string, SmoltModule> current, ScriptSubscriptions subscriptions)
    {
        subscriptions.RemoveAfter(subscriptionMark);

        bool rebound = false;
        foreach ((Globals file, (string, GlobalCell, SmoltObject)[] cells) in globals)
            rebound |= file.PutBack(cells);

        // A name added since may be bound in a file's cells; forget them, and they are found again by name.
        if (rebound)
        {
            foreach (GlobalBinding binding in bindings)
                binding.Forget();
        }

        if (
            current.Count != modules.Length
            || modules.Any(m => !current.TryGetValue(m.Key, out SmoltModule? now) || now != m.Value)
        )
        {
            current.Clear();
            foreach ((string path, SmoltModule module) in modules)
                current[path] = module;
        }

        foreach ((List<SmoltObject> list, SmoltObject[] items) in lists)
        {
            if (!Same(list, items))
            {
                list.Clear();
                list.AddRange(items);
            }
        }

        foreach ((SmoltMap map, KeyValuePair<SmoltObject, SmoltObject>[] entries) in maps)
            map.PutBack(entries);

        foreach ((SmoltSet set, SmoltObject[] items) in sets)
        {
            if (
                set.Count != items.Length
                || !set.Items.SequenceEqual(items, ReferenceEqualityComparer.Instance)
            )
            {
                set.Clear();
                foreach (SmoltObject item in items)
                    set.Add(item);
            }
        }

        foreach ((SmoltInstance instance, KeyValuePair<string, SmoltObject>[] fields) in instances)
            instance.PutBack(fields);

        foreach ((Environment environment, SmoltObject?[] values) in environments)
            values.CopyTo(environment.Values, 0);
    }

    private static bool Same(List<SmoltObject> list, SmoltObject[] items)
    {
        if (list.Count != items.Length)
            return false;

        for (int i = 0; i < items.Length; i++)
        {
            if (!ReferenceEquals(list[i], items[i]))
                return false;
        }

        return true;
    }
}
