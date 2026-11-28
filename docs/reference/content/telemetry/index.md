# NekoLib.Telemetry for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Telemetry target in the HTML reference

NekoLib.Telemetry records correlated operations with checkpoints, a terminal outcome, string dimensions and numeric measurements. It keeps the newest completed operations in a bounded in-memory window that an incident collector can read. The composition root constructs [TelemetryPipeline](xref:NekoLib.Telemetry.TelemetryPipeline) with its sinks and gives feature modules the Core `ITelemetry` contract.

## Measure one operation

<!-- targets: net481 -->
This console example uses top-level statements. For .NET Framework 4.8.1, set `<LangVersion>9.0</LangVersion>` or later in the project file.
<!-- /targets -->

```csharp
using System;
using System.Collections.Generic;
using NekoLib.Core.Telemetry;
using NekoLib.Telemetry;

var telemetry = new TelemetryPipeline(
    new TelemetryPipelineOptions { RecentOperationCapacity = 512 });
var operation = telemetry.StartOperation("Catalog", "load");
operation.Checkpoint("query_sent");
operation.Complete(
    TelemetryOutcome.Succeeded,
    new Dictionary<string, object> { ["rows"] = 42 },
    new Dictionary<string, double> { ["load.total_ms"] = 18.4 });

Console.WriteLine(telemetry.GetRecentOperations(1)[0].Outcome); // Succeeded
```

The caller owns exactly one explicit terminal call. An operation that is started and never completed is never recorded. Dispatch is synchronous and inline, so a slow sink blocks the completing thread. Read recent operations from the in-memory window. To export them, pass an `ITelemetrySink` to the pipeline constructor.

## Read next

- [Telemetry technical reference](../../../modules/Telemetry/REFERENCE.md)
- [TelemetryPipeline](xref:NekoLib.Telemetry.TelemetryPipeline) and [TelemetryPipelineOptions](xref:NekoLib.Telemetry.TelemetryPipelineOptions)
