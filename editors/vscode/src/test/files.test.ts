import * as assert from "assert";
import * as path from "path";
import { test } from "node:test";
import { watchedFiles } from "../files";

test("the server hears of changes to scripts and host descriptions", () => {
    for (const file of ["pricing.smolt", "rules/pricing.smolt", "old/rules.lox", "smolt-host.json", "shops/harbour/smolt-host.json"]) {
        assert.ok(path.posix.matchesGlob(file, watchedFiles), file);
    }
});

test("the server isn't told of other files", () => {
    for (const file of ["package.json", "rules/notes.md", "smolt-host.json.bak", "rules/old-smolt-host.json"]) {
        assert.ok(!path.posix.matchesGlob(file, watchedFiles), file);
    }
});
