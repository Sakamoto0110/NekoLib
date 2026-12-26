# Navigation long-running and recovery (E3-NAV)

**Kind:** guide

**Lifecycle:** current

**Owner:** `NekoLib.Navigation`, `NekoLib.Navigation.WinForms`, and
`NekoLib.Navigation.Wpf`

**OS / targets:** Windows, with both WinForms and WPF on `net481` and
`net9.0-windows`.

**Prerequisites:** an interactive Windows desktop for runtime modes. Builds,
isolated contract checks, and `--print-schedule` do not start a scenario window.

**Last verification:** 2026-11-28. The release owner accepted four 20-minute
native smokes for NekoLib 2.0.0. Each WinForms and WPF target passed 11/11
checks with the default 120-second idle interval and zero live page probes
after shutdown. The owner stopped the longer rehearsals. The August recovery
record remains in the verification history.
[November qualification evidence](../../../docs/modules/Navigation/VALIDATIONS.md#nav-valevid-20261128-002)

## Purpose and architecture

E3-NAV is the unattended, exit-code-decided companion to the existing
interactive WinForms and WPF smoke applications. It drives the same public
Navigation composition and native adapters on all four supported combinations:

| Host | Target | Evidence identity |
|---|---|---|
| WinForms | `net481` | `platform=winforms`, target recorded by the harness |
| WinForms | `net9.0-windows` | `platform=winforms`, target recorded by the harness |
| WPF | `net481` | `platform=wpf`, target recorded by the harness |
| WPF | `net9.0-windows` | `platform=wpf`, target recorded by the harness |

`NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Core` owns the deterministic
plan, probes, workload, recovery dispatcher, sampling, assertions, cleanup, and
exit code. The two smallest possible native hosts contain only concrete pages,
surfaces, adapter composition, and the UI message loop. A standalone run gets a
platform- and target-specific campaign directory. An orchestrated run must give
each combination a distinct `--worker-id`, so evidence cannot collide.

The existing shared harness is reused for schedule, artifact, check, sampling,
and summary contracts. It was not changed for E3-NAV. All workload switches and
fault controls are scenario-owned. There is no product `TestControl`,
Instrumentation module, reflection hook, Inspection action, or test API.

No file under `src/Navigation/` changed. The scenario composes only public
Navigation APIs and the public adapter contracts; the frozen lifecycle,
registry, factory, context, and runtime remain untouched.

## Implemented workload

Every mode begins with the same deterministic matrices:

- transient disposal, strong identity reuse, weak recreation after collection,
  keep-attached hiding, and reset release;
- history state capture and restore-before-enter ordering;
- authentication, role, permission, denial, and redirect behavior;
- `LoadBeforeShow`, `ShowImmediately`, and `LoadInBackground`, including
  successful, failed, discarded, and post-reset late completion;
- repeated toast, dialog, prompt, and popover use, overlapping modal ownership,
  and pending surface completion during reset or shutdown;
- idle denial and rearm, native interaction rearm, sign-out on admitted idle,
  stopped timers, and shutdown near a scenario-triggered tick;
- repeated `Start` / awaited `NavigationService.Shutdown()` cycles, static
  subscriber collection, an admitted pre-cutoff request, and rejection after
  shutdown;
- sustained batches of page switches, guard/session changes, surfaces, reset,
  and fresh mounts.

Assertions use public events, passive Inspection operations, scenario page
probes, weak references, native host membership, and scenario adapter wrappers.
Each explicit navigation must have one start followed by one terminal with the
same runtime ID, request ID and trigger. Idle requests can overlap that
observation. The weak-page check lets the native UI process pending unloads
before forcing collection and checking that the next visit creates a new page.
After shutdown, the scenario also drains pending UI work and requires zero live
page probes, attached pages, visible pages and native children.
The idle check renews the native timer and fires an early tick. It waits for the
configured inactivity interval on each of the denied and admitted transitions,
with five additional seconds for dispatch. The default interval is 120 seconds.
Memory, handles, threads, and managed heap are
sampled and reported; the build-first implementation does not invent a hard
memory threshold before a real baseline exists. Owned pages, backgrounds,
surfaces, native children, static handlers, timers, and Inspection providers
must return to zero at their defined cleanup boundaries.

Two requested measurements are deliberately represented at the public
boundary. `StopIdle` is an internal bootstrap-lifetime operation, not an
application API; the scenario reaches it through awaited public Shutdown and
asserts that the wrapped native timer rejects later ticks. Passive Inspection
publishes cache, queue, active-attempt, overlay, background, and idle state as
opaque `object` projections. E3-NAV asserts those providers exist but records
`-1` for their opaque numeric fields and for gate depth instead of using
reflection against the frozen runtime. Scenario-owned page, background,
surface, request, and history counts remain directly sampled.

## Modes and deterministic recovery

- `--smoke` runs the complete matrix, then sustained cycles for a default of 20
  minutes. It injects no recovery faults.
- `--recovery-rehearsal` runs the matrix and dispatches all 14 fault kinds over
  the shared 60-minute schedule window.
- `--soak <duration>` runs sustained workload and the same deterministic fault
  vocabulary concurrently. Four hours is the Phase E gate; 16 hours is optional.

The fault vocabulary covers registry lookup, page creation, page load, enter,
leave, background load, guard timeout, guard throw, redirect cycle, redirect
depth, surface binding, surface show, surface cleanup, and dispatcher
unavailability. Each control is implemented in a scenario page, guard, surface,
or adapter wrapper. After every planned fault, ordinary reset and page switching
must recover.

`schedule.json` is written with UTF-8 without BOM before Navigation is mounted
or any page, timer, surface, or workload exists. Dispatch uses persisted
monotonic offsets from the scenario start. The generation timestamp is
provenance only and is excluded from the normalized hash.

## Build and isolated checks

Build the exact required combinations:

```powershell
dotnet build runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms.csproj -f net481
dotnet build runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms.csproj -f net9.0-windows
dotnet build runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf.csproj -f net481
dotnet build runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf.csproj -f net9.0-windows
```

The isolated console checks never initialize WinForms, WPF, or Navigation. They
cover same-seed stability, seed sensitivity, platform independence, complete
fault vocabulary, smoke's empty fault plan, exact UTF-8 plan persistence,
scenario option boundaries and request correlation with overlapping idle events.

```powershell
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Tests\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Tests.csproj -f net481
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Tests\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Tests.csproj -f net9.0
```

Schedule preview exits before a native application object or window is created:

```powershell
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms.csproj -f net481 -- --recovery-rehearsal --seed 20260810 --print-schedule
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms.csproj -f net9.0-windows -- --recovery-rehearsal --seed 20260810 --print-schedule
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf.csproj -f net481 -- --recovery-rehearsal --seed 20260810 --print-schedule
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.Wpf.csproj -f net9.0-windows -- --recovery-rehearsal --seed 20260810 --print-schedule
```

## Runtime commands

For a short development smoke, override both the run duration and the idle
interval. The workload observes two complete inactivity windows before it can
start sustained cycles. Use the defaults for qualifying smoke evidence.

```powershell
dotnet run --project runtime_tests\Navigation\LongRunningRecovery\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms\NekoLib.Navigation.RuntimeTests.LongRunningRecovery.WinForms.csproj -f net481 -- --smoke --smoke-duration 2m --idle-timeout-ms 2000 --seed 20260810
```

The four E3-ORCH entries are disabled by default and can be selected together
from an interactive Windows desktop. The scenario-specific `--scenario-id`
argument is supplied by `campaign.json`; it keeps each worker's 14 schedule
events and v2 result path distinct without changing the shared harness:

```powershell
.\runtime_tests\Confidence\LongRunning\run.ps1 -Mode smoke -Scenarios E3-NAV-winforms-net481,E3-NAV-winforms-net9.0,E3-NAV-wpf-net481,E3-NAV-wpf-net9.0
```

Under outcome-first acceptance, the four qualifying smokes provide native
adapter and target parity, while the complete WinForms `net481` recovery run
provides the shared 14-fault matrix. Repeating that same recovery workload on
the other three combinations is optional unless a target/adapter-specific finding
appears. The recorded WPF private-byte trend can justify a targeted longer run;
it is not a confirmed leak or a universal four-hour gate.

The existing interactive procedures remain authoritative for pixel placement,
focus, touch/click reachability, and human UI behavior:

- [`../WinFormsSmoke/README.md`](../WinFormsSmoke/README.md)
- [`../WpfSmoke/README.md`](../WpfSmoke/README.md)

E3-NAV does not replace or automate those visual steps.

## Artifacts, exit codes, and cleanup

Each combination writes the shared Phase E artifact contract under
`artifacts/validation/phase-e/`, including `schedule.json`, `environment.json`,
`samples.csv`, `checks.ndjson` where applicable, `events.jsonl`, `stdout.log`,
`stderr.log`, `result.json`, and `summary.md`. Environment evidence records the
platform, target, runtime, adapter assembly, Navigation and Inspection versions,
repository state, seed, workload controls, and claim boundaries.

The process exit code is the verdict. Exit `0` means every selected check and
cleanup assertion passed. Nonzero shared exit codes represent assertion,
prerequisite, interruption, cleanup, unexpected, or evidence-write failure;
free-form console output is never the verdict.

Normal completion, window close, and the first Ctrl+C request cancellation and
then await the single cleanup path. Cleanup releases blocked scenario loads,
disables scenario faults, awaits `NavigationService.Shutdown()`, verifies zero
owned page/surface/native/provider/action state, clears scenario-only global
slots, and only then writes the final result. E3-NAV starts no child process,
service, endpoint, package operation, or external resource.

## What a passing run does not establish

- Pixel layout, focus order, input reachability, accessibility, DPI behavior,
  first paint, and human-perceived responsiveness remain interactive claims.
- A source-tree scenario cannot prove package-consumer behavior.
- Passive Inspection evidence applies only to Navigation's existing hooks. It
  does not activate Inspection actions or imply instrumentation in other modules.
- Scenario-triggered failures and races do not prove power loss, process crash,
  operating-system failure, or physical input hardware behavior.
- Resource samples need executed baselines before slow drift can be classified;
  build and preview results are not leak evidence.

## Verification record

- 2026-08-10 / uncommitted working tree based on `d515137`: build-first on
  Windows. Explicit builds passed for WinForms `net481`, WinForms
  `net9.0-windows`, and WPF `net9.0-windows`, with 123, 155, and 121 existing
  dependency warnings respectively and no warning originating under this
  scenario. Six isolated contract checks passed on `net481` and six on `net9.0`.
  Recovery schedule previews repeated twice in all three host/target builds at
  `fnv1a64:2af9145c9ebf63ec`; seed `99` changed it to
  `fnv1a64:838221b8dec2baa0`. The previews created no application object or
  window. No smoke, workload matrix, UI automation, recovery rehearsal, soak,
  interactive procedure, package operation, or campaign registration ran.
- 2026-08-11 / clean `e7c86a4`: the final two-minute standalone development
  probe passed on every required combination. WinForms `net481` artifact
  `e3nav-winforms-smoke-net481-s20260810-20260811T171950042Z` completed 50
  cycles in 121.7 seconds; WinForms `net9.0-windows` artifact
  `e3nav-winforms-smoke-net9.0-s20260810-20260811T172241152Z` completed 51
  cycles in 121.8 seconds; WPF `net9.0-windows` artifact
  `e3nav-wpf-smoke-net9.0-s20260810-20260811T172453517Z` completed 552 cycles
  in 120.1 seconds. Each recorded `dirty=false`, the exact commit, smoke hash
  `fnv1a64:8e55e6d894226c65`, 11 passed checks, zero failed/skipped, exit 0,
  awaited `NavigationService.Shutdown()`, and zero cleanup problems. No process
  or window remained. These are development probes below the smoke minimum,
  not qualifying smoke or resource-drift evidence.
- The first committed-source `net481` attempt at `5781e0b` exited 4 with 7/11
  checks passing. It exposed three scenario defects: the redirect check measured
  an ordinary redirect from the permission page while claiming the target was
  already current; reset and shutdown released scenario-owned blocked loads
  before the public cutoff had completed. The latter failure aborted its check
  before remount and caused the following idle/shutdown check to fail as a
  cascade. E3-NAV now establishes the intended current-page history state and
  awaits reset or shutdown before releasing late page-owned work. A dirty
  confirmation reduced the result to the redirect assertion alone, then passed
  11/11 after that assertion was aligned with the public history contract. No
  file under `src/Navigation` or shared harness source changed.
- 2026-08-11 / working tree based on `ee1a47a`: the first standalone-success
  condition allowed E3-ORCH registration. Eight isolated contracts passed on
  both core targets, including distinct scenario-ID ownership and unsafe-ID
  rejection. Build + preflight passed for all three disabled workers without
  launching one. Repeated aggregate recovery previews planned exactly 14 events
  for each worker and produced `fnv1a64:320060b0d5392105` for seed `20260810`;
  seed `99` produced `fnv1a64:d1fafc3b8bc85288`. No qualifying runtime mode or
  interactive procedure was executed by this registration validation.
- 2026-08-11 / clean `897e17b`: qualifying standalone smoke passed on all three
  combinations with seed `20260810` and hash `fnv1a64:57d706d0bd6c8799`.
  WinForms `net481` ran 1202.1 seconds and completed 130,919 operations;
  WinForms `net9.0-windows` ran 1200.3 seconds and completed 131,717 operations;
  WPF `net9.0-windows` ran 1200.1 seconds and completed 2,198,271 operations.
  Each passed 11/11 checks with zero failed/skipped and unexpected failures,
  exit 0, `belowSpecifiedWindow=false`, exact clean-commit provenance, awaited
  shutdown, zero cleanup problems/native children, and no remaining process or
  window. WinForms private bytes and handles were broadly flat through the
  sustained phase. WPF private bytes moved from 152.6 MiB at sustained-phase
  entry to 170.8 MiB at 20 minutes; handles oscillated, managed heap was
  non-monotonic, and scenario-owned state returned to zero after cleanup. This
  is a four-hour-soak observation, not a confirmed leak or a failed smoke.
- 2026-08-11 / clean `9f8f781`: WinForms `net481`
  `--recovery-rehearsal --rehearsal-duration 70m` persisted schedule hash
  `fnv1a64:1d07125271766371`, exercised all 14 faults, passed 25/25 checks with
  zero failed/skipped, and exited 0 after 3681.8 seconds. It completed 94
  operations with zero unexpected failures, awaited shutdown, reported zero
  cleanup problems/native children/stderr, and left no process or window.
  A preceding corrected default-duration run also passed 25/25 and all faults
  but remains truthfully marked `belowSpecifiedWindow=true` at 52.1 minutes.
  The first pre-fix run had exposed `NAV-CREATION-WRAPPER`: the scenario expected
  its injected exception at the outer level although the documented
  `PageFactory` contract wraps it. The oracle now accepts the documented wrapper
  and a dual-target regression passes 9/9; frozen Navigation and the shared
  harness were unchanged.
- 2026-08-11 / clean `9f8f781`: a WinForms `net9.0-windows` recovery attempt was
  interrupted at the user's request after 75.9 seconds. It exited 8 with
  `interrupted=true`, 10/10 completed checks, and clean reconciliation. It is
  interruption evidence only and was not resumed. WPF recovery was not run.
  The outcome-first decision makes neither repetition a closure requirement.
