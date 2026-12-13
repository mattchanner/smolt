using Avalonia.Headless.XUnit;
using Avalonia.Media;
using SmoltEditor.Editor;
using SmoltEditor.Theming;

namespace SmoltEditor.Tests;

/// <summary>Reading VS Code and TextMate themes, matching scopes, and the theme catalog.</summary>
public sealed class ThemeTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "smolt-themes-" + Guid.NewGuid().ToString("N")
    );

    public ThemeTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Write(string name, string text)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private const string VsCodeTheme = """
        {
          // VS Code allows comments and trailing commas in its theme files.
          "name": "Test Night",
          "type": "dark",
          "colors": {
            "editor.background": "#101010",
            "editor.selectionBackground": "#3366FF80",
            "sideBar.background": "#202020",
          },
          "tokenColors": [
            { "settings": { "foreground": "#CCCCCC" } },
            { "scope": "keyword", "settings": { "foreground": "#FF0000" } },
            { "scope": ["keyword.control", "storage"], "settings": { "foreground": "#00FF00", "fontStyle": "bold italic" } },
            { "scope": "string, constant.numeric", "settings": { "foreground": "#0000FF" } },
            { "scope": "source.js comment", "settings": { "foreground": "#777777" } },
          ],
        }
        """;

    private const string TmTheme = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>name</key>
          <string>Paper</string>
          <key>settings</key>
          <array>
            <dict>
              <key>settings</key>
              <dict>
                <key>background</key><string>#FAFAF0</string>
                <key>foreground</key><string>#222222</string>
                <key>caret</key><string>#FF8800</string>
                <key>selection</key><string>#DDEEFF</string>
                <key>lineHighlight</key><string>#F0F0E0</string>
              </dict>
            </dict>
            <dict>
              <key>name</key><string>Comment</string>
              <key>scope</key><string>comment</string>
              <key>settings</key>
              <dict>
                <key>foreground</key><string>#999988</string>
                <key>fontStyle</key><string>italic</string>
              </dict>
            </dict>
            <dict>
              <key>scope</key><string>keyword, storage.type</string>
              <key>settings</key>
              <dict><key>foreground</key><string>#AA0055</string></dict>
            </dict>
          </array>
        </dict>
        </plist>
        """;

    [Fact]
    public void Colours_are_css_hex_with_the_alpha_last()
    {
        Assert.Equal(Color.FromArgb(0x80, 0x33, 0x66, 0xFF), ThemeReader.ParseColor("#3366FF80"));
        Assert.Equal(Color.FromRgb(0x33, 0x66, 0xFF), ThemeReader.ParseColor("#3366FF"));
        Assert.Equal(Color.FromArgb(0x88, 0xAA, 0xBB, 0xCC), ThemeReader.ParseColor("#ABC8"));
        Assert.Null(ThemeReader.ParseColor("red"));
        Assert.Equal("#3366FF80", ThemeReader.FormatColor(Color.FromArgb(0x80, 0x33, 0x66, 0xFF)));
    }

    [Fact]
    public void A_vs_code_theme_gives_its_colours_and_the_most_specific_rule_wins()
    {
        ColorTheme theme = ThemeReader.Read(Write("night.json", VsCodeTheme));

        Assert.Equal("Test Night", theme.Name);
        Assert.True(theme.IsDark);
        Assert.Equal(Color.FromRgb(0x10, 0x10, 0x10), theme.Color("editor.background"));

        // "keyword.control" beats "keyword" for a control keyword, but not for another keyword.
        TokenStyle control = theme.Style("keyword.control.smolt");
        Assert.Equal(Color.FromRgb(0, 0xFF, 0), control.Foreground);
        Assert.True(control.Bold);
        Assert.True(control.Italic);
        Assert.Equal(Color.FromRgb(0xFF, 0, 0), theme.Style("keyword.operator.smolt").Foreground);

        // Comma-separated selectors, the theme's default colour, and a selector with a parent scope.
        Assert.Equal(Color.FromRgb(0, 0, 0xFF), theme.Style("constant.numeric.smolt").Foreground);
        Assert.Equal(
            Color.FromRgb(0xCC, 0xCC, 0xCC),
            theme.Style("variable.other.smolt").Foreground
        );
        Assert.Equal(
            Color.FromRgb(0x77, 0x77, 0x77),
            theme.Style("comment.line.double-slash.smolt").Foreground
        );
        Assert.False(theme.Style("string.quoted.double.smolt").Bold);
    }

    [Fact]
    public void A_vs_code_theme_can_include_a_base_theme_and_override_it()
    {
        Write("base.json", VsCodeTheme);
        string child = Write(
            "child.json",
            """
            {
              "name": "Child",
              "include": "./base.json",
              "colors": { "editor.background": "#FFFFFF" },
              "tokenColors": [ { "scope": "keyword", "settings": { "foreground": "#123456" } } ]
            }
            """
        );

        ColorTheme theme = ThemeReader.Read(child);

        Assert.Equal("Child", theme.Name);
        Assert.True(theme.IsDark); // from the base theme's "type"
        Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), theme.Color("editor.background"));
        Assert.Equal(Color.FromRgb(0x20, 0x20, 0x20), theme.Color("sideBar.background"));
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), theme.Style("keyword.operator").Foreground);
    }

    [Fact]
    public void A_textmate_theme_gives_its_editor_colours_and_token_rules()
    {
        ColorTheme theme = ThemeReader.Read(Write("Paper.tmTheme", TmTheme));

        Assert.Equal("Paper", theme.Name);
        Assert.False(theme.IsDark); // from its light background
        Assert.Equal(Color.FromRgb(0xFA, 0xFA, 0xF0), theme.Color("editor.background"));
        Assert.Equal(Color.FromRgb(0xFF, 0x88, 0x00), theme.Color("editorCursor.foreground"));
        Assert.Equal(Color.FromRgb(0xDD, 0xEE, 0xFF), theme.Color("editor.selectionBackground"));
        Assert.True(theme.Style("comment.line").Italic);
        Assert.Equal(Color.FromRgb(0xAA, 0x00, 0x55), theme.Style("storage.type.smolt").Foreground);
        Assert.Equal(Color.FromRgb(0x22, 0x22, 0x22), theme.Style("string.quoted").Foreground);
    }

    [Fact]
    public void A_file_that_is_not_a_theme_says_why()
    {
        ThemeFormatException json = Assert.Throws<ThemeFormatException>(() =>
            ThemeReader.Read(Write("bad.json", "{ not json"))
        );
        Assert.StartsWith("This isn't valid JSON", json.Message);

        ThemeFormatException plist = Assert.Throws<ThemeFormatException>(() =>
            ThemeReader.Read(Write("bad.tmTheme", "<plist><dict /></plist>"))
        );
        Assert.Equal("A .tmTheme file needs a list of settings.", plist.Message);
    }

    [Fact]
    public void Every_built_in_theme_loads_and_colours_each_part_of_smolt()
    {
        ThemeCatalog catalog = new(null);
        IReadOnlyList<ThemeEntry> themes = catalog.List();

        Assert.Equal(
            [
                "Smolt Dark",
                "Smolt Light",
                "Dark+",
                "Light+",
                "Monokai",
                "One Dark",
                "Dracula",
                "Solarized Dark",
                "Solarized Light",
            ],
            themes.Select(t => t.Name)
        );
        foreach (ThemeEntry entry in themes)
        {
            ThemePalette palette = new(catalog.Load(entry.Id));
            Assert.Equal(entry.IsDark, palette.IsDark);
            Assert.True(ThemeReader.Luminance(palette.Ground) < 0.5 == entry.IsDark, entry.Name);

            // Keywords, strings and comments look different from plain code in every theme.
            Color code = palette.EditorText;
            foreach (
                string scope in new[]
                {
                    "keyword.control.smolt",
                    "string.quoted.double.smolt",
                    "comment.line.double-slash.smolt",
                }
            )
                Assert.NotEqual(code, palette.Style(scope).Foreground);
        }
    }

    [Fact]
    public void Smolt_dark_is_the_websites_palette()
    {
        ThemePalette palette = new(new ThemeCatalog(null).Load(ThemeCatalog.DefaultId));

        // site/assets/site.css and the code colours in site/build.mjs.
        Assert.Equal(Color.Parse("#1A2633"), palette.Ground);
        Assert.Equal(Color.Parse("#15202B"), palette.Chrome);
        Assert.Equal(Color.Parse("#24364A"), palette.Raised);
        Assert.Equal(Color.Parse("#8FA5B8"), palette.Muted);
        Assert.Equal(Color.Parse("#5FC6B4"), palette.Accent);
        Assert.Equal(Color.Parse("#0F2C28"), palette.RunForeground);
        Assert.Equal(Color.Parse("#5FC6B4"), palette.Style("keyword.control.smolt").Foreground);
        Assert.Equal(
            Color.Parse("#FFA58F"),
            palette.Style("string.quoted.double.smolt").Foreground
        );
        Assert.Equal(
            Color.Parse("#BDEBE2"),
            palette.Style("entity.name.function.smolt").Foreground
        );
        Assert.True(palette.Style("entity.name.type.class.smolt").Bold);
    }

    [Fact]
    public void A_selected_row_is_readable_in_every_built_in_theme()
    {
        ThemeCatalog catalog = new(null);
        foreach (ThemeEntry entry in catalog.List())
        {
            ThemePalette palette = new(catalog.Load(entry.Id));
            double ratio = ThemePalette.ContrastRatio(
                palette.ListSelectionText,
                palette.ListSelection
            );
            Assert.True(ratio >= ThemePalette.MinimumContrast, $"{entry.Name}: {ratio:0.00} to 1");
            Assert.True(
                ThemePalette.ContrastRatio(palette.ListSelectionText, palette.ListSelectionHover)
                    >= ThemePalette.MinimumContrast,
                $"{entry.Name}, hovered"
            );
            Assert.True(
                ThemePalette.ContrastRatio(palette.ListSelectionDetail, palette.ListSelection) >= 3,
                $"{entry.Name}, detail"
            );
            Assert.NotEqual(palette.Chrome, palette.ListSelection);
        }
    }

    [Fact]
    public void Smolt_darks_selected_row_is_a_dark_tint_of_the_accent()
    {
        ThemePalette palette = new(new ThemeCatalog(null).Load(ThemeCatalog.DefaultId));

        Assert.Equal(palette.Text, palette.ListSelectionText);
        Assert.True(
            ThemePalette.ContrastRatio(palette.Text, palette.ListSelection) >= 7,
            "comfortably past the minimum"
        );
    }

    [AvaloniaFact]
    public void The_highlighting_takes_its_colours_from_the_theme()
    {
        ThemeCatalog catalog = new(null);
        ThemePalette light = new(catalog.Load("light-plus"));

        var definition = ThemedHighlighting.Smolt.For(light);

        Assert.Equal(
            Color.Parse("#AF00DB"),
            definition.GetNamedColor("Keyword").Foreground.GetColor(null)
        );
        Assert.Equal(
            Color.Parse("#A31515"),
            definition.GetNamedColor("String").Foreground.GetColor(null)
        );
        Assert.Same(definition, ThemedHighlighting.Smolt.For(new ThemePalette(light.Theme)));
    }

    [Fact]
    public void A_missing_theme_falls_back_to_smolt_dark()
    {
        Assert.Equal("Smolt Dark", new ThemeCatalog(folder).Load("user:gone.json").Name);
        Assert.Equal("Smolt Dark", new ThemeCatalog(null).Load(null).Name);
    }

    [Fact]
    public void Importing_saves_a_self_contained_vs_code_theme_that_lists_and_loads()
    {
        string imports = Path.Combine(folder, "imported");
        ThemeCatalog catalog = new(imports);

        ThemeEntry entry = catalog.Import(Write("Paper.tmTheme", TmTheme));

        Assert.False(entry.IsBuiltIn);
        Assert.Equal("Paper", entry.Name);
        Assert.Equal(["Paper.json"], Directory.GetFiles(imports).Select(Path.GetFileName));
        Assert.Contains(catalog.List(), t => t.Id == entry.Id && t.Name == "Paper");

        ColorTheme loaded = catalog.Load(entry.Id);
        Assert.Equal(Color.FromRgb(0xFA, 0xFA, 0xF0), loaded.Color("editor.background"));
        Assert.True(loaded.Style("comment").Italic);

        catalog.Remove(entry);
        Assert.DoesNotContain(catalog.List(), t => t.Id == entry.Id);
    }

    [Fact]
    public void A_broken_file_among_the_imported_themes_is_left_out()
    {
        string imports = Path.Combine(folder, "imported");
        Directory.CreateDirectory(imports);
        File.WriteAllText(Path.Combine(imports, "broken.json"), "{");

        Assert.Equal(9, new ThemeCatalog(imports).List().Count);
    }
}
