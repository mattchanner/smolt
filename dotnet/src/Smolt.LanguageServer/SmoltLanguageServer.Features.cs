using System.Text.Json.Nodes;
using Smolt.Tooling;

namespace Smolt.LanguageServer;

/// <summary>What the server offers beyond keeping documents and their problems.</summary>
public sealed partial class SmoltLanguageServer
{
    private static partial JsonObject Capabilities() =>
        new()
        {
            // Full text on each change.
            ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 },
            ["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray(".") },
            ["hoverProvider"] = true,
            ["signatureHelpProvider"] = new JsonObject
            {
                ["triggerCharacters"] = new JsonArray("(", ","),
                ["retriggerCharacters"] = new JsonArray(","),
            },
            ["definitionProvider"] = true,
            ["referencesProvider"] = true,
            ["renameProvider"] = new JsonObject { ["prepareProvider"] = true },
            ["documentSymbolProvider"] = true,
            ["foldingRangeProvider"] = true,
            ["documentFormattingProvider"] = true,
            ["codeActionProvider"] = new JsonObject
            {
                ["codeActionKinds"] = new JsonArray("quickfix"),
            },
            ["inlayHintProvider"] = true,
        };

    private partial JsonNode? Answer(string method, JsonNode? parameters)
    {
        Func<OpenDocument, JsonNode?, JsonNode?>? answer = method switch
        {
            "textDocument/completion" => Completion,
            "textDocument/hover" => Hover,
            "textDocument/signatureHelp" => SignatureHelp,
            "textDocument/definition" => Definition,
            "textDocument/references" => References,
            "textDocument/prepareRename" => PrepareRename,
            "textDocument/rename" => Rename,
            "textDocument/documentSymbol" => DocumentSymbols,
            "textDocument/foldingRange" => FoldingRanges,
            "textDocument/formatting" => Formatting,
            "textDocument/codeAction" => CodeActions,
            "textDocument/inlayHint" => InlayHints,
            _ => null,
        };

        return answer == null
            ? throw new LspException(
                LspException.MethodNotFound,
                $"The server has no method '{method}'."
            )
            : answer(Document(parameters), parameters);
    }

    // ---- Completion, hover and signatures ----

    private JsonNode? Completion(OpenDocument document, JsonNode? parameters)
    {
        var (line, column) = Lsp.FromPosition(parameters?["position"]);
        CompletionResult result = ServiceFor(document).GetCompletions(line, column);

        JsonArray items = [];
        foreach (CompletionItem item in result.Items)
        {
            JsonObject entry = new()
            {
                ["label"] = item.Label,
                ["kind"] = CompletionKindOf(item.Kind),
                ["detail"] = item.Detail,
                ["textEdit"] = new JsonObject
                {
                    ["range"] = Lsp.Range(line, result.ReplaceStartColumn, line, column),
                    ["newText"] =
                        snippets && item.InsertText != null ? item.InsertText : item.Label,
                },
            };
            if (item.SortText != null)
                entry["sortText"] = item.SortText;
            if (snippets && item.InsertText != null)
                entry["insertTextFormat"] = 2; // a snippet: "$0" is where the caret goes
            if (item.Documentation != null)
                entry["documentation"] = Markdown(item.Documentation);
            items.Add(entry);
        }

        return new JsonObject { ["isIncomplete"] = false, ["items"] = items };
    }

    private static int CompletionKindOf(CompletionKind kind) =>
        kind switch
        {
            CompletionKind.Keyword => 14,
            CompletionKind.Variable or CompletionKind.Parameter => 6,
            CompletionKind.Function or CompletionKind.Builtin => 3,
            CompletionKind.Class => 7,
            CompletionKind.Method => 2,
            CompletionKind.Field => 5,
            CompletionKind.Constant => 21,
            _ => 1,
        };

    private JsonNode? Hover(OpenDocument document, JsonNode? parameters)
    {
        HoverInfo? info = AtPosition(document, parameters, (s, l, c) => s.GetHover(l, c));
        if (info == null)
            return null;

        string text = $"```smolt\n{info.Title}\n```";
        if (!string.IsNullOrEmpty(info.Documentation))
            text += $"\n\n{info.Documentation}";
        return new JsonObject
        {
            ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = text },
        };
    }

    private JsonNode? SignatureHelp(OpenDocument document, JsonNode? parameters)
    {
        var (line, column) = Lsp.FromPosition(parameters?["position"]);
        if (ServiceFor(document).GetSignatureHelp(line, column) is not { } help)
            return null;

        JsonArray signatures = [];
        foreach (SignatureInfo signature in help.Signatures)
        {
            JsonObject entry = new()
            {
                ["label"] = signature.Label,
                ["parameters"] = new JsonArray([
                    .. signature.Parameters.Select(p => (JsonNode)new JsonObject { ["label"] = p }),
                ]),
            };
            if (signature.Documentation != null)
                entry["documentation"] = Markdown(signature.Documentation);
            signatures.Add(entry);
        }

        return new JsonObject
        {
            ["signatures"] = signatures,
            ["activeSignature"] = help.ActiveSignature,
            ["activeParameter"] = help.ActiveParameter,
        };
    }

    // ---- Navigation ----

    private JsonNode? Definition(OpenDocument document, JsonNode? parameters) =>
        AtPosition(document, parameters, (s, l, c) => s.GetDefinition(l, c)) is { } location
            ? Location(document, location)
            : null;

    private JsonNode? References(OpenDocument document, JsonNode? parameters)
    {
        IReadOnlyList<SourceLocation> found = AtPosition(document, parameters, (s, l, c) =>
            s.FindReferences(l, c) is { Count: > 0 } list ? list : null
        ) ?? [];
        return new JsonArray([.. found.Select(l => (JsonNode)Location(document, l))]);
    }

    private JsonNode? PrepareRename(OpenDocument document, JsonNode? parameters)
    {
        var (line, column) = Lsp.FromPosition(parameters?["position"]);
        LanguageService service = ServiceFor(document);

        // The name under the caret, or the one just before it.
        foreach (int at in new[] { column, column - 1 })
        {
            if (
                at < 1
                || service.TokenAt(line, at)
                    is not { Type: Smolt.Parser.TokenType.IDENTIFIER } token
            )
                continue;

            RenameResult check = service.Rename(line, at, token.Lexeme);
            if (check.Error != null)
                throw new LspException(LspException.RequestFailed, check.Error);
            return new JsonObject
            {
                ["range"] = Lsp.Range(token.Line, token.Column, token.Lexeme.Length),
                ["placeholder"] = token.Lexeme,
            };
        }

        throw new LspException(LspException.RequestFailed, "Put the caret on a name to rename it.");
    }

    private JsonNode? Rename(OpenDocument document, JsonNode? parameters)
    {
        var (line, column) = Lsp.FromPosition(parameters?["position"]);
        string newName = Lsp.Text(parameters, "newName");
        LanguageService service = ServiceFor(document);

        RenameResult result = service.Rename(line, column, newName);
        if (
            result.Error != null
            && column > 1
            && service.Rename(line, column - 1, newName) is { Error: null } before
        )
            result = before;
        if (result.Error != null)
            throw new LspException(LspException.RequestFailed, result.Error);

        return WorkspaceEdit(
            document,
            result.Locations.Select(l =>
                (l.File, new TextEdit(l.Line, l.Column, l.Length, l.Prefix + newName))
            )
        );
    }

    // ---- Inlay hints ----

    private JsonNode? InlayHints(OpenDocument document, JsonNode? parameters)
    {
        var (startLine, _) = Lsp.FromPosition(parameters?["range"]?["start"]);
        var (endLine, _) = Lsp.FromPosition(parameters?["range"]?["end"]);
        return new JsonArray([
            .. ServiceFor(document)
                .GetInlayHints(startLine, endLine)
                .Select(hint =>
                    (JsonNode)
                        new JsonObject
                        {
                            ["position"] = Lsp.Position(hint.Line, hint.Column),
                            ["label"] = hint.Label.Trim(),
                            ["kind"] = hint.Kind == InlayHintKind.Type ? 1 : 2,
                            ["paddingRight"] = hint.Kind == InlayHintKind.Parameter,
                        }
                ),
        ]);
    }

    // ---- Outline, folding and formatting ----

    private JsonNode? DocumentSymbols(OpenDocument document, JsonNode? parameters)
    {
        string[] lines = document.Text.Replace("\r\n", "\n").Split('\n');
        return new JsonArray([
            .. ServiceFor(document).GetOutline().Select(item => (JsonNode)Symbol(item, lines)),
        ]);
    }

    private static JsonObject Symbol(OutlineItem item, string[] lines)
    {
        int endLine = Math.Clamp(Math.Max(item.EndLine, item.Line), 1, lines.Length);
        int startLine = Math.Clamp(Math.Min(item.StartLine, item.Line), 1, endLine);
        JsonObject symbol = new()
        {
            ["name"] = item.Name,
            ["detail"] = item.Detail,
            ["kind"] = item.Kind switch
            {
                OutlineKind.Class => 5,
                OutlineKind.Method => 6,
                OutlineKind.Field => 8,
                OutlineKind.Function => 12,
                OutlineKind.Enum => 10,
                OutlineKind.Trait => 11,
                OutlineKind.EnumMember => 22,
                _ => 13,
            },
            ["range"] = Lsp.Range(startLine, 1, endLine, lines[endLine - 1].Length + 1),
            ["selectionRange"] = Lsp.Range(item.Line, item.Column, item.Name.Length),
        };
        if (item.Children.Count > 0)
            symbol["children"] = new JsonArray([
                .. item.Children.Select(c => (JsonNode)Symbol(c, lines)),
            ]);
        return symbol;
    }

    private JsonNode? FoldingRanges(OpenDocument document, JsonNode? parameters) =>
        new JsonArray([
            .. ServiceFor(document)
                .GetFoldingRanges()
                .Select(r =>
                    (JsonNode)
                        new JsonObject
                        {
                            ["startLine"] = r.StartLine - 1,
                            ["endLine"] = r.EndLine - 1,
                        }
                ),
        ]);

    private JsonNode? Formatting(OpenDocument document, JsonNode? parameters)
    {
        string? formatted = Formatter.TryFormat(document.Text);
        if (formatted == null || formatted == document.Text)
            return new JsonArray();

        // One edit that replaces the whole document.
        string[] lines = document.Text.Split('\n');
        return new JsonArray(
            new JsonObject
            {
                ["range"] = Lsp.Range(1, 1, lines.Length, lines[^1].Length + 1),
                ["newText"] = formatted,
            }
        );
    }

    // ---- Quick fixes ----

    private JsonNode? CodeActions(OpenDocument document, JsonNode? parameters)
    {
        LanguageService service = ServiceFor(document);
        List<Diagnostic> problems = Problems(service).ToList();
        JsonArray actions = [];

        foreach (
            JsonNode? sent in parameters?["context"]?["diagnostics"]?.AsArray() ?? new JsonArray()
        )
        {
            var (line, column) = Lsp.FromPosition(sent?["range"]?["start"]);
            string? message = sent?["message"]?.GetValue<string>();
            Diagnostic? problem = problems.FirstOrDefault(p =>
                p.Message == message
                && Math.Max(p.Line, 1) == line
                && Math.Max(p.Column, 1) == column
            );
            if (problem == null)
                continue;

            foreach (CodeFix fix in service.GetFixes(problem))
            {
                actions.Add(
                    new JsonObject
                    {
                        ["title"] = fix.Title,
                        ["kind"] = "quickfix",
                        ["diagnostics"] = new JsonArray(sent!.DeepClone()),
                        ["edit"] = WorkspaceEdit(
                            document,
                            fix.Edits.Select(e => ((string?)null, e))
                        ),
                    }
                );
            }
        }

        return actions;
    }

    // ---- Helpers ----

    /// <summary>
    /// Asks the tooling about the character at the position, then the one before it, so a caret
    /// just after a name still finds the name.
    /// </summary>
    private T? AtPosition<T>(
        OpenDocument document,
        JsonNode? parameters,
        Func<LanguageService, int, int, T?> query
    )
        where T : class
    {
        var (line, column) = Lsp.FromPosition(parameters?["position"]);
        LanguageService service = ServiceFor(document);
        return query(service, line, column)
            ?? (column > 1 ? query(service, line, column - 1) : null);
    }

    private static JsonObject Location(OpenDocument document, SourceLocation location) =>
        new()
        {
            ["uri"] = location.File == null ? document.Uri : Lsp.UriOf(location.File),
            ["range"] = Lsp.Range(location.Line, location.Column, location.Length),
        };

    /// <summary>Edits grouped by document; a null file is the document asked about.</summary>
    private static JsonObject WorkspaceEdit(
        OpenDocument document,
        IEnumerable<(string? File, TextEdit Edit)> edits
    )
    {
        JsonObject changes = new();
        foreach (var group in edits.GroupBy(e => e.File == null ? document.Uri : Lsp.UriOf(e.File)))
        {
            changes[group.Key] = new JsonArray([
                .. group.Select(e =>
                    (JsonNode)
                        new JsonObject
                        {
                            ["range"] = Lsp.Range(e.Edit.Line, e.Edit.Column, e.Edit.Length),
                            ["newText"] = e.Edit.NewText,
                        }
                ),
            ]);
        }

        return new JsonObject { ["changes"] = changes };
    }

    private static JsonObject Markdown(string text) =>
        new() { ["kind"] = "markdown", ["value"] = text };
}
