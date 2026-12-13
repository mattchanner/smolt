using System.Text.RegularExpressions;

namespace Smolt.Tests;

/// <summary>
/// Every code block the website and the package pages show is at most 44 columns wide, so it fits
/// a 390-pixel-wide phone without scrolling sideways (site.css sizes the code for that). The plans
/// in docs/plans are working notes, and are left out.
/// </summary>
public partial class DocsCodeWidthTests
{
    private const int MaxColumns = 44;

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (
                Directory.Exists(Path.Combine(dir.FullName, "docs"))
                && Directory.Exists(Path.Combine(dir.FullName, "site"))
            )
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("the repository");
    }

    public static TheoryData<string> Pages()
    {
        string root = FindRoot();
        IEnumerable<string> docs = Directory
            .GetFiles(Path.Combine(root, "docs"), "*.md", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}plans{Path.DirectorySeparatorChar}")
            );
        string[] others =
        [
            "README.md",
            "editors/vscode/README.md",
            "dotnet/src/Smolt/README.md",
            "dotnet/src/Smolt.Cli/README.md",
            "dotnet/src/Smolt.Modules/README.md",
            "site/home.html",
        ];

        return new(
            docs.Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Concat(others)
                .Order()
        );
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Code_fits_a_phone_screen_without_scrolling(string page)
    {
        string text = File.ReadAllText(Path.Combine(FindRoot(), page)).Replace("\r\n", "\n");
        Regex blocks = page.EndsWith(".html") ? HtmlCode() : MarkdownCode();

        string[] tooLong = blocks
            .Matches(text)
            .SelectMany(block =>
                Lines(block.Groups["code"].Value, block.Groups["indent"].Value.Length)
            )
            .Where(line => line.Length > MaxColumns)
            .ToArray();

        Assert.Empty(tooLong);
    }

    /// <summary>A block's lines, without the indent its fence has (a fence inside a list item).</summary>
    private static IEnumerable<string> Lines(string code, int indent) =>
        code.Split('\n')
            .Select(line =>
                line.Length >= indent && line[..indent].Trim().Length == 0
                    ? line[indent..]
                    : line.TrimStart()
            );

    [GeneratedRegex(
        @"^(?<indent>[ \t]*)(?<fence>```+|~~~+)[^\n]*\n(?<code>.*?)\n?^\k<indent>\k<fence>[ \t]*$",
        RegexOptions.Multiline | RegexOptions.Singleline
    )]
    private static partial Regex MarkdownCode();

    [GeneratedRegex(
        @"<!--code:[^>]*-->\n(?<indent>)(?<code>.*?)\n?<!--/code-->",
        RegexOptions.Singleline
    )]
    private static partial Regex HtmlCode();
}
