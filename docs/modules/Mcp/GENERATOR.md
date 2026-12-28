# Generating an MCP tool catalog

**Document ID:** MCP-GENERATOR-GUIDE

**Schema version:** 1

**Kind:** guide

**Lifecycle:** current

**Subject:** Build-time discovery and explicit registration of MCP tools in C# assemblies

**Surface:** guide

**Boundary:** mcp

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

## Install the analyzer

The analyzer joins the coordinated 3.1.0 release candidate. Use a C# compiler
with Roslyn 4.12 or later. In each project that declares tools, reference the
analyzer directly. Set `CandidateVersion` to the exact package version in
the configured candidate feed. The matching runtime supplies
`McpToolConfigurator.Include<TRequest, TReply>`, which was introduced after
3.0.0.

```xml
<ItemGroup>
  <PackageReference Include="NekoLib.Mcp" Version="[$(CandidateVersion)]" />
  <PackageReference Include="NekoLib.Mcp.Generators"
                    Version="[$(CandidateVersion)]" PrivateAssets="all" />
</ItemGroup>
```

The analyzer targets `netstandard2.0` and runs during compilation. The
application deploys its normal MCP runtime on `net481` or `net9.0`. Neither
the generator DLL nor Roslyn needs to ship with the application.

## Register tools at startup

For the [product service example](REFERENCE.md#attribute-based-tool-discovery),
use the assembly's generated `AppTools.Register` method in the bootstrap.

```csharp
using NekoLib.Mcp;
using NekoLib.Mcp.Generated;

var executor = new McpToolRegistry()
    .ConfigureTools(AppTools.Register)
    .ConfigureTools(tools =>
    {
        tools.UseInstance(productService);
        tools.Tool<ProductService>(nameof(ProductService.GetProductAsync))
            .WithTimeout(TimeSpan.FromSeconds(2));
    })
    .Build();

await new McpStdioServer("Products", "1.0")
    .UseExecutor(executor)
    .RunAsync(cancellationToken);
```

A standalone server can instead call `ConfigureTools(AppTools.Register)`
directly on `McpStdioServer`. Choose one registration path per server.
The analyzer never starts a server or registers tools automatically.
Discovery grants no permissions.

The generated method contributes only exact CLR identities. For example,
the product registration is equivalent to the following statement.

```csharp
tools.Include<ProductRequest, ProductReply>(typeof(ProductService), "GetProductAsync");
```

This avoids an assembly-wide scan. The runtime still resolves the marked
method, validates its signature, reads attributes and binds the handler.
No trimming or AOT guarantee follows from using this catalog.

Only methods declared in source with `[McpTool]` participate. The generator
skips unmarked public helpers. Static methods need no instance. The runtime
reuses one target per declaring type within a build, supplied through
`UseInstance` or a public parameterless constructor.
The compiler never instantiates a service. Without a reference to the MCP runtime,
the generator emits no catalog.

## Combine assemblies and overrides

Each catalog is internal to the declaring assembly. A library can expose a
small public forwarding method, keeping its service types internal.

```csharp
public static class LibraryTools
{
    public static void Register(NekoLib.Mcp.McpToolConfigurator tools) =>
        NekoLib.Mcp.Generated.AppTools.Register(tools);
}
```

The host can then compose catalogs, explicitly scanned plugins and manual
tools in the same registry.

```csharp
registry.ConfigureTools(AppTools.Register)
    .ConfigureTools(LibraryTools.Register)
    .RegisterToolsFromAssembly(pluginAssembly)
    .AddTool(manualTool, manualHandler, TimeSpan.FromSeconds(5));
```

A host that only forwards library catalogs can omit its own analyzer and
the local `AppTools.Register` call. Explicit scans can also cover tools from
dynamic assemblies or other generators. Repeated discovery of the same
method is safe. `AddTool` is a separate registration with its own name.

Each property starts from its default, then takes its MCP attribute and
finally any explicit override. For example, changing only the timeout
preserves the declared name and `[McpDescription]`. The standard component
`[Description]` has no effect. Use `WithDescription(null)` to clear a
description. These rules hold even when the bootstrap runs before the
catalog. An override alone never registers a tool.

Select an overloaded method by its parameter types when applying an override.

```csharp
var method = typeof(ProductService).GetMethod("Get",
    new[] { typeof(ProductRequest), typeof(CancellationToken) })!;
registry.ConfigureTools(tools => tools.Tool(method).WithName("get_product"));
```

## Compiler diagnostics

| ID | Severity | Action |
| --- | --- | --- |
| NEKOMCP001 | Error | Use a public, non-abstract, closed method with two by-value parameters `(TRequest, CancellationToken)` returning `Task<TReply>`. Use concrete reference-type DTOs. Open generic owners and methods are unsupported. |
| NEKOMCP002 | Warning | A type is private, file-local or otherwise inaccessible from the catalog, including DTOs available only through `extern alias` or types whose global names are ambiguous or shadowed. Make it accessible or use reflection for that assembly. The affected method is omitted. |
| NEKOMCP003 | Warning | Distinct methods in this assembly share an initial wire name. Both remain in the catalog. Set unique names with `[McpTool]` or a bootstrap override. |

The runtime checks final names with ordinal comparison across all sources
before opening the transport. It also checks timeouts and resolves instance
requirements. See the [automated package checks](../../../runtime_tests/Mcp/GeneratorDiscovery/README.md)
for runnable examples of overloaded, static and instance tools.
