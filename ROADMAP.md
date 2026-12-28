# NekoLib Roadmap

**Document ID:** GLOBAL-ROADMAP

**Schema version:** 1

**Kind:** roadmap/status

**Lifecycle:** current

**Subject:** product direction, strategic intentions, guardrails, freezes, and planning horizons

**Surface:** roadmap

**Boundary:** global

**Authority role:** roadmap

**Mutation:** authored

**Indexing:** include

**Direction decision date:** 2026-12-22

## Purpose

This document owns NekoLib's current direction and intentions. It explains
where the framework is heading, which boundaries must be preserved, and which
horizons are worth investigating. It does not authorize implementation by
itself.

Use:

- [`TODO.md`](TODO.md) for formally promoted work, execution order, gates, and
  completion criteria;
- [`docs/proposals/`](docs/proposals/README.md) for concise unpromoted ideas that
  still require investigation or disposition;
- module findings and issues for uncertain observations and confirmed defects;
- [`docs/audit/`](docs/audit/README.md) for dated evidence and decision records;
  and
- [`docs/history/`](docs/history/README.md) for completed or superseded roadmap
  state.

An intention recorded here is not a task. Promotion requires a formalized and
accepted decision in `TODO.md`, regardless of whether the idea originated in a
proposal, finding, issue, audit, external-consumer record, or direct owner
decision.

## Current direction

NekoLib remains a Windows-oriented application framework for small and medium
PDV/DM applications, including unattended, touch-first, single-window shells
that may remain on `net481` or run on `net9.0`.

The current direction is to:

- preserve the validated Phase E behavior and evidence boundaries;
- prefer evidence over new abstractions and narrow fixes over speculative
  modules;
- keep project references shallow and preserve opt-in and NO-OP behavior;
- preserve Logging, Telemetry, Inspection, Diagnostics, and
  Diagnostics.Windows as distinct capabilities;
- keep Windows-specific crash behavior isolated in Diagnostics.Windows;
- keep Data, Devices, Mvvm, and Pipes independent of Core unless a separately
  accepted module decision changes that graph;
- keep Watchdog a local process supervisor across a process/IPC boundary;
- distinguish automated, build-only, manual, interactive, package, provider,
  hardware, short-window, and duration evidence truthfully;
- avoid generalizing application-specific infrastructure into the framework;
  and
- require real use cases before accepting scale, fleet, portability, remote,
  or platform abstractions.

The current module map, targets, dependency graph, public entry points, and
package overview remain owned by [`README.md`](README.md), project files, and
source. Package versions remain immutable, validation remains manually
triggered, and Windows is required for full dual-target validation.

## Planning horizons

### Promoted horizon

NekoLib 3.0 integrates independent Navigation hosts, discovery
and design packages, Data batches, demand-driven diagnostics and a single
stdio MCP package. The [family changelog](CHANGELOG.md#300) and
[API decision](docs/public-api-release-policy.md#30-local-api-decision) define
the accepted scope.

`NEKOMKT-F026` closes the four-overload QueryBuilder deprecation cycle in
`2.0.0`, following owner authorization on 2026-11-27. Its warning-only window
started with the published `1.1.0` family. The migration guide and
[`TODO.md`](TODO.md) route the accepted scope and validation.

`NEKOMKT-F009`, generated XML delivery with packageable managed library assets,
completed on 2026-08-28. Its closure is routed by `TODO.md`.

The Data type-adaptation and QueryBuilder API normalization work completed on
2026-08-27. Its accepted decisions and closure evidence are preserved in the
historical
[`Data review`](docs/modules/Data/audits/type-adaptation-querybuilder-api-review-2026-08-26.md).

### Decision horizon

`NEKOMKT-F022` requires an explicit product/security decision about minidump
confidentiality. External-consumer evidence demonstrated that an exception
secret redacted from `crash.txt` remained in a `MiniDumpNormal` file. Current
Diagnostics documentation explains that `Redact` filters persisted text and
that native dumps may contain sensitive process memory.

Minidump generation stays off by default. Applications opt in by configuring
a writer as described in the [Diagnostics reference](docs/modules/Diagnostics/REFERENCE.md#redaction).
The remaining decision concerns additional storage or access-control guarantees.

Payments/Pix has a completed design review but no accepted implementation
decision. Its concise current proposal is
[`payments-pix.md`](docs/proposals/payments-pix.md); the detailed review remains
dated decision input rather than implementation authorization.

### Investigation horizon

The following directions are open for design. Each needs a representative
consumer workflow, a reviewed public boundary, and separate admission to
[`TODO.md`](TODO.md) before implementation. Candidate names below describe
design choices. They carry no API, package, or release commitment.

#### `NAV-DESIGN-PREFABS` — adapter-owned design-time prefabs

The two optional Design packages add `NavigationPanel` and `LoadingMask`
to WinForms and WPF. Applications own visual customization and accessibility.
Further controls for dialogs, prompts, popovers or other surfaces require a
separate decision. See the [package consumers](runtime_tests/Navigation/Prefabs/README.md).

#### `NAV-MULTI-HOST-2` — independently addressable Navigation hosts

NekoLib 3.0 supports fixed references for independent hosts and explicit
selection for static calls. The [migration guide](docs/modules/Navigation/migrations/host-binding.md)
covers owner affinity, state, lifecycle events and shutdown. A failed or
unfinished teardown keeps its surface reserved. Forced in-process recovery
and automatic recreation remain outside this scope. The 2.x line retains
one mounted context.

#### `NAV-CHILD-NAVIGATION` — nested pages within a mounted host

Keep a parent page mounted while a child region navigates between pages.
For example, an installation selected in a control center should retain its
filters and edits while the user visits policies, configuration, and deployment.
Each region would own its current page, history, and page lifetime.

Define which region handles Back, how guards and session expiry apply, and
when leaving the parent releases child pages and pending work. Demonstrate
independent histories, denied navigation, and recovery after a failed child
load. Keep this distinct from [transient surface regions](docs/proposals/navigation-surface-regions.md)
and assess whether it fits the single mounted context retained in `2.x`.

#### `NAV-REGISTRY-GENERATORS` — compile-time registry generation

The optional C# analyzer generates an assembly-local catalog of page types.
The runtime merges those types with reflection and manual registrations.
Attributes and explicit configuration still determine metadata. Descriptor
and factory generation remain outside 3.0. See the
[discovery consumers](runtime_tests/Navigation/RegistryDiscovery/README.md).

#### `NAV-WPF-SELECTION` — declarative navigation from XAML

Explore an optional attached behavior in `NekoLib.Navigation.Wpf` that maps
a selector item to a page type. Let a shell declare its destinations in XAML
and keep the selected item aligned with the page the runtime actually shows.

Use the existing `NavigationResult` to follow redirects and restore the
previous selection on denial. Exercise Back, programmatic navigation, failed
loads, and rapid selection changes. A late completion must never overwrite a
newer selection or trigger another switch through the binding.

#### `NAV-REQUEST-POLICY` — competing navigation requests

Explore a global policy with per-page overrides through attributes or explicit
registration. Preserve the existing serialized behavior by default. Compare
`Reject`, `Queue`, `LatestWins` (replace pending requests), and `CancelPrevious`
(request cooperative cancellation of work already in progress).

Define the outcome each caller receives and the last safe cancellation point.
The [current runtime](docs/modules/Navigation/REFERENCE.md#cancellation-and-operation-admission)
exposes no caller cancellation token. Demonstrate what happens when a guard
or loader cannot stop, including rollback, late results, and shutdown.

#### `NAV-TYPED-PAYLOADS` — typed page arguments

Explore optional `PageView<T>` and `NavigationArgs<T>` contracts so callers
and pages agree on a payload type without repeated casts. Keep the existing
non-generic path available. Review missing values, redirects to pages with a
different payload type, and history restoration before choosing the API.

#### `DATA-BATCHES` — native batch execution

NekoLib 3.0 adds portable and provider-native batch dispatch and reusable
templates. See the [Data reference](docs/modules/Data/REFERENCE.md) for
transaction boundaries. Qualification on additional providers remains open.

#### `CORE-OBSERVATION` — opt-in diagnostics across module boundaries

Explore a reusable Core contract for checking whether a diagnostic has an
interested consumer before preparing it. Account for instance subscribers,
static event forwarding, and configured sinks. An internal forwarder alone
should incur no event allocation when its destination has no subscribers.

Keep module-specific events and isolate observer failures from the operation.
Preserve Data's independence from Core and its default SQL and result
redaction. The [Inspection rollout](#deferred-inspection-module-rollout)
remains a separate decision.

NekoLib 3.0 checks demand locally before building Data diagnostic
events and Navigation success log entries. No shared Core dependency is
required for those checks.

#### `MCP-INTEGRATION` — typed client and server wrappers

The [MCP package](docs/modules/Mcp/README.md) combines typed client and server
APIs over stdio. Tools support manual registration, attributes, reflection
and explicit configuration. Timeout, cancellation and observation remain
endpoint concerns.

The 3.1.0 candidate adds optional per-assembly discovery, a shared executor
and authenticated Streamable HTTP. The MCP host and the independent typed
HTTP host target .NET 10. Both client libraries keep their original targets.
See the [MCP transport guide](docs/modules/Mcp/HTTP.md) and
[HTTP hosting guide](docs/modules/Http/HOSTING.md).

#### `CONSUMER-QUALIFICATION` — evidence from application workloads

Use VAW as a candidate external consumer. Exercise competing selections and
child pages in Control Center, atomic queue drains in its data layer, and
request correlation in Bridge. Reproduce the workflows with synthetic inputs
so qualification can run without an existing installation or private data.

Extend the [resource budget investigation](docs/proposals/performance-resource-budgets.md)
by comparing individual and batched writes in three configurations. Run each
with diagnostics disabled, with internal forwarding only, and with active
consumers. Measure allocated bytes per operation, garbage collection pressure
under sustained load, and elapsed time separately. Record the target,
provider, batch size, and storage mode so an in-memory result can be compared
with a disk-backed workload.

#### Other unpromoted directions

- [automated release confidence](docs/proposals/automated-release-confidence.md);
- [measured performance and resource budgets](docs/proposals/performance-resource-budgets.md);
- [optional external evidence export](docs/proposals/external-evidence-export.md);
- [fleet-management assessment](docs/proposals/fleet-management-assessment.md);
- [intentional portability preparation](docs/proposals/portability-preparation.md);
  and
- [Navigation surface regions and toast orchestration](docs/proposals/navigation-surface-regions.md).

Their presence identifies a direction worth investigating. It does not reserve
an implementation slot or authorize product changes.

## Active guardrails and freezes

### Deferred Inspection module rollout

Broad Inspection instrumentation and state-changing actions remain frozen.
Core contracts, the global Inspection runtime, the Navigation producer, and the
Diagnostics read-only consumer exist, but a wider rollout has not demonstrated
enough operational value or a safe common action contract.

Current guardrails:

- Navigation is the only feature module that records Inspection operations;
- Diagnostics consumes only `IInspectionSnapshotSource` and cannot invoke
  actions;
- application code calling `Record(...)` manually is not proof that Data,
  Pipes, Devices, Watchdog, or Diagnostics emit module instrumentation;
- no feature module registers a real Inspection action;
- Watchdog crash notification crosses IPC and must not be treated as ordinary
  in-process recording; and
- no Instrumentation project family, TestControl project, plugin loader,
  privileged IPC host, or reflection activation system is accepted.

A future rollout must explicitly unfreeze one bounded module, define the
operational question its data answers, validate the smallest real producer,
preserve disabled/NO-OP behavior and both targets, and restore the broad freeze
after that scope closes. Data's `QueryExecutionContext` and Pipes'
`IPipeMetrics` remain the preferred first seams if this direction is promoted.

### Navigation stability-sensitive core

On 2026-12-22 the owner lifted the qualification freeze on `NavigationContext`,
`NavigationRuntime`, `PageRegistry`, and `PageFactory`. Changes to these types
now follow the ordinary [promotion process](TODO.md) and
[public API policy](docs/public-api-release-policy.md). No separate unfreeze
or automatic refreeze applies.

Preserve the [canonical lifecycle order](docs/modules/Navigation/REFERENCE.md#canonical-lifecycle-order-do-not-change)
and qualify changes against the [Navigation validation requirements](docs/modules/Navigation/VALIDATION_REQUIREMENTS.md).
The separate Inspection freeze remains in force.

## Explicit non-goals

Without a real use case and an accepted promotion, do not create a generic
application host, Neko-specific DI container, Microsoft DI wrapper, global
service registry, message bus, event bus, universal exception policy, broader
HTTP client abstraction, API gateway, ORM expansion, repository/unit-of-work
framework, scheduler, job engine, distributed cache, configuration framework,
secret manager, plugin platform, Instrumentation project family, TestControl
project, generic remote debugger, cloud backend, dashboard, updater inside
Watchdog, or fleet-control plane.

## Completed direction milestones

- NekoLib 3.0 pilot: [four workstream outcomes and Navigation architecture limits](docs/history/nekolib-3-pilot-closeout-2026-12-26.md).
- Phases A, B, and D: [architecture roadmap through Phase D](docs/history/architecture-roadmap-through-phase-d-2026-08-01.md).
- Phase C: [repository hygiene completion](docs/history/phase-c-repository-hygiene-2026-08-01.md).
- Phase E: [confidence stabilization completion](docs/history/phase-e-confidence-stabilization-2026-08-12.md).
- Phase G1: [typed HTTP integration completion](docs/history/phase-g1-http-integration-2026-08-16.md).
- Phase F1: [public API and release stability completion](docs/history/phase-f1-public-api-release-stability-2026-08-21.md).
- Data type adaptation and QueryBuilder normalization: [accepted decision and completion evidence](docs/modules/Data/audits/type-adaptation-querybuilder-api-review-2026-08-26.md).
- Stable family baseline: [`NekoLib 1.0.0`](docs/stable-release-1.0.0.md).

Historical test counts, hashes, package results, and implementation narratives
belong to those dated evidence records, not to this direction document.
