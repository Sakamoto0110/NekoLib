using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NekoLib.Mcp.Generators;

const string header = """
    #nullable enable
    extern alias Plugin;
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using NekoLib.Mcp;
    using Command = NekoLib.Mcp.McpToolAttribute;
    namespace Sample;
    internal class Request { }
    internal class Reply { }
    internal class Box<T> { }
    internal class OtherAttribute : Attribute { }

    """;
const string valid = """
    internal static class @class
    {
        internal static class Tools
        {
            static Tools() => throw new Exception("Must never run in the compiler.");
            [Command("keyword")] public static Task<Reply?> @event(Request? r, CancellationToken t) => throw new Exception("A");
            [McpTool] public static Task<Reply> Find(Request r, CancellationToken t) => throw null!;
            [McpTool("other")] public static Task<Reply> Find(Box<Request> r, CancellationToken t) => throw null!;
            [Other] public static Task<Reply> Ignore(Request r, CancellationToken t) => throw null!;
        }
    }
    """;
const string partial = """
    internal partial class Service
    {
        [McpTool] public partial Task<Reply> Run(Request r, CancellationToken t);
    }
    internal partial class Service
    {
        public partial Task<Reply> Run(Request r, CancellationToken t) => throw null!;
    }
    """;
const string invalid = """
    internal abstract class Invalid
    {
        [McpTool] private Task<Reply> Hidden(Request r, CancellationToken t) => throw null!;
        [McpTool] public abstract Task<Reply> Abstract(Request r, CancellationToken t);
        [McpTool] public Task<Reply> Open<T>(Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<Reply> ByRef(ref Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<Reply> VarArgs(Request r, CancellationToken t, __arglist) => throw null!;
        [McpTool] public Task<Reply> NoToken(Request r) => throw null!;
        [McpTool] public Task<Reply> WrongToken(Request r, Fake.CancellationToken t) => throw null!;
        [McpTool] public ValueTask<Reply> Value(Request r, CancellationToken t) => throw null!;
        [McpTool] public Fake.Task<Reply> WrongTask(Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<int> Number(Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<Reply> Text(string r, CancellationToken t) => throw null!;
        [McpTool] public Task<Reply[]> Array(Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<Reply> Delegate(Action r, CancellationToken t) => throw null!;
        [McpTool] public Task<Task<Reply>> NestedTask(Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<Invalid> AbstractDto(Request r, CancellationToken t) => throw null!;
        [McpTool] public Task<Reply> InterfaceDto(IDisposable r, CancellationToken t) => throw null!;
        [Fake.McpTool] public void Decoy() { }
        [McpTool] public Task<Box<Plugin::External.Dto>> AliasOnly(Request r, CancellationToken t) => throw null!;
    }
    internal static class Fake
    {
        public class Task<T> { }
        public struct CancellationToken { }
        public class McpToolAttribute : Attribute { }
    }
    internal class Generic<T>
    {
        public class Nested
        {
            [McpTool] public Task<Reply> OpenType(Request r, CancellationToken t) => throw null!;
        }
    }
    internal class Container
    {
        private class HiddenType
        {
            internal class Nested
            {
                [McpTool] public Task<Reply> PrivateOwner(Request r, CancellationToken t) => throw null!;
            }
        }
    }
    file class Local
    {
        [McpTool] public Task<Reply> FileOwner(Request r, CancellationToken t) => throw null!;
    }
    """;
const string collisions = """
    internal static class More
    {
        [McpTool("Find")] public static Task<Reply> Same(Request r, CancellationToken t) => throw null!;
        [McpTool("find")] public static Task<Reply> DifferentCase(Request r, CancellationToken t) => throw null!;
    }
    """;

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();
var plugin = CSharpCompilation.Create("PluginAssembly",
    [CSharpSyntaxTree.ParseText("namespace External { public class Dto { } }")], references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var compilation = CSharpCompilation.Create("Consumer", references: references,
    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
    .AddReferences(plugin.ToMetadataReference(aliases: ["Plugin"]));
GeneratorDriver driver = CSharpGeneratorDriver.Create(
    [new ToolCatalogGenerator().AsSourceGenerator()],
    driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

string Run(string source, bool cached = false, bool namesCached = false, string errors = "", string hidden = "", string duplicate = "")
{
    var tree = CSharpSyntaxTree.ParseText(header + source, path: "Consumer.cs");
    driver = driver.RunGeneratorsAndUpdateCompilation(compilation.AddSyntaxTrees(tree), out var updated, out var diagnostics);
    var compilerErrors = updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    Check(compilerErrors.Length == 0, string.Join(Environment.NewLine, compilerErrors.Select(d => d.ToString())));
    var expected = Expected("NEKOMCP001", DiagnosticSeverity.Error, errors)
        .Concat(Expected("NEKOMCP002", DiagnosticSeverity.Warning, hidden))
        .Concat(Expected("NEKOMCP003", DiagnosticSeverity.Warning, duplicate)).Order().ToArray();
    var actual = diagnostics.Select(d => (d.Id, d.Severity, d.Location.SourceTree == tree
        ? tree.GetText().ToString(d.Location.SourceSpan) : d.ToString())).Order().ToArray();
    Check(actual.SequenceEqual(expected),
        $"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}].");

    var result = driver.GetRunResult().Results.Single();
    if (cached)
        CheckCached("McpToolCatalog");
    if (namesCached)
        CheckCached("McpToolCollisions");

    void CheckCached(string step)
    {
        var reason = result.TrackedSteps[step].Single().Outputs.Single().Reason;
        Check(reason == IncrementalStepRunReason.Cached, $"Unexpected recomputation of {step} ({reason}).");
    }
    return result.GeneratedSources.Single(s => s.HintName == "AppTools.g.cs").SourceText.ToString();

    static IEnumerable<(string, DiagnosticSeverity, string)> Expected(string id, DiagnosticSeverity severity, string names) =>
        names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => (id, severity, name));
}

var first = Run(valid + partial);
Check(first.Split("tools.Include<").Length == 5 &&
      first.Contains("""typeof(global::Sample.@class.Tools), "event")""") &&
      first.Contains("Include<global::Sample.Box<global::Sample.Request>, global::Sample.Reply>") &&
      first.Contains("""typeof(global::Sample.Service), "Run")"""), "Expected exact overloads, partial and escaped identifiers.");
Check(first == Run(valid.Replace("\"A\"", "\"edited\"") + partial, cached: true), "Body edit changed the catalog.");
Check(first == Run(valid.Replace("keyword", "renamed") + partial, cached: true), "Wire metadata leaked into output.");
Check(first == Run(valid.Replace("keyword", "Find") + partial, cached: true, duplicate: "@event Find"),
    "A name-only collision changed the catalog.");
// Roslyn tracks the warning branch when it emits diagnostics.
Check(first == Run(valid.Replace("keyword", "Find").Replace("\"A\"", "\"edited\"") + partial,
    cached: true, namesCached: true, duplicate: "@event Find"), "A body edit changed collision detection.");
Check(first == Run(partial + valid), "Declaration order changed output.");
Check(first == Run(valid + partial + invalid,
    errors: "Hidden Abstract Open ByRef VarArgs NoToken WrongToken Value WrongTask Number Text Array Delegate NestedTask AbstractDto InterfaceDto OpenType",
    hidden: "PrivateOwner FileOwner AliasOnly"), "Unsupported methods were included.");
var added = Run(valid + partial + collisions, duplicate: "Same Find");
Check(added.Split("tools.Include<").Length == 7, "A renameable collision dropped a method.");
Check(Run(valid.Replace("Box<Request>", "Box<Reply>") + partial).Contains("Include<global::Sample.Box<global::Sample.Reply>,"),
    "A signature edit left the old request type in the catalog.");
Check(Run(valid + partial) == first, "Removal left a stale registration.");
Check(!Run("").Contains("tools.Include<"), "Empty catalog retained methods.");
Console.WriteLine("PASS Roslyn diagnostics, exact symbols, overloads, deterministic output, cached edits, addition and removal");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
