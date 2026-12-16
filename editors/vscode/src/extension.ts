import * as vscode from "vscode";
import { LanguageClient, LanguageClientOptions, ServerOptions } from "vscode-languageclient/node";
import { Command, resolveSmolt } from "./command";
import { watchedFiles } from "./files";
import { registerTesting } from "./testing";

let client: LanguageClient | undefined;
/** How smolt is started, found from the settings each time the server starts. */
let smolt: Command | undefined;
let watcher: vscode.FileSystemWatcher | undefined;
/** Global state: true once smolt had to be run through dotnet, so it's run that way first. */
const preferDotnetKey = "smolt.preferDotnet";

/** Starts the Smolt language server, `smolt lsp` unless the settings name another command. */
export async function activate(context: vscode.ExtensionContext): Promise<void> {
    context.subscriptions.push(
        vscode.commands.registerCommand("smolt.restartServer", async () => {
            await stop();
            await start(context);
        }),
        vscode.debug.registerDebugAdapterDescriptorFactory("smolt", { createDebugAdapterDescriptor: debugAdapter }),
        vscode.debug.registerDebugConfigurationProvider("smolt", { resolveDebugConfiguration }),
        vscode.workspace.onDidChangeConfiguration(async (event) => {
            if (event.affectsConfiguration("smolt.server")) {
                await stop();
                await start(context);
            }
        })
    );

    await start(context);
    registerTesting(context, () => client, smoltCommand);
}

export async function deactivate(): Promise<void> {
    await stop();
}

async function start(context: vscode.ExtensionContext): Promise<void> {
    const configured = configuredCommand();
    const resolved = await resolveSmolt(configured, undefined, undefined, context.globalState.get<boolean>(preferDotnetKey, false));
    if (resolved === "not-installed" || resolved === "blocked") {
        smolt = undefined;
        void reportMissing(resolved);
        return;
    }

    // Remember whether smolt had to run through dotnet, so the next start doesn't try smolt (and
    // raise a security alert where policy blocks it) before falling back again.
    if (!configured.command.trim() || configured.command === "smolt") {
        await context.globalState.update(preferDotnetKey, resolved.command === "dotnet");
    }

    smolt = resolved;
    const { command, args } = resolved;
    const serverOptions: ServerOptions = { command, args };
    watcher = vscode.workspace.createFileSystemWatcher(watchedFiles);
    const clientOptions: LanguageClientOptions = {
        documentSelector: [
            { scheme: "file", language: "smolt" },
            { scheme: "untitled", language: "smolt" }
        ],
        // Scripts changed on disk can change the problems of open scripts that import them, and a
        // changed smolt-host.json the built-ins of the scripts below it.
        synchronize: { fileEvents: watcher }
    };

    client = new LanguageClient("smolt", "Smolt", serverOptions, clientOptions);
    try {
        await client.start();
    } catch (error) {
        client = undefined;
        const message = error instanceof Error ? error.message : String(error);
        void vscode.window.showErrorMessage(
            `The Smolt language server didn't start (${command} ${args.join(" ")}): ${message}. Set smolt.server.path to the smolt command.`);
    }
}

async function stop(): Promise<void> {
    const running = client;
    client = undefined;
    watcher?.dispose();
    watcher = undefined;
    if (running) {
        await running.stop();
    }
}

/** The server's command as the settings give it. */
function configuredCommand(): Command {
    const server = vscode.workspace.getConfiguration("smolt.server");
    return { command: server.get<string>("path", "smolt"), args: server.get<string[]>("args", ["lsp"]) };
}

/** The server's command with `lsp` changed to another subcommand, such as `test`. */
function smoltCommand(subcommand: string): Command {
    const { command, args } = smolt ?? configuredCommand();
    return { command, args: args.map((arg) => (arg === "lsp" ? subcommand : arg)) };
}

const installCommand = "dotnet tool install -g Smolt.Cli";

/** Says smolt couldn't be started and how to install it. */
async function reportMissing(why: "not-installed" | "blocked"): Promise<void> {
    const message = why === "blocked"
        ? "VS Code isn't allowed to start the smolt command here (spawn EPERM), and no Smolt.Cli tool was found to run through dotnet instead. " +
          `Install it with "${installCommand}", or see "When VS Code can't start the server" in the Smolt docs.`
        : `The smolt command isn't installed. Install it with "${installCommand}" and restart the language server, ` +
          "or set smolt.server.path to the smolt command.";
    const copy = "Copy install command";
    const settings = "Open settings";
    const choice = await vscode.window.showErrorMessage(message, copy, settings);
    if (choice === copy) {
        await vscode.env.clipboard.writeText(installCommand);
    } else if (choice === settings) {
        await vscode.commands.executeCommand("workbench.action.openSettings", "smolt.server");
    }
}

/** Starts `smolt dap`: the debugger settings, or the server's with `lsp` changed to `dap`. */
function debugAdapter(): vscode.DebugAdapterDescriptor {
    const settings = vscode.workspace.getConfiguration("smolt.debugger");
    const server = smoltCommand("dap");
    const command = settings.get<string>("path") || server.command;
    const args = settings.get<string[] | null>("args") ?? server.args;
    return new vscode.DebugAdapterExecutable(command, args);
}

/** F5 with no launch.json debugs the open script. */
function resolveDebugConfiguration(
    _folder: vscode.WorkspaceFolder | undefined,
    config: vscode.DebugConfiguration
): vscode.DebugConfiguration | undefined {
    if (!config.type && !config.request && !config.name) {
        const editor = vscode.window.activeTextEditor;
        if (editor?.document.languageId === "smolt") {
            config.type = "smolt";
            config.name = "Debug Smolt script";
            config.request = "launch";
            config.program = "${file}";
        }
    }

    if (!config.program) {
        void vscode.window.showInformationMessage("Open a Smolt script to debug it, or give the launch configuration a program.");
        return undefined;
    }

    return config;
}
