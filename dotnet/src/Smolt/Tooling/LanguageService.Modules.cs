using System.Text;
using Smolt.Ast;
using Smolt.Runtime;

namespace Smolt.Tooling;

public enum ModuleItemKind
{
    /// <summary>A heading that groups modules, such as "Built-in".</summary>
    Section,

    /// <summary>The script being edited.</summary>
    Script,

    /// <summary>A module: built in, or imported from a script or a .NET assembly.</summary>
    Module,

    Class,
    Function,
    Method,
    Field,
    Variable,

    /// <summary>A module's value, such as Math.PI or Env.args.</summary>
    Value,
}

/// <summary>
/// An entry in the Modules panel: the script's own declarations, the modules it imports and what
/// they declare, and the built-in modules and functions, each with what help can say about it.
/// </summary>
/// <param name="Key">Names the entry from its section down, such as "builtin/Http/get", the same from one analysis to the next.</param>
/// <param name="Detail">Shown after the name: parameters, a superclass, a type, or where a module comes from.</param>
public sealed record ModuleItem(
    string Key,
    string Name,
    ModuleItemKind Kind,
    string Detail,
    IReadOnlyList<ModuleItem> Children
)
{
    /// <summary>How to call or write it, one line per form, such as "Http.get(url)" and "Http.get(url, options)".</summary>
    public IReadOnlyList<string> Signatures { get; init; } = [];

    public string? Documentation { get; init; }

    /// <summary>What a function gives back, when that says more than its documentation does.</summary>
    public string? Returns { get; init; }

    /// <summary>Where it is declared, for one in the script or a script it imports.</summary>
    public SourceLocation? Location { get; init; }

    /// <summary>For the script's own declarations: the lines they span, so the panel can follow the caret.</summary>
    public int StartLine { get; init; }

    public int EndLine { get; init; }

    /// <summary>Whether the panel opens it at first: sections, the script, imports and classes, but not each built-in module.</summary>
    public bool StartsExpanded { get; init; }

    public bool HasHelp => Signatures.Count > 0 || Documentation != null || Returns != null;
}

public sealed partial class LanguageService
{
    private static ModuleItem? builtinSection;

    /// <summary>
    /// The script's declarations, then each module it imports with what that declares, then the
    /// built-in modules and functions.
    /// </summary>
    public IReadOnlyList<ModuleItem> GetModules()
    {
        List<ModuleItem> items = [ScriptItem()];
        foreach (ImportStmt import in Analysis.Statements.OfType<ImportStmt>())
            items.Add(ImportItem(import));

        items.Add(
            ReferenceEquals(natives, Builtins.All) ? BuiltinModules : BuiltinSection(natives)
        );
        return items;
    }

    /// <summary>The standard built-in modules and functions, under one heading.</summary>
    public static ModuleItem BuiltinModules => builtinSection ??= BuiltinSection(Builtins.All);

    /// <summary>Some built-in modules and functions, such as those a host offers, under one heading.</summary>
    public static ModuleItem BuiltinSection(IReadOnlyList<Builtin> natives) =>
        new("builtin", "Built-in", ModuleItemKind.Section, "", BuiltinItems(natives))
        {
            Documentation =
                "The modules and functions every script can use without importing them.",
            StartsExpanded = true,
        };

    private ModuleItem ScriptItem()
    {
        string name = filePath == null ? "This script" : Path.GetFileName(filePath);
        return new ModuleItem(
            "script",
            name,
            ModuleItemKind.Script,
            filePath == null ? "" : "this script",
            DeclarationItems(GetOutline(), "script", file: null)
        )
        {
            Documentation = "What this script declares. Pick one to go to it.",
            StartsExpanded = true,
        };
    }

    /// <param name="file">The full path of an imported script, or null for this one.</param>
    private List<ModuleItem> DeclarationItems(
        IEnumerable<OutlineItem> outline,
        string parent,
        string? file
    ) =>
        outline
            .Select(item =>
            {
                string key = $"{parent}/{item.Name}";
                HoverInfo? hover = GetHover(item.Line, item.Column);
                return new ModuleItem(
                    key,
                    item.Name,
                    KindOf(item.Kind),
                    item.Detail,
                    DeclarationItems(item.Children, key, file)
                )
                {
                    Signatures = hover == null ? [] : hover.Title.Split('\n'),
                    Documentation = hover?.Documentation,
                    Location = new SourceLocation(item.Line, item.Column, item.Name.Length)
                    {
                        File = file,
                    },
                    StartLine = item.StartLine,
                    EndLine = item.EndLine,
                    StartsExpanded =
                        item.Kind is OutlineKind.Class or OutlineKind.Enum or OutlineKind.Trait,
                };
            })
            .ToList();

    private static ModuleItemKind KindOf(OutlineKind kind) =>
        kind switch
        {
            OutlineKind.Class or OutlineKind.Enum or OutlineKind.Trait => ModuleItemKind.Class,
            OutlineKind.EnumMember => ModuleItemKind.Value,
            OutlineKind.Method => ModuleItemKind.Method,
            OutlineKind.Field => ModuleItemKind.Field,
            OutlineKind.Function => ModuleItemKind.Function,
            _ => ModuleItemKind.Variable,
        };

    private ModuleItem ImportItem(ImportStmt import)
    {
        string alias = import.Alias.Lexeme;
        string written = import.Path.Literal?.AsString() ?? "";
        string key = $"import/{alias}";
        if (import.DotNet != null)
            return NamespaceItem(written, alias, key);

        string usage = $"import \"{written}\" as {alias}";
        string? path = ImportedPath(written);

        if (path == null)
        {
            return new ModuleItem(key, alias, ModuleItemKind.Module, $"{written}, not found", [])
            {
                Signatures = [usage],
                Documentation = $"Can't find '{written}'.",
            };
        }

        if (ModuleLocator.IsAssembly(path))
        {
            (NativeType? module, string? problem) = imports.AssemblyModule(path);
            return new ModuleItem(
                key,
                alias,
                ModuleItemKind.Module,
                written,
                module == null ? [] : MemberItems(module, alias, key)
            )
            {
                Signatures = [usage],
                Documentation =
                    module == null ? problem : Join(module.Documentation, $"From {path}."),
                StartsExpanded = true,
            };
        }

        LanguageService? service = imports.ServiceFor(path);
        return new ModuleItem(
            key,
            alias,
            ModuleItemKind.Module,
            written,
            service == null
                ? []
                : service.DeclarationItems(
                    service.GetOutline().Where(i => !SmoltModule.IsPrivate(i.Name)),
                    key,
                    path
                )
        )
        {
            Signatures = [usage],
            Documentation = service == null ? $"Can't read '{written}'." : $"From {path}.",
            Location = service == null ? null : new SourceLocation(1, 1, 0) { File = path },
            StartsExpanded = true,
        };
    }

    /// <summary>
    /// An 'import dotnet': the namespace's types by name. Their constructors and statics aren't
    /// listed, so a namespace as large as System costs no reflection until a type is used.
    /// </summary>
    private ModuleItem NamespaceItem(string written, string alias, string key)
    {
        (NativeType? module, string? problem) = imports.Namespace(written);
        return new ModuleItem(
            key,
            alias,
            ModuleItemKind.Module,
            module == null ? $"{written}, not found" : written,
            module == null ? [] : MemberItems(module, alias, key)
        )
        {
            Signatures = [$"import dotnet \"{written}\" as {alias}"],
            Documentation = problem
                ?? $"The .NET namespace {written}: {module!.Properties.Count} types.",
            StartsExpanded = true,
        };
    }

    private static IReadOnlyList<ModuleItem> BuiltinItems(IReadOnlyList<Builtin> natives)
    {
        IEnumerable<ModuleItem> modules = natives
            .Where(b => b.Module != null)
            .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .Select(b => new ModuleItem(
                $"builtin/{b.Name}",
                b.Name,
                ModuleItemKind.Module,
                "",
                MemberItems(b.Module!, b.Name, $"builtin/{b.Name}")
            )
            {
                Documentation = b.Documentation,
            });

        IEnumerable<ModuleItem> functions = natives
            .Where(b => b.Module == null)
            .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .Select(b => new ModuleItem(
                $"builtin/{b.Name}",
                b.Name,
                ModuleItemKind.Function,
                Parameters(b.Function?.Signatures ?? [b.Signature]),
                []
            )
            {
                Signatures = b.Function?.Signatures ?? [b.Signature],
                Documentation = b.Documentation,
                Returns = b.Function == null ? null : ReturnsText(b.Function),
            });

        return [.. modules, .. functions];
    }

    /// <summary>A module's functions and values, written as the script uses them: prefix.name.</summary>
    private static List<ModuleItem> MemberItems(NativeType module, string prefix, string parent)
    {
        IEnumerable<ModuleItem> values = module.Properties.Select(p =>
            p.HostType != null
                ? new ModuleItem($"{parent}/{p.Name}", p.Name, ModuleItemKind.Class, "", [])
                {
                    Signatures = [$"{prefix}.{p.Name}"],
                    Documentation = Blank(p.Documentation),
                }
            : p.Module is { } inner
                ? new ModuleItem(
                    $"{parent}/{p.Name}",
                    p.Name,
                    ModuleItemKind.Module,
                    "",
                    MemberItems(inner, $"{prefix}.{p.Name}", $"{parent}/{p.Name}")
                )
                {
                    Signatures = [$"{prefix}.{p.Name}"],
                    Documentation = Blank(p.Documentation),
                }
            : new ModuleItem($"{parent}/{p.Name}", p.Name, ModuleItemKind.Value, ValueDetail(p), [])
            {
                Signatures = [$"{prefix}.{p.Signature}"],
                Documentation = Blank(p.Documentation),
            }
        );

        IEnumerable<ModuleItem> functions = module.Methods.Select(m => new ModuleItem(
            $"{parent}/{m.Name}",
            m.Name,
            ModuleItemKind.Function,
            Parameters(m.Signatures),
            []
        )
        {
            Signatures = m.Signatures.Select(s => $"{prefix}.{s}").ToList(),
            Documentation = Blank(m.Documentation),
            Returns = ReturnsText(m),
        });

        return values
            .Concat(functions)
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The parameters of the longest form, as "(url, options)".</summary>
    private static string Parameters(IEnumerable<string> signatures)
    {
        string longest = signatures.MaxBy(s => s.Length) ?? "";
        int open = longest.IndexOf('(');
        return open < 0 ? "" : longest[open..];
    }

    /// <summary>A constant's value, as "= 3.14159…"; nothing for a value that is read when used.</summary>
    private static string ValueDetail(NativeProperty property)
    {
        int equals = property.Signature.IndexOf(" = ", StringComparison.Ordinal);
        return equals < 0 ? "" : property.Signature[(equals + 1)..];
    }

    /// <summary>
    /// What a function gives back: for a .NET object, its properties and methods with their
    /// documentation, since nothing else in the panel describes them.
    /// </summary>
    private static string? ReturnsText(NativeMethod method)
    {
        if (method.ReturnsObject is { } members)
        {
            NativeType type = members.Value;
            StringBuilder text = new($"Returns {Article(type.Name)} {type.Name}:");
            foreach (NativeProperty property in type.Properties)
                text.Append($"\n  {property.Name}{Describe(property.Documentation)}");
            foreach (NativeMethod member in type.Methods)
                text.Append($"\n  {member.Signatures[0]}{Describe(member.Documentation)}");
            return text.ToString();
        }

        return HelpText.Returns(method);
    }

    private static string Describe(string documentation) =>
        documentation.Length == 0 ? "" : $": {documentation}";

    private static string Article(string name) =>
        "AEIOU".Contains(char.ToUpperInvariant(name[0])) ? "an" : "a";

    private static string? Blank(string text) => text.Length == 0 ? null : text;

    private static string Join(string first, string second) =>
        first.Length == 0 ? second : $"{first}\n\n{second}";
}
