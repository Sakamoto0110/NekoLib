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

## 3.0.0

**Packages:** `NekoLib.Mcp`

**Compatibility class:** new package in 3.0.0

**Consumer impact:** Typed standard-stream clients and servers share tool contracts and can opt into correlated timing events. Register tools explicitly or discover methods marked with `[McpTool]` before startup. The application owns process launch and reconnect.

**Migration:** none
