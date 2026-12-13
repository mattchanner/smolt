using System.Collections.Concurrent;
using Smolt;

namespace ShopRules.Scripting;

/// <summary>
/// SmoltLangs for one rules file of one shop, each set up and with the file run once, ready for
/// calls. A SmoltLang does one thing at a time, so a request takes one, calls into it and gives it
/// back. More are made when every one is busy; at most <c>keep</c> are kept idle.
/// </summary>
/// <remarks>
/// A SmoltLang that failed a call is dropped rather than given back: a script stopped part way
/// (by a limit, say) may have left its globals half changed, and Smolt has no way to put them
/// back as they were after set-up short of Reset and running the file again.
/// </remarks>
public sealed class SmoltPool(Func<CancellationToken, Task<SmoltLang>> create, int keep)
{
    private readonly ConcurrentBag<SmoltLang> idle = [];

    // Set when making one failed (the file has a mistake or fails as it runs), so later requests
    // fail at once with the same problem instead of running the file again.
    private volatile ScriptException? broken;

    public async Task<SmoltLang> RentAsync(CancellationToken cancellationToken)
    {
        if (broken != null)
            throw broken;
        if (idle.TryTake(out SmoltLang? smolt))
            return smolt;

        try
        {
            return await create(cancellationToken);
        }
        catch (ScriptException e) when (!cancellationToken.IsCancellationRequested)
        {
            broken = e;
            throw;
        }
    }

    public void Return(SmoltLang smolt, bool healthy)
    {
        if (healthy && idle.Count < keep)
            idle.Add(smolt);
    }

    /// <summary>Makes one ahead of the first request, so a broken file is found (and logged) at start-up.</summary>
    public async Task WarmAsync()
    {
        try
        {
            Return(await RentAsync(CancellationToken.None), healthy: true);
        }
        catch (ScriptException)
        {
            // Kept in 'broken'; each request reports it.
        }
    }
}
