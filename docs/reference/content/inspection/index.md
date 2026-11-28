# NekoLib.Inspection for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Inspection target in the HTML reference

NekoLib.Inspection answers "what was this process doing just now" without a debugger. A module records bounded operation evidence and registers pull-based state providers. A reader captures both through the read-only Core snapshot contract. NekoLib.Diagnostics is the shipped reader: it adds a budgeted snapshot to a crash bundle.

Inspection is opt-in and off by default. A composition root either constructs an [InspectionRuntime](xref:NekoLib.Inspection.InspectionRuntime) it owns, or installs one process-wide runtime with `EnableGlobal()`. The stable product is passive: it does not persist, transmit, redact or authorize anything.

## Capture a snapshot

<!-- targets: net481 -->
This console example uses top-level statements. For .NET Framework 4.8.1, set `<LangVersion>9.0</LangVersion>` or later in the project file.
<!-- /targets -->

```csharp
using System;
using NekoLib.Inspection;

using var inspection = new InspectionRuntime(new InspectionOptions { Capacity = 512 });
inspection.Record("Catalog", "Opened");

var snapshot = inspection.CaptureSnapshot(
    maxOperations: 100,
    timeout: TimeSpan.FromMilliseconds(250));
Console.WriteLine(snapshot.Operations[0].Operation); // Opened
```

**Changed in 2.0.** Providers share one budget per snapshot. Once a provider wait times out, `CaptureSnapshot` skips the remaining callbacks and records a timeout marker for each remaining provider. A qualification run measured 212 ms end to end against a 200 ms budget, so allow for latency beyond the configured budget. See the [2.0.0 release notes](../../../release-notes-2.0.0.md#an-inspection-capture-exceeded-the-requested-budget).

Concrete action registration and invocation remain experimental under `NEKOEXP0001`. The marker is release signaling, not access control.

## Read next

- [Inspection technical reference](../../../modules/Inspection/REFERENCE.md)
- [InspectionRuntime](xref:NekoLib.Inspection.InspectionRuntime) and [InspectionOptions](xref:NekoLib.Inspection.InspectionOptions)
- [InspectionRuntimeDiagnostics](xref:NekoLib.Inspection.InspectionRuntimeDiagnostics)
