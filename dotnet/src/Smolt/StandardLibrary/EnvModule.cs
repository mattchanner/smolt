using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Env")]
[Doc("The script's surroundings: environment variables, and the arguments it was run with.")]
public static class EnvModule
{
    [Doc(
        "Returns an environment variable's value, or the default (nil if not given) when it isn't set. Keep secrets such as client secrets here rather than in scripts."
    )]
    public static object? Get(string name, object? @default = null) =>
        System.Environment.GetEnvironmentVariable(name) ?? @default;

    [Doc(
        "The arguments given after the script's name on the command line, as a list of strings: smolt test.smolt staging gives [\"staging\"]."
    )]
    [Value]
    public static IReadOnlyList<string> Args(IScriptContext script) => script.Arguments;
}
