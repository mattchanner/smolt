import * as vscode from "vscode";
import { LanguageClient, LanguageClientOptions, ServerOptions } from "vscode-languageclient/node";

let client: LanguageClient | undefined;

/** Starts the Smolt language server, `smolt lsp` unless the settings name another command. */
export async function activate(context: vscode.ExtensionContext): Promise<void> {
    context.subscriptions.push(
        vscode.commands.registerCommand("smolt.restartServer", async () => {
            await stop();
            await start(context);
        }),
        vscode.workspace.onDidChangeConfiguration(async (event) => {
            if (event.affectsConfiguration("smolt.server")) {
                await stop();
                await start(context);
            }
        })
    );

    await start(context);
}

export async function deactivate(): Promise<void> {
    await stop();
}

async function start(context: vscode.ExtensionContext): Promise<void> {
    const settings = vscode.workspace.getConfiguration("smolt.server");
    const command = settings.get<string>("path", "smolt");
    const args = settings.get<string[]>("args", ["lsp"]);

    const serverOptions: ServerOptions = { command, args };
    const clientOptions: LanguageClientOptions = {
        documentSelector: [
            { scheme: "file", language: "smolt" },
            { scheme: "untitled", language: "smolt" }
        ]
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
    if (running) {
        await running.stop();
    }
}
