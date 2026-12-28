# NekoLib.Mcp

**Document ID:** MCP-REFERENCE

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** typed tools, standard streams, deadlines, reconnect and optional request observation

**Surface:** technical-reference

**Boundary:** mcp

**Authority role:** normative

**Mutation:** authored

**Indexing:** include

`NekoLib.Mcp` targets `net481` and `net9.0` with
`ModelContextProtocol.Core` pinned to `[2.4.1]`. It is the only NekoLib
package required for both STDIO endpoints. The published 3.0.0 package
provides the STDIO contracts below. The 3.1.0 release candidate adds shared
execution and Streamable HTTP. See the [package selection](README.md#choose-mcp-packages)
for the optional server and analyzer.

## Contracts and lifecycle

`McpTool<TRequest,TReply>` shares a wire name and two JSON object types.
The client sends one argument named `request`. The SDK builds the schema
from the registered method. Replies use structured content and the SDK's
default JSON options. Use serializable DTOs. The consumer validates inputs,
controls tool permissions and chooses a trusted peer.

Configure `McpStdioServer` on one thread before calling `RunAsync` once.
Each tool has its own execution slot. Waiting observes caller cancellation.
After acquiring the slot the handler receives a linked cancellation token
and a positive execution timeout of 1 to 2,147,483,647 milliseconds. The
deadline is cooperative. A handler that ignores cancellation can retain
its slot until it returns. Shutdown follows EOF or server cancellation.

`McpStdioClient.ConnectAsync` starts a single session over writable server
stdin and readable server stdout. `ListToolsAsync` returns names. A tool
error or missing structured response raises `McpException`. Invalid JSON
and transport exceptions can propagate. Never infer that an interrupted
operation had no effect. There is no automatic replay.

The caller launches and supervises the child, drains any redirected
stderr, closes input on completion, disposes the session and streams and
checks process exit. Reconnect by opening a new session with fresh streams
and rediscovering tools. No process-wide session or discovery cache exists.

## Attribute-based tool discovery

Queue assemblies before `RunAsync` using `RegisterToolsFromAssembly(assembly)`
or `RegisterToolsFromAssembly<TMarker>()`. The generic overload scans the
marker type's assembly. Discovery considers declared methods marked with
`[McpTool]`. A discovered method is public, has a closed signature, takes a
request DTO followed by a `CancellationToken`, and returns `Task<TReply>`.
Requests and replies use serializable reference-type DTOs.

```csharp
public sealed class ProductService
{
    [McpTool("get_product")]
    [McpDescription("Find a synthetic product.")]
    [McpTimeout(5000)]
    public Task<ProductReply> GetProductAsync(ProductRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Task.FromResult(new ProductReply { Id = request.Id });
    }
}
```

```csharp
await new McpStdioServer("Products", "1.0")
    .RegisterToolsFromAssembly<ProductService>()
    .ConfigureTools(tools =>
        tools.Tool<ProductService>(nameof(ProductService.GetProductAsync))
            .WithTimeout(TimeSpan.FromSeconds(2)))
    .RunAsync(cancellationToken);
```

Each metadata property starts from its default, then takes an attribute value
and finally a fluent override where supplied. Defaults are the CLR method
name, an unspecified description, and a 30-second execution budget.
`McpDescription` is the discovery description attribute. Use
`Tool(MethodInfo)` to select a particular marked overload, and
`WithDescription(null)` to clear an attributed description.

Static methods need no target. For instance methods the server uses a public
parameterless constructor and reuses one target per declaring type.
`ConfigureTools(tools => tools.UseInstance(productService))` supplies a
consumer-owned target for that declaring type.

Registrations from multiple scans and `AddTool` compose at startup. A
method found by overlapping scans appears once. Final wire names must be
unique across distinct methods and manual registrations. Discovery, signature
validation, and instance binding finish before stdio opens. The registry is
fixed for that server run. Both registration paths share the typed execution
slot, cancellation, deadlines, and observation.

## Shared registration and execution

In the 3.1.0 candidate, use [AppTools.Register](GENERATOR.md) for compile-time discovery and
[Streamable HTTP](HTTP.md) for authenticated clients. See the
[combined package example](../../../runtime_tests/Mcp/TransportComposition/README.md)
for one registry shared between transports.

The runtime requires System.Text.Json 10.0.16 or a compatible later version.
Update the package in both applications and deploy each complete publish
directory. For SDK-style net481 desktop executables with default settings,
MSBuild generates the matching `.exe.config` during publish and preserves
the source `App.config`. The
[upgrade verification](../../../runtime_tests/Mcp/PackageUpgrade/README.md)
documents incremental publish and a separate binary-staging test pilot. For
application deployment, publish from the project's NuGet references.

A disposed client rejects new calls and tool listings with `ObjectDisposedException`.
Concurrent disposal requests share the same completion.

A reflected inherited method and its declaration share one configuration.
The registry checks that each required service has a supplied instance or a
usable public parameterless constructor before it invokes any constructor.

Existing 3.0 servers can still configure tools directly. To share a service
and its per-tool execution slots across endpoints, configure one
`McpToolRegistry` and pass the result of `Build()` to each endpoint.

```csharp
var executor = new McpToolRegistry()
    .RegisterToolsFromAssembly<ProductService>()
    .ConfigureTools(tools => tools.UseInstance(productService))
    .Build();

var stdio = new McpStdioServer("Products", "1.0").UseExecutor(executor);
```

Configure and build on one thread. A successful build binds targets and
freezes registration, including captured configurators and metadata builders.
A validation failure allows correction and another build. The registry
validates discovery and binding before any transport opens. Each endpoint
creates its own SDK wrappers and observer before it starts. Use either
`UseExecutor` or the server's registration methods, never both.

Each tool has one execution slot per executor. The slot covers the handler
until it returns, including after cancellation. Queue order is unspecified.
Different tools can run concurrently, including methods on the same object.
Separate builds have independent slots. Passing the same service object to
two builds does not synchronize access to it. Consumers retain ownership
of supplied services and must keep them alive through all outstanding calls.
Do not store caller identity or request-specific state on shared services.

An assembly catalog can call
`tools.Include<ProductRequest, ProductReply>(typeof(ProductService), nameof(ProductService.GetProductAsync))`
to select an exact marked method without enumerating the assembly. The
configurator combines these entries with explicit scans by method identity.
Metadata overrides alone do not include methods. All paths share signature
and final wire-name validation. Explicit inclusion still resolves a method
at runtime and does not imply trimming support. Discovery grants no access.

## Opt-in observation

Supply an `Action<McpObservation>` per endpoint. Both observers run inline,
may be called concurrently and should return promptly. Observer exceptions
are isolated. A client observer enables a fresh GUID in
`org.nekolib/correlation` request metadata. A server observer accepts only a
valid N-format GUID, otherwise the ID is absent. The identifier is correlation
data and confers no authority. Events carry a stage, optional ID and optional
duration without payloads, replies or exception messages.

Both endpoints observe `transport_open` and `transport_closed` in their own
sessions. Client request stages include `request_sent`, `reply_received`, `caller_cancelled`,
`transport_lost_unknown_cause` and `request_failed`. Server stages include
`queued`, `queue_cancelled`, `execution_started`, `execution_completed`,
`execution_cancelled`, `tool_timeout` and `execution_failed`. The duration
at execution start measures queue time. Terminal server execution stages
measure handler time. Timings are local to the endpoint.

The [validation record](VALIDATIONS.md) identifies the local package versions
and runs. The package consumers exercise synthetic stdio tools with matching
runtime targets. The [Bridge lab](../../../runtime_tests/Mcp/BridgeQualification/README.md)
exercises a separate synthetic transport recovery scenario.
