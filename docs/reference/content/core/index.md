# NekoLib.Core for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Core target in the HTML reference

`NekoLib.Core` is the dependency-free contract package shared by Logging, Telemetry, Inspection, Diagnostics, Navigation and Watchdog. Applications normally receive it through one of those packages. Reference it directly to implement a custom [ILogger](xref:NekoLib.Core.Logging.ILogger), log sink, [ITelemetrySink](xref:NekoLib.Core.Telemetry.ITelemetrySink), Inspection recorder or read-only snapshot source.

Core supplies no concrete pipeline, persistence, transport or lifetime management. The composition root constructs and owns each implementation. The only process-wide slot is [InspectionProvider](xref:NekoLib.Core.Inspection.InspectionProvider), and it does not own the installed recorder.

## Count failed operations in a custom sink

Reference both NekoLib.Core and NekoLib.Telemetry to run this example.

<!-- targets: net481 -->
This console example uses top-level statements. For .NET Framework 4.8.1, set `<LangVersion>9.0</LangVersion>` or later in the project file.
<!-- /targets -->

```csharp
using System;
using System.Threading;
using NekoLib.Core.Telemetry;
using NekoLib.Telemetry;

var sink = new FailureCountingSink();
ITelemetry telemetry = new TelemetryPipeline(sinks: new ITelemetrySink[] { sink });
telemetry.StartOperation("Catalog", "load").Complete(TelemetryOutcome.Failed);
Console.WriteLine(sink.Failures); // 1

public sealed class FailureCountingSink : ITelemetrySink
{
    private long _failures;
    public long Failures => Interlocked.Read(ref _failures);

    public void Write(TelemetryOperation operation)
    {
        if (operation == null)
            throw new ArgumentNullException(nameof(operation));

        if (operation.Outcome == TelemetryOutcome.Failed)
            Interlocked.Increment(ref _failures);
    }
}
```

`TelemetryPipeline` is the concrete pipeline from the NekoLib.Telemetry package. The sink receives each completed operation.

`IInspectionRecorder.RegisterAction` is experimental under `NEKOEXP0001`. The compiler marker signals release status. It is not an authorization or remote-control boundary.

## Read next

- [Core technical reference](../../../modules/Core/REFERENCE.md)
- [ILogger](xref:NekoLib.Core.Logging.ILogger) and [ILogSink](xref:NekoLib.Core.Logging.ILogSink)
- [ITelemetry](xref:NekoLib.Core.Telemetry.ITelemetry) and [TelemetryOperation](xref:NekoLib.Core.Telemetry.TelemetryOperation)
- [IInspectionRecorder](xref:NekoLib.Core.Inspection.IInspectionRecorder)
