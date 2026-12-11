namespace Smolt.DebugAdapter;

/// <summary>A request that fails: its response says so, with this message for the user.</summary>
public sealed class DebugAdapterException(string message) : Exception(message);
