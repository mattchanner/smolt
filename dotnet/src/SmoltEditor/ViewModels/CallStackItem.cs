using Smolt.Runtime;

namespace SmoltEditor.ViewModels;

/// <summary>A row of the Call stack panel: a function call in progress and where it has got to.</summary>
/// <param name="FileName">The name of the file the call is in.</param>
public sealed record CallStackItem(StackFrameInfo Frame, string FileName)
{
    public string Name => Frame.Name;

    public string Location => $"{FileName} line {Frame.Line}";
}
