# NekoLib 2.0.0 release notes

**Kind:** guide

**Lifecycle:** current

**Subject:** consumer migration to the coordinated 2.0.0 package family

**Released:** November 28, 2026, from `8f31843`. [GitHub release](https://github.com/Sakamoto0110/NekoLib/releases/tag/v2.0.0) · [NuGet](https://www.nuget.org/packages/NekoLib.Core/2.0.0)

Install version `2.0.0` for each NekoLib package your application uses. For a WinForms project, run `dotnet add package NekoLib.Navigation.WinForms --version 2.0.0`. The README embedded in the published packages shows an older quickstart command that installs `1.4.0`.

## Upgrade from 1.x

`NekoLib.Data` removes four public `QueryBuilder` methods on both `net481`
and `net9.0`. Their replacements have been available since 1.1.0. They let
callers express comparisons and assignments directly and identify the places
where an application supplies trusted SQL text.

| Removed signature | Migration |
|---|---|
| `InsertInto(string Table, Dictionary<string, object?> Values)` | Call `InsertInto(Table)`, then `Value(column, value)` for each entry. |
| `Update(string Table, Dictionary<string, object?> Values)` | Call `Update(Table)`, then `Set(column, value)` for each entry. Keep the update predicate. |
| `Where(string Condition, params object[] Values)` | Use `Where(column, queryOperator, value)` for comparisons or `WhereTrusted(Condition, Values)` for a trusted SQL template. |
| `Join(string Table, string OnExpression, string Type = "INNER")` | Use `JoinOn` for a column comparison or `JoinTrusted` for a trusted ON expression. Both default to `QueryJoinType.Inner`. |

For example, a two-argument `Join("Stores s", "s.Id = Orders.StoreId")`
becomes `JoinOn("Stores s", "s.Id", "Orders.StoreId")`. To keep the original
trusted expression, use `JoinTrusted("Stores s", "s.Id = Orders.StoreId")`.

The change breaks source and binary compatibility for callers of these methods.
Migrate those calls while on 1.1.0 or later in the 1.x line, then rebuild
every application or library that references a removed member before deploying
with 2.0. Align all NekoLib packages to the same family version, including
`NekoLib.Watchdog.Host` for sidecar deployments. The
[QueryBuilder migration guide](modules/Data/migrations/querybuilder-structured-api.md)
covers dictionary inputs, nulls and join types.

## Other consumer-visible changes

- **Watchdog.** Await `WatchdogController.RequestStopAsync()` for a stop request with a 60-second acceptance deadline. Handle the four [receipt outcomes](modules/Watchdog/REFERENCE.md#control-contract) explicitly.

- **Navigation.** Errors for reading an unmounted context or attempting a second
  bootstrap now name the recovery steps. Mount with `PageNavBootstrap.Start()`
  and await `NavigationService.Shutdown()` before starting another context.
- **Navigation idle timeout.** In user-input handlers for controls outside the
  observed host, call `NavigationService.NotifyUserInteraction()` before
  requesting navigation. This gives the user a full inactivity interval even
  when a previous timer tick was already scheduled. Automatic sign-out now
  closes open popovers and resolves their pending results with `false` before
  presenting Idle. Both fixes passed the focused suite and a package-only
  WinForms probe on both supported targets. [Idle timeout contract](modules/Navigation/REFERENCE.md#idle-system)
- **Navigation prompt cancellation and drafts.** Session sign-out and navigation
  to Idle close open prompts and return the default result for their result type.
  A text prompt returns `null`. Direct `GoIdleAsync()` preserves the session.
  Implement `IPromptDraftState` to prefill the next opening on the same page in
  that session. [Prompt issue](modules/Navigation/ISSUES.md#nav-issue-004)
- **Navigation timeouts.** In 2.0, `UseIdleTimeout(TimeSpan.FromMinutes(5))`
  expresses the same inactivity interval as the 1.x call `UseIdleTimeout(300_000)`.
  Adding `UseSessionTimeout(TimeSpan.FromMinutes(30))` opts in to a
  fixed interval from each successful sign-in. The policy requires an Idle page
  and operates independently of the inactivity timeout. Both bootstrap options
  accept `TimeSpan`, and `UseIdleTimeout(int)` still accepts milliseconds. [Configuration](modules/Navigation/REFERENCE.md#maximum-authenticated-session-lifetime)
- **Diagnostics.** The existing folder-writing default requires a nonblank
  `CrashRootDirectory` to write the text report. `DumpWriter` defaults to null.
  To request a Windows minidump, apply `UseMiniDump()` to the options before
  constructing the handler.

<a id="an-inspection-capture-exceeded-the-requested-budget"></a>

### Inspection snapshot timing

`IInspectionSnapshotSource.CaptureSnapshot` and `InspectionRuntime.CaptureSnapshot`
use the caller's timeout as one wait budget shared across all state providers.
On expiry, the capture preserves earlier results and marks the unfinished and
skipped providers as timed out. A running callback can continue.
The 1.x XML described a bound on caller completion. Callers that require a
deadline for the entire operation must enforce it independently. [Budgeted snapshots](modules/Inspection/REFERENCE.md#budgeted-snapshots)

<a id="clean-leaves-a-published-watchdoghost-in-a-custom-directory"></a>

### Watchdog.Host cleanup

On both target families, `dotnet clean` now removes
the sidecar from the build output and the configured publish directory. When
publishing with `-o`, pass the same directory to the clean invocation with
`-p:PublishDir=...`. The package preserves files beside the sidecar directory.

See the [coordinated family changelog](../CHANGELOG.md#200) for the
release summary.

## Known issues and qualification limits

The published version passed 2,007 solution tests and 30 packaged API comparisons. All 16 packages downloaded from NuGet passed signature verification and matched the qualified payloads. Four independent WinForms and WPF consumers exercised the signed packages on .NET Framework 4.8.1 and .NET 9. [Release CI](https://github.com/Sakamoto0110/NekoLib/actions/runs/46185852001) · [NuGet publication](https://github.com/Sakamoto0110/NekoLib/actions/runs/46185959554)

### A local Pipes echo exceeded the consumer's reply deadline

On an earlier candidate, a same-user echo request exceeded its three-second response timeout during the WPF `net481` package check. A WinForms `net481` replay using the same package bytes timed out at the same read. A subsequent WPF run succeeded. A caller can therefore receive a timeout even in this local configuration. The echo passed during qualification of the published build. The cause and frequency of the earlier timeouts remain unknown.

### Legacy Watchdog shutdown exceeded two test deadlines

On an earlier WinForms `net481` candidate, cleanup after a fatal worker failure and automatic stop in same-executable mode each exceeded the 15-second exit deadline. The desktop recovery suite passed 23 of 24 cases and the automatic bootstrap suite passed 143 of 144. Applications that need to know when a process has exited must observe process exit separately. The 60-second deadline on `RequestStopAsync()` covers acceptance of a request. Its acceptance and queue-expiry cases both passed under load. The final recovery run against the public packages passed all 24 desktop recovery and 144 automatic bootstrap cases. The earlier delays remain recorded for investigation if they recur. [Watchdog control contract](modules/Watchdog/REFERENCE.md#control-contract)

<a id="cleanup-of-a-partially-written-native-dump-remains-unverified"></a>

### Partial native dump cleanup

On both target frameworks, the destination ran out of space after the native writer had written part of a real dump. The writer removed the partial file before reporting `DumpWritten=false`. The crash text report was retained. With sufficient space, the writer completed and retained the dump.

### Navigation coverage

Interactive WinForms and WPF checks passed on both target frameworks. Each of the four hosts also completed a 20-minute recovery smoke. Long-duration endurance and scheduled fault injection fall outside this result.
