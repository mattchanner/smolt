using System.Globalization;
using System.Text;
using Jint;

namespace Smolt.Benchmarks;

/// <summary>
/// How each benchmark sets up the two engines, kept in one place so both get the same treatment:
/// each in its default configuration, as a host would start with, output thrown away.
/// </summary>
internal static class Engines
{
    public static string ScriptsFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Scripts");

    public static string Read(string name) => File.ReadAllText(Path.Combine(ScriptsFolder, name));

    public static SmoltLang NewSmolt() => new(TextWriter.Null, TextWriter.Null);

    public static Engine NewJint() => new();

    /// <summary>The limits a host running untrusted scripts would set, the same for both engines.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public const long MaxSteps = 1_000_000_000;

    public const long MaxMemory = 1L << 30;

    public static SmoltLang NewLimitedSmolt() =>
        new(TextWriter.Null, TextWriter.Null)
        {
            Timeout = Timeout,
            MaxSteps = MaxSteps,
            MaxMemory = MaxMemory,
        };

    public static Engine NewLimitedJint() =>
        new(options =>
            options
                .TimeoutInterval(Timeout)
                .MaxStatements((int)Math.Min(MaxSteps, int.MaxValue))
                .LimitMemory(MaxMemory)
        );

    /// <summary>Fails the setup when a script had errors, so nothing is timed that didn't run.</summary>
    public static void Check(SmoltLang smolt)
    {
        if (smolt.HasError || smolt.HasRuntimeError)
            throw new InvalidOperationException(string.Join("\n", smolt.Diagnostics));
    }

    /// <summary>
    /// The cross-check: a benchmark only runs once both engines gave the same answer, so neither
    /// is timed doing less work than the other. Numbers are compared as doubles, as JavaScript has
    /// no other kind; Smolt's exact decimals agree with them on every case here.
    /// </summary>
    public static void Same(string what, object? smolt, object? jint)
    {
        if (!Agree(smolt, jint))
            throw new InvalidOperationException(
                $"{what}: Smolt gave {Show(smolt)} but Jint gave {Show(jint)}."
            );
    }

    public static bool Agree(object? smolt, object? jint)
    {
        if (smolt is null || jint is null)
            return smolt is null && jint is null;
        if (IsNumber(smolt) && IsNumber(jint))
        {
            double a = Convert.ToDouble(smolt, CultureInfo.InvariantCulture),
                b = Convert.ToDouble(jint, CultureInfo.InvariantCulture);
            return a == b || Math.Abs(a - b) <= 1e-9 * Math.Max(Math.Abs(a), Math.Abs(b));
        }

        return Equals(smolt.ToString(), jint.ToString());
    }

    public static string Show(object? value) =>
        value is null ? "null" : Convert.ToString(value, CultureInfo.InvariantCulture)!;

    private static bool IsNumber(object value) =>
        value is double or float or decimal or int or long or short or byte or uint or ulong;

    /// <summary>2,000 orders of 1 to 8 lines as JSON, the same text for both engines.</summary>
    public static string OrdersJson()
    {
        StringBuilder json = new("[");
        int seed = 7;
        int Next(int most)
        {
            seed = (seed * 75 + 74) % 65537;
            return seed % most;
        }

        for (int i = 0; i < 2000; i++)
        {
            if (i > 0)
                json.Append(',');
            json.Append(
                CultureInfo.InvariantCulture,
                $"{{\"id\":{i},\"customer\":\"customer-{Next(300)}\",\"lines\":["
            );
            int lines = 1 + Next(8);
            for (int j = 0; j < lines; j++)
            {
                if (j > 0)
                    json.Append(',');
                decimal price = Next(200) + Next(4) * 0.25m;
                json.Append(
                    CultureInfo.InvariantCulture,
                    $"{{\"sku\":\"SKU-{Next(5000)}\",\"price\":{price},\"qty\":{1 + Next(6)},\"tags\":[\"a\",\"b\"]}}"
                );
            }

            json.Append("]}");
        }

        return json.Append(']').ToString();
    }
}

/// <summary>A customer as a host would hand one to a rule.</summary>
public sealed record Customer(string Name, string Tier);

/// <summary>An order line.</summary>
public sealed record Line(string Sku, decimal Price, int Qty);

/// <summary>An order as a host would hand one to a rule: an ordinary .NET class.</summary>
public sealed class Order(Customer customer, decimal total, IReadOnlyList<Line> lines)
{
    public Customer Customer { get; } = customer;

    public decimal Total { get; } = total;

    public IReadOnlyList<Line> Lines { get; } = lines;

    public int ItemCount => Lines.Sum(line => line.Qty);

    public static Order Sample()
    {
        List<Line> lines = [];
        for (int i = 0; i < 100; i++)
            lines.Add(new Line($"SKU-{i}", 1.25m + i % 7, 1 + i % 4));
        return new Order(new Customer("Ada", "Gold"), 150m, lines);
    }
}
