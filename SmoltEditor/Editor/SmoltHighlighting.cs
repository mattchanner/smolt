using System.Reflection;
using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace SmoltEditor.Editor;

public static class SmoltHighlighting
{
    private static IHighlightingDefinition? definition;

    public static IHighlightingDefinition Definition => definition ??= Load();

    private static IHighlightingDefinition Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SmoltEditor.Assets.Smolt.xshd")!;
        using XmlReader reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
