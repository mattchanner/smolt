import * as assert from "assert";
import * as fs from "fs";
import * as path from "path";
import { test } from "node:test";

// The extension's Smolt Dark and Smolt Light are the Smolt editor's themes with more of VS Code's
// workbench colours added. Everything the editor's copy sets must be the same here.
const extension = path.join(__dirname, "..", "..");
const editorThemes = path.join(extension, "..", "..", "dotnet", "src", "SmoltEditor", "Assets", "Themes");
const manifest = JSON.parse(fs.readFileSync(path.join(extension, "package.json"), "utf8"));

interface Theme {
    name: string;
    type: string;
    colors: Record<string, string>;
    tokenColors: { scope: string[]; settings: Record<string, string> }[];
}

const read = (file: string): Theme => JSON.parse(fs.readFileSync(file, "utf8"));

for (const id of ["smolt-dark", "smolt-light"]) {
    test(`${id} keeps in step with the Smolt editor's theme`, () => {
        const contributed = manifest.contributes.themes.find((t: { path: string }) => t.path.includes(id));
        assert.ok(contributed, `package.json contributes ${id}`);
        const theme = read(path.join(extension, contributed.path));
        const editor = read(path.join(editorThemes, `${id}.json`));

        assert.strictEqual(contributed.label, editor.name);
        assert.strictEqual(contributed.uiTheme, editor.type === "dark" ? "vs-dark" : "vs");
        assert.strictEqual(theme.name, editor.name);
        assert.strictEqual(theme.type, editor.type);
        assert.deepStrictEqual(theme.tokenColors, editor.tokenColors);
        for (const [key, colour] of Object.entries(editor.colors))
            assert.strictEqual(theme.colors[key], colour, key);
    });
}

test("every scope the grammar gives Smolt code is coloured by both themes", () => {
    const grammar = fs.readFileSync(path.join(extension, "syntaxes", "smolt.tmLanguage.json"), "utf8");
    const scopes = [...new Set([...grammar.matchAll(/"name": "([a-z.-]+\.smolt)"/g)].map((m) => m[1]))]
        .filter((s) => !s.startsWith("punctuation.separator") && !s.startsWith("punctuation.terminator"));

    for (const id of ["smolt-dark", "smolt-light"]) {
        const theme = read(path.join(extension, "themes", `${id}-color-theme.json`));
        const selectors = theme.tokenColors.flatMap((rule) => rule.scope);
        for (const scope of scopes)
            assert.ok(selectors.some((s) => scope === s || scope.startsWith(`${s}.`)), `${id} colours ${scope}`);
    }
});
