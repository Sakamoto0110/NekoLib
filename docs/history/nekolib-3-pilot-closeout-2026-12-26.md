# NekoLib 3.0 Pilot Closeout

**Document ID:** GLOBAL-NEKOLIB-3-PILOT-CLOSEOUT

**Schema version:** 1

**Kind:** roadmap/status

**Lifecycle:** historical

**Subject:** four closed NekoLib 3.0 pilot workstreams and the Navigation shutdown and recovery limits

**Surface:** history

**Boundary:** global

**Authority role:** evidence

**Mutation:** append-only

**Indexing:** include

**Reference date:** 2026-12-26

**Reference commit:** `a4472d2889a1f03d2771e63e5203b16da8907e10` (shared pilot base)

## 2026-12-26 — NEKO3-HISTORY-001 — Pilot closeout

**Release:** none

**Evidence:** [Workstream outcomes](#workstream-outcomes) and [Navigation shutdown and recovery limits](#navigation-shutdown-and-recovery-limits)

The owner closed the four pilot workstreams on 2026-12-26. This record captures
local prototypes, investigation results, and limits at closure. Integration,
promotion, and release qualification continue to follow the [roadmap](../../ROADMAP.md)
and the [promoted-work scheduler](../../TODO.md).

### Workstream outcomes

| Workstream | Result at closure | Evidence location |
|---|---|---|
| Data and observability | SQL Server exercised native batching on `net9.0` and the portable path on `net481`. The pilot covered transaction ownership and rollback, diagnostic demand, reusable query templates, and DTO binding plans. The final Release unit run passed 240/240 on `net9.0` and 228/228 on `net481`. The final DTO probe completed 304 SQL Server samples. With eight cache slots, the nine-projection cycle's plan rebuild rate fell from 100% to 33.16%. Alternating two sets of seven raised it from 4.86% to 7.64% in the FIFO comparison. Latency varied between runs. | `codex/nekolib-3-data-observability` at `ed97ce7bd88ffd0c3ad097e05fea081489d23b71`, `runtime_tests/Data/BatchPilot/README.md` |
| MCP and consumer qualification | The stdio prototype qualified typed calls, cancellation, timeout, transport loss, and recovery on `net481` and `net9.0` with SDK 2.4.1. The two endpoints used the same runtime in each run. The separate synthetic queue comparison passed 180 SQLite and SQL Server samples against Data revision `053c713cecc3506d9fabe988dff864fe688e9a1b`. VAW adoption remains unverified. | `codex/nekolib-3-mcp-qualification` at `4cb73b1f388b6bd045b235453707b8ba7361c4fd`, `runtime_tests/Mcp/BridgeQualification/README.md` and `runtime_tests/Data/QueueQualification/README.md` |
| Navigation architecture | The investigation exercised host-scoped navigation, shutdown dependencies, bounded observation, and fault-injected cleanup. The [architecture limits](#navigation-shutdown-and-recovery-limits) below define the outcome. This workstream used exploratory in-memory prototypes and recorded findings, with no integrated runtime candidate. | [Navigation finding](../modules/Navigation/FINDINGS.md#nav-finding-005) and the source paths below |
| Navigation tooling | The contract patch introduced `ILoadingMask` and preserved binary compatibility for an existing `IGlobalLoadingMask` implementation with explicit overlay callbacks on both targets. Host and mask controls were edited and reopened in the native WinForms and WPF designers. Each adapter passed local package-consumer runs on `net481` and `net9.0-windows`. The optional Roslyn analyzer generated discovery only and passed registry-composition checks. The designer interaction evidence is per platform. | Local worktrees `codex/nekolib-3-navigation-loading-mask-contracts`, `codex/nekolib-3-navigation-prefabs`, and `codex/nekolib-3-navigation-registry-discovery` at the shared base with local patches |

The tooling patch `artifacts/evidence/NavigationTooling.patch` in the Prefabs
worktree contains contracts, Prefabs, and Registry with one copy of the shared
packer change. Its SHA-256 is
`73397f28f2afd778e148c8a296b35421344294471306a087b5c1b1e584ee95aa`.
The composition probe in `artifacts/evidence/composition.log` showed that a
generated-only catalog could leave both the custom mask and the adapter default
registered. The architecture design calls for global mask selection after all
registrations, with bootstrap failure for multiple eligible masks when the host
has made no explicit selection.

### Navigation shutdown and recovery limits

#### Shutdown requests and dependencies

The reproduced cross-host cycle occurs when host A's navigation callback
awaits shutdown of host B while B's callback awaits shutdown of A. Each
shutdown waits for the operations its own host already admitted. Both UI
dispatchers can still answer messages while neither navigation completes.

Separating the shutdown request from the completion wait broke this cycle in
the dual-target prototype. A callback can request shutdown and return. An
owner outside the affected navigation operation can then await teardown. This
is the design boundary demonstrated by the experiment.

Per-invocation identity identifies the origin of a request. Proving a cycle
also requires knowing which operation awaits which completion. An experimental
awaitable and async method builder could identify a cycle when all of its
dependencies were visible and cancel the specific wait while leaving other
waiters and the shared shutdown intact. Ordinary `Task` helpers and `Task.Run`
could hide dependencies. The investigation therefore leaves general deadlock
detection and automatic cancellation of unidentified waits outside the
supported design.

#### Last-resort heartbeat

The heartbeat was the last diagnostic experiment. The WinForms and WPF
prototypes exercised a stage-and-direction bitmask, independent availability
checks for the process connection through NekoLib.Pipes, and rejection of
stale responses after reconnect. The test used three distinct consecutive
pings per host. Replays of an invalid response or an overlap between probes
were insufficient on their own.

The heartbeat observes whether a particular route responds. Slow work,
blocked cleanup, and an async wait cycle can all delay that route. A responsive
dispatcher or live connection can also coexist with stalled navigation. Ping
results provide a diagnostic signal. Their failure alone establishes neither
the cause nor which operation could safely be interrupted.

#### Teardown and restart

In eight of 28 integrated fault-injection scenarios, shutdown completed
successfully while a subscription remained retained after a garbage collection.
The prototype blocked those restarts only by observing cleanup exceptions that
the existing shutdown result did not carry. The reviewed base contains that
failure path in [NavigationService.DisposeMountHandles](../../src/Navigation/NekoLib.Navigation/NavigationService.cs)
and [NavigationBootstrapLifetime.DisposeCore](../../src/Navigation/NekoLib.Navigation/Bootstrap/NavigationBootstrapLifetime.cs).
The former logs and absorbs mount-handle disposal failures. The latter
absorbs timer and observer disposal exceptions. The 28 scenarios are local
investigation evidence.

The owner requires confirmed cleanup of resources owned by the host before it
can be recreated. A thrown disposal, a teardown that stalls, or a dispatcher
that cannot perform UI-affine cleanup must surface a failure to the consumer
and block recreation while cleanup is unconfirmed. A managed ownership record
can retain references to pending resources and support cooperative cleanup.
It cannot guarantee forced disposal of arbitrary blocked consumer code.

One deferred experiment would put an internal supervisor per process on a
thread independent of the UI dispatchers, with access to each host's resource
ownership record. It would coordinate cleanup without waiting on a blocking
disposal on its own thread. The external supervisor would monitor the process,
IPC, and the internal supervisor. A future investigation would inject throwing
and non-returning disposal, block a dispatcher, verify an unrelated healthy
host, and check retained resources with `WeakReference` and garbage collection
as test evidence. This was a proposal at pilot closure.
