# MCP and HTTP package composition

**Kind:** guide

**Lifecycle:** current

**Subject:** Verify a shared tool executor, two transports and ordinary HTTP routes from the same local package build

Use Windows, PowerShell 7.2 or newer, .NET Framework 4.8.1 with its targeting
pack, .NET 9 and the .NET 10 SDK with ASP.NET Core. Start from a clean checkout.
Restore the solution first to populate the local NuGet cache. The script uses
that cache for external dependencies and a new feed for each run. Run these
commands from the repository root.

```powershell
$version = "3.0.1-pilot.$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))"
& ./runtime_tests/Mcp/TransportComposition/Verify.ps1 -Version $version
$feed = "artifacts/transport-composition/$version/feed"
& ./runtime_tests/Mcp/GeneratorDiscovery/Verify.ps1 -Feed $feed -Version $version
```

The version is a disposable local identifier. The first command packs
`NekoLib.Http`, `NekoLib.Http.Contracts`, `NekoLib.Http.AspNetCore`, `NekoLib.Mcp`,
`NekoLib.Mcp.AspNetCore` and `NekoLib.Mcp.Generators`. It checks the source
revision, target assets and hashes consumed by the test projects. Find
`manifest.json`, the generated catalog and logs beside the feed. The second
command runs the [discovery matrix](../GeneratorDiscovery/README.md) against
the same runtime and analyzer. Use the [net481 upgrade check](../PackageUpgrade/README.md)
to verify incremental publishing and stage the original 3.0.0 binaries.

## What the checks exercise

- The [HTTP package driver](../HttpPackageSmoke/README.md) starts a .NET 10
  server, exercises it locally and launches separate .NET Framework 4.8.1
  and .NET 9 clients. Authorization uses synthetic identities.
- [Host.cs](Host.cs) combines a generated catalog and reflection in a child
  process. Two tools survive deduplication. A second executor uses only
  the catalog. No compiler components should reach the consumer output.
- [Program.cs](Program.cs) checks the two tool names, descriptions, schemas,
  service instance and typed responses over STDIO and Streamable HTTP. An
  ordinary product route and a server-sent event share the protected MCP
  listener. An unauthenticated MCP call must fail on that same listener.
- A handler stays active after its deadline. The matching tool on the other
  transport waits until the handler returns. A second tool and a separate
  executor can still respond. Observers and shutdown signals stay local
  to their endpoint.

All listeners use ephemeral loopback ports. The harness uses synthetic DTOs,
short deadlines and process teardown on failure. Its TLS fixture tests a
consumer authentication hook. An external identity provider, Internet
deployment, load testing and release approval are separate checks.
