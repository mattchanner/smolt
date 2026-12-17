using System.Security.Cryptography;
using Smolt.Modules;

namespace Smolt.StandardLibrary;

[SmoltModule("Random")]
[Doc("Random numbers. Random.seed(n) makes them repeat from run to run.")]
public static class RandomModule
{
    [Doc("Returns a random number from 0 up to, but not including, 1.")]
    public static double Next(IScriptContext script) => script.Random.NextDouble();

    [Doc("Returns a random whole number from min to max, including both.")]
    public static long Between(IScriptContext script, int min, int max) =>
        max < min
            ? throw new ScriptError($"The max {max} is less than the min {min}.")
            : script.Random.NextInt64(min, (long)max + 1);

    [Doc("Returns a random item from a list.")]
    public static object? Choice(IScriptContext script, IList<object?> list) =>
        list.Count == 0
            ? throw new ScriptError("Can't choose from an empty list.")
            : list[script.Random.Next(list.Count)];

    [Doc("Shuffles a list in place and returns it.")]
    public static IList<object?> Shuffle(IScriptContext script, IList<object?> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = script.Random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    [Doc(
        "Returns a new random UUID (version 4) as text, such as \"3f2b...-...\", for ids. It comes from the system's secure generator, so Random.seed doesn't repeat it."
    )]
    public static string Uuid() => Guid.NewGuid().ToString();

    [Doc(
        "Returns a list of count random bytes from the system's secure generator, for keys, tokens and salts; Random.seed doesn't repeat them. Bytes.hex or Bytes.base64 writes them as text."
    )]
    public static byte[] Bytes(int count) =>
        count is < 0 or > 1_048_576
            ? throw new ScriptError($"The count must be from 0 to 1048576, not {count}.")
            : RandomNumberGenerator.GetBytes(count);

    [Doc("Restarts the random numbers from a seed, so the same seed gives the same numbers.")]
    public static void Seed(IScriptContext script, int seed) => script.Random = new Random(seed);
}
