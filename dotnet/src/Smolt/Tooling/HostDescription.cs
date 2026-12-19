using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Smolt.Runtime;

namespace Smolt.Tooling;

/// <summary>
/// What a host gives its scripts, as <see cref="SmoltLang.DescribeHost"/> writes it to
/// <c>smolt-host.json</c>: its globals, modules and types with their members and documentation,
/// the standard built-ins it withheld and its import policy. The language server reads the file
/// nearest a script and builds its <see cref="Natives"/> from it, so completion, hover, signature
/// help, hint checks and undeclared names match the host without loading the host's code.
/// </summary>
/// <remarks>
/// The format is versioned by its <c>smoltHost</c> number (<see cref="Format"/>): a reader refuses
/// a newer number, and ignores fields it doesn't know, so later versions of the same number only
/// add fields. The schema is <c>editors/vscode/schemas/smolt-host.schema.json</c>.
/// </remarks>
public sealed class HostDescription
{
    /// <summary>The name of the file a host writes beside its scripts.</summary>
    public const string FileName = "smolt-host.json";

    /// <summary>The version of the format this Smolt writes and reads.</summary>
    public const int Format = 1;

    /// <summary>What a described function or value says if something tries to run it: only the host can.</summary>
    internal const string OnlyDescribed =
        "This is only described in smolt-host.json: the host runs it.";

    private HostDescription(
        IReadOnlyList<Builtin> natives,
        ImportPolicy imports,
        IReadOnlyList<string> withheld
    )
    {
        Natives = natives;
        Imports = imports;
        Withheld = withheld;
    }

    /// <summary>
    /// The built-ins the host's scripts can use, as tooling takes them: the standard ones it kept,
    /// then its own. Described functions can't be run.
    /// </summary>
    public IReadOnlyList<Builtin> Natives { get; }

    /// <summary>What the host lets scripts import.</summary>
    public ImportPolicy Imports { get; }

    /// <summary>The standard built-ins the host took away.</summary>
    public IReadOnlyList<string> Withheld { get; }

    /// <summary>Analyses of imported files for the host's scripts: they see its built-ins and its import policy.</summary>
    /// <param name="readFile">Reads a script by full path, as for <see cref="ImportedFiles"/>.</param>
    public ImportedFiles Files(Func<string, string?>? readFile = null) =>
        new(readFile, natives: Natives) { Policy = Imports };

    /// <summary>The nearest <c>smolt-host.json</c>: in the folder or the folders above it; null if there is none.</summary>
    public static string? Find(string? folder)
    {
        for (
            string? current = folder;
            !string.IsNullOrEmpty(current);
            current = Path.GetDirectoryName(current)
        )
        {
            string path = Path.Combine(current, FileName);
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    /// <summary>Reads a description from a file.</summary>
    /// <exception cref="InvalidDataException">The file isn't a description this Smolt can read; the message says why and names the file.</exception>
    public static HostDescription Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{path}: {e.Message}", e);
        }
    }

    /// <summary>Reads a description from its JSON.</summary>
    /// <exception cref="InvalidDataException">The JSON isn't a description this Smolt can read; the message says why.</exception>
    public static HostDescription Parse(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(
                json,
                documentOptions: new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                }
            );
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"It isn't valid JSON: {e.Message}", e);
        }

        if (root is not JsonObject description)
            throw new InvalidDataException("It should be a JSON object.");

        int format =
            description["smoltHost"] is JsonValue number && number.TryGetValue(out int found)
                ? found
                : throw new InvalidDataException(
                    "It has no \"smoltHost\" format number, so it isn't a host description."
                );
        if (format > Format)
            throw new InvalidDataException(
                $"It is format {format}, written by a newer Smolt than this one, which reads format {Format}. Update Smolt."
            );

        Reader reader = new(description["types"] as JsonObject);
        ImportPolicy imports = description["imports"] is { } policy
            ? reader.Policy(policy)
            : ImportPolicy.All;
        List<string> withheld = Reader.Strings(description["withheld"], "withheld");

        List<Builtin> natives = [.. Builtins.All.Where(b => !withheld.Contains(b.Name))];
        foreach (JsonNode? global in Reader.Array(description["globals"], "globals"))
        {
            Builtin builtin = reader.Global(global);
            int index = natives.FindIndex(b => b.Name == builtin.Name);
            if (index >= 0)
                natives[index] = builtin;
            else
                natives.Add(builtin);
        }

        reader.CheckTypes();
        return new HostDescription(natives, imports, withheld);
    }

    // ---- Writing ----

    /// <summary>The description of a host's built-ins and import policy, as JSON.</summary>
    internal static string Write(IReadOnlyList<Builtin> natives, ImportPolicy imports)
    {
        Writer writer = new();
        JsonArray globals = [];
        foreach (
            Builtin builtin in natives.Where(b =>
                !Builtins.All.Any(standard => ReferenceEquals(standard, b))
            )
        )
            globals.Add(writer.Global(builtin));

        JsonObject description = new()
        {
            ["smoltHost"] = Format,
            ["imports"] = imports.ToString().ToLowerInvariant(),
            ["withheld"] = new JsonArray([
                .. Builtins
                    .All.Where(s => natives.All(n => n.Name != s.Name))
                    .Select(s => JsonValue.Create(s.Name)),
            ]),
            ["globals"] = globals,
            ["types"] = writer.Types(),
        };

        return description.ToJsonString(
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    NewLine = "\n",
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }
            ) + "\n";
    }

    private sealed class Writer
    {
        private readonly Dictionary<NativeType, string> ids = new(
            ReferenceEqualityComparer.Instance
        );
        private readonly HashSet<string> taken = [];
        private readonly Queue<NativeType> pending = [];

        // The types a parameter or key builds from a map, whose entries get the keys.
        private readonly Dictionary<NativeType, HostShape> keyed = new(
            ReferenceEqualityComparer.Instance
        );

        public JsonObject Global(Builtin builtin)
        {
            JsonObject global = new() { ["name"] = builtin.Name };
            if (builtin.Type != null || builtin.InstancesOf != null)
            {
                NativeType instances = builtin.Instances!;
                global["kind"] = "type";
                Doc(global, builtin.Documentation);
                global["type"] = Id(instances);
                if (builtin.Function is { } constructor)
                {
                    JsonObject made = new() { ["signatures"] = Signatures(constructor) };
                    Doc(made, constructor.Documentation);
                    Parameters(made, constructor.Parameters);
                    global["constructor"] = made;
                }

                // An enum's statics, its values, values() and parse(name), come from its names.
                if (builtin.Module is { } statics && !IsEnum(instances))
                    global["statics"] = Members(new JsonObject(), statics);
            }
            else if (builtin.Function is { } function)
            {
                global["kind"] = "function";
                Doc(global, builtin.Documentation);
                Method(global, function);
            }
            else if (builtin.Module is { } module)
            {
                global["kind"] = "module";
                Doc(global, builtin.Documentation);
                Members(global, module);
            }
            else if (builtin.ObjectType is { } type)
            {
                global["kind"] = "object";
                Doc(global, builtin.Documentation);
                global["type"] = Id(type);
            }
            else
            {
                global["kind"] = "value";
                Doc(global, builtin.Documentation);
            }

            return global;
        }

        /// <summary>
        /// The types the globals named, those their members return and those their parameters
        /// build, by id in order.
        /// </summary>
        public JsonObject Types()
        {
            SortedDictionary<string, JsonObject> types = new(StringComparer.Ordinal);
            // Writing a type's keys can name more types, and those more keys.
            bool more;
            do
            {
                while (pending.TryDequeue(out NativeType? type))
                    types[ids[type]] = Type(type);

                more = false;
                foreach ((NativeType type, HostShape shape) in keyed.ToList())
                {
                    JsonObject entry = types[ids[type]];
                    if (entry["keys"] == null)
                    {
                        entry["keys"] = new JsonArray([
                            .. shape.Keys.Select(k => (JsonNode)Key(k)),
                        ]);
                        if (shape.OtherKeys.Count > 0)
                            entry["otherKeys"] = new JsonArray([
                                .. shape.OtherKeys.Select(k => JsonValue.Create(k)),
                            ]);
                        more = true;
                    }
                }
            } while (more || pending.Count > 0);

            JsonObject result = [];
            foreach ((string id, JsonObject type) in types)
                result[id] = type;
            return result;
        }

        private JsonObject Type(NativeType type)
        {
            JsonObject entry = new() { ["name"] = type.Name };
            if (IsEnum(type))
            {
                entry["enum"] = new JsonArray([
                    .. Enum.GetNames(type.ClrType!).Select(n => JsonValue.Create(n)),
                ]);
                return entry;
            }

            Doc(entry, type.Documentation);
            IEnumerable<string> bases = type.ClrType is { } clr ? BasesOf(clr) : type.Bases;
            if (bases.Any())
                entry["bases"] = new JsonArray([.. bases.Select(b => JsonValue.Create(b))]);
            return Members(entry, type);
        }

        private static bool IsEnum(NativeType type) => type.ClrType?.IsEnum == true;

        /// <summary>The names of the classes a type derives from and the interfaces it implements.</summary>
        private static IEnumerable<string> BasesOf(Type type)
        {
            List<string> bases = [];
            for (
                Type? parent = type.BaseType;
                parent != null && parent != typeof(object) && parent != typeof(ValueType);
                parent = parent.BaseType
            )
                bases.Add(parent.Name);
            bases.AddRange(type.GetInterfaces().Select(i => i.Name).Order(StringComparer.Ordinal));
            return bases.Distinct();
        }

        private JsonObject Members(JsonObject target, NativeType type)
        {
            if (type.Methods.Count > 0)
                target["methods"] = new JsonArray([
                    .. type.Methods.Select(m =>
                        (JsonNode)Method(new JsonObject { ["name"] = m.Name }, m, doc: true)
                    ),
                ]);

            if (type.Properties.Count > 0)
                target["properties"] = new JsonArray([
                    .. type.Properties.Select(p => (JsonNode)Property(p)),
                ]);

            return target;
        }

        private JsonObject Method(JsonObject target, NativeMethod method, bool doc = false)
        {
            if (doc)
                Doc(target, method.Documentation);
            target["signatures"] = Signatures(method);
            Returns(target, method.Returns, method.ReturnsObject);
            Parameters(target, method.Parameters);
            return target;
        }

        /// <summary>What each parameter builds from a map or calls back with, by position; left out when nothing is known.</summary>
        private void Parameters(JsonObject target, IReadOnlyList<HostShape?> parameters)
        {
            JsonNode?[] shapes =
            [
                .. parameters.Select(p =>
                {
                    JsonObject shape = [];
                    return Shape(shape, p) ? shape : null;
                }),
            ];
            if (shapes.Any(s => s != null))
                target["parameters"] = new JsonArray(shapes);
        }

        /// <summary>
        /// Adds "type", the id of the record or class a map builds, or "callback", the ids of a
        /// delegate's parameters (null where unknown), written inline so Func and Action need no
        /// entry. False when there is nothing to say.
        /// </summary>
        private bool Shape(JsonObject target, HostShape? shape)
        {
            if (shape?.Callback is { } callback)
            {
                target["callback"] = new JsonArray([
                    .. callback.Select(p => ObjectId(p) is { } id ? JsonValue.Create(id) : null),
                ]);
                return true;
            }

            if (shape?.ClrType is { } clr && !IsFramework(clr))
            {
                NativeType type = NativeModules.TypeOfObject(clr);
                keyed.TryAdd(type, shape);
                target["type"] = Id(type);
                return true;
            }

            return false;
        }

        private JsonObject Key(HostKey key)
        {
            JsonObject entry = new() { ["name"] = key.Name };
            if (key.Required)
                entry["required"] = true;
            Doc(entry, key.Documentation);
            entry["text"] = key.TypeText;
            Shape(entry, key.Shape);
            return entry;
        }

        private static JsonArray Signatures(NativeMethod method) =>
            new([.. method.Signatures.Select(s => JsonValue.Create(s))]);

        private JsonObject Property(NativeProperty property)
        {
            JsonObject entry = new() { ["name"] = property.Name };
            if (property.Signature != property.Name)
                entry["signature"] = property.Signature;
            Doc(entry, property.Documentation);
            if (property.Module is { } module)
            {
                JsonObject members = new() { ["name"] = module.Name };
                Doc(members, module.Documentation);
                entry["module"] = Members(members, module);
            }

            Returns(entry, property.Returns, property.ReturnsObject);
            return entry;
        }

        private void Returns(JsonObject target, ResultKind kind, Lazy<NativeType>? returnsObject)
        {
            if (kind != ResultKind.Unknown)
                target["returns"] = kind.ToString().ToLowerInvariant();

            if (ObjectId(returnsObject) is { } id)
                target["returnsType"] = id;
        }

        /// <summary>
        /// The id of an object's or enum value's type. Framework types, such as a Type or a
        /// Stream, are left out (null): following them would describe much of .NET.
        /// </summary>
        private string? ObjectId(Lazy<NativeType>? returnsObject) =>
            returnsObject?.Value is { } type
            && !(type.ClrType is { IsEnum: false } clr && IsFramework(clr))
                ? Id(type)
                : null;

        private static bool IsFramework(Type type) =>
            type.Assembly == typeof(object).Assembly
            || type.Assembly.GetName().Name is { } name
                && (
                    name == "System"
                    || name == "netstandard"
                    || name.StartsWith("System.", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.", StringComparison.Ordinal)
                );

        /// <summary>A type's id in "types": its .NET full name, or its name when it has none, made unique.</summary>
        private string Id(NativeType type)
        {
            if (ids.TryGetValue(type, out string? id))
                return id;

            string wanted = type.ClrType?.FullName ?? type.Name;
            id = wanted;
            for (int n = 2; !taken.Add(id); n++)
                id = $"{wanted}#{n}";

            ids[type] = id;
            pending.Enqueue(type);
            return id;
        }

        private static void Doc(JsonObject target, string documentation)
        {
            if (documentation.Length > 0)
                target["doc"] = documentation;
        }
    }

    // ---- Reading ----

    private sealed class Reader
    {
        private readonly Dictionary<string, Lazy<NativeType>> types = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> enums = new(StringComparer.Ordinal);

        // The types with "keys": what a map passed for one may hold. Keys are read lazily, so
        // a record that holds one of its own kind names itself without looping.
        private readonly Dictionary<string, HostShape> shapes = new(StringComparer.Ordinal);

        public Reader(JsonObject? described)
        {
            foreach ((string id, JsonNode? node) in described ?? [])
            {
                JsonObject entry =
                    node as JsonObject
                    ?? throw new InvalidDataException($"The type \"{id}\" should be an object.");
                string name = Text(entry["name"], $"The type \"{id}\"'s name");
                if (entry["enum"] is { } names)
                {
                    enums[id] = Strings(names, $"The type \"{id}\"'s enum");
                    types[id] = new Lazy<NativeType>(() => Library.EnumValues(name));
                }
                else
                {
                    types[id] = new Lazy<NativeType>(() =>
                        new NativeType(
                            name,
                            Doc(entry),
                            Methods(entry, name),
                            Properties(entry, name)
                        )
                        {
                            Bases = Strings(entry["bases"], $"The type \"{id}\"'s bases"),
                        }
                    );
                }

                if (entry["keys"] is { } keys)
                    shapes[id] = HostShape.Described(
                        name,
                        () => Keys(keys, id),
                        null,
                        () => Strings(entry["otherKeys"], $"The type \"{id}\"'s otherKeys")
                    );
            }
        }

        /// <summary>Makes every type, so a mistake in one is found as the file is read rather than when the editor first follows it.</summary>
        public void CheckTypes()
        {
            foreach (Lazy<NativeType> type in types.Values)
                _ = type.Value;
            foreach (HostShape shape in shapes.Values)
            {
                _ = shape.Keys;
                _ = shape.OtherKeys;
            }
        }

        public Builtin Global(JsonNode? node)
        {
            JsonObject global =
                node as JsonObject
                ?? throw new InvalidDataException("Each of \"globals\" should be an object.");
            string name = Text(global["name"], "A global's name");
            string doc = Doc(global);
            string kind = Text(global["kind"], $"The global '{name}''s kind");
            switch (kind)
            {
                case "function":
                    return Builtin.For(Method(global, name, doc));
                case "module":
                    return Builtin.For(
                        new NativeType(name, doc, Methods(global, name), Properties(global, name))
                    );
                case "object":
                    return new Builtin(name, name, doc, SmoltObject.Nil)
                    {
                        ObjectType = Type(global["type"], name).Value,
                    };
                case "value":
                    return new Builtin(name, name, doc, SmoltObject.Nil);
                case "type":
                    string id = Text(global["type"], $"The type '{name}''s type");
                    Lazy<NativeType> instances = Type(global["type"], name);
                    NativeType statics =
                        enums.TryGetValue(id, out List<string>? values)
                            ? Library.EnumType(name, doc, values, null)
                        : global["statics"] is JsonObject described
                            ? new NativeType(
                                name,
                                Doc(described),
                                Methods(described, name),
                                Properties(described, name)
                            )
                        : new NativeType(name, doc, []);
                    NativeMethod? constructor = global["constructor"] is JsonObject made
                        ? new NativeMethod(
                            name,
                            Doc(made),
                            ResultKind.Unknown,
                            Unavailable,
                            Signatures(made, name)
                        )
                        {
                            ReturnsObject = instances,
                            Parameters = Parameters(made, name),
                        }
                        : null;
                    return new Builtin(
                        name,
                        constructor?.Signatures[0] ?? name,
                        doc,
                        SmoltObject.Nil
                    )
                    {
                        Function = constructor,
                        Module = statics,
                        InstancesOf = instances,
                    };
                default:
                    throw new InvalidDataException(
                        $"The global '{name}' is of kind \"{kind}\": expected function, module, object, value or type."
                    );
            }
        }

        public ImportPolicy Policy(JsonNode node) =>
            Text(node, "\"imports\"") is var text
            && Enum.TryParse(text, ignoreCase: true, out ImportPolicy policy)
            && Enum.IsDefined(policy)
            && !int.TryParse(text, out _)
                ? policy
                : throw new InvalidDataException(
                    $"\"imports\" is \"{text}\": expected all, scripts, none or dotnet."
                );

        private List<NativeMethod> Methods(JsonObject owner, string ownerName) =>
            [
                .. Array(owner["methods"], $"{ownerName}'s methods")
                    .Select(m =>
                        m as JsonObject
                        ?? throw new InvalidDataException(
                            $"Each of {ownerName}'s methods should be an object."
                        )
                    )
                    .Select(m =>
                        Method(m, Text(m["name"], $"A method of {ownerName}'s name"), Doc(m))
                    ),
            ];

        private NativeMethod Method(JsonObject method, string name, string doc) =>
            new(name, doc, Kind(method["returns"], name), Unavailable, Signatures(method, name))
            {
                ReturnsObject = method["returnsType"] is { } returned ? Type(returned, name) : null,
                Parameters = Parameters(method, name),
            };

        private HostShape?[] Parameters(JsonObject method, string name) =>
            [
                .. Array(method["parameters"], $"{name}'s parameters")
                    .Select(p =>
                        p == null ? null
                        : p is JsonObject shape ? Shape(shape, $"{name}'s parameter")
                        : throw new InvalidDataException(
                            $"Each of {name}'s parameters should be an object or null."
                        )
                    ),
            ];

        /// <summary>A parameter's or key's shape: the keyed type it names, or a callback's parameter types.</summary>
        private HostShape? Shape(JsonObject owner, string user)
        {
            if (owner["callback"] is { } callback)
                return HostShape.Described(
                    "function",
                    () => [],
                    [
                        .. Array(callback, $"{user}'s callback")
                            .Select(id => id == null ? null : Type(id, user)),
                    ]
                );

            if (owner["type"] is not { } reference)
                return null;
            _ = Type(reference, user);
            return shapes.GetValueOrDefault(Text(reference, $"{user}'s type"));
        }

        private List<HostKey> Keys(JsonNode keys, string id) =>
            [
                .. Array(keys, $"The type \"{id}\"'s keys")
                    .Select(k =>
                        k as JsonObject
                        ?? throw new InvalidDataException(
                            $"Each of the type \"{id}\"'s keys should be an object."
                        )
                    )
                    .Select(k =>
                    {
                        string name = Text(k["name"], $"A key of \"{id}\"'s name");
                        return new HostKey(
                            name,
                            k["required"] is JsonValue required
                                && required.TryGetValue(out bool yes)
                                && yes,
                            Doc(k),
                            k["text"] is { } text ? Text(text, $"The key '{name}''s text") : "",
                            Shape(k, $"The key '{name}'")
                        );
                    }),
            ];

        private List<NativeProperty> Properties(JsonObject owner, string ownerName) =>
            [
                .. Array(owner["properties"], $"{ownerName}'s properties")
                    .Select(p =>
                        p as JsonObject
                        ?? throw new InvalidDataException(
                            $"Each of {ownerName}'s properties should be an object."
                        )
                    )
                    .Select(Property),
            ];

        private NativeProperty Property(JsonObject property)
        {
            string name = Text(property["name"], "A property's name");
            return new NativeProperty(
                name,
                property["signature"] is { } signature
                    ? Text(signature, $"{name}'s signature")
                    : name,
                Doc(property),
                Kind(property["returns"], name),
                (_, _) => throw new RuntimeError(OnlyDescribed)
            )
            {
                Module = property["module"] is JsonObject module
                    ? new NativeType(
                        Text(module["name"], $"{name}'s module's name"),
                        Doc(module),
                        Methods(module, name),
                        Properties(module, name)
                    )
                    : null,
                ReturnsObject = property["returnsType"] is { } returned
                    ? Type(returned, name)
                    : null,
            };
        }

        private static string[] Signatures(JsonObject owner, string name)
        {
            List<string> signatures = Strings(owner["signatures"], $"{name}'s signatures");
            if (signatures.Count == 0)
                throw new InvalidDataException(
                    $"{name} has no signatures: give at least one, as \"{name}()\"."
                );
            if (
                signatures.FirstOrDefault(s =>
                    s.IndexOf('(') is var open && (open < 1 || !s.EndsWith(')'))
                ) is
                { } wrong
            )
                throw new InvalidDataException(
                    $"{name}'s signature \"{wrong}\" should be a name and its parameters in brackets, as \"{name}(a, b)\"."
                );
            return [.. signatures];
        }

        private Lazy<NativeType> Type(JsonNode? reference, string user)
        {
            string id = Text(reference, $"{user}'s type");
            return types.TryGetValue(id, out Lazy<NativeType>? type)
                ? type
                : throw new InvalidDataException(
                    $"{user} names the type \"{id}\", which isn't in \"types\"."
                );
        }

        private static ResultKind Kind(JsonNode? node, string user) =>
            node == null ? ResultKind.Unknown
            : Enum.TryParse(Text(node, $"{user}'s returns"), ignoreCase: true, out ResultKind kind)
            && Enum.IsDefined(kind)
            && !int.TryParse(Text(node, ""), out _)
                ? kind
            : throw new InvalidDataException(
                $"{user} returns \"{Text(node, "")}\": expected nil, bool, number, string, list, set, map or unknown."
            );

        private static string Doc(JsonObject owner) =>
            owner["doc"] is { } doc ? Text(doc, "A doc") : "";

        public static JsonArray Array(JsonNode? node, string what) =>
            node == null
                ? []
                : node as JsonArray ?? throw new InvalidDataException($"{what} should be a list.");

        public static List<string> Strings(JsonNode? node, string what) =>
            [.. Array(node, what).Select(item => Text(item, $"Each of {what}"))];

        private static string Text(JsonNode? node, string what) =>
            node is JsonValue value && value.TryGetValue(out string? text)
                ? text
                : throw new InvalidDataException($"{what} should be a string.");

        private static SmoltObject Unavailable(
            Interpreter interpreter,
            SmoltObject self,
            SmoltObject[] arguments
        ) => throw new RuntimeError(OnlyDescribed);
    }
}
