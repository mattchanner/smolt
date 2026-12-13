# Built-in colour themes

The editor's built-in themes are VS Code colour themes (JSON), embedded in the editor and read
the same way as an imported theme (`SmoltEditor/Theming/ThemeReader.cs`).

Smolt Dark and Smolt Light are Smolt's own, in the website's colours (`site/assets/site.css`,
and the code colours in `site/build.mjs`): keep them in step. The VS Code extension contributes
them too (`editors/vscode/themes/`), with more of VS Code's workbench colours added; its
`themes.test.ts` checks that every colour and token rule set here is the same there. The others were written for Smolt from the
published palettes of well-known themes. They follow those themes' colours for code and
choose their own for the parts of the window Smolt has, so they are close to the originals
rather than copies of them. The originals, all under the MIT licence:

| Theme | Original |
|---|---|
| Dark+, Light+ | Visual Studio Code's default themes, Microsoft |
| Monokai | Monokai by Wimer Hazenberg, as packaged with Visual Studio Code |
| One Dark | Atom's One Dark syntax theme, GitHub |
| Dracula | Dracula Theme, Zeno Rocha and contributors |
| Solarized Dark, Solarized Light | Solarized by Ethan Schoonover |

To add a theme to the list, put its JSON here, add its id (the file name without `.json`) to
`ThemeCatalog.BuiltInIds`, and give it the keys `ThemePalette` reads (see that class) so the
window looks finished rather than falling back to mixed colours.
