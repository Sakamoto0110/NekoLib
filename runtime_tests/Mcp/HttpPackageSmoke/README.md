# Streamable HTTP package smoke

**Kind:** guide

**Lifecycle:** current

**Subject:** Synthetic cross-runtime HTTP clients against the optional ASP.NET Core host

Run on Windows with the .NET Framework 4.8.1 targeting pack and runtime,
the .NET 9 runtime, ASP.NET Core 10 and the .NET 10 SDK. Set `$feed` to a
local feed containing `NekoLib.Mcp` and `NekoLib.Mcp.AspNetCore` and `$version`
to their exact matching version. Use the coordinated 3.1.0 candidate or the
isolated feed built by the [composition test](../TransportComposition/README.md).
Cache the dependencies of the pinned SDK beforehand. Run from the repository
root.

```powershell
$lab = 'runtime_tests/Mcp/HttpPackageSmoke'
dotnet build "$lab/HttpPackageSmoke.csproj" -c Release "-p:RestoreSources=$feed" "-p:CandidateVersion=$version"
if ($LASTEXITCODE -ne 0) { throw 'HTTP qualification build failed' }
& "$lab/bin/Release/net10.0/HttpPackageSmoke.exe"
if ($LASTEXITCODE -ne 0) { throw 'HTTP qualification failed' }
```

The net10.0 driver starts ephemeral loopback listeners and launches its
net481 and net9.0 clients. Build all three targets together. Exit 0 covers all
three client runtimes, including a typed call, filtered discovery, a direct denial,
reconnection and caller-owned HttpClient reuse. The driver has a 25-second
deadline. It coordinates calls through handler and observer signals.

The server cases cover denied credentials and grants, host and origin
checks, metadata overrides, request and concurrency limits, credential
changes, two hosts sharing an executor, independent tools, queued and active
cancellation, a slow handler retaining its slot, timeout, connection loss
without replay, isolated traces, a sibling HTTP route and host shutdown.
Four concurrent clients exercise case-sensitive grants for tool names. A
cancellation callback also requests disposal again and shares completion
with the original shutdown. Disposed clients must reject further operations.
The direct TLS case pins a short-lived self-signed test certificate and
uses a synthetic ASP.NET Core scheme and a resource metadata route.
It leaves the trust store unchanged. No external identity provider or
non-loopback endpoint is contacted.

This exercise does not certify a real OAuth flow, deployment behind a
proxy, mixed STDIO/HTTP execution or source generation. See the
[HTTP guide](../../../docs/modules/Mcp/HTTP.md) for the hosting contract.
