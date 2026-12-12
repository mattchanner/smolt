import * as vscode from "vscode";
import { LanguageClient, LanguageClientOptions, ServerOptions } from "vscode-languageclient/node";
import { registerTesting } from "./testing";

let client: LanguageClient | undefined;
let watcher: vscode.FileSystemWatcher | undefined;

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
    const settings = vscode.workspace.getConfiguration("smolt.server");
    const command = settings.get<string>("path", "smolt");
    const args = settings.get<string[]>("args", ["lsp"]);

    const serverOptions: ServerOptions = { command, args };
    watcher = vscode.workspace.createFileSystemWatcher("**/*.{smolt,lox}");
    const clientOptions: LanguageClientOptions = {
        documentSelector: [
            { scheme: "file", language: "smolt" },
            { scheme: "untitled", language: "smolt" }
        ],
        // Scripts changed on disk can change the problems of open scripts that import them.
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

/** The server's command with `lsp` changed to another subcommand, such as `test`. */
function smoltCommand(subcommand: string): { command: string; args: string[] } {
    const server = vscode.workspace.getConfiguration("smolt.server");
    return {
        command: server.get<string>("path", "smolt"),
        args: server.get<string[]>("args", ["lsp"]).map((arg) => (arg === "lsp" ? subcommand : arg))
    };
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
