namespace Smolt;

/// <summary>How a SmoltLang's scripts work out numbers (<see cref="SmoltLang.Numbers"/>).</summary>
public enum NumberMode
{
    /// <summary>
    /// The default: numbers are exact decimals, so 0.1 + 0.2 == 0.3, unless something inexact
    /// made them (Math.sqrt, a double from .NET); then they are doubles.
    /// </summary>
    Exact,

    /// <summary>
    /// Every number a script writes, reads from text, is given by the host or works out is an
    /// IEEE double, as in JavaScript: 0.1 + 0.2 is 0.30000000000000004 and 1 / 3 is
    /// 0.3333333333333333. The exception: counts, lengths and indexes from built-ins may stay
    /// exact, and any arithmetic on them gives a double.
    /// </summary>
    Double,
}
