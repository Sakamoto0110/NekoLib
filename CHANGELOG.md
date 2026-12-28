# Changelog

**Kind:** reference

**Lifecycle:** current

**Subject:** consumer-visible package, public API, compatibility, and migration
changes

This changelog follows the rules in
[`docs/public-api-release-policy.md`](docs/public-api-release-policy.md).
`TODO.md` owns open work; historical implementation and validation narratives
remain under `docs/history/`.

## Unreleased

## 3.1.0

Upgrade the NekoLib packages together. The four new packages are
`NekoLib.Mcp.Generators`, `NekoLib.Mcp.AspNetCore`, `NekoLib.Http.Contracts`
and `NekoLib.Http.AspNetCore`. The two hosting packages require .NET 10.
Both client libraries continue to target .NET Framework 4.8.1 and .NET 9.

### MCP

| Area | What changes for you |
| --- | --- |
| Registration | Build one `McpToolRegistry` and share the executor between STDIO and HTTP when calls must use the same instance and concurrency limits. Independent executors keep their own queues. |
| Discovery | Add the [optional C# analyzer](docs/modules/Mcp/GENERATOR.md) per assembly and register its catalog explicitly. Combine it with reflection, manual tools and supplied instances. Explicit settings override individual attribute values. |
| Access | The [HTTP adapter](docs/modules/Mcp/HTTP.md) authenticates each request through your application. Its endpoint and tool policies limit discovery and calls independently. Existing STDIO registration remains available. |
| Cancellation | A call can be cancelled while queued. The execution timeout starts after admission. A running handler holds its slot until it finishes. A lost response has an unknown outcome and calls are never automatically replayed. |
| Reliability | The registry checks required service instances before invoking constructors. Inherited methods use one configuration. Closed clients reject new requests and concurrent disposal shares completion. |

### HTTP

| Area | What changes for you |
| --- | --- |
| Streaming | [Read responses incrementally or upload a stream](docs/modules/Http/REFERENCE.md#streaming-and-lifetime). Dispose open responses and event readers. Existing buffered calls remain available. |
| Typed routes | [Share an explicit request contract](docs/modules/Http/HOSTING.md) between clients and a .NET 10 server. Ordinary routes, server-sent events and MCP can use the same listener. A tool registration creates no REST route. |
| Validation | The server rejects duplicate JSON properties, repeated charset parameters and malformed numeric input. SSE headers are sent before the publisher runs. Apply access checks and custom headers first. |
| Response handling | HEAD and 304 respect actual body size. Cancelled uploads release pending response reads. An early HTTP rejection preserves its response body. |

### Upgrade from 3.0

- Keep `System.Text.Json` at 10.0.16 or a compatible later version when pinning
  dependencies. Republish the application and deploy the complete output.
  On net481, default desktop builds generate the binding redirects.
- The [net481 upgrade check](runtime_tests/Mcp/PackageUpgrade/README.md)
  also supports staging a standard 3.0.0 MCP deployment without recompiling.
- Keep analyzer packages private to the projects that generate catalogs.
  Install the ASP.NET Core adapters only in applications that host endpoints.

## 3.0.0

[GitHub release](https://github.com/Sakamoto0110/NekoLib/releases/tag/v3.0.0) · [NuGet](https://www.nuget.org/packages/NekoLib.Core/3.0.0)

Upgrade the NekoLib packages together. Navigation consumers must rebuild.
The four new packages are `NekoLib.Mcp`, `NekoLib.Navigation.WinForms.Design`,
`NekoLib.Navigation.Wpf.Design` and `NekoLib.Navigation.Generators`.

### Navigation

`NekoLib.Navigation`, `NekoLib.Navigation.WinForms` and `NekoLib.Navigation.Wpf`
support independent navigation in multiple windows or panels. Each host keeps
its own history, session, overlays and timers.

- **Breaking API changes.** Rebuild consumers. Keep the `NavigationHost`
  returned by `PageNavBootstrap.Start()`, replace `NavigationService.Current`
  with `NavigationService.CurrentPage` and migrate all eight navigation
  events to `(sender, e)` handlers.
- **Routing.** Use a fixed host for a specific window. Static calls follow
  the selected host. Indexing `NavigationService.TargetHost[id]` changes the
  selection, while `TryGetHost` only looks up the host.
- **Loading screens.** Startup selects one global mask per host after all
  registrations. If multiple custom masks qualify, choose one with
  `UseGlobalLoadingMask<TMask>()` before `Start()`.
- **Shutdown.** Cleanup errors now reach the caller. The native surface
  stays reserved until cleanup succeeds. Inside a navigation callback,
  request shutdown and let the owner await completion.
- **Success logs.** The runtime creates a `PageLogEntry` for a successful
  navigation when that host has a subscriber or a diagnostics sink.
- **Optional authoring packages.** The WinForms and WPF Design packages
  provide `NavigationPanel` and `LoadingMask`. The opt-in C# analyzer
  generates a page-discovery catalog. Runtime metadata, factories and
  explicit registration continue to use the existing bootstrap.

See the [Navigation changelog](docs/modules/Navigation/CHANGELOG.md#300)
and the [migration from 2.0](docs/modules/Navigation/migrations/host-binding.md)
for event, ownership and shutdown examples.

### Data

- `IBatchGateway` executes ordered DML in a transaction. Portable batches
  are the default. Native batching is an explicit choice and depends on the
  target, provider and command shape. An existing transaction remains the
  caller's responsibility.
- Compile fixed INSERT, UPDATE, DELETE and SELECT shapes for reuse within
  one gateway context. DTO reads reuse mapping plans.
- Query events construct their payloads on demand. Data redacts SQL and
  omits results by default.
  [Data changelog](docs/modules/Data/CHANGELOG.md#300)

### MCP

- The single `NekoLib.Mcp` package provides typed tools and standard-stream
  client and server APIs on `net481` and `net9.0`. Configure tools
  explicitly or discover marked methods before opening the transport.
- Opt in to endpoint timing and request correlation. Execution deadlines are
  cooperative. The client opens a fresh session to reconnect.
  [MCP reference](docs/modules/Mcp/REFERENCE.md)

## 2.0.0

**Released:** 2026-11-28. [GitHub release](https://github.com/Sakamoto0110/NekoLib/releases/tag/v2.0.0) · [NuGet](https://www.nuget.org/packages/NekoLib.Core/2.0.0)

See the [2.0.0 release notes](docs/release-notes-2.0.0.md) for
the removed signatures and upgrade steps. The [known issues and qualification limits](docs/release-notes-2.0.0.md#known-issues-and-qualification-limits) summarize earlier timing observations and the coverage of the published release.

- `NekoLib.Watchdog` adds `RequestStopAsync()` with a 60-second acceptance deadline and a request-specific receipt. An expired stop cannot execute later. See the [control contract](docs/modules/Watchdog/REFERENCE.md#control-contract).
- `NekoLib.Watchdog.Host` now removes its sidecar from both the build output and the configured publish directory on `Clean`. When publishing with `-o`, pass the same directory to `dotnet clean -p:PublishDir=...`.
- `NekoLib.Data` removes four QueryBuilder overloads deprecated since `1.1.0`:
  dictionary-based `InsertInto` and `Update`, condition-template `Where`, and
  string-typed `Join`. Migrate to `Value`, `Set`, structured `Where` or
  `WhereTrusted`, and `JoinOn` or `JoinTrusted`, then rebuild consumers.
  This is a breaking source and binary change on both targets. See the
  [migration guide](docs/modules/Data/migrations/querybuilder-structured-api.md).
- `NekoLib.Navigation` directs callers to `PageNavBootstrap.Start()` and
  `NavigationService.Shutdown()` when a mounted-context property is read
  outside the active lifetime or a second bootstrap is attempted.
- `NekoLib.Navigation` adds `NavigationService.NotifyUserInteraction()` for
  input outside the observed host, rejects stale inactivity ticks after renewal,
  and dismisses open popovers before showing Idle after automatic sign-out.
  See the [idle timeout contract](docs/modules/Navigation/REFERENCE.md#idle-system).
- `NekoLib.Navigation` cancels open prompts on session sign-out or before
  presenting Idle. Prompts can implement `IPromptDraftState` to prefill the
  next opening on the same page after a signed-in visit to Idle. [Prompt issue](docs/modules/Navigation/ISSUES.md#nav-issue-004)
- `NekoLib.Navigation` adds `PageNavBootstrap.UseSessionTimeout(TimeSpan)` to
  opt in to a fixed authenticated session lifetime. Expiration signs out and
  opens Idle even during continuous use. [Session timeout contract](docs/modules/Navigation/REFERENCE.md#maximum-authenticated-session-lifetime)
- `NekoLib.Navigation` accepts `TimeSpan` in `UseIdleTimeout` and continues to
  support the existing overload in milliseconds. [Idle configuration](docs/modules/Navigation/REFERENCE.md#idle-system)
- `NekoLib.Diagnostics` clarifies the existing crash-report defaults.
  Folder writing is enabled by default and requires a configured
  `CrashRootDirectory` for the text report. `DumpWriter` defaults to null.
  Configure `UseMiniDump()` before constructing the handler to request a
  native Windows dump.
- `NekoLib.Inspection` fixes shared snapshot budgeting. After a provider times
  out, the capture marks all remaining providers as timed out and skips their
  callbacks. The 2.0 Core and Inspection XML specifies one budget for provider
  waits. Callers requiring an end-to-end deadline must enforce it separately.
  [Inspection snapshot timing](docs/release-notes-2.0.0.md#inspection-snapshot-timing) · [Prior behavior](docs/modules/Inspection/ISSUES.md#insp-issue-001)

## 1.4.0 — compatible minor released 2026-11-24

- **Watchdog UI-hang recovery:** automatic desktop bootstrap enables bounded
  external window-message probes. Configurable timeout/startup grace, native
  responsiveness status and the existing restart path recover a sustained UI
  hang without application Main calls. Manual runtimes remain opt-in. See the
  [policy and migration contract](docs/watchdog-ui-hang-detection.md).

## 1.3.0 — compatible minor released 2026-11-24

- **1.3 compatible minor:** opt-in Watchdog auto bootstrap for WPF/WinForms,
  same-executable supervisor mode, optional startup configuration/cancellation,
  global Disable/Enable/Shutdown and nonterminating Detach. Existing sidecar/manual defaults remain available.
  See the [accepted integration decision](docs/watchdog-auto-bootstrap.md).
  Automatic UI-hang detection remains a separate next step.

## 1.2.1 — compatible patch released 2026-11-24

- **1.2.1 compatible patch:** native interaction blockers hold background views
  disabled across enabled-state binding refreshes. WinForms also restores the
  current Enabled binding value and original update mode without writing modal
  state into the view model. Public APIs and accepted manifests are unchanged.
  See the [modal binding correction](docs/desktop-readiness-1.2.1.md) and
  [stable release evidence](docs/stable-release-1.2.1.md). Upgrade the entire
  coordinated family, including Watchdog and Host, to 1.2.1.

## 1.2.0 — compatible minor packages published 2026-11-24

Superseded by 1.2.1 for desktop readiness; published 1.2.0 bytes remain immutable.

- **1.2.0 compatible minor:** additive scoped `WindowsCrash.HookWpf` and explicit
  `InteractionObservationMode` observer overloads and bootstrap
  `UseInteractionObserver` factory; existing constructors and
  WinForms crash policy remain available. WPF toolkit focus now marshals worker
  requests. Dispatcher shutdown rejects worker execution and runtime teardown
  returns dispatch failures instead of mutating native UI off-thread. Await
  shutdown before destroying the UI owner. See the
  [compatibility and migration decision](docs/desktop-readiness-1.2.0.md).
- **NekoLib.Watchdog — bootstrap restart correction:** forced termination of the
  initially attached application's tree now preserves the Host's own branch,
  preventing the first manual restart/stop from killing its supervisor. Later
  replacement tree termination, public APIs and Host protocol remain unchanged.

## 1.1.0 — compatible minor released 2026-08-31

NekoLib `1.1.0` is the approved first compatible minor of the coordinated stable family.
It adds the structured QueryBuilder and explicit temporal type-adaptation
surfaces, retains all four replaced QueryBuilder overloads as warning-only
compatibility shims, and removes no stable API. Every package remains aligned
on one family version; exact package provenance and hashes are recorded in the
[`1.1.0` stable release record](docs/stable-release-1.1.0.md).

### Public API

- **NekoLib.Data — additive stable API with warning-only deprecations, targeting
  the next compatible minor after `1.0.0`.** `QueryBuilder` now provides the
  canonical `InsertInto(...).Value(...)`, `Update(...).Set(...)`, structured
  `Where(...)`, `JoinOn(...)`, `WhereTrusted(...)`, and `JoinTrusted(...)`
  surface with `QueryOperator` and `QueryJoinType`. The replaced dictionary,
  condition-template, and raw-join overloads remain available with
  `Obsolete(error: false)` and may be removed only in `2.0.0` or later. Named
  and positional binding behavior is unchanged. See the
  [QueryBuilder migration guide](docs/modules/Data/migrations/querybuilder-structured-api.md).
- **NekoLib.Data — explicit write and DTO temporal type adaptation.** Structured logical
  parameters now support exact promotion and decay rules. Gateway options add
  default `ExplicitOnly` promotion, strict-or-fallback decay, explicit lossy
  authorization, and disabled/lazy/preload schema discovery. The concrete
  gateway provides single-flight schema preload/refresh/clear controls and a
  sanitized, instance-scoped `OnTypeAdaptation` hook. Adaptation completes
  before one database dispatch, reports once per logical parameter across named
  and positional binders, supports ordered representation fallbacks ending in
  an explicitly formatted temporal string, never infers raw-SQL schema, and
  never retries a mutation after provider failure. Hook attempts include the
  selected formatter and culture but never the value. DTO gateway reads now
  report lossless temporal conversions and require a DTO-property rule plus
  `AllowExplicitAndReport` before discarding an offset, precision, kind, or
  formatting intent. Exact DTO types and non-temporal mapping remain unchanged;
  arbitrary temporal parsing is no longer inferred. See the
  [Data type-adaptation migration guide](docs/modules/Data/migrations/data-type-adaptation.md).

### Behavioral corrections

- **NekoLib.Logging — compatible budget-enforcement correction.** A sink that
  exhausts `Logger.Flush(timeout)` now stops admission of later sink flushes
  immediately. The returned result remains `false`, signatures and accepted API
  manifests are unchanged, and no migration is required.

### Documentation and packaging

- All 15 managed library packages now carry matching XML documentation beside
  every target assembly. The comments describe accepted behavior and consumer
  extension seams but do not replace the normative module references, compiled
  API baselines, tests, or runtime evidence.
- Public XML comments were corrected across the coordinated family without
  changing compiled signatures or runtime behavior. `NekoLib.Watchdog.Host`
  remains a deployment package and carries no managed public-API XML asset.

## 1.0.0 — stable baseline declared 2026-08-21

NekoLib `1.0.0` is the first stable coordinated family support baseline. The
qualifying immutable local candidate is `1.0.0-local.22`, built from clean
source commit `7090e40eed7c6b888ce8da732f21cbe10f1a936c`. The accepted compiled
API manifests and Watchdog Host deployment contract at that commit are the
initial stable baselines. `IInspectionRecorder.RegisterAction` remains
explicitly experimental under `NEKOEXP0001`; the other accepted public and
protected surfaces are stable under the release policy.

The coordinated `1.0.0` package set was materialized locally from clean source
commit `db63529cafce11690a18a595e4abc6c0610b9b8e` through the complete
canonical package flow. The annotated `v1.0.0` Git tag points to that
package-source commit. The 16 main packages and 15 symbol packages were
subsequently published to
NuGet.org through trusted publishing, and the GitHub Release retains the exact
approved assets. Package hashes and qualifying evidence are recorded in
[`docs/stable-release-1.0.0.md`](docs/stable-release-1.0.0.md).

### Public API

- **NekoLib.Navigation family — breaking, additive, and behavioral pre-stable
  candidate correction for the first `1.0.0` stable family release.** The
  intentional static facade remains, but `SwitchPage` now accepts
  `NavigationArgs?` directly and returns a call-scoped `NavigationResult` for
  success, denial, and redirect. Removed ineffective request-mode factories,
  transient aliases, forged public back requests, the nonfunctional
  `UseRegistered`, inert presentation/timeout-target metadata, two unused page
  interfaces, and `DefaultUserContext`. Registration rules now compose and
  descriptors copy their collections. Guard attributes honor `RedirectTo`
  uniformly and role/permission/session inputs are validated and copied.
  History is a top-first read-only snapshot surface; framework evidence can be
  subscribed to but no longer fabricated through public constructors, emitters,
  or sinks. Optional payload, state, result, event, and platform-factory
  nullability now matches runtime behavior. The WinForms and WPF adapter events,
  default loading masks, protected shown hooks, and typed prompt completion now
  also declare their nullable runtime values. WinForms renamed the timer named
  argument from `intervalMilis` to `intervalMillis`, removed the blocker-to-host
  conversion, and retains the simple runtime type-name fallback introduced before
  F1. WPF retains the prefixed observer/subscription replacements for two removed
  dead duplicate types, stabilizes virtual disposal on its four surface bases,
  and documents its dispatcher-shutdown inline teardown fallback. Lifecycle
  ordering, the navigation gate, guard bound, redirect correlation, rollback,
  caching, surface behavior, passive Inspection, targets, and dependencies remain
  unchanged. See the [F1-NAV migration guide](docs/modules/Navigation/migrations/f1.md).
- **NekoLib.Watchdog.Host — breaking and behavioral pre-stable deployment
  correction for the first `1.0.0` stable family release.** The Host remains a
  separate framework-dependent tools/build package with no compile-time API,
  but deployment is now direct-only: the accidental `buildTransitive` asset was
  removed, so each executable must reference the Host package explicitly.
  Coordinated Host/library pairs now use internal protocol v1 with a required
  launch version, version check, and `attached:v1:<pid>:<token>` identity;
  stale or mismatched pairs fail clearly. Explicit working directories must
  exist before supervision. Fatal startup evidence moved from an unbounded
  relative sidecar file to a fail-soft per-user LocalApplicationData log with a
  256 KiB active bound, one backup, UTC timestamp, and process identity. The
  AnyCPU `net481` and framework-dependent x86/x64 .NET 9 payload roots, owned
  output directory, opt-out property, runtime requirements, and cooperative
  same-user security boundary remain. See the
  [F1-WDOG-HOST migration guide](docs/modules/WatchdogHost/migrations/f1.md).
- **NekoLib.Watchdog — breaking, additive, and behavioral pre-stable candidate
  correction for the first `1.0.0` stable family release.** Retained
  `WatchdogBootstrap` as the ordinary application entry and
  `WatchdogRuntime` as a deliberate advanced supervisor surface. Runtime
  construction now captures normalized configuration without mutating the
  caller's `WatchdogOptions`, copies the sink array, exposes the effective
  `PipeName`, and implements one terminal, race-safe start/wait/stop/dispose
  lifecycle. Removed the ineffective `Stop(bool)` distinction, unsupported
  update options, obsolete raw-log server, and public implementation helpers;
  internalized batching and Host-only protocol constants. Mutating
  `WatchdogController` operations now return whether the exact acknowledgement
  was accepted; notification remains fail-soft. `LogEvent.Meta` became nullable
  serializer-neutral `MetaJson`, and nullable event fields now match wire data.
  Added `WatchdogOptions.EnableHotkeys`, defaulting `true`, with observable
  registration failure when enabled. Shutdown now interrupts crash-loop
  cooldown, drains owned workers, disposes process handles, and resolves the
  system `taskkill.exe` explicitly. Status evidence distinguishes history
  eviction, event-queue drops, and publish failures; crash finalization records
  complete, partial, or failed outcomes internally. Targets, dependencies,
  deterministic target identity, current-user pipe policy, cooperative
  same-user security model, and separate Host packaging remain unchanged. See
  the [F1-WDOG migration guide](docs/modules/Watchdog/migrations/f1.md).
- **NekoLib.Pipes — breaking, additive, and behavioral pre-stable candidate
  correction for the first `1.0.0` stable family release.** Removed the no-op
  `IDisposable`/`IAsyncDisposable` surface from stateless `PipeClient`; each
  `SendAsync` still owns and closes its stream, so remove `using` around the
  client. Sealed `SimplePipeMetrics`; custom collectors implement
  `IPipeMetrics`. Added cross-target `ShutdownAsync` to `PipeServer`,
  `PipeEventHub`, and `PipeEventClient`, made their lifecycle terminal and
  race-safe, corrected modern async disposal, and added modern server async
  disposal. Constructors now capture and validate options instead of retaining
  live mutable configuration. Metrics callback exceptions are isolated from
  transport outcomes. Oversized events are rejected before enqueue without
  disconnecting subscribers or incrementing `Published`. `PipeEventClient`
  gained isolated `OnError` observation and now raises `OnDisconnected` only
  for an established connection. Added `PipeErrorCodes` for the four framework
  wire codes, and made in-flight `net481` connect observe cancellation. The
  target-specific `JToken?`/`JsonElement?` payload contract, `net481`
  Newtonsoft.Json dependency, access-policy defaults, bounded event policies,
  application-defined error codes, and application-owned authorization remain
  unchanged. See the [F1-PIPE migration guide](docs/modules/Pipes/migrations/f1.md).
- **NekoLib.Devices — breaking, additive, and behavioral pre-stable candidate
  correction for the first `1.0.0` stable family release.** Removed
  `Protocols.HardwareProtocol`, a public abstract class whose single `Template`
  property nothing read, wrote, or derived from, and which participated in no
  contract; implement `IHardwareProtocol` directly. Added the opt-in
  `HardwareEngine.CloseTransportOnNoResponse`, default off: a timed-out operation
  leaves the transport in an indeterminate receive state, and by default a late
  reply can still be returned as the next operation's successful response, which
  is now documented and testable. Added `HardwareResponse.Failure`, so a
  fail-soft response carries the real exception instead of only `ex.Message` in
  the same `Status` field a protocol uses for `"Ok"` — a disposed transport, a
  caller bug and a silent device were previously indistinguishable. The engine
  now hands the transport a copy of `IHardwareProtocol.PortConfig` and neither
  shipped transport writes the resolved endpoint back into a caller-owned config,
  so a single send no longer rewrites the protocol's own configuration; read
  `ICommTransport.PortName` or `PortInfo` instead. `SerialCommTransport` discards
  the port input buffer on open, matching the stream transports, and its
  `Dispose` now takes the transport gate so it cannot race an in-flight read.
  `Checksum.Sum` and `Checksum.Xor` both reject null with
  `ArgumentNullException`. `ReadLine`, `ReadExact` and `ReadAll` now declare the
  null they always returned on timeout, `ParseResponse` takes `byte[]?`, and
  `Log` is nullable across the contracts. See the
  [F1-DEV migration guide](docs/modules/Devices/migrations/f1.md).
- **NekoLib.Mvvm — behavioral and binary-breaking pre-stable candidate correction
  for the first `1.0.0` stable family release.** No type, member, signature,
  default value, namespace, target, or dependency was added or removed. The
  public nullability contract now matches `ICommand`,
  `INotifyPropertyChanged`, and the module's own behaviour: `CanExecute` and
  `Execute` take `object?`, both events and every optional delegate and
  `propertyName` parameter are nullable, and `RelayCommand` takes
  `Action<object?>`. The surface previously declared non-nullable exactly where
  `null` is the documented, default and correct value, so a nullable-enabled
  consumer was warned for `OnPropertyChanged(null)`, `Execute(null)` and an
  explicit null predicate; those are now clean, while a lambda dereferencing the
  command parameter without a null check gains a true-positive `CS8602`. The
  module itself went from 20 nullable warnings to 0. `OnPropertyChanged` is now
  `virtual`, giving the single funnel `SetProperty` routes through — the seam a
  WinForms view-model needs to marshal notifications to the UI thread. Adding
  `virtual` is classified binary-breaking by the repository's NAV-009(b) rule and
  requires recompiling an external assembly that derives from `ViewModelBase`;
  measured on both targets, an un-recompiled consumer still loads and runs. See
  the [F1-MVVM migration guide](docs/modules/Mvvm/migrations/f1.md).
- **NekoLib.Http — breaking, additive, and behavioral pre-stable candidate
  correction for the first `1.0.0` stable family release.** Reduced the
  `HttpEndpoint` constructor from `protected` to `private protected`, removing it
  from both manifests: it advertised an extension point that never existed,
  because `CreateRequest` is `internal abstract` and an external subclass failed
  with `CS0534`. An unresolvable response charset no longer throws — .NET
  Framework ships the full code-page set and .NET does not, so a `windows-1252`
  response succeeded on `net481` and threw a bare `ArgumentException` out of
  `SendAsync` on `net9.0`, destroying the status, headers and body the module
  exists to preserve; it now falls back to UTF-8 and returns the response intact,
  and applications needing byte-accurate legacy decoding register
  `CodePagesEncodingProvider` themselves.
  `HttpResponseContentTooLargeException` gained `StatusCode`, `ReasonPhrase` and
  `Headers`, captured before the body is read, so an oversized `502` with
  `Retry-After` stays actionable. `HttpApiClientOptions` validation now reports
  one exception type — `ArgumentException` naming `options` — instead of
  `InvalidOperationException` and `ArgumentOutOfRangeException`. Sending an
  endpoint that is not the registered instance now says so, instead of claiming
  the name is unregistered. See the
  [F1-HTTP migration guide](docs/modules/Http/migrations/f1.md).
- **NekoLib.Diagnostics.Windows — behavioral pre-stable candidate correction for
  the first `1.0.0` stable family release.** No public type, member, signature,
  target, or dependency changed, and both accepted API manifests are unchanged;
  consumers need no source change. `WindowsCrash.HookWinForms()` now attempts the
  `Application.ThreadException` subscription independently of the application-wide
  unhandled-exception mode change. Setting that mode throws once a window exists
  on the thread, and both calls previously shared one `try` block, so an
  application that hooked after creating its shell silently got **no UI-thread
  crash reporting at all**; the subscription alone is sufficient on both targets.
  Call it before creating any window for deterministic behavior. The minidump
  writer now passes a NULL exception parameter when no native exception is in
  flight on the calling thread — `NekoLib.Diagnostics` runs the dump writer on its
  own contributor thread, so the previous structure labelled the dump with a
  bystander thread and a null exception context — and deletes the file it created
  when the native call does not succeed, instead of leaving an empty `crash.dmp`
  beside a bundle that reports no dump was written.
  `CrashSuppressor.Enable()` now merges into the current process error mode
  instead of replacing it, preserving flags set by the host. `UseMiniDump()` must
  be applied before **constructing** the handler; see the
  [F1-DIAG migration guide](docs/modules/Diagnostics/migrations/f1.md).
- **NekoLib.Diagnostics — breaking, additive, and behavioral pre-stable candidate
  correction for the first `1.0.0` stable family release.** Removed the obsolete
  `CrashHandlerOptions.NotifyWatchdog` gate, whose Watchdog-specific policy was
  already moved to composition in Phase E6 and whose stated preservation window
  closed with that phase; leave `ExternalNotifier` null instead. Added
  `CrashHandler.CrashBundleFailed` and `CrashBundleFailedEventArgs`, so an
  unattended application can observe that incident evidence was lost — previously
  a failed bundle was indistinguishable from a successful one because
  `CrashDetected` and the notifier still fired. `CrashHandlerOptions` values are
  now captured by the constructor and `TailFiles` is copied, so validation holds
  and a caller mutating its own options object cannot re-target a live handler;
  `WindowsCrash.UseMiniDump()` must therefore be applied before **constructing**
  the handler. `Dispose()` is now terminal and idempotent, `Install()` after
  disposal throws `ObjectDisposedException`, and disposing the last installed
  handler releases the `AppDomain` and `TaskScheduler` subscriptions instead of
  keeping them — and their `SetObserved()` behaviour — for the process lifetime.
  `Install()` and `Dispose()` now serialize their registry transition, so a race
  cannot register an already-disposed handler after disposal removed it.
  Contributors are abandoned after their budget plus a 50 ms settle margin, so a
  flusher or snapshot source that correctly consumes its whole budget reports its
  own result instead of being recorded as a hang. The three evidence limits are
  now enforced locally as well as passed to the source, a record whose
  `ToString()` throws no longer destroys its section, colliding tail file names
  are disambiguated and recorded rather than overwriting each other, and the
  crash-text block is redacted as one bounded batch instead of one thread per
  line. In `crash.txt`, `ThreadId` is now `ManagedThreadId`. See the
  [F1-DIAG migration guide](docs/modules/Diagnostics/migrations/f1.md).
- **NekoLib.Inspection - behavioral and experimental pre-stable candidate
  correction for the first `1.0.0` stable family release.** No public type,
  member, signature, nullability annotation, default value, namespace, target,
  or dependency was removed or changed. `RegisterAction`, `TryInvokeAction`,
  `ActionKeys`, and `InspectionRuntimeDiagnostics.ActionCount` now carry the
  exact `NEKOEXP0001` marker on both targets; deliberate callers gain `CS0618`
  and must opt into this in-process experiment narrowly. Valid passive APIs
  retain `module::key` output while rejecting blank or delimiter-ambiguous
  identities, and identity comparison is explicitly ordinal and case-sensitive.
  Provider invocation and key discovery now follow registration order. Repeated
  budgeted snapshots share one outstanding task per provider registration and
  observe late failures without adding cancellation. Invalid capacity now
  reports `Capacity`, and clear is inert after disposal while enabled empty
  clears still count. See the
  [F1-INSP migration guide](docs/modules/Inspection/migrations/f1.md).
- **NekoLib.Telemetry — behavioral pre-stable candidate correction for the first
  `1.0.0` stable family release.** No public type, member, signature,
  nullability annotation, default value, namespace, target, or dependency
  changed, and both accepted API manifests are unchanged; consumers need no
  source change. `ITelemetryOperation.Complete` now materializes the caller's
  terminal dimensions and measurements before committing completion state: a
  malformed dictionary previously left the operation marked terminal but never
  retained, never dispatched to a sink, and unable to be completed again, which
  silently destroyed the record. The exception still surfaces; the operation now
  survives it. `TelemetryPipeline.StartOperation` now normalizes a
  null-or-whitespace `parentOperationId` to `null`, matching how a blank
  `operationId` is already replaced and restoring the documented contract that a
  root operation has no parent — a whitespace parent previously read as a real
  correlation link. `TelemetryPipeline` now copies the supplied sink array, so a
  caller mutating its own array can no longer re-target a live pipeline. See the
  [F1-TEL migration guide](docs/modules/Telemetry/migrations/f1.md).
- **NekoLib.Logging — behavioral pre-stable candidate correction for the first
  `1.0.0` stable family release.** No public type, member, signature,
  nullability annotation, default value, namespace, target, or dependency
  changed, and both accepted API manifests are unchanged; consumers need no
  source change. `DebugLogSink` now writes through `Trace.WriteLine` instead of
  the `[Conditional("DEBUG")]` `Debug.WriteLine`, restoring the documented
  contract that it writes entries to the debug channel — the call was removed
  from every Release-built, packaged assembly, so the shipped sink silently
  discarded everything. `DebugLogSink.Write(null)` now throws
  `ArgumentNullException`, matching `RollingFileLogSink` and the non-null
  `ILogSink.Write` annotation. `Logger.Flush` now isolates a thrown sink failure
  and continues to later sinks while budget remains, while budget exhaustion
  still stops further flush admission; observes the failure of a sink that
  outlived the budget, so a slow sink is no longer reported through
  `TaskScheduler.UnobservedTaskException` and recorded as a crash by
  `NekoLib.Diagnostics`; and is inert after completed disposal instead of
  flushing already disposed sinks. A concurrent bounded flush now waits for the
  final disposal flush or returns `false` when its budget expires. `Logger` now
  copies the supplied sink array, so a caller
  mutating its own array can no longer re-target a live pipeline. See the
  [F1-LOG migration guide](docs/modules/Logging/migrations/f1.md).
- **NekoLib.Core — behavioral and experimental pre-stable candidate correction
  for the first `1.0.0` stable family release.** `TelemetryCheckpoint`,
  `TelemetryOperation`, and `InspectionSnapshot` now defensively copy and wrap
  their outer collections while preserving shallow contained values;
  `IInspectionRecorder.RegisterAction` is explicitly experimental as
  `NEKOEXP0001`, with concrete action behavior and module adoption deferred to
  each module's future F1 review. No Core type, member, target, dependency, or
  null-object behavior was removed. See the
  [F1-CORE migration guide](docs/modules/Core/migrations/f1.md).
- **NekoLib.Data — breaking pre-stable candidate correction for the first
  `1.0.0` stable family release.** Moved `DatabaseGateway` from
  `NekoLib.Data.Internal.Gateway` to `NekoLib.Data.Gateway` without a shim;
  removed `IUniversalQueryGateway` and the redundant `Get<TTranslator,T>`,
  `Read`, and `StreamData` families; normalized concrete/interface and session
  overloads; exposed parameterized `ContainsData`; removed the unusable
  `IDqlStreamingGateway` and `Microsoft.Bcl.AsyncInterfaces` dependency from
  `net481`; internalized `DbDataReaderExtensions`; sealed concrete types whose
  extension seams are interfaces/composition; and propagated net9 DTO
  reflection metadata through the public interface and mapping paths. See the
  [F1-DATA migration guide](docs/modules/Data/migrations/f1.md).
- **NekoLib.Data — additive fluent DELETE surface with a fail-closed behavioral
  guard.** Added `QueryBuilder.DeleteFrom`, `AllowAllRowsDelete`, and matching
  `IDmlGateway`/`DatabaseGateway` builder overloads. Deletes without predicates
  fail by default unless the current statement explicitly opts into all rows;
  builder deletes participate in translation and raise `OnSqlGenerated` before
  dispatch. Raw string overloads remain supported. See the
  [F1-DATA migration guide](docs/modules/Data/migrations/f1.md).

### Release governance

- Activated F1 public API and release stability work. Added the coordinated
  SemVer, stability classification, deprecation, compatibility baseline, and
  migration policy. This changes no product assembly or package API.
- Added assembly-derived candidate API snapshots for all 15 library packages
  and both supported targets, plus a deterministic comparison command and the
  cross-target experimental marker rule. This changes no product assembly or
  package API.

## Entry format

Future consumer-visible entries must identify:

- the affected package or package family;
- whether the change is additive, behavioral, deprecated, experimental, or
  breaking;
- the intended release version;
- the replacement or migration steps when consumer action is required.

The immutable `1.0.0-local.*` artifacts are pre-stable package candidates, not
individual stable releases. Their build and runtime evidence remains in the
owning completion or scenario records rather than being duplicated here.
