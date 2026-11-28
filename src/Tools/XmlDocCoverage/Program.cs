using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

try
{
    var root = args[0];
    using var manifest = JsonDocument.Parse(File.ReadAllText(args[1]));
    var properties = manifest.RootElement.GetProperty("Properties");
    string Property(string name) => properties.GetProperty(name).GetString()!;
    var items = manifest.RootElement.GetProperty("Items");
    IEnumerable<string> Paths(string name) => items.GetProperty(name).EnumerateArray()
        .Select(item => item.GetProperty("FullPath").GetString()!);

    var kinds = args[2].Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
    bool publicOnly = args[3] == "public";
    if (string.IsNullOrWhiteSpace(Property("DocumentationFile")))
        throw new InvalidDataException("XML documentation output is disabled for this target.");
    string projectDirectory = Property("MSBuildProjectDirectory");
    string intermediate = Path.GetFullPath(Property("IntermediateOutputPath"), projectDirectory);
    string assembly = Property("AssemblyName");
    string xmlPath = Path.Combine(Path.GetDirectoryName(Property("TargetPath"))!,
        Path.GetFileName(Property("DocumentationFile")));
    var document = XDocument.Load(xmlPath);
    if (document.Root?.Element("assembly")?.Element("name")?.Value != assembly ||
        document.Root.Element("members") is not XElement members)
        throw new InvalidDataException($"Invalid XML documentation for {assembly}: {xmlPath}");
    var entries = members.Elements("member").ToLookup(member => (string?)member.Attribute("name"));

    if (!LanguageVersionFacts.TryParse(Property("LangVersion"), out var language))
        throw new InvalidDataException($"Unsupported C# language version: {Property("LangVersion")}");
    var parseOptions = new CSharpParseOptions(language, DocumentationMode.Parse,
        preprocessorSymbols: Property("DefineConstants").Split([';', ','],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    var trees = Paths("Compile").Select(path =>
    {
        using var stream = File.OpenRead(path);
        return CSharpSyntaxTree.ParseText(SourceText.From(stream), parseOptions, path);
    });
    var compilation = CSharpCompilation.Create(assembly, trees,
        Paths("ReferencePath").Select(path => MetadataReference.CreateFromFile(path)),
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

    var seen = new HashSet<string>(StringComparer.Ordinal);
    var missing = new List<Gap>();
    void Inspect(ISymbol symbol)
    {
        if (symbol is INamespaceSymbol ns)
        {
            foreach (var child in ns.GetMembers())
                Inspect(child);
            return;
        }

        if (symbol.IsImplicitlyDeclared || (publicOnly && !IsApi(symbol)))
            return;
        if (symbol is INamedTypeSymbol type)
        {
            foreach (var member in type.GetMembers())
                Inspect(member);
        }
        string? kind = symbol switch
        {
            INamedTypeSymbol => "Type",
            IMethodSymbol { AssociatedSymbol: null } => "Method",
            IPropertySymbol => "Property",
            IEventSymbol => "Event",
            IFieldSymbol => "Field",
            _ => null
        };
        if (kind is null || (!kinds.Contains("All") && !kinds.Contains(kind)))
            return;
        var location = symbol.Locations.Where(loc => loc.IsInSource &&
                !IsUnder(loc.SourceTree!.FilePath, intermediate))
            .OrderBy(loc => loc.SourceTree!.FilePath, StringComparer.Ordinal)
            .ThenBy(loc => loc.SourceSpan.Start).FirstOrDefault();
        if (location is null || symbol.GetDocumentationCommentId() is not string id || !seen.Add(id))
            return;
        if (!entries[id].Any(HasContent))
        {
            var file = Path.GetRelativePath(root, location.SourceTree!.FilePath).Replace('\\', '/');
            missing.Add(new Gap(kind, id, file, location.GetLineSpan().StartLinePosition.Line + 1,
                entries.Contains(id) ? "empty" : "missing"));
        }
    }

    Inspect(compilation.Assembly.GlobalNamespace);
    Console.WriteLine(JsonSerializer.Serialize(new { @checked = seen.Count, missing = missing.OrderBy(gap => gap.Id, StringComparer.Ordinal) },
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

static bool IsUnder(string path, string directory)
{
    string relative = Path.GetRelativePath(directory, path);
    return !Path.IsPathRooted(relative) && relative != ".." &&
        !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}

static bool IsApi(ISymbol symbol)
{
    if (symbol.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)
        return true;
    // An explicit implementation can be called through a visible interface.
    return symbol switch
    {
        IMethodSymbol method => method.ExplicitInterfaceImplementations.Any(IsVisibleMember),
        IPropertySymbol property => property.ExplicitInterfaceImplementations.Any(IsVisibleMember),
        IEventSymbol ev => ev.ExplicitInterfaceImplementations.Any(IsVisibleMember),
        _ => false
    };
}

static bool IsVisibleMember(ISymbol? symbol)
{
    for (; symbol is not null && symbol is not INamespaceSymbol; symbol = symbol.ContainingSymbol)
        if (symbol.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
            return false;
    return true;
}

static bool HasContent(XElement member) =>
    member.DescendantNodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
    member.Descendants().Any(element => element.Name.LocalName switch
    {
        "inheritdoc" => true,
        "see" or "seealso" => new[] { "cref", "href", "langword" }.Any(name => !string.IsNullOrWhiteSpace((string?)element.Attribute(name))),
        "paramref" or "typeparamref" => !string.IsNullOrWhiteSpace((string?)element.Attribute("name")),
        _ => false
    });

internal sealed record Gap(string Kind, string Id, string File, int Line, string Reason);
