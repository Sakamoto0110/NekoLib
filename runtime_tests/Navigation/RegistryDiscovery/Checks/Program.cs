using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NekoLib.Navigation.Generators;

const string sample = """
    using NekoLib.Navigation.Contracts.Pages;
    using NekoLib.Navigation.Generated;
    namespace Sample;
    abstract class Base : IPageView
    {
        public object NativeView => this;
        public string Name => "example";
        public bool IsDisposed => false;
        public void Dispose() { }
    }
    sealed partial class Order : Base { }
    sealed partial class Order : System.IDisposable { }
    class Container
    {
        internal class Nested : Base { }
        private partial class Hidden { }
        private partial class Hidden : Base { }
        private partial class Hidden : System.IDisposable { }
        [ExcludeFromNavigationCatalog] private class Ignored : Base { }
    }
    sealed class Open<T> : Base { }
    file sealed class Local : Base { }
    """;

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(file => MetadataReference.CreateFromFile(file));
var compilation = CSharpCompilation.Create("Example", references: references,
    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
GeneratorDriver driver = CSharpGeneratorDriver.Create(
    new[] { new PageCatalogGenerator().AsSourceGenerator() },
    driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

string Run(string source, bool unchanged)
{
    var tree = CSharpSyntaxTree.ParseText(source, path: "Example.cs");
    driver = driver.RunGeneratorsAndUpdateCompilation(compilation.AddSyntaxTrees(tree), out var updated, out var diagnostics);
    var errors = updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0) throw new Exception(string.Join(Environment.NewLine, errors.Select(e => e.ToString())));

    var unsupported = diagnostics.Select(d =>
    {
        if (d.Id != "NEKONAV001" || d.Severity != DiagnosticSeverity.Warning || d.Location.SourceTree != tree)
            throw new Exception(d.ToString());
        return source.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length);
    }).OrderBy(n => n, StringComparer.Ordinal);
    if (!unsupported.SequenceEqual(new[] { "Hidden", "Local", "Open" }))
        throw new Exception("Expected exactly the private, file-local, and open generic diagnostics.");

    var result = driver.GetRunResult().Results.Single();
    var reason = result.TrackedSteps["NavigationCatalog"].Single().Outputs.Single().Reason;
    if (unchanged && reason != IncrementalStepRunReason.Cached && reason != IncrementalStepRunReason.Unchanged)
        throw new Exception("Method body edit invalidated catalog: " + reason);
    Console.WriteLine("Catalog step " + reason);
    return result.GeneratedSources.Single(s => s.HintName == "AppPages.g.cs").SourceText.ToString();
}

var first = Run(sample, false);
if (!first.Contains("Register<global::Sample.Container.Nested>") ||
    !first.Contains("Register<global::Sample.Order>") ||
    first.Split("pages.Register<").Length != 3)
    throw new Exception("Partial or nested discovery mismatch.");
if (Run(sample.Replace("example", "new display name"), true) != first)
    throw new Exception("Output changed after an unrelated edit.");
const string mask = """

    class Added : Base, IGlobalLoadingMask
    {
        public System.Threading.Tasks.Task OnOverlayOpenedAsync(object payload)
            => System.Threading.Tasks.Task.CompletedTask;
        public System.Threading.Tasks.Task OnOverlayClosingAsync()
            => System.Threading.Tasks.Task.CompletedTask;
    }
    """;
if (!Run(sample + mask, false).Contains("Register<global::Sample.Added>"))
    throw new Exception("The new global mask was not discovered as a page type.");
if (Run(sample, false) != first) throw new Exception("Removal left stale output.");
Console.WriteLine("PASS deterministic discovery, diagnostics, exclusion, partial, edit, add and removal");
