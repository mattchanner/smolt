import * as vscode from "vscode";
import * as path from "path";
import { spawn } from "child_process";
import { LanguageClient } from "vscode-languageclient/node";

/** A test the server found: `smolt/tests` answers with one per test function, in order. */
interface FoundTest {
    name: string;
    range: { start: { line: number; character: number }; end: { line: number; character: number } };
}

/** One line of `smolt test --json`, or the body of the debug adapter's `smoltTest` event. */
interface TestReport {
    event?: string;
    state?: string;
    test?: string;
    duration?: number;
    output?: string;
    message?: string;
    line?: number;
    column?: number;
    file?: string | null;
}

/** The command that runs a `smolt` subcommand, such as `test`. */
export type SmoltCommand = (subcommand: string) => { command: string; args: string[] };

/**
 * Adds Smolt scripts' tests to the Test Explorer: the server finds them (`smolt/tests`), Run
 * runs `smolt test --json`, and Debug launches the debug adapter with the tests to run.
 */
export function registerTesting(
    context: vscode.ExtensionContext,
    client: () => LanguageClient | undefined,
    smolt: SmoltCommand
): void {
    const controller = vscode.tests.createTestController("smolt", "Smolt");
    const watcher = vscode.workspace.createFileSystemWatcher("**/*.{smolt,lox}");
    const pending = new Map<string, NodeJS.Timeout>();
    context.subscriptions.push(controller, watcher);

    controller.resolveHandler = async (item) => {
        if (!item) {
            await discoverWorkspace();
        }
    };
    controller.refreshHandler = () => discoverWorkspace();

    async function discoverWorkspace(): Promise<void> {
        const files = await vscode.workspace.findFiles("**/*.{smolt,lox}", "**/node_modules/**");
        await Promise.all(files.map((uri) => update(uri)));
    }

    /** Lists a file's tests again; a file with none leaves the explorer. */
    async function update(uri: vscode.Uri, text?: string): Promise<void> {
        if (uri.scheme !== "file") {
            return;
        }

        const id = uri.toString();
        if (text === undefined) {
            const open = vscode.workspace.textDocuments.find((d) => d.uri.toString() === id);
            try {
                text = open?.getText() ?? Buffer.from(await vscode.workspace.fs.readFile(uri)).toString("utf8");
            } catch {
                controller.items.delete(id);
                return;
            }
        }

        // Most scripts have no tests: only ask the server about those that might.
        const server = client();
        if (!/\bfun\s+test/.test(text) || !server) {
            controller.items.delete(id);
            return;
        }

        let tests: FoundTest[];
        try {
            tests = await server.sendRequest<FoundTest[]>("smolt/tests", { textDocument: { uri: id } });
        } catch {
            return;
        }

        if (tests.length === 0) {
            controller.items.delete(id);
            return;
        }

        const file = controller.items.get(id) ?? controller.createTestItem(id, vscode.workspace.asRelativePath(uri), uri);
        file.children.replace(tests.map((test) => {
            const item = file.children.get(`${id}#${test.name}`) ?? controller.createTestItem(`${id}#${test.name}`, test.name, uri);
            item.range = new vscode.Range(test.range.start.line, test.range.start.character, test.range.end.line, test.range.end.character);
            return item;
        }));
        controller.items.add(file);
    }

    /** Updates a file shortly after its last change, so typing doesn't ask the server every key. */
    function updateSoon(document: vscode.TextDocument): void {
        if (document.languageId !== "smolt" || document.uri.scheme !== "file") {
            return;
        }

        const id = document.uri.toString();
        clearTimeout(pending.get(id));
        pending.set(id, setTimeout(() => {
            pending.delete(id);
            void update(document.uri, document.getText());
        }, 500));
    }

    context.subscriptions.push(
        vscode.workspace.onDidOpenTextDocument(updateSoon),
        vscode.workspace.onDidChangeTextDocument((event) => updateSoon(event.document)),
        watcher.onDidCreate((uri) => void update(uri)),
        watcher.onDidChange((uri) => void update(uri)),
        watcher.onDidDelete((uri) => controller.items.delete(uri.toString())),
        { dispose: () => pending.forEach(clearTimeout) }
    );

    // Open scripts show their run buttons straight away; the rest appear when the Test Explorer opens.
    vscode.workspace.textDocuments.forEach(updateSoon);

    controller.createRunProfile("Run", vscode.TestRunProfileKind.Run,
        (request, token) => runTests(request, token, false), true);
    controller.createRunProfile("Debug", vscode.TestRunProfileKind.Debug,
        (request, token) => runTests(request, token, true), true);

    async function runTests(request: vscode.TestRunRequest, token: vscode.CancellationToken, debug: boolean): Promise<void> {
        const run = controller.createTestRun(request);
        const byFile = testsByFile(request);
        byFile.forEach((tests) => tests.forEach((test) => run.enqueued(test)));

        // Tests run from the file on disk, so run what the editor shows.
        await Promise.all(vscode.workspace.textDocuments
            .filter((d) => d.isDirty && byFile.has(d.uri.toString()))
            .map((d) => d.save()));

        for (const [id, tests] of byFile) {
            if (token.isCancellationRequested) {
                tests.forEach((test) => run.skipped(test));
                continue;
            }

            const file = controller.items.get(id)!;
            // Every test in the file asked for: name none, so the file's own order and set are used.
            const names = tests.length === file.children.size ? [] : tests.map((t) => t.label);
            const results = new Results(run, file.uri!, tests);
            if (debug) {
                await debugFile(file.uri!, names, results, run, token);
            } else {
                await runFile(file.uri!, names, results, token);
            }
            results.finish();
        }

        run.end();
    }

    /** The tests a request asks for, by file, in the order they appear in it. */
    function testsByFile(request: vscode.TestRunRequest): Map<string, vscode.TestItem[]> {
        const excluded = new Set((request.exclude ?? []).map((t) => t.id));
        const byFile = new Map<string, vscode.TestItem[]>();
        const roots: vscode.TestItem[] = [];
        if (request.include) {
            roots.push(...request.include);
        } else {
            controller.items.forEach((item) => roots.push(item));
        }

        for (const root of roots) {
            if (excluded.has(root.id)) {
                continue;
            }

            const file = root.parent ?? root;
            const picked: vscode.TestItem[] = [];
            if (root.parent) {
                picked.push(root);
            } else {
                root.children.forEach((test) => picked.push(test));
            }

            const chosen = new Set([...(byFile.get(file.id) ?? []), ...picked.filter((test) => !excluded.has(test.id))]);
            if (chosen.size > 0) {
                const inOrder: vscode.TestItem[] = [];
                file.children.forEach((test) => inOrder.push(test));
                byFile.set(file.id, inOrder.filter((test) => chosen.has(test)));
            }
        }

        return byFile;
    }

    /** Runs `smolt test --json` on a file and reports each line it prints. */
    function runFile(uri: vscode.Uri, names: string[], results: Results, token: vscode.CancellationToken): Promise<void> {
        const { command, args } = smolt("test");
        return new Promise((resolve) => {
            const child = spawn(command, [...args, "--json", uri.fsPath, ...names], { cwd: path.dirname(uri.fsPath) });
            const cancel = token.onCancellationRequested(() => child.kill());
            let buffered = "";
            let errors = "";

            child.stdout.setEncoding("utf8");
            child.stdout.on("data", (chunk: string) => {
                buffered += chunk;
                let end: number;
                while ((end = buffered.indexOf("\n")) >= 0) {
                    const line = buffered.slice(0, end).trim();
                    buffered = buffered.slice(end + 1);
                    if (line) {
                        try {
                            results.report(JSON.parse(line) as TestReport);
                        } catch {
                            results.output(line + "\n");
                        }
                    }
                }
            });
            child.stderr.setEncoding("utf8");
            child.stderr.on("data", (chunk: string) => { errors += chunk; });
            child.on("error", (error) => {
                errors += `${command} ${args.join(" ")} didn't start (${error.message}). Set smolt.server.path to the smolt command.`;
            });
            child.on("close", () => {
                cancel.dispose();
                results.unfinished(token.isCancellationRequested ? undefined : errors.trim() || "The run ended without reporting this test.");
                resolve();
            });
        });
    }

    /** Debugs a file's tests with the debug adapter, which reports each through a "smoltTest" event. */
    async function debugFile(uri: vscode.Uri, names: string[], results: Results, run: vscode.TestRun,
        token: vscode.CancellationToken): Promise<void> {
        const marker = `${uri.toString()}#${Date.now()}`;
        let session: vscode.DebugSession | undefined;
        let ended: () => void = () => undefined;
        const finished = new Promise<void>((resolve) => { ended = resolve; });

        const listeners = [
            vscode.debug.onDidStartDebugSession((s) => {
                if (s.configuration.smoltTestRun === marker) {
                    session = s;
                }
            }),
            vscode.debug.onDidReceiveDebugSessionCustomEvent((e) => {
                if (e.session.configuration.smoltTestRun === marker && e.event === "smoltTest") {
                    results.report(e.body as TestReport);
                }
            }),
            vscode.debug.onDidTerminateDebugSession((s) => {
                if (s.configuration.smoltTestRun === marker) {
                    ended();
                }
            }),
            token.onCancellationRequested(() => {
                if (session) {
                    void vscode.debug.stopDebugging(session);
                }
            })
        ];

        try {
            const started = await vscode.debug.startDebugging(vscode.workspace.getWorkspaceFolder(uri), {
                type: "smolt",
                request: "launch",
                name: `Debug tests in ${path.basename(uri.fsPath)}`,
                program: uri.fsPath,
                tests: names,
                smoltTestRun: marker
            }, { testRun: run });
            if (started) {
                await finished;
            }
            results.unfinished(started && !token.isCancellationRequested ? "The debug session ended before this test finished." : undefined);
        } finally {
            listeners.forEach((l) => l.dispose());
        }
    }
}

/** Marks a file's tests as reports about them arrive. */
class Results {
    private readonly waiting: Map<string, vscode.TestItem>;

    constructor(private readonly run: vscode.TestRun, private readonly uri: vscode.Uri, tests: vscode.TestItem[]) {
        this.waiting = new Map(tests.map((t) => [t.label, t]));
    }

    report(report: TestReport): void {
        const state = report.event ?? report.state;
        if (state === "error") {
            // The file doesn't compile, so none of its tests can run.
            const message = this.message(report);
            this.waiting.forEach((test) => this.run.errored(test, message));
            this.waiting.clear();
            return;
        }

        const test = report.test ? this.waiting.get(report.test) : undefined;
        if (!test) {
            return;
        }

        if (report.output) {
            this.output(report.output, test);
        }

        switch (state) {
            case "started":
                this.run.started(test);
                break;
            case "passed":
                this.run.passed(test, report.duration);
                this.waiting.delete(report.test!);
                break;
            case "failed":
                this.run.failed(test, this.message(report), report.duration);
                this.waiting.delete(report.test!);
                break;
        }
    }

    output(text: string, test?: vscode.TestItem): void {
        this.run.appendOutput(text.replace(/\r?\n/g, "\r\n"), undefined, test);
    }

    /** Tests that got no result: errored with the reason, or skipped when there is none (a cancelled run). */
    unfinished(reason: string | undefined): void {
        this.waiting.forEach((test) => reason ? this.run.errored(test, new vscode.TestMessage(reason)) : this.run.skipped(test));
        this.waiting.clear();
    }

    finish(): void {
        this.unfinished(undefined);
    }

    private message(report: TestReport): vscode.TestMessage {
        const message = new vscode.TestMessage(report.message ?? "Failed.");
        if (report.line && report.line > 0) {
            const uri = report.file ? vscode.Uri.file(report.file) : this.uri;
            message.location = new vscode.Location(uri, new vscode.Position(report.line - 1, Math.max((report.column ?? 1) - 1, 0)));
        }
        return message;
    }
}
