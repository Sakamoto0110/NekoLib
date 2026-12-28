# Local HTTP hosting and shared contracts

**Document ID:** HTTP-LOCAL-HOSTING

**Schema version:** 1

**Kind:** guide

**Lifecycle:** current

**Subject:** Shared HTTP contracts and optional ASP.NET Core hosting in the 3.1.0 release candidate

**Surface:** guide

**Boundary:** http

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

The coordinated 3.1.0 candidate includes both contracts and ASP.NET Core
hosting. Restore the exact same version from the candidate feed in the client,
shared route declarations and host. A client using shared routes references
`NekoLib.Http.Contracts`. A .NET 10 Web application serving those routes
references `NekoLib.Http.AspNetCore` and receives the contracts transitively.
The published 3.0.0 family contains the base HTTP client.

| Package | Targets | Dependencies |
|---|---|---|
| `NekoLib.Http` | `net481`, `net9.0` | Existing Newtonsoft.Json 13.0.3 dependency and System.Net.Http |
| `NekoLib.Http.Contracts` | `net481`, `net9.0` | Project reference to NekoLib.Http |
| `NekoLib.Http.AspNetCore` | `net10.0` | Project reference to Contracts and framework reference to Microsoft.AspNetCore.App |

## Hosting decision

Kestrel binds [an ephemeral port on an explicit IP address](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints#dynamic-port-binding).
The helper uses only `127.0.0.1:0`, HTTP/1.1 and a fresh empty application
builder. It installs no external configuration sources, certificate, proxy,
default logging provider or credential. Plain loopback HTTP offers no identity
or confidentiality guarantee. Every route requires a consumer decision.

The [framework reference probe](../../../runtime_tests/Http/Hosting/Test-FrameworkReference.ps1)
compiles `WebApplication` on `net10.0`. The same reference on `net481` fails
with NETSDK1073. Framework clients can call the modern host across a process
boundary. There is no in-process Kestrel adapter for Framework in this design.
This result applies to the shared framework reference. Other server stacks
have different hosting requirements. In particular, Windows
[HttpListener](https://learn.microsoft.com/en-us/dotnet/api/system.net.httplistener?view=netframework-4.8.1)
uses HTTP.sys and receives limited servicing. The hosting package uses
ASP.NET Core and Kestrel for listener and HTTP protocol handling.

The .NET 10 host consumes the same contract library as the executable
client. The client can stay on .NET Framework 4.8.1 or .NET 9. See the
[loopback test procedure](../../../runtime_tests/Http/Hosting/README.md).

## Share explicit request shapes

```csharp
using NekoLib.Http;
using NekoLib.Http.Contracts;
using System.Net.Http;

public sealed class Lookup
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
}
public sealed class Edit
{
    public int Id { get; set; }
    public Changes Body { get; set; } = new();
}
public sealed class Changes { public string Name { get; set; } = ""; }
public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public static class Products
{
    public static readonly HttpContract<Lookup, Product> Get = new(
        "products.get", HttpMethod.Get, "/products/{id}",
        HttpBinding.Route(nameof(Lookup.Id), "id"),
        HttpBinding.Query(nameof(Lookup.Label), "label"));

    public static readonly HttpContract<Edit, Product> Post = new(
        "products.edit", HttpMethod.Post, "/products/{id}",
        HttpBinding.Route(nameof(Edit.Id), "id"),
        HttpBinding.Body(nameof(Edit.Body)));
}
```

The client registers the endpoint once per catalog. The server maps the shared
contract. Existing arbitrary URI factories, selectors and callbacks keep their
original meaning. No attempt is made to derive routes from them.

```csharp
var catalog = HttpApiCatalog.Create(b => b
    .Register(Products.Get.Endpoint)
    .Register(Products.Post.Endpoint));
var api = new HttpApiClient(transport, catalog);
var item = await api.SendAsync(Products.Get.Endpoint,
    new Lookup { Id = 42, Label = "a+b & tea" }, token);
var update = await api.SendAsync(Products.Post.Endpoint,
    new Edit { Id = 42, Body = new Changes { Name = "Green" } }, token);
```

The resulting requests are `GET /products/42?label=a%2Bb%20%26%20tea` and
`POST /products/42` with only `{"Name":"Green"}` in the body.

- Templates begin with a slash. Each segment is an ASCII letter/digit,
  hyphen or underscore sequence, or one whole placeholder with such a name.
  Every placeholder has exactly one binding. Path values reject blanks,
  dot segments, slash, backslash, percent and NUL to avoid ambiguous decoding.
  Client URIs remain relative to the transport base, including a group prefix.
- Bindings use reflection over public readable and writable properties on a
  request class with a public parameterless constructor. Scalars support
  `string`, `int`, `long`, `bool` and `Guid` with invariant numeric conversion.
  A declared query name requires one value. Undeclared query keys are ignored.
  Unbound properties keep constructor defaults. Body binding selects a single
  non-null DTO. GET and HEAD reject a body declaration.
- Use plain JSON DTOs. The adapter uses System.Text.Json with case-insensitive
  property matching and depth 32. Duplicate JSON properties produce 400 and
  repeated charset parameters produce 415. The client keeps its own serializer. Custom
  naming, converters, polymorphism and trimming require separate qualification.
  Validate business fields in the handler. No DTO validation framework is added.
- The adapter rejects invalid input with 400, unsupported JSON media or charset
  with 415 and excess request bytes with 413. A contract reply is JSON, plain
  UTF-8 for `string`, or 204 for `HttpNoContent`. By default each contract
  buffers at most 1 MiB of request input. The default 1 MiB response check
  runs **after serialization** and before sending. An excess result yields 500.
  Producers must separately bound the objects they create. Use ordinary
  ASP.NET routes for other protocol outcomes or large streaming bodies.

## Compose with ASP.NET Core

The extension methods target `IEndpointRouteBuilder` and return
`IEndpointConventionBuilder`. In an existing consumer application configured
with authentication and an authorization policy named `products`, map them
alongside any ordinary route before startup.

```csharp
using NekoLib.Http.AspNetCore;

app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", () => "ok");
var group = app.MapGroup("/v1").RequireAuthorization("products");
group.MapContract(Products.Get, (_, query, ct) => store.FindAsync(query.Id, query.Label, ct));
group.MapContract(Products.Post, (_, edit, ct) => store.UpdateAsync(edit.Id, edit.Body, ct));
group.MapEventStream("/events", async (_, writer, ct) =>
{
    await foreach (var change in store.WatchAsync(ct))
        await writer.WriteAsync(change.Name, "product", change.Id.ToString());
});
```

The application owns listeners, DI, authorization, lifetime and connection
limits. Use a client base address ending in `/v1/` for this group. The
[consumer composition test](../../../runtime_tests/Http/Hosting/ConsumerCompositionTests.cs)
runs a real WebApplication on loopback with a native authentication scheme
and a policy covering both contract and SSE routes.

## Use the isolated helper

```csharp
await using var host = await LoopbackHttpHost.StartAsync(
    authorize: (context, ct) => access.CheckAsync(context, ct),
    map: routes =>
    {
        routes.MapGet("/health", () => "ok");
        routes.MapContract(Products.Get,
            (_, query, ct) => store.FindAsync(query.Id, query.Label, ct));
        routes.MapContract(Products.Post,
            (_, edit, ct) => store.UpdateAsync(edit.Id, edit.Body, ct));
        routes.MapEventStream("/events", PublishAsync);
    },
    cancellationToken: startupToken);
// Pass host.BaseAddress to the consumer's configured transport.
```

The callback returns `ValueTask<bool>`. Denial yields 403. The consumer must
define the identity, origin and access policy. The host also validates the
remote address and the numeric Host authority with its actual port. Each
instance has independent routes, state and admission. Defaults are 16 active
requests, 40 connections (twice the request limit plus eight), 10 seconds for
request headers, 30 seconds for idle keep-alive and 1 MiB per request. Excess
concurrent requests receive 503. Kestrel enforces its body limit during reads,
including chunked transfer. Declared excess is rejected before dispatch.
A contract can apply a smaller independent bound.

The startup token applies to startup. During shutdown the helper links the
application stopping signal and peer disconnect to each request. Handlers and
publishers must await work and observe that token. Async disposal requests a
graceful stop with a five-second deadline, disposes the app and shares shutdown
completion or failure with repeat callers. Cancellation cannot forcibly stop
arbitrary consumer code.

Each subscription receives an independent writer and publisher invocation.
The server flushes response headers before calling the publisher, even when
no events are ready. Complete authorization and set custom headers in the
route or middleware before the publisher runs.
Await each write to apply transport backpressure. A validated UTF-8 frame is
flushed immediately. The default 65,536-byte wire limit includes all framing,
including the blank line. Data newlines are normalized to LF. Metadata cannot
inject extra lines. IDs also reject NUL. There is no broker, replay storage,
heartbeat loop, retry timer or background queue. The consumer owns fan-out,
subscription lifetimes and any resume policy.

See the [automated checks](../../../runtime_tests/Http/Hosting/README.md)
for exact commands and scope.
