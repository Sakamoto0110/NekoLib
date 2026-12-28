# MCP reflection discovery package smoke

**Kind:** guide

**Lifecycle:** current

**Subject:** Package-only checks for attribute-based MCP tool discovery over stdio

On Windows, use the .NET Framework 4.8.1 targeting pack, a .NET SDK with
.NET 9 support, and both runtimes. Point `$feed` at a local folder containing
the exact candidate package. External package dependencies must be available
in the NuGet cache.

```powershell
$lab = 'runtime_tests/Mcp/DiscoveryPackageSmoke'
dotnet build "$lab/DiscoveryPackageSmoke.csproj" -c Release "-p:RestoreSources=$feed" "-p:CandidateVersion=$version"
& "$lab/bin/Release/net481/DiscoveryPackageSmoke.exe"
& "$lab/bin/Release/net9.0/DiscoveryPackageSmoke.exe"
```

The executable checks startup validation, retry after failed validation, exact
method inclusion, frozen configuration and mutually exclusive executor selection.
It launches separate stdio children with reflection, explicit catalog entries and
both combined. The fixture uses the catalog API directly, without an analyzer.
It then checks the advertised tool registry, metadata precedence, coexistence
with the standard component description attribute, typed calls, and
cooperative deadlines. The driver closes the child's stdin and checks its
exit. The fixtures use synthetic values and transient local processes.

On 2026-12-26 UTC the test passed on both targets against
`3.0.0-local.261226193958.mcp-discovery.2` from the qualification worktree at
`a4472d2` plus the local MCP discovery delta. The existing manual
[PackageSmoke](../PackageSmoke/Program.cs) also passed on both targets.
The local evidence folder contains the package hash, restore checks,
build and runtime logs, and the delta against the initial MCP snapshot.
