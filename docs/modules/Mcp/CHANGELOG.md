# NekoLib.Mcp Changelog

**Document ID:** MCP-CHANGELOG

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** consumer-visible evolution of the NekoLib.Mcp boundary

**Surface:** changelog

**Boundary:** mcp

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

## 3.1.0

This version is in preparation for release.

**Packages:** `NekoLib.Mcp`, `NekoLib.Mcp.Generators`, `NekoLib.Mcp.AspNetCore`

**Compatibility class:** additive API changes and package dependency update

**Consumer impact:** A registry can share service instances and execution slots across STDIO and authenticated HTTP. Add [build-time discovery](GENERATOR.md) per assembly or keep reflection. The HTTP client works on both client targets. The [optional .NET 10 host](HTTP.md) requires explicit access decisions. The registry checks required instances before constructing services and applies inherited method overrides once. Disposed clients reject new operations immediately.

**Migration:** Existing STDIO callers can keep their registration code. Applications that need shared execution can build one executor and pass it to each endpoint. If you pin System.Text.Json, restore version 10.0.16 or a compatible later version. Publish the updated applications with their generated configurations. The [net481 upgrade check](../../../runtime_tests/Mcp/PackageUpgrade/README.md) exercises a separate test kit against copies of the original 3.0.0 test executables.

## 3.0.0

See the [coordinated 3.0.0 release](../../../CHANGELOG.md#300).

**Packages:** `NekoLib.Mcp`

**Compatibility class:** new package in 3.0.0

**Consumer impact:** Typed standard-stream clients and servers share tool contracts and can opt into correlated timing events. Register tools explicitly or discover methods marked with `[McpTool]` before startup. The application owns process launch and reconnect.

**Migration:** none
