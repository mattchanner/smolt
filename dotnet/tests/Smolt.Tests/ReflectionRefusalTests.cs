using System.Reflection;
using Smolt.Runtime;

namespace Smolt.Tests;

/// <summary>
/// .NET reflection kept from scripts: a host value that is a Type, anything in
/// System.Reflection, an AssemblyLoadContext, an AppDomain or a runtime handle is refused on its
/// way to a script, unless the script may already import .NET namespaces.
/// </summary>
public sealed class ReflectionRefusalTests
{
    public sealed class Host
    {
        public Type Kind => typeof(File);

        public Assembly Library => typeof(File).Assembly;

        public MethodInfo Method => typeof(File).GetMethod(nameof(File.Exists))!;

        public AppDomain Domain => AppDomain.CurrentDomain;

        public RuntimeTypeHandle Handle => typeof(File).TypeHandle;

        public System.Runtime.Loader.AssemblyLoadContext Context =>
            System.Runtime.Loader.AssemblyLoadContext.Default;

        public List<Type> Kinds { get; } = [typeof(File)];

        public Type[] KindArray => [typeof(File)];

        public string Name => "host";

        public void Each(Action<object> visit) => visit(typeof(File));

        public Func<int, int> Twice => x => x * 2;

        public List<Func<int>> Makers { get; } = [() => 7];

        private Action<object>? kept;

        public void Keep(Action<object> handler) => kept = handler;

        public void Raise() => kept!(typeof(File));
    }

    private readonly StringWriter output = new(),
        errors = new();

    private SmoltLang Create(ImportPolicy imports = ImportPolicy.None)
    {
        SmoltLang smolt = new(output, errors) { Imports = imports };
        smolt.UseBuiltins(Builtins.Safe);
        smolt.SetGlobal("host", new Host());
        return smolt;
    }

    private string Failure(string source, ImportPolicy imports = ImportPolicy.None)
    {
        SmoltLang smolt = Create(imports);
        smolt.Run(source);
        Diagnostic error = Assert.Single(smolt.Diagnostics);
        return error.Message;
    }

    [Theory]
    [InlineData("host.kind", "System.Type")]
    [InlineData("host.library", "System.Reflection.Assembly")]
    [InlineData("host.method", "System.Reflection.MethodInfo")]
    [InlineData("host.domain", "System.AppDomain")]
    [InlineData("host.handle", "System.RuntimeTypeHandle")]
    [InlineData("host.context", "System.Runtime.Loader.AssemblyLoadContext")]
    [InlineData("host.kinds[0]", "System.Type")]
    [InlineData("host.kindArray", "System.Type")]
    [InlineData("host.each(k => print(k))", "System.Type")]
    public void A_reflection_value_is_refused_on_its_way_to_a_script(string expression, string type)
    {
        Assert.Equal(
            $"A script can't be given a {type}: it would reach .NET reflection, which only ImportPolicy.DotNet allows.",
            Failure(expression)
        );
    }

    [Fact]
    public void The_refusal_is_an_error_of_kind_refused()
    {
        SmoltLang smolt = Create();

        smolt.Run(
            """
            try {
                host.kind.getMethod("Exists")
            } catch (e) {
                print(e.kind)
            }
            """
        );

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("refused\n", output.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void The_hosts_other_members_still_work()
    {
        SmoltLang smolt = Create();

        smolt.Run("print(host.name)");

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("host\n", output.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void A_script_that_may_import_dotnet_namespaces_may_have_them()
    {
        SmoltLang smolt = Create(ImportPolicy.DotNet);

        smolt.Run(
            """
            print(host.kind.name)
            print(host.method.name)
            print(host.kinds[0].name)
            """
        );

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("File\nExists\nFile\n", output.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void A_reflection_global_is_refused_when_it_is_set()
    {
        SmoltLang smolt = new(output, errors);

        ArgumentException refused = Assert.Throws<ArgumentException>(() =>
            smolt.SetGlobal("kind", typeof(File))
        );

        Assert.Contains("A script can't be given a System.Type", refused.Message);
    }

    [Fact]
    public void A_reflection_global_is_allowed_under_dotnet()
    {
        SmoltLang smolt = new(output, errors) { Imports = ImportPolicy.DotNet };

        smolt.SetGlobal("kind", typeof(File));
        smolt.Run("print(kind.name)");

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("File\n", output.ToString().Replace("\r\n", "\n"));
    }

    [Theory]
    [InlineData(typeof(Type))]
    [InlineData(typeof(Assembly))]
    [InlineData(typeof(MethodInfo))]
    [InlineData(typeof(System.Reflection.Emit.AssemblyBuilder))]
    [InlineData(typeof(System.Runtime.Loader.AssemblyLoadContext))]
    [InlineData(typeof(AppDomain))]
    public void A_reflection_type_is_refused_by_add_type(Type type)
    {
        SmoltLang smolt = new(output, errors);

        ArgumentException refused = Assert.Throws<ArgumentException>(() =>
            smolt.AddType(type, "Reflected")
        );

        Assert.Contains("it would reach .NET reflection", refused.Message);
    }

    [Fact]
    public void Add_type_allows_a_reflection_type_under_dotnet()
    {
        SmoltLang smolt = new(output, errors) { Imports = ImportPolicy.DotNet };

        smolt.AddType(typeof(Type), "Kind");
    }

    [Fact]
    public void A_module_made_from_a_reflection_object_is_refused()
    {
        SmoltLang smolt = new(output, errors);

        Assert.Throws<ArgumentException>(() => smolt.AddModule(typeof(File).Assembly, "lib"));
    }

    [Fact]
    public void A_reflection_argument_to_a_script_function_is_refused()
    {
        SmoltLang smolt = new(output, errors);
        smolt.Run("fun name(k) { return k.name }");

        ScriptException refused = Assert.Throws<ScriptException>(() =>
            smolt.Call("name", typeof(File))
        );

        Assert.Contains("A script can't be given a System.Type", refused.Message);
    }

    [Fact]
    public void A_reflection_argument_is_allowed_under_dotnet()
    {
        SmoltLang smolt = new(output, errors) { Imports = ImportPolicy.DotNet };
        smolt.Run("fun name(k) { return k.name }");

        Assert.Equal("File", smolt.Call("name", typeof(File)));
    }

    [Fact]
    public void A_delegate_is_a_function_and_hides_its_target()
    {
        SmoltLang smolt = Create();

        smolt.Run(
            """
            print(host.twice(4))
            print(host.makers[0]())
            print(type(host.twice))
            """
        );

        Assert.Empty(smolt.Diagnostics);
        Assert.Equal("8\n7\nfunction\n", output.ToString().Replace("\r\n", "\n"));
        Assert.NotEmpty(Failure("host.twice.target"));
        Assert.DoesNotContain("reflection", Failure("print(host.twice.method)"));
    }

    [Fact]
    public void A_trusted_script_running_doesnt_let_an_untrusted_one_be_given_reflection()
    {
        Host host = new();
        StringWriter trustedOutput = new(),
            untrustedOutput = new();
        SmoltLang untrusted = new(untrustedOutput, untrustedOutput);
        untrusted.UseBuiltins(Builtins.Safe);
        untrusted.SetGlobal("host", host);
        untrusted.Run("host.keep(k => print(k))");
        Assert.Empty(untrusted.Diagnostics);
        SmoltLang trusted = new(trustedOutput, trustedOutput) { Imports = ImportPolicy.DotNet };
        trusted.SetGlobal("host", host);

        trusted.Run("host.raise()");

        Assert.Contains(
            "A script can't be given a System.Type",
            Assert.Single(trusted.Diagnostics).Message
        );
        Assert.Equal("", untrustedOutput.ToString());
    }

    [Fact]
    public void A_refused_handler_argument_raised_off_the_script_goes_to_handler_failed()
    {
        Host host = new();
        SmoltLang smolt = new(output, errors);
        smolt.SetGlobal("host", host);
        smolt.Run("host.keep(k => print(k))");
        List<ScriptException> failures = [];
        smolt.HandlerFailed += (_, e) => failures.Add(e.Error);

        host.Raise();

        Assert.Contains("A script can't be given a System.Type", Assert.Single(failures).Message);
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void A_refused_handler_argument_raised_off_the_script_throws_a_script_exception()
    {
        Host host = new();
        SmoltLang smolt = new(output, errors);
        smolt.SetGlobal("host", host);
        smolt.Run("host.keep(k => print(k))");

        ScriptException refused = Assert.Throws<ScriptException>(host.Raise);

        Assert.Contains("A script can't be given a System.Type", refused.Message);
    }
}
