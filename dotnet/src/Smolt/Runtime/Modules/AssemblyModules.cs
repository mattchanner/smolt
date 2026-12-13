using System.Reflection;
using System.Runtime.Loader;
using Smolt.Modules;

namespace Smolt.Runtime;

/// <summary>
/// Loads the modules a .NET assembly offers: its public classes marked
/// <see cref="SmoltModuleAttribute"/>. An assembly is read into memory rather than opened in
/// place, so it can be rebuilt while a script or the editor uses it; it is loaded again when
/// the file changes. Its dependencies are found beside it.
/// </summary>
public static class AssemblyModules
{
    private static readonly Dictionary<string, (DateTime Written, NativeType Module)> Loaded = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly object Gate = new();

    /// <summary>
    /// The assembly's module, or, when it has several, a module whose values are those
    /// modules. Throws <see cref="ScriptError"/> if it can't be loaded or has none.
    /// </summary>
    public static NativeType Load(string path)
    {
        DateTime written = File.GetLastWriteTimeUtc(path);
        lock (Gate)
        {
            if (Loaded.TryGetValue(path, out var entry) && entry.Written == written)
                return entry.Module;
        }

        NativeType module = Read(path);
        lock (Gate)
            Loaded[path] = (written, module);

        return module;
    }

    private static NativeType Read(string path)
    {
        string name = Path.GetFileName(path);
        Assembly assembly;
        try
        {
            assembly = new ModuleLoadContext(Path.GetDirectoryName(path)!).LoadFromBytes(path);
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            throw new ScriptError($"Can't load '{name}': {e.Message}", e);
        }

        Type[] types;
        try
        {
            types = assembly.GetExportedTypes();
        }
        catch (Exception e)
            when (e is ReflectionTypeLoadException or FileNotFoundException or FileLoadException)
        {
            throw new ScriptError($"Can't load '{name}': {e.Message}", e);
        }

        List<NativeType> modules = types
            .Where(NativeModules.IsModule)
            .Select(NativeModules.TypeOfModule)
            .ToList();
        return modules.Count switch
        {
            0 => throw new ScriptError(
                $"'{name}' has no Smolt modules. Mark a public class with [SmoltModule(\"Name\")]."
            ),
            1 => modules[0],
            _ => Combine(Path.GetFileNameWithoutExtension(path), modules),
        };
    }

    /// <summary>A module whose values are other modules, for an assembly that has several.</summary>
    public static NativeType Combine(string name, IEnumerable<NativeType> modules) =>
        new(
            name,
            $"The modules in {name}.",
            [],
            modules.Select(m => new NativeProperty(
                m.Name,
                m.Name,
                m.Documentation,
                ResultKind.Unknown,
                (_, _) => new SmoltObject(new SmoltModule(m))
            )
            {
                Module = m,
            })
        );

    /// <summary>
    /// Loads a module assembly and the assemblies it needs from its folder. Smolt's own
    /// assemblies come from the host, so the module and Smolt agree on the contract's types.
    /// </summary>
    private sealed class ModuleLoadContext(string folder)
        : AssemblyLoadContext(isCollectible: false)
    {
        private static readonly HashSet<string> Shared =
        [
            typeof(SmoltModuleAttribute).Assembly.GetName().Name!,
            typeof(AssemblyModules).Assembly.GetName().Name!,
        ];

        public Assembly LoadFromBytes(string path)
        {
            using MemoryStream image = new(File.ReadAllBytes(path));
            string symbols = Path.ChangeExtension(path, ".pdb");
            if (!File.Exists(symbols))
                return LoadFromStream(image);

            using MemoryStream pdb = new(File.ReadAllBytes(symbols));
            return LoadFromStream(image, pdb);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == null || Shared.Contains(assemblyName.Name))
                return null;

            string candidate = Path.Combine(folder, assemblyName.Name + ".dll");
            return File.Exists(candidate) ? LoadFromBytes(candidate) : null;
        }
    }
}
