# NekoLib.Watchdog — Technical Reference

**Document ID:** WDG-REFERENCE

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** normative technical contract for the NekoLib.Watchdog boundary

**Surface:** technical-reference

**Boundary:** watchdog

**Authority role:** normative

**Mutation:** authored

**Indexing:** include

`NekoLib.Watchdog` is a Windows process-supervision library for unattended
applications on `net481` and `net9.0-windows`. It supervises exactly one target
executable: it attaches to an already-running instance or launches one, watches
it, replaces it after an exit or a confirmed configured UI hang, exposes a
bounded control and event channel over
named pipes, forwards operational logs, and finalizes crash evidence.

Automatic desktop startup defaults to `SameExecutable`, using the application
executable in a second, headless supervisor process. The managed Watchdog
package supplies this integration. The optional `NekoLib.Watchdog.Host` package
owns deployment, payload selection and launch arguments for `Sidecar` mode.

Consumers integrate through the published package's public API, public project
properties and this reference. The compiled assemblies and accepted API
manifests remain the signature authority. No implementation-source access is
required for normal application integration.

| Consumer need | Public surface | Contract |
|---|---|---|
| Automatic desktop integration | `WatchdogAutoBootstrap`, `WatchdogAutoBootstrapOptions`, `WatchdogHostingMode` | [Startup](#automatic-application-startup), [configuration](#optional-startup-configuration), [generated-entry hooks](#generated-entry-hooks) |
| Global application controls | `WatchdogController` | [Controls and reconfiguration](#global-controls-and-runtime-reconfiguration), [acknowledgements](#control-contract) |
| Manual sidecar startup | `WatchdogBootstrap.EnsureStarted` overloads | [Manual composition](#manual-sidecar-startup), [attach handshake](#bootstrap-and-attach) |
| Custom supervisor | `WatchdogRuntime`, `WatchdogOptions` | [Composition](#custom-supervisor-runtime), [configuration ownership](#configuration-ownership-and-capture), [lifecycle](#lifecycle-and-terminal-state) |
| Forward or consume logs | `WatchdogPipeLogSink`, `WatchdogController.LogEvent`, controller subscriptions | [Log forwarding](#log-forwarding-and-subscriptions) |
| Implement a custom protocol client | `WatchdogCommands` | [Control contract](#control-contract) |

## Targets, dependencies, and package boundary

| Target | Custom symbols | Project dependencies | Package dependencies |
|---|---|---|---|
| `net481` | `NETFRAMEWORK` | `NekoLib.Core`, `NekoLib.Pipes` | `Newtonsoft.Json` 13.0.3 |
| `net9.0-windows7.0` | `NET_9`, `NET9` | `NekoLib.Core`, `NekoLib.Pipes` | none |

The project does not declare `NEKOLIB`. Nullable analysis is enabled, implicit
usings are disabled, and `net481` additionally sets `NoWarn 1591`.

Core types are deliberately part of the public surface through
`NekoLib.Core.Logging.ILogSink`, `NekoLib.Core.Logging.LogEntry`, and
`NekoLib.Core.Telemetry.ITelemetry`. Pipes and Newtonsoft.Json are
implementation dependencies: no Pipes or Newtonsoft type appears in a public
signature. On `net481` the wire is produced by Newtonsoft.Json and on
`net9.0-windows` by `System.Text.Json`; `LogEvent.MetaJson` exists so that this
split never reaches the consumer.

The two accepted manifests under
[`eng/public-api/NekoLib.Watchdog/`](../../../eng/public-api/NekoLib.Watchdog/)
are identical for namespace types and members and differ only in their
assembly-level target and platform attributes. The modern assembly carries
`SupportedOSPlatform("Windows7.0")`.

The `NekoLib.Watchdog` package contains its two target assemblies with their
matching XML documentation files, plus dependency groups. It embeds no Host
payload. Starting with 1.3, it also carries a direct-only `build` target and a
build-only source generator for explicitly enabled automatic startup; neither
adds a runtime compiler dependency. `eng/pack-local.ps1` enforces
the XML pairing for every managed package as a permanent guard.

## Supported composition paths

There are three supported composition paths.

### Automatic application startup

Automatic application startup opts a C# WPF/WinForms executable into package
entry routing. Reference `NekoLib.Watchdog` directly and set the properties
below. Define `NekoLibFamilyVersion` in your project or `Directory.Build.props`
using the exact version of the coordinated packages you consume. For a local
2.0 candidate this includes its prerelease suffix.

```xml
<PropertyGroup>
  <NekoLibWatchdogAutoBootstrap>true</NekoLibWatchdogAutoBootstrap>
  <NekoLibWatchdogHostingMode>SameExecutable</NekoLibWatchdogHostingMode>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="NekoLib.Watchdog" Version="$(NekoLibFamilyVersion)" />
</ItemGroup>
```

The generated STA entry handles supervisor mode before original application
entry code. The same executable runs as a second, headless supervisor; it adds
no companion window or separate Host payload. Application mode prepares policy
before original Main and automatically activates on first WinForms idle or a
WPF Loaded-priority callback. WPF's generated App.xaml Main and private/async
explicit Main are supported. No application Main call is required.

Rebuild after enabling the property and launch the application apphost `.exe`.
Automatic mode rejects `dotnet application.dll` because the current executable
would be the shared dotnet host. The existing desktop project still declares
its usual target and `UseWindowsForms` or `UseWPF` property.

For automatic Sidecar mode, use `NekoLibWatchdogHostingMode=Sidecar` in that
property group and directly reference `NekoLib.Watchdog.Host` at the same
version. The public library controls remain the same. The
[Host reference](../WatchdogHost/REFERENCE.md#installation-and-ownership) owns
deployment; application code does not invoke Host implementation classes.

### Optional startup configuration

Optional startup configuration runs after package preparation and before the
native-loop activation callback. A WinForms main-form constructor is suitable,
before Application.Run starts pumping messages:

```csharp
using NekoLib.Watchdog;
using System.Diagnostics;

public partial class MainForm : System.Windows.Forms.Form
{
    public MainForm()
    {
        InitializeComponent();
        WatchdogAutoBootstrap.Warning += message => Trace.TraceWarning(message);
        WatchdogAutoBootstrap.Configure(options =>
        {
            options.RuntimeOptions.UiHangTimeoutMs = 10000;
            options.RuntimeOptions.UiHangStartupGraceMs = 20000;
        });
    }
}
```

InitializeComponent is the existing designer method. Configure once at startup,
rather than in every subsequent form. For WPF, use App.xaml.cs:

```csharp
using NekoLib.Watchdog;
using System.Windows;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        WatchdogAutoBootstrap.Configure(options =>
        {
            options.RuntimeOptions.UiHangTimeoutMs = 10000;
            options.RuntimeOptions.UiHangStartupGraceMs = 20000;
        });
        base.OnStartup(e);
    }
}
```

Both callbacks are optional. Omit them to use the defaults. To cancel startup,
call WatchdogController.Disable() from the same pre-activation location;
a later generated callback will not reactivate it.

| Policy | Automatic default | Consumer contract |
|---|---|---|
| `HostingMode` | `SameExecutable`, unless selected by the project | SameExecutable or Sidecar; Sidecar needs direct Host deployment |
| `HandshakeTimeoutMs` | 5,000 ms | Positive total activation/attach budget |
| `RuntimeOptions.EnableUiHangDetection` | `true` | Set false to keep exit/crash supervision without UI probing |
| `RuntimeOptions.UiHangTimeoutMs` | 15,000 ms | Consecutive failure interval; minimum 1,000 ms |
| `RuntimeOptions.UiHangStartupGraceMs` | 30,000 ms | Per-instance/resume grace; minimum zero |
| `RuntimeOptions.RestartDelayMs` | 1,000 ms | Replacement delay; minimum 200 ms |
| `RuntimeOptions.EnableHotkeys` | `false` | Explicit opt-in for supervisor global hotkeys |

Keep the provided RuntimeOptions object when changing individual values.
Replacing it with new WatchdogOptions() uses manual defaults, including
disabled UI detection and enabled hotkeys. Full normalization rules belong to
[configuration capture](#configuration-ownership-and-capture).

Configure copies and validates options. HostingMode must be a declared enum
value, HandshakeTimeoutMs must be positive and RuntimeOptions cannot be null.
TargetPath, TargetArguments, InitialProcessId and AttachToken are bootstrap-owned
and must remain unset/empty. Process-local LogSinks and Telemetry instances
cannot cross this configuration boundary. Invalid values throw ArgumentException
or its applicable subclasses. Retaining the callback object cannot mutate the
captured session.

A null callback throws ArgumentNullException. Configure before preparation,
during activation or while active throws InvalidOperationException; it does not
wait for a running session to end.

### Global controls and runtime reconfiguration

Alternatively, `WatchdogAutoBootstrap.Disable()` prevents startup or detaches
already active supervision while keeping the application running. Repeated
Disable calls are safe. `WatchdogController.Disable()` forwards the same global
operation, and `WatchdogController.Enable()` explicitly starts it again. While
disabled, Configure may change policy for the next session. All are static and
callable from any application component. `WatchdogController.Shutdown(exitCode)`
confirms detachment and calls Environment.Exit; finish application-owned cleanup
first. A detach failure throws instead of exiting into an unconfirmed restart
race. This differs from `WatchdogController.Stop()`, which still
terminates the target. `IsActive` means attachment was confirmed; it is not a
continuous liveness probe. `Warning` callbacks, Trace/standard error and the
bounded per-user `NekoLib/Watchdog/auto-bootstrap.log` report activation errors.
The application continues without claiming confirmed supervision after failure.

Normal return from Main automatically detaches. An escaping exception or abrupt
exit leaves recovery to the supervisor; Environment.Exit bypasses normal-return
cleanup. A supervisor-requested stop/restart takes precedence over automatic
normal-return detach. Startup before the UI callback is not supervised hang
detection. Configuration is snapshotted for a supervisor session; Configure
while active is rejected and does not mutate that running session; disable and
re-enable explicitly to use a new configuration.

The static controller requires no stored instance or main-window access.
Disable/Enable/Shutdown delegate to the automatic facade; Enable without
package preparation returns false and emits Warning. Disable and Shutdown may
throw InvalidOperationException or TimeoutException when activation/detachment
cannot safely complete. Shutdown exits only after confirmed detach.

To change a running policy from a settings action, perform the blocking work
off the UI thread:

```csharp
using NekoLib.Watchdog;
using System.Threading.Tasks;

public static class WatchdogSettings
{
    public static Task<bool> ApplyAsync(int timeoutMs)
    {
        return Task.Run(() =>
        {
            WatchdogController.Disable();
            WatchdogAutoBootstrap.Configure(options =>
                options.RuntimeOptions.UiHangTimeoutMs = timeoutMs);
            return WatchdogController.Enable();
        });
    }
}
```

Await the result, handle control exceptions and inspect Warning if Enable
returns false. Give this sequence one application-level owner: individual calls
are synchronized, but Disable/Configure/Enable is not an atomic transaction.
Warning callbacks run on the reporting thread; dispatch before updating UI.
Enable/IsActive confirms attachment at that moment; Ping/Status observes the
current supervisor.

### Generated-entry hooks

These additional public methods support generated entry or an explicitly
authored supervisor. Ordinary automatic consumers let the package call them:

| Member | Contract |
|---|---|
| `Prepare(WatchdogAutoBootstrapOptions)` | One-time private configuration snapshot before application entry; a second preparation throws InvalidOperationException |
| `TryRunSupervisor(string[], out int)` | Handles reserved supervisor invocation before application/UI initialization; false for ordinary arguments; recognized invalid invocation returns true with exit code 1 |
| `Activate()` | Generated native-loop activation; repeated calls are safe and respect Disable; use Enable for explicit reactivation |
| `CompleteApplication()` | Generated normal-return detach cleanup; must not run on fatal/abrupt exit |

Generated entry keeps the headless supervisor from initializing application UI.
A supervisor is a separate process from its target, even when both roles use
the same executable. A runtime inside the supervised process cannot recover
that process after it terminates.

`SameExecutable` is the default hosting mode after project opt-in.
`Sidecar` selects the existing Host and requires its direct same-version
package reference. Referencing the package
alone does not activate either mode. Ambiguous/unsupported entries produce
NEKOWDG001/NEKOWDG002 diagnostics. A Roslyn 4.12-compatible compiler (.NET 9 SDK
family or newer) is required. NEKOWDG003 warns when direct manual EnsureStarted
calls overlap automatic startup. Excluding the package analyzer is rejected with
NEKOWDG001; it cannot silently bypass the generated entry. Top-level statements,
trimming and NativeAOT are outside this first integration. See the
[accepted decision](../../watchdog-auto-bootstrap.md) for process boundaries,
configuration transfer, API review and qualification gates.

### UI-hang recovery

UI-hang recovery is enabled by automatic desktop bootstrap starting with
1.4.0. Its defaults are a 15-second consecutive failed-window-probe interval and
a 30-second initialization grace. Manual runtime options leave it disabled.
Configure may change this policy before activation, or while globally disabled:

```csharp
WatchdogAutoBootstrap.Configure(options =>
{
    options.RuntimeOptions.EnableUiHangDetection = true;
    options.RuntimeOptions.UiHangTimeoutMs = 15000;
    options.RuntimeOptions.UiHangStartupGraceMs = 30000;
});
```

The separate supervisor probes one discovered native window thread using a
bounded WM_NULL acknowledgement. It recovers a sustained unresponsive UI through
the existing graceful/forced restart path, including supervisor-preserving
termination of the initially attached tree. It does not depend on an application
worker sending a heartbeat. Status adds `uiResponsiveness`; its states are
`waiting`, `warming_up`, `responsive`, `unresponsive`, `no_window`, `unavailable`,
`paused` and `disabled`. The object records enabled policy, observed PID/HWND,
consecutive failure duration, effective timeout/grace and native error code.
Recovery logs `[ui_hang]` and sets `restartReason` to `ui_hang`.

Pause discards failure history; Resume grants fresh grace. Disable detaches and
stops probing, Enable starts a fresh session, and Shutdown retains its confirmed
detach-before-exit contract. A probe result from before pause/resume cannot commit
termination after the new session boundary. Successful probes, changed HWND/PID
or unavailable observations clear the failure interval. No observed window does
not imply a hang. Modal loops remain responsive; intentionally blocked UI work
longer than the policy is recoverable regardless of its business intent.
See the [accepted detector contract](../../watchdog-ui-hang-detection.md) for
native bounds, startup, worker-health and multi-dispatcher limits.

### Manual sidecar startup

The manual application path calls `WatchdogBootstrap.EnsureStarted` near the start
of `Main`. Bootstrap locates the deployed Host below the application base
directory, starts it, hands over the current process, and returns. The
application then uses `WatchdogController` to observe or control its own
supervisor.

```csharp
using NekoLib.Watchdog;

static void Main(string[] args)
{
    WatchdogBootstrap.EnsureStarted(args);
    // Continue the application's existing startup here.
}
```

This route directly deploys the same-version Host and leaves automatic entry
routing disabled. It keeps manual defaults, including disabled UI detection.
Choose automatic startup to transfer application policy to the external
supervisor without writing a custom supervisor. EnsureStarted calls in an
automatically routed application are diagnosed as overlapping bootstrap paths.

### Custom supervisor runtime

The advanced path hosts `WatchdogRuntime` directly in a custom supervisor
process:

```csharp
var options = new WatchdogOptions
{
    TargetPath = targetPath,
    EnableHotkeys = false
};

using (var runtime = new WatchdogRuntime(options))
{
    Console.WriteLine(runtime.PipeName);
    runtime.Start();
    runtime.WaitForExit();
}
```

This is a deliberate public extension, not Host-only infrastructure. The owner
must reach a terminal state. Stop and Dispose terminate the supervised target;
Detach ends supervision while leaving the target and its descendants running.
Each is terminal and idempotent; Dispose after an accepted Detach leaves the
target running. A stopped/detached runtime is terminal;
construct a new instance to supervise again.

`WatchdogController` is static and bound once to the current executable. It is
not a controller for arbitrary targets: only `ResolvePipeNameForTarget` and
`NotifyExceptionForTarget` accept another target path, and neither performs
control. A custom controller for a different target derives the pipe name and
sends the public `WatchdogCommands` constants through `NekoLib.Pipes` itself.

## Bootstrap and attach

This section describes the optional manual sidecar route,
`WatchdogBootstrap.EnsureStarted`. Automatic startup in either hosting mode
uses the [generated entry](#automatic-application-startup).

`EnsureStarted` is synchronous and bounded by one total handshake budget
(default 5,000 ms; the two-argument overload requires a positive value).

Before anything else it checks the recursion guard: if `NEKO_UNDER_WATCHDOG` is
present it returns immediately, without validating its arguments. The guard
reads the variable and, because .NET Framework reports an explicitly empty
process variable as null, also inspects the environment block for the key. A
process launched as a replacement always carries it.

A process-wide lock serializes concurrent in-process bootstrap calls. Inside
that lock the call:

1. resolves the current executable path and PID, and derives the target pipe
   name from the path;
2. spends a preflight slice — `min(500, max(1, budget / 4))`, further capped by
   the remaining budget — asking any already-running Host for `protocol_version`
   and then `attach_status`. A Host already supervising this exact PID means the
   call is satisfied and returns. A Host that answers with a different
   supervised PID, an error code, or an unparsable identity fails the call with
   an explanatory `InvalidOperationException`;
3. otherwise requires `<base>/NekoLib.Watchdog.Host/NekoLib.Watchdog.Host.exe`
   to exist, or throws `FileNotFoundException`;
4. generates a one-time token, re-encodes the supplied arguments with Windows
   command-line quoting, and starts the Host hidden with the sidecar directory
   as its working directory;
5. polls for the versioned attachment identity within the remaining budget,
   alternating a bounded `protocol_version` check and a bounded `attach_status`
   request with 50 ms pauses.

Success means the Host returned exactly `attached:v1:<pid>:<token>` for the
current PID and this call's token.

Failure is specific rather than generic:

| Condition | Result |
|---|---|
| Host answers with an unexpected protocol version or a protocol error | `InvalidOperationException` naming the observed and expected versions and instructing to align both package versions |
| Host process exited before confirming | `InvalidOperationException` naming the Host fatal-evidence path |
| Budget elapsed with a live Host | `TimeoutException` |
| Deployed Host missing | `FileNotFoundException` |
| Running Host supervises a different PID | `InvalidOperationException` naming both PIDs |

On any failure, bootstrap terminates the Host process **it launched** and could
not confirm. It never terminates a Host it did not start.

The launch command line is an internal contract between the coordinated
`NekoLib.Watchdog` and `NekoLib.Watchdog.Host` packages; its options, the
`protocol_version` exchange, and the attachment shape are owned by the
[Host reference](../WatchdogHost/REFERENCE.md).
Applications do not construct it.

## Configuration ownership and capture

The `WatchdogRuntime` constructor validates and captures a normalized internal
snapshot. It does not mutate `WatchdogOptions`, and later property or outer
`LogSinks` array changes have no effect on a constructed runtime. Sink and
telemetry objects are references owned by the caller; the runtime never disposes
them.

Construction rejects, in this order:

- a null options object (`ArgumentNullException`);
- a null, empty, or whitespace `TargetPath` (`InvalidOperationException`);
- an `InitialProcessId` below 1, an `InitialProcessId` without a non-blank
  `AttachToken`, or an `AttachToken` without an `InitialProcessId`
  (`InvalidOperationException`);
- a `TargetPath` that does not resolve to an existing file
  (`FileNotFoundException`).

Capture then normalizes:

| Value | Normalization |
|---|---|
| `TargetPath` | full path; must exist at construction |
| `WorkingDirectory` | full path; defaults to the target's directory |
| `TargetArguments` | `null` becomes empty |
| `LogPath` | full path; defaults to `watchdog.log` under the working directory **only when `EnableFileLogging` is true** |
| `MaxLogBytes` | at least 64 KiB |
| `MonitorPollMs` | at least 50 |
| `RestartDelayMs` | at least 200 |
| `GracefulKillTimeoutMs` | at least 0 |
| `ForceKillTimeoutMs` | at least 100 |
| `UiHangTimeoutMs` | at least 1,000 |
| `UiHangStartupGraceMs` | at least 0 |
| `PendingCrashRoot` | full path; defaults to `crash/pending` under the working directory |
| `BundleRoot` | full path; defaults to `crash/bundles` under the working directory |
| `LogSinks` | outer array cloned; `null` becomes empty |
| `PipeName` | derived from the captured target path; not settable |

`HeartbeatIntervalMs` and `MaxBundles` are captured verbatim. A non-positive
`HeartbeatIntervalMs` disables the heartbeat; a non-positive `MaxBundles`
disables retention deletion.

Capture creates the pending-crash root, the bundle root, and the log directory
best effort. A directory that cannot be created does not fail construction; the
unavailability surfaces when the corresponding operation runs.

The effective pipe identity is read from `WatchdogRuntime.PipeName`. That value
names the RPC endpoint; the event endpoint is its `.events` sibling, created by
`NekoLib.Pipes`.

`EnableHotkeys` defaults to `true` for compatibility. Set it before construction
for a headless or custom supervisor that must not claim process-wide keys.

## Lifecycle and terminal state

The lifecycle is one-shot and every transition is serialized by one lock:

```text
created -> starting -> running -> stopping -> stopped
```

- `Start` is admitted exactly once. A second call, or a call after `Stop`,
  throws `InvalidOperationException`.
- `Stop` before `Start` is terminal: the instance becomes permanently stopped
  and can never be started.
- Concurrent Stop, Detach and Dispose callers serialize on the same lock
  and observe the first accepted terminal policy. Dispose requests Stop;
  after Detach has completed, it has no further target-termination effect.
- Detach releases the runtime's threads, endpoints and handles while leaving
  the target and its descendants running. It cannot be resumed; construct a
  new runtime for a later supervision session.
- A failed `Start` performs terminal cleanup and rethrows. Cleanup after a
  failed start does **not** terminate an initially attached process, because the
  runtime did not start it; it does terminate a process the runtime launched.
- `WaitForExit` throws `InvalidOperationException` unless `Start` completed
  successfully, then blocks until complete terminal cleanup — not merely until
  the monitor loop ends.

`Start` performs, in order: claim the per-target instance slot, attach the
initial process when configured, create and start the current-user RPC/event
server, start the event publisher thread, log `[watchdog_start]`, start the
foreground monitor thread, and — when hotkeys are enabled — start the hotkey
thread and **block until it signals readiness**. Only then does the runtime
answer `attach_status` and enter `running`.

Terminal cleanup posts WM_QUIT to the hotkey thread, terminates the target for
Stop/Dispose or leaves it running for Detach, joins the monitor and hotkey
threads, disposes the target process handle,
completes the event queue, joins the event thread, disposes the RPC server, and
releases and disposes the instance semaphore.

Thread joins during shutdown are unbounded. The monitor's pause, restart-delay,
and crash-loop cooldown waits are all interruptible by the shutdown flag, so the
monitor exits promptly. A caller-supplied synchronous sink can still extend a
logging call and therefore shutdown; sinks must not block indefinitely.

## Process ownership

While running, the runtime owns:

- the current target `Process` handle;
- the per-target named semaphore `Global\NekoLib.Watchdog::<pipe-name>`, taken
  with a non-blocking acquire;
- the current-user RPC server and its event hub, admitting at most 8 RPC clients
  and 16 event subscribers;
- one foreground monitor thread (`WDG-Monitor`);
- one background event-publisher thread (`WDG-Events`); and
- one optional background hotkey thread (`WDG-Hotkeys`).

The monitor thread is foreground and keeps the hosting process alive until
shutdown. That is what lets the deployed Host block in `WaitForExit`.

Losing the instance semaphore means another runtime already supervises this
target. `Start` then optionally brings the existing target window to the
foreground — best effort, controlled by `BringToFrontOnStartIfRunning` — and
throws `InvalidOperationException`. A semaphore rather than a mutex is used
deliberately: the permit is released from whichever thread runs shutdown, which
is frequently not the thread that acquired it, and mutex ownership is
thread-affine.

Attaching to an initial process requires the PID to exist, to be alive, and for
its main module path to equal the captured `TargetPath` (full path, ordinal
case-insensitive). The attach path materializes the native handle while the
process is alive so its exit code stays observable after it terminates even when
no launcher retains another handle. Any failure throws
`InvalidOperationException` naming the PID.

Launched replacements start with `UseShellExecute = false`,
`CreateNoWindow = false`, the captured working directory and arguments, and
`NEKO_UNDER_WATCHDOG=1` added to the child environment. `TargetArguments` apply
to launched instances only; an attached initial process keeps the command line
it was started with.

## Supervision, restart, and crash-loop behavior

The monitor loop runs until shutdown:

1. While paused, it sleeps in `MonitorPollMs` slices.
2. It ensures a live target, launching one if needed. A launch failure is logged
   as `[child_start_failed]`, waits `RestartDelayMs`, and retries indefinitely —
   it never terminates the monitor thread.
3. It waits for the target in `MonitorPollMs` slices, emitting a `[heartbeat]`
   log and a telemetry publication when `HeartbeatIntervalMs` has elapsed. The
   heartbeat is therefore observed on a poll boundary, not on an exact timer,
   and only while a target is alive.
   It measures process existence through WaitForExit. Independently enabled
   UI-hang recovery samples the window between short wait slices and can
   terminate a sustained unresponsive target, even while its process and
   background control pipe remain alive.
4. On exit it records the exit code, logs `[child_exit]`, finalizes crash
   evidence, disposes the target handle, applies crash-loop accounting, waits
   `RestartDelayMs`, and publishes telemetry.

Crash-loop protection: an exit less than three seconds after start increments a
fast-crash counter; a longer run resets it. Five consecutive fast exits log
`[crash_loop] cooling 10s`, wait ten seconds, and reset the counter. That wait
is interruptible by shutdown.

`restartCount` counts actual replacement launches. It is zero for the first
supervised process in both attach and launch modes and increments only when a
later replacement starts.

Termination is two-stage. `TryKill` requests `CloseMainWindow()` and waits
`GracefulKillTimeoutMs`. If the process is still alive it starts the absolute
`Environment.SystemDirectory\taskkill.exe` path with `/PID <id> /T /F`, waits
`ForceKillTimeoutMs`, and disposes the helper process. Resolving the absolute
path is deliberate: the forced path never honors an alternate `taskkill` from
the process search path. Watchdog waits for exit even when `CloseMainWindow()`
returns false. If a windowless target exits during that wait, the supervisor
can finish early without forcing termination. `/T` terminates the
target's process tree, not only the target. The initially attached application
is an exception to the `/T` mechanism: `EnsureStarted` launches the Host as that
application's descendant, so `/T` would kill the supervisor too. On that first
attached process, Watchdog snapshots process parents and directly terminates
the target branch from leaves to root while excluding the Host and its branch.
If the snapshot fails, it forces only the target root rather than risking the
supervisor. Descendant enumeration remains best effort under concurrent process
creation/exit. Later replacement processes are launched by the Host and retain
the absolute `taskkill /T /F` mechanism. No public API or wire protocol changes.

Every stage of termination is best effort and swallows its own failures; the
graceful and forced attempts are logged.

## Control contract

`WatchdogCommands` publishes exactly six wire names: `ping`, `status`, `pause`,
`resume`, `restart`, and `stop`. `log_history`, `exception_notify`,
`protocol_version`, `attach_status`, `log_write`, `log_write_batch`, and
`update` are internal protocol names already wrapped by public APIs.

The legacy synchronous controller calls use a 1,500 ms connect timeout and a
3,000 ms request timeout per call. Automatic Enable/Disable/Shutdown use the
configured total handshake/detach budget. Avoid blocking a live UI thread:

| Member | Result |
|---|---|
| `Disable()` | Confirms detach and keeps the application running; returns void and propagates activation/detach failures |
| `Enable()` | Starts/reuses prepared automatic supervision; Boolean attachment result and Warning on activation failure |
| `Shutdown(int exitCode = 0)` | Confirms Disable then calls Environment.Exit with the requested code; failed detach propagates without exiting |
| `Ping()` | `true` only for `pong` |
| `Status()` | serialized status evidence, or `error=watchdog_not_running` on timeout, `error=pipe_io` on any other transport failure, or `error=<protocol-code>` for a structured error |
| `Pause()` | `true` only for `paused` |
| `Resume()` | `true` only for `running` |
| `Restart()` | `true` only for `restarting` |
| `Stop()` | `true` only for `stopped` |
| `await RequestStopAsync()` | `WatchdogStopResult` for this request ID; a 60-second acceptance budget covers connection and queueing |
| `NotifyException`, `NotifyExceptionForTarget`, `NotifyLog` | fail-soft; never throw for pipe or protocol failure |

The acknowledgement describes command **acceptance**, not completion:

- `pause` and `resume` are applied before the reply.
- `restart` attempts termination of the current target before replying; the
  replacement launches after `RestartDelayMs`.
- `stop` replies first and performs shutdown on a pooled thread after a short
  delay. A `true` result therefore means the Host accepted the request, not that
  supervision has already ended. Poll `Ping` to observe the endpoint closing.

`RequestStopAsync()` uses the separate internal `request_stop` command. The
caller sets a deadline using the machine-wide monotonic performance counter
before connecting. The supervisor checks the deadline when the worker claims
shutdown under its lifecycle lock. A worker reaching that point after expiry
skips shutdown, including when the timer callback itself ran late.

- `Accepted` means the worker took ownership before the deadline. Process
  cleanup can finish later. The Host gives the response a chance to flush.
- `Expired` confirms this request cannot stop the target, even if its queued
  callback runs later.
- `Rejected` means the Host declined the request, already has another active
  stop request, or supports only the legacy command.
- `Unknown` means the caller could not verify the outcome. If the direct reply
  is lost or is still pending at the deadline, the controller queries
  `stop_receipt` once with the same ID. During that three-second window it can
  also receive the original reply. The Host retains the latest request in memory.
  A missing endpoint or receipt cannot prove success. The controller never
  resubmits the stop automatically.

The runtime answers the internal `update` command with a structured pipe
**error** whose code is `not_implemented`. This exists only so a coordinated
Host/library pair answers deterministically; the library exposes no update
option and no supported update command. Update orchestration requires a separate
design and is explicitly not an experimental Watchdog feature.

## Log forwarding and subscriptions

`WatchdogPipeLogSink` is a public `NekoLib.Core.Logging.ILogSink` adapter.
Construction starts one background flush thread (`WDG-LogFlush`) and normalizes
invalid bounds to their minimums rather than rejecting them. `Write` never waits
for pipe I/O: it enqueues into a bounded local queue and increments cumulative
`DroppedCount` only when that queue is full. Entries are sent in batches so one
connection is amortized over many entries. Transport failures are swallowed.
Disposal completes the queue and waits at most three seconds for the flush
thread; it does not promise delivery of queued entries, and entries abandoned at
disposal or lost in a failed batch are **not** counted by `DroppedCount`.

The runtime deliberately skips any configured `LogSinks` element that is a
`WatchdogPipeLogSink`. Such a sink would push the runtime's own entries back
onto the control pipe, and the runtime would record them again. Placing one in
`WatchdogOptions.LogSinks` is therefore silently ineffective; use it in the
supervised application, not in the supervisor.

Entries received over the wire from `NotifyLog`, the internal batch path, or a
`WatchdogPipeLogSink` are recorded into the runtime's own stream without being
re-emitted to sinks, which closes the same loop from the other direction. Such
an entry is recorded at **info** severity regardless of its original level; the
original level and the category travel in the entry's metadata. The exception
text is transmitted but is not retained by the runtime.

The runtime keeps the latest 300 structured log entries for replay and emits
live log events through Pipes. `SubscribeLogs` first performs synchronous replay
on the subscribing thread, then starts a live listener whose callbacks run on
the event-client thread. **The handoff is not gapless**: entries produced
between the end of replay and the start of the live listener can be missed.
Ordering is preserved within replay and within the live stream, but not across
the handoff. Each application callback is exception-isolated, individually, in
both phases. `SubscribeLogLines` is `SubscribeLogs` projected to the
preformatted line, or the message when no line is present. The returned handle
is caller-owned and stops the live subscription when disposed; it does not undo
replay.

`WatchdogController.LogEvent` carries `TsUnixMs` plus nullable `Level`, `Msg`,
`Line`, and `MetaJson`. `MetaJson` is compact raw JSON text for an object,
array, scalar, or string, and is null when metadata is absent or JSON null. It
never exposes a Newtonsoft `JToken` or a `System.Text.Json.JsonElement`.

## Bounded events, counters, and status

Runtime log and telemetry events enter one 1,024-item FIFO queue drained by the
single event thread, which publishes each event with a 1,000 ms bound.
Supervision never blocks to make diagnostics lossless.

Queue-full drops are counted, and a warning is written on the first drop and
then every thousandth. That warning is written directly to the file log and to
configured sinks, bypassing the saturated queue.

`Status()` exposes cumulative, non-resetting counters that distinguish the loss
boundaries:

| Field | Meaning |
|---|---|
| `historyEvictions` | entries evicted from the 300-entry replay history |
| `eventQueueDropped` | events rejected because the producer queue was full |
| `eventPublishFailures` | queued events whose bounded publish attempt failed |
| `eventsDropped` | compatibility alias for `eventQueueDropped` |
| `restartCount` | replacement launches after the first supervised process |

Status also reports `state` (`running`, `paused`, or `stopped`), `uptimeMs`,
`childUptimeMs`, `restartReason`, `childPid`, `attachedInitialProcessId`,
`lastExitCode`, and a `metrics` object carrying the Pipes server, event, and
error snapshots with the Pipes module's cumulative snapshot semantics.

`WatchdogPipeLogSink.DroppedCount` is scoped to that sink's own queue and is not
part of status.

Telemetry, when supplied, receives one completed `Watchdog` operation per log
entry (`watchdog.log`) and per publication (`watchdog.telemetry`), with the
payload as a dimension. Telemetry failures are swallowed.

## Crash evidence

Crash finalization is runtime-owned internal implementation, not an independent
public filesystem API. It runs after every non-shutdown target exit when
`EnableCrashBundling` is true.

The newest `crash-*` directory under `PendingCrashRoot`, selected by creation
time, is copied recursively into `BundleRoot/bundle-<utc-timestamp>`. The
runtime then adds, each optionally:

- `watchdog-status.txt` — the serialized status snapshot;
- `watchdog.log.tail` — the last 600 lines of the runtime log, when file logging
  is enabled and the log exists;
- `manifest.json` — schema version 1, bundle ID, UTC timestamp, application and
  Watchdog version blocks, the restart reason and count, the checksum flag, and
  one entry per top-level bundle file with its name, size, and — when
  `EnableBundleChecksums` is true — its SHA-256.

The pending directory is then deleted and `MaxBundles` retention is applied to
the bundle root, newest first.

The internal outcome is `complete`, `partial`, or `failed`, plus a separate
no-pending result. Optional status, tail, manifest, pending-cleanup, and
retention failures produce a partial outcome and a truthful log entry naming the
failed parts. A mandatory copy or setup failure produces a failed outcome.
Reporting-callback exceptions are isolated and can never replace the outcome,
and the manifest is emitted by the target's JSON serializer, so control
characters are escaped correctly.

The restart reason recorded in the manifest is the reason carried by a preceding
`exception_notify` when one arrived, and `child_exit` otherwise. The
notification flag is reset after every finalization so one crash's reason cannot
contaminate the next.

The runtime supplies the Watchdog version and status callbacks but supplies no
application-version callback, so `application.version` in a runtime-produced
manifest is always null. Producing the pending `crash-*` content is the
application's responsibility — typically through `NekoLib.Diagnostics` — and is
outside this boundary.

## Hotkeys

When `EnableHotkeys` is true the runtime creates a message-only window on a
dedicated thread and attempts three fixed process-wide registrations:

| Key | Action |
|---|---|
| Ctrl+Alt+P | pause supervision |
| Ctrl+Alt+R | resume supervision |
| Ctrl+Alt+Q | stop the runtime and the supervised target |

Registration failure is written to configured local logging with the Win32 error
code; it does not fail startup. `Start` waits for the hotkey thread to signal
readiness, so a failure to create the window does not hang startup. There is
intentionally no public hotkey binding model, and the chords are not
configurable.

## Security boundary

RPC and event endpoints explicitly use `PipeAccessPolicy.CurrentUserOnly` on
both targets. This prevents ordinary cross-user access. It is **not**
authentication or authorization against a hostile process already running as the
same user: any such process can open the endpoint and issue `pause`, `restart`,
or `stop`, inject crash and log records, or read status and history. Command
dispatch is by name only; there is no per-command authorization, caller
allowlist, or session protocol.

The deterministic pipe name is the lowercase full target path hashed with SHA-1
and truncated to 16 hexadecimal characters. It is stable target identity, not a
secret, and a same-user process can compute or squat it. The attach token is
bootstrap correlation, not a credential: it is returned over the same
unauthenticated endpoint by `attach_status`, and PIDs and command lines are
observable.

The application or installer owns filesystem ACLs on the application, working,
log, and crash directories, binary signing and integrity, elevation topology,
and service identity. Watchdog provides no remote control, credentials, replay
protection, or privileged administration, and adding any of them requires an
accepted threat-model change rather than a new option.

Log, status, and crash payloads are transmitted and written verbatim. A secret
placed in a log message, a telemetry dimension, or pending crash content is
disclosed to whoever can open the endpoint or read the bundle directory.

## Extension points and non-goals

Deliberate extension surfaces:

- `WatchdogRuntime` plus `WatchdogOptions` for a custom supervisor process;
- `WatchdogPipeLogSink` as an `ILogSink` in an application's logging pipeline;
- `WatchdogOptions.LogSinks` and `WatchdogOptions.Telemetry` for
  application-owned observation of the runtime's own stream;
- `WatchdogCommands` plus `WatchdogController.ResolvePipeNameForTarget` for a
  controller written directly against `NekoLib.Pipes`.

Not provided, by decision: update or self-update orchestration, remote or
cross-machine supervision, fleet control, authentication or authorization,
supervision of more than one target per runtime instance, a configurable hotkey
model, Watchdog self-supervision, and Host deployment. The library also emits no
Inspection instrumentation; the broad rollout remains frozen in
[`ROADMAP.md`](../../../ROADMAP.md).

## Target differences

Behavior is intentionally identical across targets. The differences are:

| Concern | `net481` | `net9.0-windows7.0` |
|---|---|---|
| JSON | Newtonsoft.Json 13.0.3 package dependency | platform `System.Text.Json` |
| Platform annotation | none | `SupportedOSPlatform("Windows7.0")` |
| Missing-XML-comment diagnostic | suppressed by `NoWarn 1591` | active |
| Recursion guard | also inspects the environment block, because an explicitly empty variable reads as null | variable read is sufficient |

The public surface, the wire vocabulary, the acknowledgement strings, the
counters, and the crash-bundle layout are the same on both.

## Verification

```powershell
dotnet test tests\NekoLib.Watchdog.Tests\Unit\NekoLib.Watchdog.Tests.Unit.csproj -f net481 -m:1
dotnet test tests\NekoLib.Watchdog.Tests\Unit\NekoLib.Watchdog.Tests.Unit.csproj -f net9.0-windows -m:1
.\eng\verify-public-api.ps1 -PackageId NekoLib.Watchdog
```

The focused suite starts real child processes and binds real named pipes despite
its `Unit` project location, and it covers the Host argument parser and fatal
log as well, which belong to the deployment boundary rather than to this one.
The [deployed-Host crash and recovery scenario](../../../runtime_tests/Watchdog/CrashRecovery/README.md)
adds unattended supervision across real deployment and IPC boundaries, and the
[interactive supervisor scenario](../../../runtime_tests/Watchdog/Supervisor481/README.md)
is the only exercise of the advanced in-process composition.

[`VALIDATION_REQUIREMENTS.md`](VALIDATION_REQUIREMENTS.md) owns the evidence
contract derived from the profiles the [manifest](MANIFEST.md) inherits;
[`VALIDATIONS.md`](VALIDATIONS.md) records what has actually run and what has
not. Confirmed defects live in [`ISSUES.md`](ISSUES.md) and unverified
observations in [`FINDINGS.md`](FINDINGS.md); neither is scheduled work until it
is promoted to [`TODO.md`](../../../TODO.md).

In the [local 2.0 VM run](VALIDATIONS.md#wdg-valevid-20261128-002), Watchdog
denied a second authenticated Windows account access to its RPC and event
endpoints on both targets. This observation was carried forward from a local
candidate with unchanged endpoint protection. Access across elevation levels
within one account remains unverified. Global hotkey registration
and window activation have not been exercised. The 1.2.1 desktop package
campaign executes actual forced termination after graceful-close vetoes,
checks descendant cleanup and supervisor survival, and observes the absolute
system `taskkill` replacement-tree path on both targets. That automated runtime
evidence is recorded in [`VALIDATIONS.md`](VALIDATIONS.md); it is not a human
interactive or UI-hang-detection claim.

For the later 1.4.0 native UI policy, the
[public qualification record](../../stable-release-1.4.0-public-qualification.md)
owns the completed four-way desktop matrix and both hosting modes. That evidence
is separate from the earlier 1.2.1 campaign and the conditional security,
hardware/provider and soak coverage above.
