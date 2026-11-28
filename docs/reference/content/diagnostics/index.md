# NekoLib.Diagnostics for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Diagnostics target in the HTML reference

NekoLib.Diagnostics is the opt-in incident-evidence family for unattended and desktop applications. The cross-platform `NekoLib.Diagnostics` package coordinates unhandled-fault reporting, bounded contributors, redacted text bundles, optional dump and tail artifacts, and observable success or failure. The `NekoLib.Diagnostics.Windows` adapter adds WinForms and WPF exception hooks, `dbghelp.dll` minidumps and process-wide error-dialog suppression.

<!-- targets: net9 net481 -->
## Write a crash bundle

Construct a [CrashHandler](xref:NekoLib.Diagnostics.CrashHandler) with application-owned Core contracts and budgets, subscribe to its outcome events, and call `Install()`.

```csharp
var crashes = new CrashHandler(new CrashHandlerOptions
{
    CrashRootDirectory = Path.Combine(AppContext.BaseDirectory, "crash"),
    Logger = logger,
    TelemetrySnapshotSource = telemetry,
    InspectionSnapshotSource = inspection,
    EvidenceCollectionTimeout = TimeSpan.FromMilliseconds(250)
});

crashes.CrashBundleWritten += (s, e) => Console.WriteLine("bundle: " + e.BundleDirectory);
crashes.CrashBundleFailed  += (s, e) => Console.WriteLine("LOST: " + e.Reason);

crashes.Install();
```

Folder writing is enabled by default and needs a nonblank `CrashRootDirectory` for the text report. `DumpWriter` defaults to null, so no native dump is written unless the application asks for one.
<!-- /targets -->

<!-- targets: net9-windows net481 -->
## Add Windows hooks and an opt-in minidump

The Windows adapter targets `net481` and `net9.0-windows` and references `NekoLib.Diagnostics`. Apply `UseMiniDump()` to the options before constructing the handler to request a native Windows dump.

```csharp
CrashSuppressor.Enable();                       // as early as possible in Main
var options = new CrashHandlerOptions
{
    CrashRootDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "crash")
};
options.UseMiniDump();                          // explicit native-dump opt-in
var crashes = new CrashHandler(options);
crashes.Install();
WindowsCrash.HookWinForms();                    // before creating any window
```

WinForms consumers call `WindowsCrash.HookWinForms()` before creating a window. WPF consumers call `WindowsCrash.HookWpf(dispatcher)` on the owning thread and dispose the returned lease there. By default the hook reports the exception and leaves it unhandled. See [WindowsCrash](xref:NekoLib.Diagnostics.Windows.WindowsCrash) and [CrashSuppressor](xref:NekoLib.Diagnostics.Windows.CrashSuppressor).

The 2.0.0 qualification inspected twelve real dump files. Whether a partially written dump is removed when the native writer fails mid-write remains unverified, so do not treat a file's presence as proof that the dump is complete. See the [known issue](../../../release-notes-2.0.0.md#cleanup-of-a-partially-written-native-dump-remains-unverified).
<!-- /targets -->

<!-- targets: net9 -->
The Windows adapter is a separate package for `net481` and `net9.0-windows`. Select **.NET 9 (Windows)** on the module page to browse it.
<!-- /targets -->

## Read next

- [Diagnostics technical reference](../../../modules/Diagnostics/REFERENCE.md)
- [Changes in 2.0](../../../release-notes-2.0.0.md#other-consumer-visible-changes)
