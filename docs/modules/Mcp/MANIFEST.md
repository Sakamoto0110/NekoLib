# NekoLib.Mcp Manifest

**Document ID:** MCP-MANIFEST

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** identity and documentation routing for the NekoLib.Mcp boundary

**Surface:** manifest

**Boundary:** mcp

**Authority role:** normative

**Mutation:** authored

**Indexing:** include

**Projects:** `src/Mcp/NekoLib.Mcp/NekoLib.Mcp.csproj`, `src/Mcp/NekoLib.Mcp.AspNetCore/NekoLib.Mcp.AspNetCore.csproj`, `src/Mcp/NekoLib.Mcp.Generators/NekoLib.Mcp.Generators.csproj`

**Packages:** `NekoLib.Mcp`, `NekoLib.Mcp.AspNetCore`, `NekoLib.Mcp.Generators`

**Targets:** `net481`, `net9.0`, `net10.0`, `netstandard2.0`

**Project dependencies:** `NekoLib.Mcp`

**Package dependencies:** `ModelContextProtocol.Core`, `System.Text.Json`, `ModelContextProtocol.AspNetCore`, `Microsoft.CodeAnalysis.CSharp`

**Solution membership:** included

**Distribution:** shipped-library

**Stability:** stable

**Experimental APIs:** none

**API baselines:** `eng/public-api/NekoLib.Mcp/net481.approved.txt`, `eng/public-api/NekoLib.Mcp/net9.0.approved.txt`, `eng/public-api/NekoLib.Mcp.AspNetCore/net10.0.approved.txt`, `eng/public-api/NekoLib.Mcp.Generators/netstandard2.0.approved.txt`

**Profiles:** `standard-library`, `transport`

**Technical reference:** `docs/modules/Mcp/REFERENCE.md`

**Related boundaries:** none

**Source:** `src/Mcp/NekoLib.Mcp`, `src/Mcp/NekoLib.Mcp.AspNetCore`, `src/Mcp/NekoLib.Mcp.Generators`

**Tests:** `runtime_tests/Mcp/PackageSmoke`, `runtime_tests/Mcp/DiscoveryPackageSmoke`, `runtime_tests/Mcp/GeneratorDiscovery`, `runtime_tests/Mcp/HttpPackageSmoke`, `runtime_tests/Mcp/TransportComposition`

**Runtime scenarios:** `runtime_tests/Mcp/BridgeQualification`, `runtime_tests/Mcp/PackageSmoke`, `runtime_tests/Mcp/DiscoveryPackageSmoke`, `runtime_tests/Mcp/GeneratorDiscovery`, `runtime_tests/Mcp/HttpPackageSmoke`, `runtime_tests/Mcp/TransportComposition`

**Package evidence:** `eng/test-candidate-packages.ps1`, `docs/modules/Mcp/VALIDATIONS.md`

The 3.1.0 candidate includes the MCP runtime, the optional
[generator](GENERATOR.md) and the optional [ASP.NET Core host](HTTP.md).
The [composition check](../../../runtime_tests/Mcp/TransportComposition/README.md)
exercises all three together. The 3.0.0 release contains the STDIO runtime.

The listed baselines capture the accepted 3.1.0 candidate API.
[Getting started](README.md) and the [technical reference](REFERENCE.md)
cover the consumer API. [Requirements](VALIDATION_REQUIREMENTS.md) and
[evidence](VALIDATIONS.md) distinguish the packaged consumer from the SDK lab.
See [history](HISTORY.md), [changes](CHANGELOG.md), [issues](ISSUES.md)
and [findings](FINDINGS.md) for the decision and its limits.
