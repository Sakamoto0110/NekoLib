# MCP catalog qualification

**Kind:** guide

**Lifecycle:** current

**Subject:** Roslyn checks and package-only STDIO consumers for generated MCP catalogs

Run from the repository root on Windows with PowerShell 7.2+, the .NET
Framework 4.8.1 targeting pack and runtime, a .NET SDK with Roslyn 4.12+
and .NET 9 support, and the .NET 9 runtime. The local NuGet cache must
already contain third-party packages for both frameworks.

```powershell
pwsh -NoProfile -File runtime_tests/Mcp/GeneratorDiscovery/Verify.ps1
```

By default the script packs the runtime and generator with a fresh local
test version. To verify the coordinated 3.1.0 candidate or a composition
test build, supply both `-Feed` (a local folder containing both .nupkg files)
and `-Version` (their exact version).
The script checks NuGet restore hashes against the archives, verifies the
analyzer-only package layout and inspects both fixture output directories.
Each executable has a 30-second limit. Per-target logs, hashes and generated
source snapshots stay under `artifacts/mcp-gen/<run>/`.

- `Checks` runs a Roslyn 4.12 driver on .NET 9 with project references.
  It compiles synthetic declarations without running them. It checks exact
  symbols, aliases, diagnostics, deterministic output, additions and removals,
  cache reuse for body and metadata edits, and analyzer-only projects without
  the MCP runtime reference.
- `Library` and `Consumer` use the two candidate packages. The library
  forwards its internal catalog. The executable compares full advertised
  tool metadata and typed results from fresh STDIO children using reflection,
  generated catalogs, overlapping discovery and a catalog plus a scanned
  library. It tests registration failures, per-property overrides, deadlines,
  overloads, instance reuse and `AddTool`. Both parent and child check loaded
  assemblies for compiler dependencies.
- `PackageSmoke` and `DiscoveryPackageSmoke` exercise the runtime without
  the analyzer on both targets.

See the [generator guide](../../../docs/modules/Mcp/GENERATOR.md) for
bootstrap examples. These checks use local STDIO only.
