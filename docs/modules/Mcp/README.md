# NekoLib.Mcp

**Document ID:** MCP-INTRODUCTION

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** concise consumer introduction to the NekoLib.Mcp boundary

**Surface:** introduction

**Boundary:** mcp

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

For the local pilot, see the [shared executor](REFERENCE.md#shared-registration-and-execution-local-pilot),
[per-assembly tool catalog](GENERATOR.md) and [authenticated HTTP adapter](HTTP.md).
The example below uses the published STDIO API.

Install `NekoLib.Mcp` version `3.0.0` in the client and server. Share the tool contract
and JSON object types between both applications. The package targets `net481`
and `net9.0`.

```csharp
using NekoLib.Mcp;

public sealed class CountRequest { public int Count { get; set; } }
public sealed class CountReply { public int Accepted { get; set; } }

public static class Tools
{
    public static readonly McpTool<CountRequest, CountReply> Preview = new("preview");
}
```

Start the server in a dedicated process. Reserve stdout for protocol traffic.

```csharp
await new McpStdioServer("Example", "1.0")
    .AddTool(Tools.Preview, (request, token) =>
        Task.FromResult(new CountReply { Accepted = request.Count }), TimeSpan.FromSeconds(2))
    .RunAsync(cancellationToken);
```

The client owns the child process, its redirected streams and shutdown.
Use a cancellation token with a finite deadline for connection and calls.

```csharp
await using var client = await McpStdioClient.ConnectAsync(
    child.StandardInput.BaseStream, child.StandardOutput.BaseStream,
    cancellationToken: cancellationToken);
var result = await client.CallAsync(Tools.Preview,
    new CountRequest { Count = 7 }, cancellationToken);
```

The [package consumer](../../../runtime_tests/Mcp/PackageSmoke/Program.cs)
shows bounded cleanup and a new connection. To discover tools from marked
methods or to add per-endpoint observation, see the
[technical reference](REFERENCE.md).
