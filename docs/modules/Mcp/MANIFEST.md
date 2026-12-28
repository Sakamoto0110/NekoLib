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

**Stability:** preview

**Experimental APIs:** none

**API baselines:** `eng/public-api/NekoLib.Mcp/net481.approved.txt`, `eng/public-api/NekoLib.Mcp/net9.0.approved.txt`

**Profiles:** `standard-library`, `transport`

**Technical reference:** `docs/modules/Mcp/REFERENCE.md`

**Related boundaries:** none

**Source:** `src/Mcp/NekoLib.Mcp`, `src/Mcp/NekoLib.Mcp.AspNetCore`, `src/Mcp/NekoLib.Mcp.Generators`

**Tests:** `runtime_tests/Mcp/PackageSmoke`, `runtime_tests/Mcp/DiscoveryPackageSmoke`, `runtime_tests/Mcp/GeneratorDiscovery`, `runtime_tests/Mcp/HttpPackageSmoke`, `runtime_tests/Mcp/TransportComposition`

**Runtime scenarios:** `runtime_tests/Mcp/BridgeQualification`, `runtime_tests/Mcp/PackageSmoke`, `runtime_tests/Mcp/DiscoveryPackageSmoke`, `runtime_tests/Mcp/GeneratorDiscovery`, `runtime_tests/Mcp/HttpPackageSmoke`, `runtime_tests/Mcp/TransportComposition`

**Package evidence:** `eng/test-candidate-packages.ps1`, `docs/modules/Mcp/VALIDATIONS.md`

The [generator](GENERATOR.md) and [ASP.NET Core host](HTTP.md) are local
pilot packages. The [composition check](../../../runtime_tests/Mcp/TransportComposition/README.md)
uses both with the local runtime. The 3.0.0 release omits these extensions.

The baselines capture the compiled API of NekoLib.Mcp 3.0.0.
[Getting started](README.md) and the [technical reference](REFERENCE.md)
cover the consumer API. [Requirements](VALIDATION_REQUIREMENTS.md) and
[evidence](VALIDATIONS.md) distinguish the packaged consumer from the SDK lab.
See [history](HISTORY.md), [changes](CHANGELOG.md), [issues](ISSUES.md)
and [findings](FINDINGS.md) for the decision and its limits.
