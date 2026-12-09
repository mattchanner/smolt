using System.Reflection;
using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace LoxEditor.Editor;

public static class LoxHighlighting
{
    private static IHighlightingDefinition? definition;

    public static IHighlightingDefinition Definition => definition ??= Load();

    private static IHighlightingDefinition Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LoxEditor.Assets.Lox.xshd")!;
        using XmlReader reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
