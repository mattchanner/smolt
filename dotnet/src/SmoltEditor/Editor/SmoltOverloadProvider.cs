using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using Smolt.Tooling;

namespace SmoltEditor.Editor;

/// <summary>
/// Feeds signature help to AvaloniaEdit's <see cref="OverloadInsightWindow"/>: the call's
/// signature with the argument being typed highlighted, and its documentation.
/// </summary>
public sealed class SmoltOverloadProvider : IOverloadProvider
{
    private readonly FontFamily codeFont;
    private readonly IBrush accent;
    private readonly IBrush muted;
    private int selectedIndex;

    public SmoltOverloadProvider(
        SignatureHelp help,
        FontFamily codeFont,
        IBrush accent,
        IBrush muted
    )
    {
        this.codeFont = codeFont;
        this.accent = accent;
        this.muted = muted;
        Help = help;
        selectedIndex = help.ActiveSignature;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SignatureHelp Help { get; private set; }

    /// <summary>Shows new help, e.g. after a comma moves to the next argument.</summary>
    public void Update(SignatureHelp help)
    {
        Help = help;
        selectedIndex = help.ActiveSignature;
        foreach (
            string name in new[]
            {
                nameof(SelectedIndex),
                nameof(Count),
                nameof(CurrentIndexText),
                nameof(CurrentHeader),
                nameof(CurrentContent),
            }
        )
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            selectedIndex = Math.Clamp(value, 0, Count - 1);
            foreach (
                string name in new[]
                {
                    nameof(SelectedIndex),
                    nameof(CurrentIndexText),
                    nameof(CurrentHeader),
                    nameof(CurrentContent),
                }
            )
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public int Count => Help.Signatures.Count;

    public string? CurrentIndexText => Count > 1 ? $"{SelectedIndex + 1} of {Count}" : null;

    private SignatureInfo Current => Help.Signatures[SelectedIndex];

    public object CurrentHeader
    {
        get
        {
            SignatureInfo signature = Current;
            int open = signature.Label.IndexOf('(');
            TextBlock block = new() { FontFamily = codeFont };
            block.Inlines!.Add(new Run(open < 0 ? signature.Label : signature.Label[..(open + 1)]));
            if (open < 0)
                return block;

            for (int i = 0; i < signature.Parameters.Count; i++)
            {
                if (i > 0)
                    block.Inlines.Add(new Run(", "));

                block.Inlines.Add(
                    i == Help.ActiveParameter
                        ? new Run(signature.Parameters[i])
                        {
                            Foreground = accent,
                            FontWeight = FontWeight.SemiBold,
                        }
                        : new Run(signature.Parameters[i])
                );
            }

            block.Inlines.Add(new Run(")"));
            return block;
        }
    }

    public object? CurrentContent =>
        Current.Documentation == null
            ? null
            : new TextBlock
            {
                Text = Current.Documentation,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
            };
}
