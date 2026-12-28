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

## Choose MCP packages

The 3.1.0 release candidate is in preparation. Use the exact version from the
candidate feed in every NekoLib package reference, including any prerelease
suffix. The published 3.0.0 family contains only the base MCP package and
provides the STDIO API shown below.

| Package | Target | When to reference it |
| --- | --- | --- |
| `NekoLib.Mcp` | `net481` or `net9.0` | STDIO clients and servers. The 3.1.0 candidate adds the [shared executor](REFERENCE.md#shared-registration-and-execution) and the Streamable HTTP client. |
| `NekoLib.Mcp.AspNetCore` | `net10.0` | An application serving [authenticated Streamable HTTP](HTTP.md). The package brings in the matching MCP runtime. |
| `NekoLib.Mcp.Generators` | `netstandard2.0` analyzer | A C# project that declares tools and uses the [per-assembly catalog](GENERATOR.md). Reference it with `PrivateAssets="all"`. |

Use your approved third-party NuGet sources and configure the candidate feed
before restoring the 3.1.0 packages. Match the runtime package version across
the client, server and any library that shares tool contracts.

## STDIO quickstart

Install `NekoLib.Mcp` in both projects. For the published example, use
`dotnet add package NekoLib.Mcp --version 3.0.0`. Share the tool contract and
JSON object types between the applications.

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
