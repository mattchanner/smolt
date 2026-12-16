import { execFile } from "child_process";
import * as fs from "fs";
import * as os from "os";
import * as path from "path";

/** A program and the arguments that start `smolt`, before the subcommand's own. */
export interface Command {
    command: string;
    args: string[];
}

/** Why `smolt` couldn't be started, when no way to start it was found. */
export type Missing = "not-installed" | "blocked";

/**
 * How to start the smolt command the settings name. A setting other than the default `smolt` is
 * used as it is; an empty one means the default. The default is tried first; if it can't be started, because it isn't on the PATH
 * or because a policy stops editors starting programs they don't know (`spawn EPERM`), the newest
 * `Smolt.Cli` .NET tool installed is run through `dotnet`, which is signed.
 *
 * With `preferDotnet` (an earlier start fell back to `dotnet`), the tool is run through `dotnet`
 * without trying `smolt` first, since a blocked attempt can raise a security alert each time; only
 * when no tool can be run that way is `smolt` tried.
 */
export async function resolveSmolt(
    configured: Command,
    probe: (command: string, args: string[]) => Promise<string | undefined> = start,
    toolsFolder: string = globalToolsFolder(),
    preferDotnet = false
): Promise<Command | Missing> {
    if (!configured.command.trim()) {
        configured = { ...configured, command: "smolt" };
    }
    if (configured.command !== "smolt") {
        return configured;
    }

    const throughDotnet = async () => {
        const dll = newestToolDll(toolsFolder);
        return dll && !(await probe("dotnet", [dll, "--help"])) ? { command: "dotnet", args: [dll, ...configured.args] } : undefined;
    };

    if (preferDotnet) {
        const viaDotnet = await throughDotnet();
        if (viaDotnet) {
            return viaDotnet;
        }
    }

    const failure = await probe("smolt", ["--help"]);
    if (!failure) {
        return configured;
    }

    const viaDotnet = preferDotnet ? undefined : await throughDotnet();
    if (viaDotnet) {
        return viaDotnet;
    }

    return failure === "EPERM" ? "blocked" : "not-installed";
}

/** Where `dotnet tool install -g` puts tools: ~/.dotnet/tools, or under DOTNET_CLI_HOME. */
export function globalToolsFolder(): string {
    return path.join(process.env.DOTNET_CLI_HOME || os.homedir(), ".dotnet", "tools");
}

/** The Smolt.Cli.dll of the newest Smolt.Cli tool in the folder's store, or undefined. */
export function newestToolDll(toolsFolder: string): string | undefined {
    const store = path.join(toolsFolder, ".store", "smolt.cli");
    const versions = folders(store).sort(compareVersions).reverse();
    for (const version of versions) {
        // .store/smolt.cli/<version>/smolt.cli/<version>/tools/<framework>/any/Smolt.Cli.dll
        const tools = path.join(store, version, "smolt.cli", version, "tools");
        for (const framework of folders(tools).sort().reverse()) {
            const dll = path.join(tools, framework, "any", "Smolt.Cli.dll");
            if (fs.existsSync(dll)) {
                return dll;
            }
        }
    }
    return undefined;
}

/** Orders versions such as 0.2.0, 0.10.0 and 1.0.0-preview.1, oldest first. */
export function compareVersions(a: string, b: string): number {
    const [aRelease, aPre] = splitVersion(a);
    const [bRelease, bPre] = splitVersion(b);
    for (let i = 0; i < Math.max(aRelease.length, bRelease.length); i++) {
        const difference = (aRelease[i] ?? 0) - (bRelease[i] ?? 0);
        if (difference !== 0) {
            return difference;
        }
    }
    if (aPre === bPre) {
        return 0;
    }
    // A release comes after its previews.
    if (aPre === undefined) {
        return 1;
    }
    if (bPre === undefined) {
        return -1;
    }
    return aPre.localeCompare(bPre, undefined, { numeric: true });
}

function splitVersion(version: string): [number[], string | undefined] {
    const dash = version.indexOf("-");
    const release = dash < 0 ? version : version.slice(0, dash);
    return [release.split(".").map((part) => Number(part) || 0), dash < 0 ? undefined : version.slice(dash + 1)];
}

function folders(folder: string): string[] {
    try {
        return fs.readdirSync(folder, { withFileTypes: true }).filter((entry) => entry.isDirectory()).map((entry) => entry.name);
    } catch {
        return [];
    }
}

/** Runs the program and gives the error code if it couldn't be started (ENOENT, EPERM), else undefined. */
function start(command: string, args: string[]): Promise<string | undefined> {
    return new Promise((resolve) => {
        try {
            execFile(command, args, { timeout: 10000, windowsHide: true }, (error) => {
                const code = (error as NodeJS.ErrnoException | null)?.code;
                // A program that started and then failed or timed out still starts.
                resolve(typeof code === "string" ? code : undefined);
            });
        } catch (error) {
            resolve((error as NodeJS.ErrnoException).code ?? "failed");
        }
    });
}
