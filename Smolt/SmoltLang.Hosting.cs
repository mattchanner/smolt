using System.Reflection;
using Smolt.Modules;
using Smolt.Parser;
using Smolt.Runtime;

namespace Smolt;

/// <summary>What a host application gives its scripts: values, functions and modules of its own.</summary>
public sealed partial class SmoltLang
{
    /// <summary>
    /// Defines a global every file of the script sees, from any .NET value: a number, string, bool,
    /// list or map (copied), a delegate (a function whose parameters convert as a module function's
    /// do), or any other object, whose public properties and methods the script uses in camelCase.
    /// Host globals are built-ins: they stay through <see cref="Reset"/>, and help() lists them.
    /// </summary>
    /// <param name="documentation">What help() and the editor say about it.</param>
    public void SetGlobal(string name, object? value, string? documentation = null)
    {
        CheckName(name);
        interpreter.AddNative(value is Delegate function
            ? Builtin.For(NativeModules.FunctionOf(name, function, documentation))
            : new Builtin(name, name, documentation ?? "", Interop.FromClr(value)));
    }

    /// <summary>
    /// Adds a module written as a class marked [SmoltModule]: its public static methods are the
    /// module's functions and its public static properties and fields its values.
    /// </summary>
    public void AddModule(Type moduleType)
    {
        if (!NativeModules.IsModule(moduleType))
            throw new ArgumentException($"{moduleType.FullName} has no [SmoltModule] attribute.", nameof(moduleType));

        CheckName(NativeModules.ModuleName(moduleType));
        interpreter.AddNative(Builtin.For(NativeModules.TypeOfModule(moduleType)));
    }

    /// <summary>
    /// Adds a module made from an object: its public instance methods are the module's functions
    /// and its public properties its values, so each script can be given its own state.
    /// </summary>
    /// <param name="name">The name scripts use; the class's [SmoltModule] name when null.</param>
    public void AddModule(object module, string? name = null)
    {
        Type type = module.GetType();
        name ??= type.GetCustomAttribute<SmoltModuleAttribute>()?.Name
                 ?? throw new ArgumentException($"Give a name for the module, or mark {type.Name} with [SmoltModule].", nameof(name));

        CheckName(name);
        interpreter.AddNative(Builtin.ForInstance(NativeModules.TypeOfModuleInstance(type, name), module));
    }

    private static void CheckName(string name)
    {
        bool valid = name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_')
                     && name.All(c => char.IsLetterOrDigit(c) || c == '_');
        if (!valid || Scanner.Keywords.Contains(name))
            throw new ArgumentException($"'{name}' can't be used as a name in a script.", nameof(name));
    }
}
