using System.Text.Json.Nodes;
using Smolt.Modules;
using Smolt.Runtime;
using Smolt.Tooling;

namespace Smolt.Tests;

/// <summary>
/// smolt-host.json: a host describes what it gives scripts, and tooling built from the
/// description answers as tooling made by the host itself does.
/// </summary>
public class HostDescriptionTests
{
    public enum Tier
    {
        Bronze,
        Silver,
        Gold,
    }

    [Doc("Something the shop keeps.")]
    public abstract class Entity
    {
        [Doc("The record's id.")]
        public string Id { get; } = "1";
    }

    [Doc("Someone who buys from the shop.")]
    public sealed class Customer(string name, Tier tier) : Entity
    {
        [Doc("The customer's name.")]
        public string Name => name;

        public Tier Tier => tier;
    }

    [Doc("An order.")]
    public sealed class Order(string code, Customer customer, decimal total) : Entity
    {
        public string Code => code;

        [Doc("Who placed the order.")]
        public Customer Customer => customer;

        public decimal Total => total;

        public List<string> Reasons { get; } = [];

        [Doc("The total less a percentage.")]
        public decimal Discounted(decimal percent) => total - total * percent / 100;

        [Doc("No order at all.")]
        public static Order None { get; } = new("", new Customer("", Tier.Bronze), 0);
    }

    public sealed class OrderBook
    {
        [Doc("The order with a code, or nil.")]
        public Order? Find(string code) => null;

        public int Count => 0;
    }

    [SmoltModule("Shop")]
    public sealed class ShopModule
    {
        [Doc("Whether a code is live today.")]
        public bool CodeIsLive(string code) => code == "SPRING";
    }

    [SmoltModule("Tax")]
    public static class TaxModule
    {
        [Doc("Adds tax to an amount.")]
        public static decimal Add(decimal amount, decimal rate = 0.2m) => amount * (1 + rate);

        public const double Rate = 0.2;
    }

    private static SmoltLang Host()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());
        smolt.UseBuiltins(Builtins.Safe);
        smolt.Imports = ImportPolicy.Scripts;
        smolt.AddType<Entity>();
        smolt.AddType<Order>();
        smolt.AddType<Customer>();
        smolt.AddType<Tier>();
        smolt.AddModule(new ShopModule());
        smolt.AddModule(typeof(TaxModule));
        smolt.SetGlobal("orders", new OrderBook(), "The shop's orders.");
        smolt.SetGlobal("discount", (decimal total) => total * 0.9m, "Takes 10% off a total.");
        smolt.SetGlobal("rate", 0.2m, "The tax rate.");
        return smolt;
    }

    private static LanguageService Described(SmoltLang host, string source, string? path = null)
    {
        HostDescription description = HostDescription.Parse(host.DescribeHost());
        return new LanguageService(source, SmoltLang.Analyze(source), path, description.Files());
    }

    /// <summary>The source without its '|', and the line and column the '|' marked.</summary>
    private static (string Source, int Line, int Column) Marked(string marked)
    {
        int index = marked.IndexOf('|');
        string before = marked[..index];
        return (
            marked.Remove(index, 1),
            before.Count(c => c == '\n') + 1,
            index - (before.LastIndexOf('\n') + 1) + 1
        );
    }

    private const string Made = "let order = Order(\"A1\", Customer(\"Ada\", Tier.Gold), 10)\n";

    [Theory]
    [InlineData("|")]
    [InlineData("Order.|")]
    [InlineData(Made + "order.|")]
    [InlineData(Made + "order.customer.|")]
    [InlineData(Made + "order.customer.tier.|")]
    [InlineData("Tier.|")]
    [InlineData("Shop.|")]
    [InlineData("Tax.|")]
    [InlineData("orders.|")]
    [InlineData("orders.find(\"A1\").|")]
    [InlineData("fun f(order: Order) {\n    order.|\n}")]
    [InlineData("fun f(tier: Tier) {\n    tier.|\n}")]
    public void Completion_from_a_description_matches_the_hosts(string marked)
    {
        var (source, line, column) = Marked(marked);
        SmoltLang host = Host();

        IReadOnlyList<CompletionItem> expected = host.LanguageServiceFor(source)
            .GetCompletions(line, column)
            .Items;
        IReadOnlyList<CompletionItem> described = Described(host, source)
            .GetCompletions(line, column)
            .Items;

        Assert.NotEmpty(expected);
        Assert.Equal(expected, described);
    }

    [Theory]
    [InlineData("print(Ord|er)")]
    [InlineData("print(Shop.codeIs|Live(\"A\"))")]
    [InlineData("print(disc|ount(1))")]
    [InlineData("print(ra|te)")]
    [InlineData("print(Tax.ad|d(1))")]
    [InlineData("print(Tax.Ra|te)")]
    [InlineData(Made + "print(order.custo|mer)")]
    [InlineData(Made + "print(order.discoun|ted(5))")]
    [InlineData("print(Tier.Go|ld)")]
    public void Hover_from_a_description_matches_the_hosts(string marked)
    {
        var (source, line, column) = Marked(marked);
        SmoltLang host = Host();

        HoverInfo? expected = host.LanguageServiceFor(source).GetHover(line, column);

        Assert.NotNull(expected);
        Assert.Equal(expected, Described(host, source).GetHover(line, column));
    }

    [Theory]
    [InlineData("Order(|")]
    [InlineData("Shop.codeIsLive(|")]
    [InlineData("Tax.add(1, |")]
    [InlineData("discount(|")]
    [InlineData(Made + "order.discounted(|")]
    public void Signature_help_from_a_description_matches_the_hosts(string marked)
    {
        var (source, line, column) = Marked(marked);
        SmoltLang host = Host();

        SignatureHelp? expected = host.LanguageServiceFor(source).GetSignatureHelp(line, column);
        SignatureHelp? described = Described(host, source).GetSignatureHelp(line, column);

        Assert.NotNull(expected);
        Assert.NotNull(described);
        static IEnumerable<string> Shown(SignatureHelp help) =>
            help.Signatures.Select(s =>
                $"{s.Label} [{string.Join(", ", s.Parameters)}] {s.Documentation}"
            );
        Assert.Equal(Shown(expected), Shown(described));
        Assert.Equal(
            (expected.ActiveSignature, expected.ActiveParameter),
            (described.ActiveSignature, described.ActiveParameter)
        );
    }

    [Fact]
    public void Problems_from_a_description_match_the_hosts()
    {
        const string source =
            Made
            + """
                fun price(order: Order, tier: Tier): number {
                    return order.total
                }
                fun keep(record: Entity) {}
                print(price(order, Tier.Gold))
                print(price("A1", "gold"))
                keep(order.customer)
                keep(5)
                print(File.read("x"))
                print(nope)
                let reasons = order.reasons
                """;
        SmoltLang host = Host();

        string[] expected = host.LanguageServiceFor(source)
            .GetNameDiagnostics()
            .Select(d => $"{d.Line}:{d.Column} {d.Message}")
            .ToArray();
        string[] described = Described(host, source)
            .GetNameDiagnostics()
            .Select(d => $"{d.Line}:{d.Column} {d.Message}")
            .ToArray();

        Assert.Equal(expected, described);
        // Two hint warnings for price("A1", "gold"), one for keep(5), File and nope; a customer is an Entity.
        Assert.Equal(5, expected.Length);
        Assert.Contains(expected, m => m.EndsWith("'File' isn't available to this script."));
        Assert.Contains(expected, m => m.EndsWith("'nope' isn't declared anywhere."));
    }

    [Fact]
    public void The_modules_panel_from_a_description_lists_what_the_hosts_does()
    {
        SmoltLang host = Host();

        static IEnumerable<string> Names(ModuleItem item) =>
            item
                .Children.SelectMany(Names)
                .Prepend(item.Name + " " + string.Join("|", item.Signatures));

        Assert.Equal(
            Names(host.LanguageServiceFor("").GetModules().Single(m => m.Key == "builtin")),
            Names(Described(host, "").GetModules().Single(m => m.Key == "builtin"))
        );
    }

    // ---- The file ----

    [Fact]
    public void The_description_says_what_the_host_gives_and_withholds()
    {
        JsonObject description = JsonNode.Parse(Host().DescribeHost())!.AsObject();

        Assert.Equal(1, description["smoltHost"]!.GetValue<int>());
        Assert.Equal("scripts", description["imports"]!.GetValue<string>());
        Assert.Contains(
            "File",
            description["withheld"]!.AsArray().Select(n => n!.GetValue<string>())
        );
        Assert.DoesNotContain(
            "Math",
            description["withheld"]!.AsArray().Select(n => n!.GetValue<string>())
        );

        Dictionary<string, JsonObject> globals = description["globals"]!
            .AsArray()
            .Select(g => g!.AsObject())
            .ToDictionary(g => g["name"]!.GetValue<string>());
        Assert.Equal(
            ["Entity", "Order", "Customer", "Tier", "Shop", "Tax", "orders", "discount", "rate"],
            globals.Keys
        );
        Assert.Equal(
            ["type", "type", "type", "type", "module", "module", "object", "function", "value"],
            globals.Values.Select(g => g["kind"]!.GetValue<string>())
        );
        Assert.Equal("Takes 10% off a total.", globals["discount"]["doc"]!.GetValue<string>());

        JsonObject types = description["types"]!.AsObject();
        JsonObject order = types[globals["Order"]["type"]!.GetValue<string>()]!.AsObject();
        Assert.Equal(["Entity"], order["bases"]!.AsArray().Select(n => n!.GetValue<string>()));
        JsonObject customer = order["properties"]!
            .AsArray()
            .Single(p => p!["name"]!.GetValue<string>() == "customer")!
            .AsObject();
        Assert.Equal("Who placed the order.", customer["doc"]!.GetValue<string>());
        Assert.Equal(
            ["Bronze", "Silver", "Gold"],
            types[globals["Tier"]["type"]!.GetValue<string>()]!["enum"]!
                .AsArray()
                .Select(n => n!.GetValue<string>())
        );
    }

    [Fact]
    public void The_schema_knows_every_field_and_value_the_description_writes()
    {
        string root = AppContext.BaseDirectory;
        while (
            !File.Exists(
                Path.Combine(root, "editors", "vscode", "schemas", "smolt-host.schema.json")
            )
        )
            root = Path.GetDirectoryName(root)
                ?? throw new DirectoryNotFoundException("the repository");
        JsonObject schema = JsonNode
            .Parse(
                File.ReadAllText(
                    Path.Combine(root, "editors", "vscode", "schemas", "smolt-host.schema.json")
                )
            )!
            .AsObject();

        HashSet<string> known = [],
            values = [];
        void Collect(JsonNode? node)
        {
            if (node is JsonObject o)
            {
                if (o["properties"] is JsonObject properties)
                    known.UnionWith(properties.Select(p => p.Key));
                if (o["enum"] is JsonArray choices)
                    values.UnionWith(choices.Select(c => c!.GetValue<string>()));
                foreach (var (_, child) in o)
                    Collect(child);
            }
            else if (node is JsonArray a)
            {
                foreach (JsonNode? child in a)
                    Collect(child);
            }
        }
        Collect(schema);

        List<string> unknown = [];
        void Check(JsonNode? node, bool ids = false)
        {
            if (node is JsonObject o)
            {
                foreach (var (key, child) in o)
                {
                    if (!ids && !known.Contains(key))
                        unknown.Add(key);
                    if (
                        key is "kind" or "returns" or "imports"
                        && !values.Contains(child!.GetValue<string>())
                    )
                        unknown.Add($"{key}: {child}");
                    Check(child, ids: !ids && key == "types");
                }
            }
            else if (node is JsonArray a)
            {
                foreach (JsonNode? child in a)
                    Check(child);
            }
        }
        Check(JsonNode.Parse(Host().DescribeHost()));
        Check(JsonNode.Parse(HostShapeToolingTests.Host().DescribeHost()));

        Assert.Empty(unknown);
    }

    [Fact]
    public void Parameter_shapes_are_described()
    {
        JsonObject description = JsonNode
            .Parse(HostShapeToolingTests.Host().DescribeHost())!
            .AsObject();
        JsonObject types = description["types"]!.AsObject();
        JsonObject monster = description["globals"]!
            .AsArray()
            .Single(g => g!["name"]!.GetValue<string>() == "monster")!
            .AsObject();

        JsonArray parameters = monster["parameters"]!.AsArray();
        Assert.Null(parameters[0]);
        JsonObject definition = types[parameters[1]!["type"]!.GetValue<string>()]!.AsObject();
        JsonArray keys = definition["keys"]!.AsArray();
        Assert.Equal(
            ["glyph", "hp", "colour", "act", "speed"],
            keys.Select(k => k!["name"]!.GetValue<string>())
        );
        JsonObject act = keys.Single(k => k!["name"]!.GetValue<string>() == "act")!.AsObject();
        JsonArray callback = act["callback"]!.AsArray();
        Assert.Equal(2, callback.Count);
        Assert.All(callback, id => Assert.True(types.ContainsKey(id!.GetValue<string>())));
    }

    [Fact]
    public void Old_descriptions_still_load()
    {
        const string json = """
            {
              "smoltHost": 1,
              "globals": [
                { "name": "greet", "kind": "function", "signatures": ["greet(options)"] }
              ]
            }
            """;
        const string source = "greet({ })";

        HostDescription description = HostDescription.Parse(json);
        LanguageService service = new(source, SmoltLang.Analyze(source), null, description.Files());

        Assert.Empty(description.Natives.Single(b => b.Name == "greet").Function!.Parameters);
        Assert.Equal(
            LanguageService.Create(source).GetCompletions(1, 9).Items.Select(i => i.Label),
            service.GetCompletions(1, 9).Items.Select(i => i.Label).Where(l => l != "greet")
        );
        Assert.Empty(service.GetNameDiagnostics());
    }

    [Fact]
    public void A_host_that_adds_nothing_describes_only_its_policy()
    {
        SmoltLang smolt = new(new StringWriter(), new StringWriter());

        HostDescription description = HostDescription.Parse(smolt.DescribeHost());

        Assert.Equal(Builtins.All.Select(b => b.Name), description.Natives.Select(b => b.Name));
        Assert.Equal(ImportPolicy.All, description.Imports);
        Assert.Empty(description.Withheld);
    }

    [Fact]
    public void Fields_a_reader_does_not_know_are_ignored()
    {
        const string json = """
            {
              // written by hand
              "smoltHost": 1,
              "comment": "a later field",
              "globals": [
                { "name": "greet", "kind": "function", "signatures": ["greet(name)"], "returns": "string", "colour": "blue" },
              ]
            }
            """;

        HostDescription description = HostDescription.Parse(json);

        Builtin greet = description.Natives.Single(b => b.Name == "greet");
        Assert.Equal(["greet(name)"], greet.Function!.Signatures);
        Assert.Equal(ResultKind.String, greet.Function.Returns);
    }

    [Theory]
    [InlineData(
        "{ \"smoltHost\": 2 }",
        "It is format 2, written by a newer Smolt than this one, which reads format 1. Update Smolt."
    )]
    [InlineData("{ }", "It has no \"smoltHost\" format number, so it isn't a host description.")]
    [InlineData("[1]", "It should be a JSON object.")]
    [InlineData(
        "{ \"smoltHost\": 1, \"imports\": \"some\" }",
        "\"imports\" is \"some\": expected all, scripts, none or dotnet."
    )]
    [InlineData(
        "{ \"smoltHost\": 1, \"globals\": [{ \"name\": \"x\", \"kind\": \"thing\" }] }",
        "The global 'x' is of kind \"thing\": expected function, module, object, value or type."
    )]
    [InlineData(
        "{ \"smoltHost\": 1, \"globals\": [{ \"name\": \"x\", \"kind\": \"object\", \"type\": \"Nowhere\" }] }",
        "x names the type \"Nowhere\", which isn't in \"types\"."
    )]
    [InlineData(
        "{ \"smoltHost\": 1, \"globals\": [{ \"name\": \"f\", \"kind\": \"function\", \"signatures\": [\"f\"] }] }",
        "f's signature \"f\" should be a name and its parameters in brackets, as \"f(a, b)\"."
    )]
    public void A_description_that_cant_be_read_says_why(string json, string message)
    {
        Assert.Equal(
            message,
            Assert.Throws<InvalidDataException>(() => HostDescription.Parse(json)).Message
        );
    }

    [Fact]
    public void Described_functions_cant_be_run()
    {
        HostDescription description = HostDescription.Parse(Host().DescribeHost());

        NativeMethod discount = description.Natives.Single(b => b.Name == "discount").Function!;
        RuntimeError error = Assert.Throws<RuntimeError>(() =>
            discount.Invoke(null!, SmoltObject.Nil, [new SmoltObject(1)])
        );
        Assert.Contains("smolt-host.json", error.Message);
    }

    // ---- Finding it ----

    [Fact]
    public void The_nearest_description_above_a_script_applies()
    {
        InFolder(folder =>
        {
            string rules = Directory
                .CreateDirectory(Path.Combine(folder, "shop", "rules"))
                .FullName;
            File.WriteAllText(
                Path.Combine(folder, HostDescription.FileName),
                Host().DescribeHost()
            );
            HostDescriptions hosts = new();

            ScriptHost host = hosts.For(Path.Combine(rules, "pricing.smolt"));

            Assert.Equal(Path.Combine(folder, HostDescription.FileName), host.DescriptionPath);
            Assert.Contains(host.Files.Natives, b => b.Name == "Order");
            Assert.Equal(ImportPolicy.Scripts, host.Files.Policy);
            Assert.Same(host.Files, hosts.For(Path.Combine(rules, "approval.smolt")).Files);
            Assert.Same(hosts.Default, hosts.For(null).Files);
        });
    }

    [Fact]
    public void A_changed_description_is_read_again()
    {
        InFolder(folder =>
        {
            string path = Path.Combine(folder, HostDescription.FileName),
                script = Path.Combine(folder, "rules.smolt");
            HostDescriptions hosts = new();
            Assert.Same(hosts.Default, hosts.For(script).Files);

            File.WriteAllText(path, Host().DescribeHost());
            ImportedFiles first = hosts.For(script).Files;
            Assert.Contains(first.Natives, b => b.Name == "Order");

            File.WriteAllText(
                path,
                "{ \"smoltHost\": 1, \"globals\": [{ \"name\": \"shop\", \"kind\": \"value\" }] }"
            );
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            ImportedFiles second = hosts.For(script).Files;
            Assert.Contains(second.Natives, b => b.Name == "shop");
            Assert.DoesNotContain(second.Natives, b => b.Name == "Order");
        });
    }

    [Fact]
    public void A_description_that_cant_be_read_leaves_the_standard_built_ins_and_says_why()
    {
        InFolder(folder =>
        {
            string path = Path.Combine(folder, HostDescription.FileName);
            File.WriteAllText(path, "{ not json");

            ScriptHost host = new HostDescriptions().For(Path.Combine(folder, "rules.smolt"));

            Assert.Same(Builtins.All, host.Files.Natives);
            Assert.StartsWith(path + ": It isn't valid JSON", host.Problem);
        });
    }

    // ---- What the tooling does with it ----

    [Fact]
    public void An_objects_property_that_is_an_object_completes_with_the_hosts_tooling_too()
    {
        var (source, line, column) = Marked(Made + "order.customer.|");

        IEnumerable<string> labels = Host()
            .LanguageServiceFor(source)
            .GetCompletions(line, column)
            .Items.Select(i => i.Label);

        Assert.Equal(["id", "name", "tier"], labels.Order());
    }

    [Theory]
    [InlineData(
        ImportPolicy.None,
        "import \"lib.smolt\" as lib",
        "This script can't import other files."
    )]
    [InlineData(
        ImportPolicy.Scripts,
        "import \"Tools.dll\" as tools",
        "This script can't import .NET assemblies such as 'Tools.dll'."
    )]
    [InlineData(
        ImportPolicy.All,
        "import dotnet \"System.Text\" as text",
        "This script can't import .NET namespaces such as 'System.Text': its host doesn't allow it."
    )]
    public void Imports_the_host_refuses_are_problems(
        ImportPolicy policy,
        string source,
        string message
    )
    {
        InFolder(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "lib.smolt"), "fun helper() {}\n");
            File.WriteAllText(Path.Combine(folder, "Tools.dll"), "");
            string script = Path.Combine(folder, "rules.smolt");
            SmoltLang smolt = new(new StringWriter(), new StringWriter()) { Imports = policy };

            Assert.Equal(
                [message],
                smolt
                    .LanguageServiceFor(source, script)
                    .GetImportDiagnostics()
                    .Select(d => d.Message)
            );
            Assert.Equal(
                [message],
                Described(smolt, source, script).GetImportDiagnostics().Select(d => d.Message)
            );
        });
    }

    [Fact]
    public void Tooling_without_a_host_allows_every_import()
    {
        LanguageService service = LanguageService.Create("import dotnet \"System.Text\" as text");

        Assert.Empty(service.GetImportDiagnostics());
    }

    // ---- The language server ----

    private static string[] Messages(JsonArray diagnostics) =>
        [.. diagnostics.Select(d => d!["message"]!.GetValue<string>())];

    [Fact]
    public async Task The_language_server_checks_a_script_against_the_description_above_it()
    {
        await InFolderAsync(async folder =>
        {
            File.WriteAllText(
                Path.Combine(folder, HostDescription.FileName),
                Host().DescribeHost()
            );
            string rules = Directory.CreateDirectory(Path.Combine(folder, "rules")).FullName;
            string uri = new Uri(Path.Combine(rules, "pricing.smolt")).AbsoluteUri;
            LanguageServerTests.Client client =
                await new LanguageServerTests.Client().Initialized();

            await client.Open("print(Order.none)\nprint(File)\n", uri);

            Assert.Equal(
                ["'File' isn't available to this script."],
                Messages(client.LastDiagnostics(uri))
            );
            JsonNode? completions = await client.Request(
                "textDocument/completion",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = uri },
                    ["position"] = new JsonObject { ["line"] = 0, ["character"] = 12 },
                }
            );
            Assert.Contains(
                "none",
                completions!["items"]!.AsArray().Select(i => i!["label"]!.GetValue<string>())
            );
        });
    }

    [Fact]
    public async Task The_language_server_reads_a_changed_description_again()
    {
        await InFolderAsync(async folder =>
        {
            string path = Path.Combine(folder, HostDescription.FileName),
                uri = new Uri(Path.Combine(folder, "pricing.smolt")).AbsoluteUri;
            LanguageServerTests.Client client =
                await new LanguageServerTests.Client().Initialized();
            await client.Open("print(Order)\n", uri);
            Assert.Equal(
                ["'Order' isn't declared anywhere."],
                Messages(client.LastDiagnostics(uri))
            );

            File.WriteAllText(path, Host().DescribeHost());
            await client.Notify(
                "workspace/didChangeWatchedFiles",
                new JsonObject
                {
                    ["changes"] = new JsonArray(
                        new JsonObject { ["uri"] = new Uri(path).AbsoluteUri, ["type"] = 1 }
                    ),
                }
            );

            Assert.Empty(client.LastDiagnostics(uri));
        });
    }

    [Fact]
    public async Task The_language_server_says_once_when_a_description_cant_be_read()
    {
        await InFolderAsync(async folder =>
        {
            File.WriteAllText(
                Path.Combine(folder, HostDescription.FileName),
                "{ \"smoltHost\": 9 }"
            );
            LanguageServerTests.Client client =
                await new LanguageServerTests.Client().Initialized();

            await client.Open("print(1)\n", new Uri(Path.Combine(folder, "a.smolt")).AbsoluteUri);
            await client.Open("print(2)\n", new Uri(Path.Combine(folder, "b.smolt")).AbsoluteUri);

            JsonObject shown = Assert.Single(client.Sent, m =>
                m["method"]?.GetValue<string>() == "window/showMessage"
            );
            Assert.Contains("It is format 9", shown["params"]!["message"]!.GetValue<string>());
        });
    }

    private static async Task InFolderAsync(Func<string, Task> test)
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-host-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            await test(folder);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void InFolder(Action<string> test)
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "smolt-host-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            test(folder);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
