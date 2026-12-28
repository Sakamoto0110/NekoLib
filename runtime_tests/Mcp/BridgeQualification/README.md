# MCP Bridge qualification

**Kind:** guide

**Lifecycle:** historical

**Subject:** Synthetic SDK stdio investigation with process-owned client and server

This Windows lab records the SDK-only prototype behind the 3.0.0 STDIO
package. It uses one executable in two processes. The driver discovers
and calls `queue_preview`, a typed tool that returns the count it would
accept. A single server-side execution slot gives overlapping requests a
synthetic queue. The lab owns the child and uses redirected standard streams.

## Build and run

Use a .NET SDK with the .NET Framework 4.8.1 targeting pack and .NET 9 support.
To run both executables, install the .NET Framework 4.8.1 and .NET 9 runtimes.
Run from the repository root.

```powershell
$lab = 'runtime_tests/Mcp/BridgeQualification'
dotnet build "$lab/BridgeQualification.csproj" -c Release -p:RestoreLockedMode=true
& "$lab/bin/Release/net481/BridgeQualification.exe" --observe
& "$lab/bin/Release/net9.0/BridgeQualification.exe" --observe
```

Exit 0 means the driver passed the enabled checks. Without `--observe`, the
driver checks discovery, the structured reply, and a silent server diagnostic
stream. With it, the driver also exercises client cancellation while a second
call waits, overlapping request correlation, a server execution timeout,
loss of a reply after abruptly ending its own child, and discovery and a
successful call in a fresh child. The timeout starts when execution begins.

## Compatibility and observation

The project pins `ModelContextProtocol.Core` 2.4.1 and locks the transitive
graph. On Windows 11 x64, the .NET SDK 11.0.101 Release build succeeded for
both targets with zero warnings and errors. NuGet resolved the SDK's
`netstandard2.0` assets for `net481` and its `net9.0` assets for `net9.0`.
The two-process scenarios ran on .NET Framework 4.8.1
(runtime description 4.8.10011.0) and .NET 9.0.23 on 2026-12-26 UTC.
Both ends of each test use the same runtime and package revision.
[Official SDK package](https://www.nuget.org/packages/ModelContextProtocol.Core/2.4.1)

Tracing is process-local and opt-in. Each endpoint checks for a consumer before
constructing an event or taking a diagnostic timestamp. The child emits only
trace envelopes on stderr. Stdout carries MCP frames. The driver validates the
trace envelope and prints it to its own stdout only for the observed exercise.
The envelopes contain endpoint, transport generation, random request ID,
stage, and timing. A broken connection completes the pending call with a transport error. The
driver reports an unknown peer cause based on what the client observed.

The queue duration covers admission to the execution slot and execution
duration covers the work through its terminal event. Both are measured on the
server with a monotonic clock. Client duration measures the call as observed by
the client. Correlate endpoints by transport generation and request ID. Elapsed
timestamps have endpoint-local origins.

This exercises the SDK's low-level server and client with explicit tool
registration and a typed argument and result. Assembly discovery, HTTP,
cross-version interoperability, shared Core diagnostics, Watchdog integration,
and production VAW Bridge integration remain outside the exercise.
