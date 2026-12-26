# NekoLib.Mcp Validation Requirements

**Document ID:** MCP-VALIDATION-REQUIREMENTS

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** evidence contract for qualifying the NekoLib.Mcp boundary

**Surface:** validation-requirements

**Boundary:** mcp

**Authority role:** normative

**Mutation:** authored

**Indexing:** include

The [manifest](MANIFEST.md) identifies the library and transport profiles.
The following short gate qualifies the local candidate. Public release
requires separate API acceptance and broader transport qualification.

## MCP-VALREQ-001

**Classification:** REQUIRED

**Trigger:** changes to the client, server, contracts or package graph

**Category:** package-consumer

**Boundary:** process

**Targets:** `net481` and `net9.0`

**Acceptance criteria:** A package-only consumer initializes a stdio child, discovers a tool, calls it with typed data, correlates cancellation and deadline events, closes the child and reconnects to a fresh child with observation off.

**Required evidence level:** automated-runtime

**Rationale:** An SDK-only test cannot establish how downstream callers restore and execute the packaged API.
