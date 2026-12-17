using Smolt.Ast;

namespace Smolt.Runtime;

/// <summary>
/// What help() prints about a value and the names dir() gives for it. Both come from the same
/// definitions the editor's completion and hover use: a native method's signatures and
/// documentation, and the '//' comments above a script's own functions and classes.
/// </summary>
public static class HelpText
{
    private const string Indent = "    ";
    private const int LongestValue = 60;

    /// <summary>What help() with no value prints: how to use it, and the built-ins there are.</summary>
    /// <param name="natives">The built-ins there are; the standard ones when null.</param>
    public static IReadOnlyList<string> Overview(IReadOnlyList<Builtin>? natives = null) =>
        OverviewLines(natives).Select(l => l.Text).ToList();

    /// <summary>As <see cref="Overview"/>, with what each line is, for colouring.</summary>
    public static IReadOnlyList<HelpLine> OverviewLines(IReadOnlyList<Builtin>? natives = null)
    {
        natives ??= Builtins.All;
        string modules = string.Join(
            ", ",
            natives
                .Where(b => b.Module != null)
                .Select(b => b.Name)
                .Order(StringComparer.OrdinalIgnoreCase)
        );
        string functions = string.Join(
            ", ",
            natives
                .Where(b => b.Module == null)
                .Select(b => b.Name)
                .Order(StringComparer.OrdinalIgnoreCase)
        );
        HelpLines lines = new();
        lines.Text(
            "help(value) describes a module, class, function, instance or other value: what it is,"
        );
        lines.Text(
            "what it has and how to call it. dir(value) gives the names you can write after 'value.'."
        );
        lines.Blank();
        lines.Heading("Built-in modules");
        lines.Code(Indent + modules);
        lines.Blank();
        lines.Heading("Built-in functions");
        lines.Code(Indent + functions);
        return lines;
    }

    /// <summary>What help(value) prints.</summary>
    /// <param name="natives">The built-ins there are, to name a built-in function; the standard ones when null.</param>
    public static IReadOnlyList<string> Describe(
        SmoltObject value,
        IReadOnlyList<Builtin>? natives = null
    ) => DescribeLines(value, natives).Select(l => l.Text).ToList();

    /// <summary>As <see cref="Describe"/>, with what each line is, for colouring.</summary>
    public static IReadOnlyList<HelpLine> DescribeLines(
        SmoltObject value,
        IReadOnlyList<Builtin>? natives = null
    )
    {
        natives ??= Builtins.All;
        HelpLines lines = new();
        switch (value.SmoltType)
        {
            case SmoltType.Module:
                DescribeModule(value.AsModule()!, lines);
                break;
            case SmoltType.Class when value.AsHostType() is { } host:
                DescribeHostType(host, lines);
                break;
            case SmoltType.Class when value.AsScriptEnum() is { } scriptEnum:
                DescribeEnum(scriptEnum, lines);
                break;
            case SmoltType.Class when value.AsTrait() is { } trait:
                DescribeTrait(trait, lines);
                break;
            case SmoltType.Class:
                DescribeClass(value.GetClass(), lines);
                break;
            case SmoltType.Instance:
                DescribeInstance(value.GetSmoltInstance(), lines);
                break;
            case SmoltType.Callable:
                DescribeCallable(value.GetCallable(), natives, lines);
                break;
            case SmoltType.Native:
                NativeObject native = value.AsNative()!;
                lines.Heading($"{native.Type.Name} object");
                Documentation(native.Type.Documentation, Indent, lines);
                Members(native.Type, "", "Methods", lines);
                break;
            case SmoltType.Str:
            case SmoltType.Num:
            case SmoltType.List:
            case SmoltType.Set:
            case SmoltType.Map:
                NativeType type = TypeOf(value)!;
                lines.Heading($"A {value.TypeName}: {Shorten(value.Repr())}");
                Documentation(type.Documentation, Indent, lines);
                Members(type, value.TypeName + ".", "Methods", lines);
                break;
            case SmoltType.Enum when value.AsScriptEnumMember() is { } member:
                lines.Heading($"A {member.Enum.Name} member: {member.Name} (value {member.Value})");
                Documentation(Library.ScriptEnumValue.Documentation, Indent, lines);
                break;
            case SmoltType.Enum:
                lines.Heading($"A {value.AsEnum()!.GetType().Name} value: {value}");
                Documentation(Library.Enum.Documentation, Indent, lines);
                break;
            case SmoltType.Bool:
                lines.Heading($"A boolean: {value}");
                break;
            default:
                lines.Heading("nil: no value.");
                break;
        }

        return lines;
    }

    /// <summary>What dir(value) gives: the names that can follow 'value.', in order.</summary>
    public static IReadOnlyList<string> Names(SmoltObject value)
    {
        IEnumerable<string> names = value.SmoltType switch
        {
            SmoltType.Module => value.AsModule() is { Type: { } type }
                ? NamesOf(type)
                : value.AsModule()!.Members.Select(m => m.Name),
            SmoltType.Instance => value.GetSmoltInstance() is var instance
                ? instance
                    .Fields.Select(f => f.Key)
                    .Concat(
                        Chain(instance.Class).SelectMany(c => c.Methods.Keys.Concat(c.Setters.Keys))
                    )
                    .Where(name => !Interpreter.IsPrivateName(name))
                : [],
            SmoltType.Class => value.AsHostType() is { } host ? NamesOf(host.Statics)
            : value.AsScriptEnum() is { } scriptEnum
                ? scriptEnum
                    .Members.Select(m => m.AsScriptEnumMember()!.Name)
                    .Concat(NamesOf(Library.ScriptEnumType))
            : value.AsTrait() is { } trait
                ? trait
                    .Required.Select(m => m.Name.Lexeme)
                    .Concat(trait.Defaults.Keys)
                    .Where(name => !Interpreter.IsPrivateName(name))
            : Chain(value.GetClass())
                .SelectMany(c => c.Statics.Keys.Concat(c.StaticSetters.Keys))
                .Where(name => !Interpreter.IsPrivateName(name)),
            SmoltType.Native => NamesOf(value.AsNative()!.Type),
            SmoltType.Enum => NamesOf(
                value.AsScriptEnumMember() != null ? Library.ScriptEnumValue : Library.Enum
            ),
            _ => TypeOf(value) is { } type ? NamesOf(type) : [],
        };

        return names.Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>What a native function gives back, as a sentence; null when that isn't known.</summary>
    public static string? Returns(NativeMethod method)
    {
        if (method.ReturnsObject is { } members)
        {
            string name = members.Value.Name;
            return $"Returns {("AEIOU".Contains(char.ToUpperInvariant(name[0])) ? "an" : "a")} {name}.";
        }

        return method.Returns switch
        {
            ResultKind.Number => "Returns a number.",
            ResultKind.String => "Returns a string.",
            ResultKind.Bool => "Returns true or false.",
            ResultKind.List => "Returns a list.",
            ResultKind.Set => "Returns a set.",
            ResultKind.Map => "Returns a map.",
            _ => null,
        };
    }

    private static NativeType? TypeOf(SmoltObject value) =>
        value.SmoltType switch
        {
            SmoltType.Str => Library.String,
            SmoltType.Num => Library.Number,
            SmoltType.List => Library.List,
            SmoltType.Set => Library.Set,
            SmoltType.Map => Library.Map,
            _ => null,
        };

    private static IEnumerable<string> NamesOf(NativeType type) =>
        type.Properties.Select(p => p.Name).Concat(type.Methods.Select(m => m.Name));

    /// <summary>The class, then its superclass, and so on.</summary>
    private static IEnumerable<SmoltClass> Chain(SmoltClass? @class)
    {
        for (; @class != null; @class = @class.Superclass)
            yield return @class;
    }

    // ---- Modules ----

    private static void DescribeModule(SmoltModule module, HelpLines lines)
    {
        lines.Heading($"Module {module.Name}");
        if (module.Type != null)
        {
            Documentation(module.Type.Documentation, Indent, lines);
            Members(module.Type, module.Name + ".", "Functions", lines);
            return;
        }

        Documentation($"From {module.Path}", Indent, lines);
        List<(string Name, SmoltObject Value)> members = module
            .Members.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Section(
            "Classes",
            members.Where(m => m.Value.AsClass() != null),
            m => ClassHeading(m.Value.GetClass()),
            m => m.Value.GetClass().Documentation,
            lines
        );
        Section(
            "Traits",
            members.Where(m => m.Value.AsTrait() != null),
            m => $"trait {m.Value.AsTrait()!.Name}",
            m => m.Value.AsTrait()!.Documentation,
            lines
        );
        Section(
            "Enums",
            members.Where(m => m.Value.AsScriptEnum() != null),
            m => EnumHeading(m.Value.AsScriptEnum()!),
            m => m.Value.AsScriptEnum()!.Documentation,
            lines
        );
        Section(
            "Functions",
            members.Where(m => m.Value.SmoltType == SmoltType.Callable),
            m => Signature(m.Value.GetCallable(), m.Name),
            m => DocumentationOf(m.Value.GetCallable()),
            lines
        );
        Section(
            "Values",
            members.Where(m => !m.Value.IsCallable),
            m => $"{m.Name} = {Shorten(m.Value.Repr())}",
            _ => null,
            lines
        );
    }

    // ---- Enums ----

    /// <summary>"enum Status { Pending, Shipped }"</summary>
    private static string EnumHeading(ScriptEnum scriptEnum) =>
        $"enum {scriptEnum.Name} {{ {string.Join(", ", scriptEnum.Members.Select(m => m.AsScriptEnumMember()!.Name))} }}";

    /// <summary>A trait: what a class taking it must have, and what it gives.</summary>
    private static void DescribeTrait(ScriptTrait trait, HelpLines lines)
    {
        lines.Code($"trait {trait.Name}");
        Documentation(trait.Documentation, Indent, lines);
        Section(
            "Required methods",
            trait.Required,
            m => m.Name.Lexeme + Resolver.ParameterList(m),
            m => m.Documentation,
            lines
        );
        Section(
            "Methods",
            trait
                .Defaults.Where(d => !Interpreter.IsPrivateName(d.Key))
                .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase),
            d => Accessor(d.Value, d.Key, null),
            d => d.Value.Declaration.Documentation,
            lines
        );
    }

    private static void DescribeEnum(ScriptEnum scriptEnum, HelpLines lines)
    {
        lines.Code($"enum {scriptEnum.Name}");
        Documentation(scriptEnum.Documentation, Indent, lines);
        Section(
            "Members",
            scriptEnum.Members.Select(m => m.AsScriptEnumMember()!),
            m => $"{scriptEnum.Name}.{m.Name} = {m.Value}",
            _ => null,
            lines
        );
        lines.Blank();
        lines.Heading("Functions");
        foreach (NativeMethod method in Library.ScriptEnumType.Methods)
            Method(method, scriptEnum.Name + ".", Indent, lines);
    }

    /// <summary>A native type's values, then its functions, each written as prefix.name.</summary>
    private static void Members(
        NativeType type,
        string prefix,
        string methodsHeading,
        HelpLines lines
    )
    {
        Section("Values", type.Properties, p => prefix + p.Signature, p => p.Documentation, lines);

        if (type.Methods.Count == 0)
            return;

        lines.Blank();
        lines.Heading(methodsHeading);
        foreach (NativeMethod method in type.Methods)
            Method(method, prefix, Indent, lines);
    }

    /// <param name="indent">Before each signature; the documentation goes one step further in.</param>
    private static void Method(NativeMethod method, string prefix, string indent, HelpLines lines)
    {
        foreach (string signature in method.Signatures)
            lines.Code(indent + prefix + signature);

        Documentation(method.Documentation, indent + Indent, lines);
        // The documentation usually says what comes back; a .NET object's type is worth naming anyway.
        if (
            Returns(method) is { } returns
            && (
                method.ReturnsObject != null
                || !method.Documentation.Contains("returns", StringComparison.OrdinalIgnoreCase)
            )
        )
            lines.Text(indent + Indent + returns);
    }

    // ---- Classes and instances ----

    private static void DescribeClass(SmoltClass @class, HelpLines lines)
    {
        lines.Code(ClassHeading(@class));
        Documentation(@class.Documentation, Indent, lines);
        ClassMembers(@class, lines);
    }

    /// <summary>A type the host added: how to make one, its static members, and what an instance has.</summary>
    private static void DescribeHostType(HostType type, HelpLines lines)
    {
        // The standard library's own types (Error) don't name the .NET type behind them.
        string clr =
            type.ClrType.Assembly == typeof(HostType).Assembly
                ? ""
                : $" (.NET {type.ClrType.Name})";
        lines.Code(type.ClrType.IsEnum ? $"enum {type.Name}{clr}" : $"class {type.Name}{clr}");
        Documentation(type.Constructor?.Documentation ?? type.Statics.Documentation, Indent, lines);
        if (type.Constructor != null)
            Section("Constructors", type.Constructor.Signatures, s => s, _ => null, lines);

        Members(
            type.Statics,
            type.Name + ".",
            type.ClrType.IsEnum ? "Functions" : "Static methods",
            lines
        );
        if (
            !type.ClrType.IsEnum
            && type.Instances is { } instances
            && (instances.Methods.Count > 0 || instances.Properties.Count > 0)
        )
        {
            Section(
                "Instance values",
                instances.Properties,
                p => p.Signature,
                p => p.Documentation,
                lines
            );
            Section(
                "Instance methods",
                instances.Methods.SelectMany(m => m.Signatures),
                s => s,
                _ => null,
                lines
            );
        }
    }

    private static void DescribeInstance(SmoltInstance instance, HelpLines lines)
    {
        lines.Heading($"An instance of {ClassHeading(instance.Class)}");
        Documentation(instance.Class.Documentation, Indent, lines);
        Section(
            "Fields",
            instance.Fields.Where(f => !Interpreter.IsPrivateName(f.Key)),
            f => $"{f.Key} = {Shorten(f.Value.Repr())}",
            _ => null,
            lines
        );
        ClassMembers(instance.Class, lines);
    }

    private static string ClassHeading(SmoltClass @class) =>
        (@class.IsData ? "data " : "")
        + (
            @class.Superclass == null
                ? $"class {@class.Name}"
                : $"class {@class.Name} < {@class.Superclass.Name}"
        )
        + (
            @class.Traits.Count == 0
                ? ""
                : " with " + string.Join(", ", @class.Traits.Select(t => t.Name))
        );

    /// <summary>
    /// Methods, getters, setters and static methods, with those inherited marked by the class
    /// they come from. A property is listed once, as "(getter and setter)" when it has both.
    /// </summary>
    private static void ClassMembers(SmoltClass @class, HelpLines lines)
    {
        Section(
            "Methods",
            WithSetters(Inherited(@class, c => c.Methods), Inherited(@class, c => c.Setters)),
            m => Accessor(m.Function, m.Name, @class.FindSetter(m.Name)) + From(@class, m.Owner),
            m => m.Function.Declaration.Documentation,
            lines
        );
        Section(
            "Static methods",
            WithSetters(Inherited(@class, c => c.Statics), Inherited(@class, c => c.StaticSetters)),
            m =>
                $"{@class.Name}.{Accessor(m.Function, m.Name, @class.FindStaticSetter(m.Name))}"
                + From(@class, m.Owner),
            m => m.Function.Declaration.Documentation,
            lines
        );
    }

    /// <summary>The methods, and the setters whose name no method or getter has, in name order.</summary>
    /// <remarks>Private ('_') members are left out: they are the class's own business.</remarks>
    private static List<(string Name, SmoltFunction Function, SmoltClass Owner)> WithSetters(
        List<(string Name, SmoltFunction Function, SmoltClass Owner)> methods,
        List<(string Name, SmoltFunction Function, SmoltClass Owner)> setters
    ) =>
        methods
            .Concat(setters.Where(s => !methods.Exists(m => m.Name == s.Name)))
            .Where(m => !Interpreter.IsPrivateName(m.Name))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string Accessor(SmoltFunction function, string name, SmoltFunction? setter) =>
        function switch
        {
            { IsGetter: true } when setter != null => $"{name} (getter and setter)",
            { IsSetter: true } => $"{name} (setter)",
            _ => Signature(function, name),
        };

    /// <summary>Each name once, from the nearest class that declares it, in name order.</summary>
    private static List<(string Name, SmoltFunction Function, SmoltClass Owner)> Inherited(
        SmoltClass @class,
        Func<SmoltClass, IReadOnlyDictionary<string, SmoltFunction>> table
    )
    {
        Dictionary<string, (string, SmoltFunction, SmoltClass)> found = new();
        foreach (SmoltClass owner in Chain(@class))
        {
            foreach ((string name, SmoltFunction function) in table(owner))
                found.TryAdd(name, (name, function, owner));
        }

        return found.Values.OrderBy(m => m.Item1, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string From(SmoltClass @class, SmoltClass owner) =>
        owner == @class ? "" : $"  (from {owner.Name})";

    // ---- Functions ----

    private static void DescribeCallable(
        ISmoltCallable callable,
        IReadOnlyList<Builtin> natives,
        HelpLines lines
    )
    {
        if (callable is NativeMethod.Bound bound)
        {
            Method(bound.Method, Owner(bound.Method, natives), "", lines);
            return;
        }

        if (
            natives.FirstOrDefault(b => ReferenceEquals(b.Value.AsCallable(), callable)) is
            { } builtin
        )
        {
            lines.Code(builtin.Signature);
            Documentation(builtin.Documentation, Indent, lines);
            return;
        }

        lines.Code(Signature(callable, null));
        Documentation(DocumentationOf(callable), Indent, lines);
    }

    /// <summary>"Math." for a function of a built-in module, "string." for a string method, otherwise nothing.</summary>
    private static string Owner(NativeMethod method, IReadOnlyList<Builtin> natives)
    {
        if (natives.FirstOrDefault(b => b.Module?.Methods.Contains(method) == true) is { } module)
            return module.Name + ".";

        foreach (
            NativeType type in (NativeType[])
                [Library.String, Library.Number, Library.List, Library.Set, Library.Map]
        )
        {
            if (type.Methods.Contains(method))
                return type.Name.ToLowerInvariant() + ".";
        }

        return "";
    }

    /// <param name="name">The name it is known by, when the callable doesn't carry one.</param>
    private static string Signature(ISmoltCallable callable, string? name) =>
        callable switch
        {
            SmoltFunction { Declaration: var function } when function.IsGetter =>
                $"{function.Name.Lexeme} (getter)",
            SmoltFunction { Declaration: var function } => function.Name.Lexeme
                + Resolver.ParameterList(function),
            LambdaFunction { Expression: var lambda } => (name == null ? "" : name + " = ")
                + Resolver.ParameterList(lambda)
                + " => ...",
            NativeMethod.Bound bound => (name ?? bound.Method.Name)
                + Parameters(bound.Method.Signatures.MaxBy(s => s.Length)!),
            _ => $"{name ?? "function"}(...)",
        };

    /// <summary>The "(a, b)" part of a signature.</summary>
    private static string Parameters(string signature)
    {
        int open = signature.IndexOf('(');
        return open < 0 ? "" : signature[open..];
    }

    private static string? DocumentationOf(ISmoltCallable callable) =>
        callable switch
        {
            SmoltFunction function => function.Declaration.Documentation,
            LambdaFunction lambda => lambda.Expression.Documentation,
            NativeMethod.Bound bound => bound.Method.Documentation,
            _ => null,
        };

    // ---- Layout ----

    /// <summary>A heading and, under it, each item with its documentation indented below; nothing when there are no items.</summary>
    private static void Section<T>(
        string heading,
        IEnumerable<T> items,
        Func<T, string> line,
        Func<T, string?> documentation,
        HelpLines lines
    )
    {
        bool first = true;
        foreach (T item in items)
        {
            if (first)
            {
                lines.Blank();
                lines.Heading(heading);
                first = false;
            }

            lines.Code(Indent + line(item));
            Documentation(documentation(item), Indent + Indent, lines);
        }
    }

    private static void Documentation(string? text, string indent, HelpLines lines)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length == 0)
                lines.Blank();
            else
                lines.Text(indent + line);
        }
    }

    private static string Shorten(string text)
    {
        text = text.Replace("\n", " ");
        return text.Length <= LongestValue ? text : text[..(LongestValue - 3)] + "...";
    }
}

/// <summary>What a line of help() is, for colouring it.</summary>
public enum HelpLineKind
{
    Blank,

    /// <summary>What a value is ("Module Math"), or a section ("Functions").</summary>
    Heading,

    /// <summary>A signature, a declaration or a value, written as Smolt: "Math.round(x, digits)".</summary>
    Code,

    /// <summary>Documentation and other prose.</summary>
    Text,
}

/// <summary>A line help() prints, with its indent, and what it is.</summary>
public readonly record struct HelpLine(string Text, HelpLineKind Kind)
{
    public override string ToString() => Text;
}

internal sealed class HelpLines : List<HelpLine>
{
    public void Blank() => Add(new HelpLine("", HelpLineKind.Blank));

    public void Heading(string text) => Add(new HelpLine(text, HelpLineKind.Heading));

    public void Code(string text) => Add(new HelpLine(text, HelpLineKind.Code));

    public void Text(string text) => Add(new HelpLine(text, HelpLineKind.Text));
}
