namespace Smolt.Runtime;

public static partial class Library
{
    private static SmoltList L(SmoltObject self) => self.GetList();

    private static SmoltSet S(SmoltObject self) => self.GetSet();

    private static SmoltMap M(SmoltObject self) => self.GetMap();

    private static SmoltObject ListOf(IEnumerable<SmoltObject> items) => new(new SmoltList(items));

    /// <summary>list.join: under a memory limit, reserves room for the separators and the string items first.</summary>
    private static string Join(Interpreter interpreter, IList<SmoltObject> items, string separator)
    {
        if (interpreter.MaxMemory != null && items.Count > 0)
        {
            long characters = (long)separator.Length * (items.Count - 1);
            foreach (SmoltObject item in items)
                characters += item.AsString()?.Length ?? 0;
            interpreter.Reserve(sizeof(char) * characters);
        }

        return string.Join(separator, items);
    }

    public static NativeType List { get; } =
        new(
            "List",
            "A list of values, in order. Index with list[i], starting at 0.",
            [
                Method(
                    "add",
                    "Appends an item to the end of the list.",
                    ResultKind.Nil,
                    (_, l, a) =>
                    {
                        L(l).Add(a[0]);
                        return SmoltObject.Nil;
                    },
                    "add(item)"
                ),
                Method(
                    "at",
                    "Returns the item at a zero-based index, like list[index].",
                    ResultKind.Unknown,
                    (_, l, a) => L(l).At(a[0]),
                    "at(index)"
                ),
                Method(
                    "count",
                    "Returns the number of items.",
                    ResultKind.Number,
                    (_, l, _) => L(l).Count(),
                    "count()"
                ),
                Method(
                    "remove",
                    "Removes the item at a zero-based index and returns it.",
                    ResultKind.Unknown,
                    (_, l, a) => L(l).Remove(a[0]),
                    "remove(index)"
                ),
                Method(
                    "insert",
                    "Inserts an item before a zero-based index; an index equal to count() appends.",
                    ResultKind.Nil,
                    (_, l, a) =>
                    {
                        L(l).Items.Insert(Native.Position(a[0], L(l).Items.Count, "index"), a[1]);
                        return SmoltObject.Nil;
                    },
                    "insert(index, item)"
                ),
                Method(
                    "clear",
                    "Removes every item.",
                    ResultKind.Nil,
                    (_, l, _) =>
                    {
                        L(l).Items.Clear();
                        return SmoltObject.Nil;
                    },
                    "clear()"
                ),
                Method(
                    "isEmpty",
                    "Returns true if the list has no items.",
                    ResultKind.Bool,
                    (_, l, _) => Bool(L(l).Items.Count == 0),
                    "isEmpty()"
                ),
                Method(
                    "contains",
                    "Returns true if an item equals the value.",
                    ResultKind.Bool,
                    (_, l, a) => Bool(L(l).Items.Contains(a[0])),
                    "contains(value)"
                ),
                Method(
                    "indexOf",
                    "Returns the index of the first item equal to the value, or -1.",
                    ResultKind.Number,
                    (_, l, a) => new SmoltObject(L(l).Items.IndexOf(a[0])),
                    "indexOf(value)"
                ),
                Method(
                    "slice",
                    "Returns a new list of the items from start up to, but not including, end (or to the end), or of all of them. A negative position counts from the end, and positions past either end stop there: xs.slice(0, 3) is at most three items, xs.slice(-2) the last two.",
                    ResultKind.List,
                    (_, l, a) => ListOf(Slice(L(l).Items, a)),
                    "slice()",
                    "slice(start)",
                    "slice(start, end)"
                ),
                Method(
                    "join",
                    "Joins the items' printed forms into one string, with the separator between them.",
                    ResultKind.String,
                    (i, l, a) =>
                        new SmoltObject(Join(i, L(l).Items, a.Length > 0 ? a[0].GetString() : "")),
                    "join()",
                    "join(separator)"
                ),
                Method(
                    "reverse",
                    "Reverses the list in place and returns it.",
                    ResultKind.Same,
                    (_, l, _) =>
                    {
                        Replace(L(l).Items, L(l).Items.Reverse().ToArray());
                        return l;
                    },
                    "reverse()"
                ),
                Method(
                    "sort",
                    "Sorts the list in place and returns it. compare(a, b) returns a negative number if a comes first, 0 if equal, positive if b comes first.",
                    ResultKind.Same,
                    (i, l, a) =>
                    {
                        Sort(i, L(l).Items, a);
                        return l;
                    },
                    "sort()",
                    "sort(compare)"
                ),
                Method(
                    "map",
                    "Returns a new list of f(item) for each item.",
                    ResultKind.List,
                    (i, l, a) =>
                        ListOf(
                            L(l)
                                .Items.ToList()
                                .Select(item => Native.Callback(i, a[0], "map", item))
                                .ToList()
                        ),
                    "map(f)"
                ),
                Method(
                    "filter",
                    "Returns a new list of the items for which keep(item) is truthy.",
                    ResultKind.List,
                    (i, l, a) =>
                        ListOf(
                            L(l)
                                .Items.ToList()
                                .Where(item => Native.Callback(i, a[0], "filter", item).IsTruthy())
                                .ToList()
                        ),
                    "filter(keep)"
                ),
                Method(
                    "reduce",
                    "Combines the items with f(total, item), starting from start or else the first item.",
                    ResultKind.Unknown,
                    (i, l, a) => Reduce(i, L(l).Items, a),
                    "reduce(f)",
                    "reduce(f, start)"
                ),
                Method(
                    "forEach",
                    "Calls f(item) for each item.",
                    ResultKind.Nil,
                    (i, l, a) =>
                    {
                        foreach (SmoltObject item in L(l).Items.ToList())
                            Native.Callback(i, a[0], "forEach", item);
                        return SmoltObject.Nil;
                    },
                    "forEach(f)"
                ),
                Method(
                    "any",
                    "Returns true if test(item) is truthy for any item.",
                    ResultKind.Bool,
                    (i, l, a) =>
                        Bool(
                            L(l)
                                .Items.ToList()
                                .Any(item => Native.Callback(i, a[0], "any", item).IsTruthy())
                        ),
                    "any(test)"
                ),
                Method(
                    "all",
                    "Returns true if test(item) is truthy for every item.",
                    ResultKind.Bool,
                    (i, l, a) =>
                        Bool(
                            L(l)
                                .Items.ToList()
                                .All(item => Native.Callback(i, a[0], "all", item).IsTruthy())
                        ),
                    "all(test)"
                ),
                Method(
                    "find",
                    "Returns the first item for which test(item) is truthy, or nil.",
                    ResultKind.Unknown,
                    (i, l, a) =>
                        L(l)
                            .Items.ToList()
                            .FirstOrDefault(item =>
                                Native.Callback(i, a[0], "find", item).IsTruthy()
                            )
                        ?? SmoltObject.Nil,
                    "find(test)"
                ),
            ]
        );

    public static NativeType Set { get; } =
        new(
            "Set",
            "Unique values, in the order they were added. Make one with Set() or Set(list).",
            [
                Method(
                    "add",
                    "Adds a value. Returns true if it wasn't already in the set.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(S(s).Add(a[0])),
                    "add(value)"
                ),
                Method(
                    "remove",
                    "Removes a value. Returns true if it was in the set.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(S(s).Remove(a[0])),
                    "remove(value)"
                ),
                Method(
                    "contains",
                    "Returns true if the value is in the set.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(S(s).Contains(a[0])),
                    "contains(value)"
                ),
                Method(
                    "count",
                    "Returns the number of values.",
                    ResultKind.Number,
                    (_, s, _) => new SmoltObject(S(s).Count),
                    "count()"
                ),
                Method(
                    "isEmpty",
                    "Returns true if the set has no values.",
                    ResultKind.Bool,
                    (_, s, _) => Bool(S(s).Count == 0),
                    "isEmpty()"
                ),
                Method(
                    "clear",
                    "Removes every value.",
                    ResultKind.Nil,
                    (_, s, _) =>
                    {
                        S(s).Clear();
                        return SmoltObject.Nil;
                    },
                    "clear()"
                ),
                Method(
                    "union",
                    "Returns a new set of the values in either set (also: a + b). other can be a set or a list.",
                    ResultKind.Set,
                    (_, s, a) => new SmoltObject(S(s).Union(Native.Items(a[0], "union"))),
                    "union(other)"
                ),
                Method(
                    "intersect",
                    "Returns a new set of the values in both sets.",
                    ResultKind.Set,
                    (_, s, a) => new SmoltObject(S(s).Intersect(Native.Items(a[0], "intersect"))),
                    "intersect(other)"
                ),
                Method(
                    "difference",
                    "Returns a new set of the values in this set but not the other (also: a - b).",
                    ResultKind.Set,
                    (_, s, a) => new SmoltObject(S(s).Difference(Native.Items(a[0], "difference"))),
                    "difference(other)"
                ),
                Method(
                    "symmetricDifference",
                    "Returns a new set of the values in exactly one of the two sets.",
                    ResultKind.Set,
                    (_, s, a) =>
                        new SmoltObject(
                            S(s).SymmetricDifference(Native.Items(a[0], "symmetricDifference"))
                        ),
                    "symmetricDifference(other)"
                ),
                Method(
                    "isSubsetOf",
                    "Returns true if every value in this set is also in the other.",
                    ResultKind.Bool,
                    (_, s, a) => Bool(S(s).IsSubsetOf(Native.Items(a[0], "isSubsetOf"))),
                    "isSubsetOf(other)"
                ),
                Method(
                    "isSupersetOf",
                    "Returns true if every value in the other is also in this set.",
                    ResultKind.Bool,
                    (_, s, a) =>
                        Bool(
                            new SmoltSet(Native.Items(a[0], "isSupersetOf")).IsSubsetOf(S(s).Items)
                        ),
                    "isSupersetOf(other)"
                ),
                Method(
                    "isDisjointFrom",
                    "Returns true if the sets have no values in common.",
                    ResultKind.Bool,
                    (_, s, a) =>
                        Bool(S(s).Intersect(Native.Items(a[0], "isDisjointFrom")).Count == 0),
                    "isDisjointFrom(other)"
                ),
                Method(
                    "toList",
                    "Returns the values as a list, in the order they were added.",
                    ResultKind.List,
                    (_, s, _) => ListOf(S(s).Items),
                    "toList()"
                ),
                Method(
                    "forEach",
                    "Calls f(value) for each value.",
                    ResultKind.Nil,
                    (i, s, a) =>
                    {
                        foreach (SmoltObject value in S(s).Items.ToList())
                            Native.Callback(i, a[0], "forEach", value);
                        return SmoltObject.Nil;
                    },
                    "forEach(f)"
                ),
            ]
        );

    public static NativeType Map { get; } =
        new(
            "Map",
            "Keys and their values. Make one with Map() or { name: value }; read and write with map[key], or map.name for a key that is a name and not a method's.",
            [
                Method(
                    "get",
                    "Returns the value for a key, or missing (nil if not given) if there is none.",
                    ResultKind.Unknown,
                    (_, m, a) => M(m).Get(a[0], a.Length > 1 ? a[1] : null),
                    "get(key)",
                    "get(key, missing)"
                ),
                Method(
                    "set",
                    "Sets the value for a key, like map[key] = value.",
                    ResultKind.Nil,
                    (_, m, a) =>
                    {
                        M(m).Set(a[0], a[1]);
                        return SmoltObject.Nil;
                    },
                    "set(key, value)"
                ),
                Method(
                    "has",
                    "Returns true if the map has the key.",
                    ResultKind.Bool,
                    (_, m, a) => Bool(M(m).Has(a[0])),
                    "has(key)"
                ),
                Method(
                    "remove",
                    "Removes a key and returns its value, or nil if it wasn't there.",
                    ResultKind.Unknown,
                    (_, m, a) => M(m).Remove(a[0]),
                    "remove(key)"
                ),
                Method(
                    "count",
                    "Returns the number of keys.",
                    ResultKind.Number,
                    (_, m, _) => new SmoltObject(M(m).Count),
                    "count()"
                ),
                Method(
                    "isEmpty",
                    "Returns true if the map has no keys.",
                    ResultKind.Bool,
                    (_, m, _) => Bool(M(m).Count == 0),
                    "isEmpty()"
                ),
                Method(
                    "clear",
                    "Removes every key.",
                    ResultKind.Nil,
                    (_, m, _) =>
                    {
                        M(m).Clear();
                        return SmoltObject.Nil;
                    },
                    "clear()"
                ),
                Method(
                    "keys",
                    "Returns the keys as a list, in the order they were added.",
                    ResultKind.List,
                    (_, m, _) => ListOf(M(m).Keys),
                    "keys()"
                ),
                Method(
                    "values",
                    "Returns the values as a list.",
                    ResultKind.List,
                    (_, m, _) => ListOf(M(m).Values),
                    "values()"
                ),
                Method(
                    "entries",
                    "Returns a list of [key, value] pairs.",
                    ResultKind.List,
                    (_, m, _) => ListOf(M(m).Entries.Select(e => ListOf([e.Key, e.Value]))),
                    "entries()"
                ),
                Method(
                    "forEach",
                    "Calls f(key, value) for each key.",
                    ResultKind.Nil,
                    (i, m, a) =>
                    {
                        foreach (var e in M(m).Entries.ToList())
                            Native.Callback(i, a[0], "forEach", e.Key, e.Value);
                        return SmoltObject.Nil;
                    },
                    "forEach(f)"
                ),
            ]
        );

    private static IEnumerable<SmoltObject> Slice(IList<SmoltObject> items, SmoltObject[] arguments)
    {
        (int start, int end) = Native.Range(arguments, items.Count);
        return items is List<SmoltObject> own
            ? own.GetRange(start, end - start)
            : items.Skip(start).Take(end - start).ToList();
    }

    /// <summary>Puts new items in a list's place, item by item, so a host's list is changed in place too.</summary>
    private static void Replace(IList<SmoltObject> items, SmoltObject[] replacement)
    {
        for (int i = 0; i < replacement.Length; i++)
            items[i] = replacement[i];
    }

    private static void Sort(
        Interpreter interpreter,
        IList<SmoltObject> items,
        SmoltObject[] arguments
    )
    {
        Comparison<SmoltObject> compare =
            arguments.Length == 0
                ? (a, b) =>
                    a < b ? -1
                    : b < a ? 1
                    : 0
                : (a, b) =>
                    Math.Sign(Native.Callback(interpreter, arguments[0], "sort", a, b).GetNumber());

        // A merge sort: stable, unlike List.Sort, and errors from compare pass through unwrapped.
        Replace(items, MergeSort(items.ToArray(), compare));
    }

    private static SmoltObject[] MergeSort(SmoltObject[] items, Comparison<SmoltObject> compare)
    {
        if (items.Length < 2)
            return items;

        SmoltObject[] left = MergeSort(items[..(items.Length / 2)], compare);
        SmoltObject[] right = MergeSort(items[(items.Length / 2)..], compare);

        int l = 0,
            r = 0;
        for (int i = 0; i < items.Length; i++)
        {
            // Take from the left on ties, which keeps equal items in their original order.
            items[i] =
                r >= right.Length || l < left.Length && compare(left[l], right[r]) <= 0
                    ? left[l++]
                    : right[r++];
        }

        return items;
    }

    private static SmoltObject Reduce(
        Interpreter interpreter,
        IList<SmoltObject> items,
        SmoltObject[] arguments
    )
    {
        List<SmoltObject> snapshot = items.ToList();
        int first = 0;
        SmoltObject total;
        if (arguments.Length > 1)
            total = arguments[1];
        else if (snapshot.Count > 0)
            (total, first) = (snapshot[0], 1);
        else
            throw new RuntimeError("Can't reduce an empty list without a start value.");

        for (int i = first; i < snapshot.Count; i++)
            total = Native.Callback(interpreter, arguments[0], "reduce", total, snapshot[i]);

        return total;
    }
}
