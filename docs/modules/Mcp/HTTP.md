# Streamable HTTP for NekoLib.Mcp

**Document ID:** MCP-HTTP

**Schema version:** 1

**Kind:** guide

**Lifecycle:** current

**Subject:** Streamable HTTP clients, optional ASP.NET Core hosting and consumer-owned HTTPS integration

**Surface:** guide

**Boundary:** mcp

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

## Choose the host

Use the coordinated 3.1.0 candidate packages from the same feed and at the
same version. Reference `NekoLib.Mcp` in a client application and
`NekoLib.Mcp.AspNetCore` in the server project. The published 3.0.0 MCP
package provides STDIO.

| Package | Targets | Use |
| --- | --- | --- |
| `NekoLib.Mcp` | `net481`, `net9.0` | STDIO and `McpHttpClient` over ModelContextProtocol.Core 2.4.1 |
| `NekoLib.Mcp.AspNetCore` | `net10.0` | Optional server over ModelContextProtocol.AspNetCore 2.4.1 and Microsoft.AspNetCore.App |

A running application can accept multiple clients. Neither package depends on
`NekoLib.Http`. The base package requires no ASP.NET runtime. Use a .NET 10
application to serve requests. Clients may stay on .NET Framework 4.8.1 or
.NET 9. The loopback fixtures exercise both clients and a .NET 10 consumer.

## Embedded loopback server

Build the [registry](REFERENCE.md#shared-registration-and-execution)
before listening. The sample assumes a consumer-provided credential verifier
that returns an authenticated `ClaimsPrincipal` or `null`.

```csharp
using NekoLib.Mcp;
using NekoLib.Mcp.AspNetCore;

var executor = new McpToolRegistry()
    .RegisterToolsFromAssembly<ProductService>()
    .ConfigureTools(tools => tools.UseInstance(productService))
    .Build();

var server = new McpHttpServer("Products", "1.0", executor)
{
    AuthenticateBearer = localCredentials.Validate,
    AllowEndpoint = user => user.HasClaim("permission", "connect"),
    AllowTool = (user, name) => name == "get_product" &&
        user.HasClaim("permission", "read-products")
};

await using var host = await server.StartAsync(cancellationToken);
var endpoint = host.Endpoint;
// Keep the host alive until the application is ready to stop serving.
```

The embedded host binds only to `127.0.0.1` on an OS-assigned port. It ignores
ambient server bindings and does not own process shutdown. Pass the endpoint
and a separate, short-lived credential per client through a trusted channel.
The application owns credential generation, verification, expiry and revocation.
Plain loopback HTTP provides no encryption. Never forward this listener through
a proxy or tunnel. Use HTTPS when the local trust boundary is insufficient.

## Typed client

```csharp
using System.Net.Http;
using System.Net.Http.Headers;
using NekoLib.Mcp;

using var http = new HttpClient(new HttpClientHandler
{
    UseProxy = false,
    AllowAutoRedirect = false,
    UseCookies = false
});
http.DefaultRequestHeaders.Authorization =
    new AuthenticationHeaderValue("Bearer", localCredential);

await using var client = await McpHttpClient.ConnectAsync(
    endpoint, http, cancellationToken: cancellationToken);
var names = await client.ListToolsAsync(cancellationToken);
var tool = new McpTool<ProductRequest, ProductReply>("get_product");
var value = await client.CallAsync(tool, new ProductRequest { Id = 7 }, cancellationToken);
```

Use one caller-owned `HttpClient` per identity and destination. Disable
redirects, replay policies and local proxies. For renewable credentials, use
a request handler that obtains the current access token before sending.
Do not mutate default headers during concurrent calls. Only literal loopback
addresses can use cleartext HTTP. Credentials in URLs, query strings and
fragments are rejected. Disposal leaves the supplied client open.

The adapter selects Streamable HTTP explicitly. Replies may use JSON or
request-scoped SSE. It disables standalone GET, legacy SSE fallback and
stream resumption. The SDK negotiates the protocol revision. A failed call
can have side effects even if the client never received a reply. Reconnect
and rediscover explicitly. Reconcile an uncertain outcome before retrying.

## Consumer-owned application

Register before building and map the same server before starting. Use the
protected mapping exactly once per host. Reserve the SDK's MCP registrations
for this endpoint. Other routes keep their own authentication and limits.

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
server.AddTo(builder.Services);
var app = builder.Build();
app.MapGet("/health", () => "alive");
server.Map(app);
await app.RunAsync(cancellationToken);
```

Control all listener configuration in the host. A local endpoint checks both
socket addresses, the Host name and port, and the exact path `/mcp`.
Do not trust forwarded headers from arbitrary peers. A supplied Origin must
match a configured `AllowedOrigins` value exactly (scheme, host and optional
non-default port, no trailing slash). The empty list rejects every supplied
Origin. A native client can omit Origin. Browser CORS remains the consumer's
responsibility. No identity is inferred from addresses, Origin, sessions,
correlation IDs or the client-provided MCP metadata.

## Access and execution

- Every POST requires a bearer credential. Absent or failed authentication
  returns 401. Missing endpoint permission returns 403. Missing tool grants
  yield an empty list. Each callback must be safe for concurrent execution.
- For every admitted POST, the stateless SDK receives a fresh collection
  containing only the wrappers permitted for that principal. The policy sees
  the final wire names. A denied direct call follows the SDK's unknown-tool
  path before argument binding or queue admission. Tool decisions are made
  at admission. Revocation does not retract a previously admitted invocation.
- Responses use private, no-store caching. By default the endpoint limits
  request bodies to 1 MiB and admits 32 concurrent requests including queued
  calls. Overload returns 429. A smaller host limit still applies. Configure
  host-level timeouts, rate limits and per-identity quotas as appropriate.
- Share an executor explicitly to share service instances and execution
  slots across hosts or STDIO. Build separate executors for independent
  slots. Keep identity and per-user data off shared targets. These grants
  control whole tools. The consumer owns object-level access and data isolation.
- Cancellation while waiting consumes no execution budget. Disconnect or
  shutdown requests cooperative cancellation. A handler retains its slot until
  it returns. A different tool can continue. Disposing the host leaves the
  executor and consumer services under consumer ownership.
- Optional observations contain only a stage, optional correlation GUID and
  optional duration. Observers are endpoint-local. Treat SDK exceptions and
  application logs separately. Avoid logging headers, bodies and credentials.
  Reserve stdout for MCP frames when hosting STDIO in the same process.

## Optional HTTPS resource

Use a consumer-owned, directly TLS-terminated host. Set `HttpsResource` to
the canonical absolute URI ending at `/mcp` and `AuthenticationScheme` to a
registered ASP.NET Core bearer scheme. Omit `AuthenticateBearer`. The
embedded host rejects this mode. The route verifies TLS and the configured
authority, then invokes the named scheme. Configure endpoint and tool
policies against validated permissions. Filtered tools remain undisclosed
even when called directly.

The consumer must validate issuer, audience for this resource, expiry,
signature or introspection result, and scopes. Reject ID tokens and tokens
issued to other resources. The 401 challenge advertises the consumer's
`/.well-known/oauth-protected-resource/mcp` document on that HTTPS authority.
Serve the document and authorize clients through the consumer's identity
provider. Token issuance, client registration, authorization flows, token
refresh, incremental scope challenges and reverse-proxy termination are
remain with the host and its identity provider. The package smoke uses a
named synthetic scheme to check the integration boundary. Production OAuth
deployment requires its own qualification.

See the [SDK transport guide](https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.1/docs/concepts/transports/transports.md),
[stateless lifecycle](https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.1/docs/concepts/stateless/stateless.md),
[MCP Streamable HTTP](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/streamable-http),
[authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)
and [protected resource metadata](https://www.rfc-editor.org/rfc/rfc9728.html).
The [package smoke](../../../runtime_tests/Mcp/HttpPackageSmoke/README.md)
describes the local test scope.
