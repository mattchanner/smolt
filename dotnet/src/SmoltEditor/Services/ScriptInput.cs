namespace SmoltEditor.Services;

/// <summary>
/// What a running script's input() reads from: each line is asked for through
/// <paramref name="requestLine"/> (which shows the input box) and the script's thread
/// waits for the answer. Stopping the run ends the wait with no line.
/// </summary>
public sealed class ScriptInput(Func<Task<string?>> requestLine, CancellationToken cancellation)
    : TextReader
{
    public override string? ReadLine()
    {
        try
        {
            return requestLine().WaitAsync(cancellation).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}
