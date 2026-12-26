# NekoLib.Mcp Validation Evidence

**Document ID:** MCP-VALIDATION-EVIDENCE

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** executed validation evidence for the NekoLib.Mcp boundary

**Surface:** validation-evidence

**Boundary:** mcp

**Authority role:** evidence

**Mutation:** authored

**Indexing:** include

## MCP-VALEVID-20261226-001

**Requirement IDs:** `MCP-VALREQ-001`

**Version:** `3.0.0-local.261226145635`

**Commit:** `a4472d2889a1f03d2771e63e5203b16da8907e10` plus local integration changes

**Tree state:** dirty isolated qualification worktree

**Environment:** Windows, .NET SDK 11.0.101, redirected standard streams, same runtime at each end

**Targets:** `net481`, `net9.0`

**Command or scenario:** `pwsh -File eng/test-candidate-packages.ps1 -PackageVersion 3.0.0-local.261226145635`, MCP case

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** [Consumer](../../../runtime_tests/Mcp/PackageSmoke/Program.cs) and local `artifacts/qualification/3.0.0-local.261226145635/Mcp-*.log`

**Gaps:** Synthetic tools only. No external host, cross-runtime pair, forced transport loss, long-running validation or public release qualification.

**Supersedes:** none

## MCP-VALEVID-20261226-002

**Requirement IDs:** `MCP-VALREQ-001`

**Version:** `3.0.0-local.261226193958.mcp-discovery.2`

**Commit:** `a4472d2889a1f03d2771e63e5203b16da8907e10` plus the local MCP discovery delta

**Tree state:** dirty isolated qualification worktree

**Environment:** Windows, .NET SDK 11.0.101, redirected standard streams

**Targets:** `net481`, `net9.0`

**Command or scenario:** PackageSmoke and DiscoveryPackageSmoke against the exact local package

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** [Discovery consumer](../../../runtime_tests/Mcp/DiscoveryPackageSmoke/README.md) and local `artifacts/qualification/mcp-discovery-261226193958/`

**Gaps:** Coverage uses synthetic stdio tools with matching endpoint runtimes.

**Supersedes:** none
