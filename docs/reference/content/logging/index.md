# NekoLib.Logging for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Logging target in the HTML reference

NekoLib.Logging is a concrete pipeline for ordered, severity-filtered entries, a bounded in-memory window that an incident collector can read, and size-bounded rolling files. The composition root constructs [Logger](xref:NekoLib.Logging.Logger) with its sinks, gives feature modules the Core `ILogger` contract, and owns the logger's lifetime.

## Write to a rolling file

```csharp
var fileSink = new RollingFileLogSink(new RollingFileLogSinkOptions
{
    FilePath = Path.Combine(AppContext.BaseDirectory, "logs", "app.log"),
    MaximumFileBytes = 2 * 1024 * 1024,
    RetainedFileCount = 4
});

using var logger = new Logger(LogLevel.Info, fileSink);
logger.Info("Application started", category: "Startup");
```

Dispatch is synchronous and inline on the calling thread. That keeps delivery ordered and makes the bounded flush meaningful, and it also means a slow sink slows its callers. There is no background queue, sampling or transport. Logging never redacts or truncates caller content.

## Read next

- [Logging technical reference](../../../modules/Logging/REFERENCE.md)
- [Logger](xref:NekoLib.Logging.Logger) and [LoggerOptions](xref:NekoLib.Logging.LoggerOptions)
- [RollingFileLogSink](xref:NekoLib.Logging.Sinks.RollingFileLogSink) and [DebugLogSink](xref:NekoLib.Logging.Sinks.DebugLogSink)
