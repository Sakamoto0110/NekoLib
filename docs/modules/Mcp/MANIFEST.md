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

**Projects:** `src/Mcp/NekoLib.Mcp/NekoLib.Mcp.csproj`

**Packages:** `NekoLib.Mcp`

**Targets:** `net481`, `net9.0`

**Project dependencies:** none

**Package dependencies:** `ModelContextProtocol.Core`

**Solution membership:** included

**Distribution:** shipped-library

**Stability:** preview

**Experimental APIs:** none

**API baselines:** `eng/public-api/NekoLib.Mcp/net481.approved.txt`, `eng/public-api/NekoLib.Mcp/net9.0.approved.txt`

**Profiles:** `standard-library`, `transport`

**Technical reference:** `docs/modules/Mcp/REFERENCE.md`

**Related boundaries:** none

**Source:** `src/Mcp/NekoLib.Mcp`

**Tests:** `runtime_tests/Mcp/PackageSmoke`, `runtime_tests/Mcp/DiscoveryPackageSmoke`

**Runtime scenarios:** `runtime_tests/Mcp/BridgeQualification`, `runtime_tests/Mcp/PackageSmoke`, `runtime_tests/Mcp/DiscoveryPackageSmoke`

**Package evidence:** `eng/test-candidate-packages.ps1`, `docs/modules/Mcp/VALIDATIONS.md`

The baselines capture the compiled API of the local 3.0 candidate.
[Getting started](README.md) and the [technical reference](REFERENCE.md)
cover the consumer API. [Requirements](VALIDATION_REQUIREMENTS.md) and
[evidence](VALIDATIONS.md) distinguish the packaged consumer from the SDK lab.
See [history](HISTORY.md), [changes](CHANGELOG.md), [issues](ISSUES.md)
and [findings](FINDINGS.md) for the decision and its limits.
