import * as assert from "assert";
import * as fs from "fs";
import * as os from "os";
import * as path from "path";
import { test } from "node:test";
import { Command, compareVersions, newestToolDll, resolveSmolt } from "../command";

const configured: Command = { command: "smolt", args: ["lsp"] };

/** A probe where the named programs fail to start with the given code and the rest start. */
const failing = (codes: Record<string, string>) => async (command: string) => codes[command];

/** A tools folder with the Smolt.Cli versions installed in its store. */
function toolsWith(...versions: string[]): string {
    const tools = fs.mkdtempSync(path.join(os.tmpdir(), "smolt-tools-"));
    for (const version of versions) {
        const folder = path.join(tools, ".store", "smolt.cli", version, "smolt.cli", version, "tools", "net10.0", "any");
        fs.mkdirSync(folder, { recursive: true });
        fs.writeFileSync(path.join(folder, "Smolt.Cli.dll"), "");
    }
    return tools;
}

test("versions sort by number, with previews before their release", () => {
    const versions = ["1.0.0", "0.10.0", "0.2.0", "1.0.0-preview.2", "1.0.0-preview.10"];
    assert.deepStrictEqual(versions.sort(compareVersions), ["0.2.0", "0.10.0", "1.0.0-preview.2", "1.0.0-preview.10", "1.0.0"]);
});

test("the newest installed tool's DLL is found, skipping a version with none", () => {
    const tools = toolsWith("0.2.0", "0.10.0");
    fs.mkdirSync(path.join(tools, ".store", "smolt.cli", "0.11.0"));

    assert.strictEqual(newestToolDll(tools),
        path.join(tools, ".store", "smolt.cli", "0.10.0", "smolt.cli", "0.10.0", "tools", "net10.0", "any", "Smolt.Cli.dll"));
    assert.strictEqual(newestToolDll(path.join(tools, "missing")), undefined);
});

test("a command set in the settings is used as it is", async () => {
    const custom = { command: "C:\\Tools\\Smolt.Cli.exe", args: ["lsp"] };
    assert.deepStrictEqual(await resolveSmolt(custom, failing({ [custom.command]: "EPERM" }), toolsWith()), custom);
});

test("smolt is used when it starts", async () => {
    assert.deepStrictEqual(await resolveSmolt(configured, failing({}), toolsWith("0.1.0")), configured);
});

test("an empty server path means the default", async () => {
    assert.deepStrictEqual(await resolveSmolt({ command: "", args: ["lsp"] }, failing({}), toolsWith()), configured);
    const tools = toolsWith("0.1.0");
    assert.deepStrictEqual(await resolveSmolt({ command: " ", args: ["lsp"] }, failing({ smolt: "EPERM" }), tools),
        { command: "dotnet", args: [newestToolDll(tools)!, "lsp"] });
});

test("when smolt can't start, the installed tool runs through dotnet", async () => {
    const tools = toolsWith("0.1.0");
    const dll = newestToolDll(tools)!;
    for (const code of ["EPERM", "ENOENT"]) {
        assert.deepStrictEqual(await resolveSmolt(configured, failing({ smolt: code }), tools), { command: "dotnet", args: [dll, "lsp"] });
    }
});

test("after a fallback, the tool runs through dotnet without trying smolt", async () => {
    const tools = toolsWith("0.1.0");
    const tried: string[] = [];
    const probe = async (command: string) => {
        tried.push(command);
        return undefined;
    };
    assert.deepStrictEqual(await resolveSmolt(configured, probe, tools, true), { command: "dotnet", args: [newestToolDll(tools)!, "lsp"] });
    assert.deepStrictEqual(tried, ["dotnet"]);
});

test("preferring dotnet with no tool installed tries smolt", async () => {
    assert.deepStrictEqual(await resolveSmolt(configured, failing({}), toolsWith(), true), configured);
    assert.strictEqual(await resolveSmolt(configured, failing({ smolt: "EPERM" }), toolsWith(), true), "blocked");
});

test("with no tool to fall back on, it says why", async () => {
    assert.strictEqual(await resolveSmolt(configured, failing({ smolt: "EPERM" }), toolsWith()), "blocked");
    assert.strictEqual(await resolveSmolt(configured, failing({ smolt: "ENOENT" }), toolsWith()), "not-installed");
    assert.strictEqual(await resolveSmolt(configured, failing({ smolt: "ENOENT", dotnet: "ENOENT" }), toolsWith("0.1.0")), "not-installed");
});
