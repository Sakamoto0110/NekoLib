# NekoLib.Pipes for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Pipes target in the HTML reference

NekoLib.Pipes connects cooperative processes on one Windows machine over named pipes. It offers framed JSON request/response RPC and an optional bounded, best-effort event stream on a sibling `<name>.events` endpoint. It carries the Watchdog control channel and can be used on its own. It has no NekoLib project dependency.

## Serve and call one operation

<!-- targets: net481 -->
This console example uses top-level statements. For .NET Framework 4.8.1, set `<LangVersion>9.0</LangVersion>` or later in the project file.
<!-- /targets -->

```csharp
using System;
using System.Threading.Tasks;
using NekoLib.Pipes;

string pipeName = "nekolib-demo-" + Guid.NewGuid().ToString("N");
using var server = new PipeServer(new PipeServerOptions
{
    PipeName = pipeName,
    AccessPolicy = PipeAccessPolicy.CurrentUserOnly
});
server.Map("ping", (request, cancellationToken) =>
    Task.FromResult(new PipeMessage { Ok = true }));

server.Start();
try
{
    var client = new PipeClient(new PipeClientOptions { PipeName = pipeName });
    var response = await client.SendAsync("ping");
    Console.WriteLine(response.Ok); // True
}
finally
{
    await server.ShutdownAsync();
}
```

Each `SendAsync` opens and closes its own connection, so the client needs no disposal. Pipes is not an authorization boundary: `CurrentUserOnly` is opt-in and does not defend against a hostile process running as the same user. If a reply times out, the server may already have performed the operation. Before retrying a command with side effects, check its outcome or make the request safe to repeat.

An early 2.0.0 candidate exceeded a three-second local echo deadline. The echo passed on the published build. [Qualification details](../../../release-notes-2.0.0.md#a-local-pipes-echo-exceeded-the-consumers-reply-deadline).

## Read next

- [Pipes technical reference](../../../modules/Pipes/REFERENCE.md)
- [PipeServer](xref:NekoLib.Pipes.PipeServer) and [PipeServerOptions](xref:NekoLib.Pipes.PipeServerOptions)
- [PipeClient](xref:NekoLib.Pipes.PipeClient)
- [PipeEventHub](xref:NekoLib.Pipes.PipeEventHub) and [PipeEventClient](xref:NekoLib.Pipes.PipeEventClient)
