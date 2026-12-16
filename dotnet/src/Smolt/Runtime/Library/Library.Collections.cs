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
                    "remove",
                    "Removes the item at a zero-based index and returns it.",
                    ResultKind.Unknown,
                    (_, l, a) => L(l).Remove(a[0]),
                    "remove(index)"
                ),
                Method(
                    "pop",
                    "Removes the last item and returns it, so a list works as a stack with add; an error on an empty list.",
                    ResultKind.Unknown,
                    (_, l, _) => L(l).Pop(),
                    "pop()"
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
                    "Sorts the list in place and returns it, smallest first; strings by character code, so \"Z\" before \"a\". Given a function of one item, sorts by what it returns: people.sort(p => p.age), words.sort(w => w.lower()). Given a function of two, compare(a, b) returns a negative number if a comes first, 0 if equal, positive if b comes first. Equal items keep their order.",
                    ResultKind.Same,
                    (i, l, a) =>
                    {
                        Sort(i, L(l).Items, a);
                        return l;
                    },
                    "sort()",
                    "sort(key)",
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
                            ),
                    "find(test)"
                ),
                Method(
                    "findIndex",
                    "Returns the index of the first item for which test(item) is truthy, or -1.",
                    ResultKind.Number,
                    (i, l, a) =>
                        new SmoltObject(
                            L(l)
                                .Items.ToList()
                                .FindIndex(item =>
                                    Native.Callback(i, a[0], "findIndex", item).IsTruthy()
                                )
                        ),
                    "findIndex(test)"
                ),
                Method(
                    "sum",
                    "Returns the total of the items, which must be numbers: 0 for an empty list.",
                    ResultKind.Number,
                    (_, l, _) => Sum(L(l).Items),
                    "sum()"
                ),
                Method(
                    "min",
                    "Returns the smallest item, or nil for an empty list. Given key, compares key(item) instead: people.min(p => p.age) is the youngest. The first of equal items wins.",
                    ResultKind.Unknown,
                    (i, l, a) => Extreme(i, L(l).Items, a, "min", smallest: true),
                    "min()",
                    "min(key)"
                ),
                Method(
                    "max",
                    "Returns the largest item, or nil for an empty list. Given key, compares key(item) instead: words.max(w => w.length) is the longest. The first of equal items wins.",
                    ResultKind.Unknown,
                    (i, l, a) => Extreme(i, L(l).Items, a, "max", smallest: false),
                    "max()",
                    "max(key)"
                ),
                Method(
                    "unique",
                    "Returns a new list without repeated items, each kept where it first appears.",
                    ResultKind.List,
                    (_, l, _) => ListOf(L(l).Items.Distinct().ToList()),
                    "unique()"
                ),
                Method(
                    "chunk",
                    "Returns the items in lists of size, in order; the last may be shorter: [1, 2, 3, 4, 5].chunk(2) is [[1, 2], [3, 4], [5]].",
                    ResultKind.List,
                    (_, l, a) => Chunk(L(l).Items, Native.Whole(a[0], "size")),
                    "chunk(size)"
                ),
                Method(
                    "zip",
                    "Returns a list of [item, other item] pairs, one for each position both lists have: [1, 2].zip([\"a\", \"b\"]) is [[1, \"a\"], [2, \"b\"]].",
                    ResultKind.List,
                    (_, l, a) =>
                        ListOf(
                            L(l)
                                .Items.Zip(Native.Items(a[0], "zip"))
                                .Select(p => ListOf([p.First, p.Second]))
                                .ToList()
                        ),
                    "zip(other)"
                ),
                Method(
                    "repeat",
                    "Returns a new list of the items repeated count times: [0].repeat(3) is [0, 0, 0]. The items themselves aren't copied, so [[]].repeat(3) holds the same list three times.",
                    ResultKind.List,
                    (i, l, a) => RepeatList(i, L(l).Items, Native.Whole(a[0], "count")),
                    "repeat(count)"
                ),
                Method(
                    "first",
                    "Returns the first item, or nil when the list is empty.",
                    ResultKind.Unknown,
                    (_, l, _) => L(l).Items is { Count: > 0 } items ? items[0] : SmoltObject.Nil,
                    "first()"
                ),
                Method(
                    "last",
                    "Returns the last item, or nil when the list is empty.",
                    ResultKind.Unknown,
                    (_, l, _) => L(l).Items is { Count: > 0 } items ? items[^1] : SmoltObject.Nil,
                    "last()"
                ),
                Method(
                    "take",
                    "Returns a new list of the first count items, or all of them when there are fewer.",
                    ResultKind.List,
                    (_, l, a) => ListOf(L(l).Items.Take(Native.Whole(a[0], "count")).ToList()),
                    "take(count)"
                ),
                Method(
                    "skip",
                    "Returns a new list without the first count items.",
                    ResultKind.List,
                    (_, l, a) => ListOf(L(l).Items.Skip(Native.Whole(a[0], "count")).ToList()),
                    "skip(count)"
                ),
                Method(
                    "flatten",
                    "Returns a new list with the items of each list in it in its place, one level deep: [[1, 2], 3, [4]].flatten() is [1, 2, 3, 4].",
                    ResultKind.List,
                    (_, l, _) => ListOf(L(l).Items.ToList().SelectMany(Flattened).ToList()),
                    "flatten()"
                ),
                Method(
                    "flatMap",
                    "Returns a new list of what f(item) gives for each item, with a list it gives put in as its items: orders.flatMap(o => o.lines).",
                    ResultKind.List,
                    (i, l, a) =>
                        ListOf(
                            L(l)
                                .Items.ToList()
                                .SelectMany(item =>
                                    Flattened(Native.Callback(i, a[0], "flatMap", item))
                                )
                                .ToList()
                        ),
                    "flatMap(f)"
                ),
                Method(
                    "groupBy",
                    "Returns a map from each key(item) to the list of items with that key, in order: words.groupBy(w => w.length).",
                    ResultKind.Map,
                    (i, l, a) => GroupBy(i, L(l).Items, a[0]),
                    "groupBy(key)"
                ),
                Method(
                    "countBy",
                    "Returns a map from each key(item) to how many items have that key: votes.countBy(v => v).",
                    ResultKind.Map,
                    (i, l, a) => CountBy(i, L(l).Items, a[0]),
                    "countBy(key)"
                ),
                Method(
                    "partition",
                    "Returns two lists: the items for which test(item) is truthy, and the rest. let [big, small] = orders.partition(o => o.total > 100).",
                    ResultKind.List,
                    (i, l, a) => Partition(i, L(l).Items, a[0]),
                    "partition(test)"
                ),
            ],
            [
                new NativeProperty(
                    "count",
                    "count",
                    "The number of items: [1, 2].count is 2.",
                    ResultKind.Number,
                    (_, l) => new SmoltObject(L(l).Items.Count)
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
            ],
            [
                new NativeProperty(
                    "count",
                    "count",
                    "The number of values.",
                    ResultKind.Number,
                    (_, s) => new SmoltObject(S(s).Count)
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
            ],
            [
                new NativeProperty(
                    "count",
                    "count",
                    "The number of keys.",
                    ResultKind.Number,
                    (_, m) => new SmoltObject(M(m).Count)
                ),
            ]
        );

    /// <summary>A list's items, or anything else as the one item it is.</summary>
    private static IEnumerable<SmoltObject> Flattened(SmoltObject item) =>
        item.AsList() is { } list ? list.Items.ToList() : [item];

    private static SmoltObject GroupBy(
        Interpreter interpreter,
        IList<SmoltObject> items,
        SmoltObject key
    )
    {
        SmoltMap groups = new();
        foreach (SmoltObject item in items.ToList())
        {
            SmoltObject group = Native.Callback(interpreter, key, "groupBy", item);
            if (groups.Get(group).AsList() is { } list)
                list.Add(item);
            else
                groups.Set(group, ListOf([item]));
        }
        return new SmoltObject(groups);
    }

    private static SmoltObject CountBy(
        Interpreter interpreter,
        IList<SmoltObject> items,
        SmoltObject key
    )
    {
        Dictionary<SmoltObject, int> counts = [];
        List<SmoltObject> order = [];
        foreach (SmoltObject item in items.ToList())
        {
            SmoltObject group = Native.Callback(interpreter, key, "countBy", item);
            if (counts.TryGetValue(group, out int count))
                counts[group] = count + 1;
            else
            {
                counts[group] = 1;
                order.Add(group);
            }
        }

        SmoltMap map = new();
        foreach (SmoltObject group in order)
            map.Set(group, new SmoltObject(counts[group]));
        return new SmoltObject(map);
    }

    private static SmoltObject Partition(
        Interpreter interpreter,
        IList<SmoltObject> items,
        SmoltObject test
    )
    {
        List<SmoltObject> yes = [],
            no = [];
        foreach (SmoltObject item in items.ToList())
            (Native.Callback(interpreter, test, "partition", item).IsTruthy() ? yes : no).Add(item);
        return ListOf([ListOf(yes), ListOf(no)]);
    }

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
        // A function of one item is a key: work out each item's key once, then sort by them.
        if (arguments.Length > 0 && arguments[0].AsCallable() is { Arity: 1 } key)
        {
            SmoltObject[] snapshot = items.ToArray();
            (SmoltObject Key, SmoltObject Item)[] keyed =
            [
                .. snapshot.Select(item =>
                    (Native.Callback(interpreter, arguments[0], "sort", item), item)
                ),
            ];
            (SmoltObject Key, SmoltObject Item)[] sorted = MergeSort(keyed, (a, b) =>
                a.Key < b.Key ? -1
                : b.Key < a.Key ? 1
                : 0
            );
            Replace(items, [.. sorted.Select(pair => pair.Item)]);
            return;
        }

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

    private static T[] MergeSort<T>(T[] items, Comparison<T> compare)
    {
        if (items.Length < 2)
            return items;

        T[] left = MergeSort(items[..(items.Length / 2)], compare);
        T[] right = MergeSort(items[(items.Length / 2)..], compare);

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

    private static SmoltObject Sum(IList<SmoltObject> items)
    {
        SmoltObject total = new(0);
        for (int i = 0; i < items.Count; i++)
        {
            if (!items[i].IsNumber)
                throw new RuntimeError(
                    $"sum() needs numbers, but item {i} is {items[i].Described}."
                );
            total = SmoltObject.Add(total, items[i]);
        }

        return total;
    }

    /// <summary>min() and max(): the first item whose key (the item itself without one) is smallest or largest.</summary>
    private static SmoltObject Extreme(
        Interpreter interpreter,
        IList<SmoltObject> items,
        SmoltObject[] arguments,
        string method,
        bool smallest
    )
    {
        List<SmoltObject> snapshot = items.ToList();
        if (snapshot.Count == 0)
            return SmoltObject.Nil;

        SmoltObject KeyOf(SmoltObject item) =>
            arguments.Length == 0 ? item : Native.Callback(interpreter, arguments[0], method, item);

        SmoltObject best = snapshot[0],
            bestKey = KeyOf(best);
        for (int i = 1; i < snapshot.Count; i++)
        {
            SmoltObject key = KeyOf(snapshot[i]);
            if (smallest ? key < bestKey : bestKey < key)
                (best, bestKey) = (snapshot[i], key);
        }

        return best;
    }

    private static SmoltObject Chunk(IList<SmoltObject> items, int size)
    {
        if (size < 1)
            throw new RuntimeError($"The size must be at least 1, not {size}.");
        return ListOf(items.Chunk(size).Select(chunk => ListOf(chunk)).ToList());
    }

    private static SmoltObject RepeatList(
        Interpreter interpreter,
        IList<SmoltObject> items,
        int count
    )
    {
        if (count < 0)
            throw new RuntimeError("The count can't be negative.");

        long total = (long)items.Count * count;
        if (total > Array.MaxLength)
            throw new RuntimeError($"A list can't hold {total} items.");
        interpreter.Reserve(Interpreter.BytesPerItem * total);
        List<SmoltObject> repeated = new((int)total);
        for (int i = 0; i < count; i++)
            repeated.AddRange(items);
        return ListOf(repeated);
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
