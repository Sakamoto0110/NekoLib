# Navigation 3.0 — Host binding and event propagation

**Document ID:** NAV-HOST-BINDING-PLAN

**Schema version:** 1

**Kind:** guide

**Lifecycle:** current

**Subject:** Resumable design and implementation plan for independent Navigation host bindings and instance event propagation

**Surface:** guide

**Boundary:** navigation

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

**Plan status:** Hybrid target implemented and verified in automated checks on both targets. Resume at 9.C for remaining qualification and G for approval.

**Objective.** Expose a single shared resolver as `NavigationService.TargetHost`. Preserve a one-to-one relationship between context and runtime. Keep each binding operationally independent throughout its lifetime.

This plan belongs to [NAV-MULTI-HOST-2](../../../ROADMAP.md#investigation-horizon) (baseline line 148). The 2.x contract remains single-host. The 3.0 architecture window carries no release commitment. [TODO.md](../../../TODO.md) remains the authority for promoted work.

**Resume after an interruption.** Locate the item marked “In progress” or “Blocked” and its last evidence. Reread this file from the title through the end of that item, including earlier decisions, diagrams, examples and parent requirements. If several items are open, read through the last one involved. When starting from scratch, begin at item 1. A conversation summary cannot replace this read.

**Update discipline.** Keep the item IDs and the two lines under each item. Update the status line when work starts, blocks or finishes. Record the last verified result, evidence location and next action with the item before pausing. Check a box only after verification. Keep historical evidence separate from new results. Close a parent item only after its children have been verified.

**Baseline.** The investigation used the working copy based on `a4472d2889a1f03d2771e63e5203b16da8907e10`. The [technical reference](REFERENCE.md) describes the existing implementation. Code sketches below are candidates. The original plan contains nine numbered items, eight implementation phases and a final approval gate.

## 1. Intended architecture

**Status:** Verified for the implemented candidate in the focused, native and IL checks. Release review is separate.

**Resume:** Before working on item 1, reread this plan from the beginning through item 1, inclusive.

```text
NavigationService.TargetHost (shared NavigationTarget)
    │
    └── ConcurrentDictionary
            │
            ├── NavigationEntry A
            │   ├── NavigationContext
            │   ├── NavigationRuntime
            │   ├── NavigationBootstrapLifetime
            │   ├── SessionTimeoutLifetime
            │   ├── Event subscriptions
            │   └── Operation admission
            │
            └── NavigationEntry B
                ├── NavigationContext
                ├── NavigationRuntime
                ├── NavigationBootstrapLifetime
                ├── SessionTimeoutLifetime
                ├── Event subscriptions
                └── Operation admission
```

### 1.A · Architectural invariants

**Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

**Resume:** Before working on item 1.A, reread this plan from the beginning through item 1.A, inclusive.

- **1.01** Each mounted context has exactly one runtime. Each runtime owns exactly one context.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.01, reread this plan from the beginning through 1.01, inclusive.

- **1.02** Each active binding owns one native surface exclusively. The same surface cannot belong to another live binding.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.02, reread this plan from the beginning through 1.02, inclusive.

- **1.03** Give every mount a unique, immutable identity. A remount receives a fresh identity.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.03, reread this plan from the beginning through 1.03, inclusive.

- **1.04** Allow multiple consumers to use the same binding.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.04, reread this plan from the beginning through 1.04, inclusive.

- **1.05** Changing the external destination affects new requests through that route. Admitted operations, continuations, redirects and timers keep their original binding.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.05, reread this plan from the beginning through 1.05, inclusive.

- **1.06** Internal operations use the owner they already have. They never resolve a global destination.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.06, reread this plan from the beginning through 1.06, inclusive.

- **1.07** Limit internal singleton access to construction and teardown. External callers can still resolve a binding by identity.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.07, reread this plan from the beginning through 1.07, inclusive.

- **1.08** Keep the runtime inaccessible to consumers.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.08, reread this plan from the beginning through 1.08, inclusive.

- **1.09** Preserve the [canonical lifecycle order](REFERENCE.md#canonical-lifecycle-order-do-not-change), including UI dispatch before the navigation gate.

  **Status:** Verified. See full-release, full-debug, consumer-one and the compiled boundary audit in il.log.

  **Resume:** Before working on 1.09, reread this plan from the beginning through 1.09, inclusive.

## 2. Phase 1 — Establish regression coverage

**Status:** Verified. All regression and pilot cases passed in pilot-3 on both targets.

**Resume:** Before working on item 2, reread this plan from the beginning through item 2, inclusive.

Turn the investigation findings into reproducible tests before refactoring. Capture the initial behavior and use the same scenarios to check the corrected behavior.

- [x] **2.01** Reenter the bootstrap through `ConfigureServices()` on the same UI thread and native surface.

  **Status:** Verified on both targets in selection. Reentry fails before inner callbacks.

  **Resume:** Before working on 2.01, reread this plan from the beginning through 2.01, inclusive.

- [x] **2.02** Start a second bootstrap while the first host has an admitted operation waiting to finish.

  **Status:** Verified on both targets in selection. The original operation drains normally.

  **Resume:** Before working on 2.02, reread this plan from the beginning through 2.02, inclusive.

- [x] **2.03** Keep an old context across shutdown and remount. Resume a delayed callback and check that it cannot navigate the replacement host.

  **Status:** Verified on both targets in selection. Former callbacks cannot use the remount.

  **Resume:** Before working on 2.03, reread this plan from the beginning through 2.03, inclusive.

- [x] **2.04** Attempt to pair context A with runtime B. Construction must prevent that combination.

  **Status:** Verified on both targets. The entry derives its context solely from the runtime. Mismatched expiry was rejected.

  **Resume:** Before working on 2.04, reread this plan from the beginning through 2.04, inclusive.

- [x] **2.05** Attempt to create two runtimes for the same context. Verify exclusive ownership even when both would share one dispatcher.

  **Status:** Verified on both targets in selection. A second runtime cannot claim the context.

  **Resume:** Before working on 2.05, reread this plan from the beginning through 2.05, inclusive.

- [x] **2.06** Publish events after changing the external destination. Check the sender and the original binding.

  **Status:** Verified on both targets in HostSelectionTests, including an in-handler selection change.

  **Resume:** Before working on 2.06, reread this plan from the beginning through 2.06, inclusive.

- [x] **2.07** Inject failures that existing teardown paths silently absorb. Verify the caller can distinguish failure from success.

  **Status:** Verified for the first fault in HostBindingRegressionTests. Extend to the pilot matrix in 9.B.15.

  **Resume:** Before working on 2.07, reread this plan from the beginning through 2.07, inclusive.

- [x] **2.08** Check for retained references and subscriptions after shutdown.

  **Status:** Verified. The pilot-3 failure cases retained only the injected roots until explicit test cleanup. All silent failures were surfaced.

  **Resume:** Before working on 2.08, reread this plan from the beginning through 2.08, inclusive.

In the [previous pilot](../../history/nekolib-3-pilot-closeout-2026-12-26.md#teardown-and-restart), **8 of 28 fault-injection scenarios** reported success while a subscription remained reachable after garbage collection. Include all eight in regression coverage and repeat the full set in phase 8. This is historical evidence. See [NAV-FINDING-005](FINDINGS.md#nav-finding-005).

## 3. Phase 2 — Construct and register the binding

**Status:** Verified. Startup and rollback coverage passed on both targets.

**Resume:** Before working on item 3, reread this plan from the beginning through item 3, inclusive.

Only the bootstrap initiates construction. It builds a runtime from one context. The internal `NavigationEntry` claims that runtime and obtains the matching context from it. The entry has no second context parameter. See [PageNavBootstrap.Start](../../../src/Navigation/NekoLib.Navigation/Bootstrap/PageNavBootstrap.cs) and [NavigationEntry](../../../src/Navigation/NekoLib.Navigation/Runtime/Core/NavigationEntry.cs).

```csharp
internal sealed class NavigationEntry
    : INavigationTimeoutOwner, IAsyncDisposable
{
    private NavigationRuntime? _runtime;
    internal NavigationContext Context => Volatile.Read(ref _runtime)?.Context
        ?? throw new ObjectDisposedException(nameof(NavigationHost));

    internal Guid BindingId { get; }
}
```

### 3.A · Mount sequence

**Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

**Resume:** Before working on item 3.A, reread this plan from the beginning through item 3.A, inclusive.

```text
Use(panel) checks for a null native surface
  ↓
Start() or Start(owner)
  ↓
TryAdd(nativeHost, reservation)
  ↓
Construct adapter and validate native host
  ↓
Build and validate page registry
  ↓
Create platform services
  ↓
Create context
  ↓
Create runtime
  ↓
Wire instance events
  ↓
Configure observers and timers
  ↓
Publish, select and enable admission under the selection lock
  ↓
Return fixed host reference
  ↓
For an out overload, copy the returned host's BindingId and return that same host
```

Keep `Start()` synchronous. Create a reservation separately from the object under construction so that `this` never escapes an unfinished constructor. Only an active binding can be returned to a caller.

- [x] **3.01** Use a `ConcurrentDictionary` keyed by the native surface with reference identity comparison. The native panel remains the same even when an adapter creates another wrapper.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.01, reread this plan from the beginning through 3.01, inclusive.

- [x] **3.02** Use `TryAdd` to reserve the surface before any consumer-configurable callback can reenter the bootstrap. A duplicate fails without constructing resources or changing the original reservation.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.02, reread this plan from the beginning through 3.02, inclusive.

- [x] **3.03** Keep binding identity independent of the native window address or handle.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.03, reread this plan from the beginning through 3.03, inclusive.

- [x] **3.04** Prevent lookup of partially constructed bindings. Publish a complete entry only after all required wiring succeeds.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.04, reread this plan from the beginning through 3.04, inclusive.

- [x] **3.05** Prevent timers and observers from starting operational callbacks before activation. Wire them before enabling admission.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.05, reread this plan from the beginning through 3.05, inclusive.

- [x] **3.06** On failure, roll back the acquired resources in reverse acquisition order. Preserve the original error and report cleanup failures.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.06, reread this plan from the beginning through 3.06, inclusive.

- [x] **3.07** Release only the matching reservation after confirmed rollback.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.07, reread this plan from the beginning through 3.07, inclusive.

- [x] **3.08** Retain the reservation and block recreation if rollback fails or remains incomplete.

  **Status:** Verified by HostConstructionTests and HostBindingRegressionTests. Publication requires completed wiring and matching ownership.

  **Resume:** Before working on 3.08, reread this plan from the beginning through 3.08, inclusive.

## 4. Phase 3 — Move facade state to each binding

**Status:** Verified on both targets. The fixed entry owns admission, shutdown and lifecycle state.

**Resume:** Before working on item 4, reread this plan from the beginning through item 4, inclusive.

Move the following fields from [NavigationService](../../../src/Navigation/NekoLib.Navigation/NavigationService.cs), starting at baseline line 28. Each binding needs independent state, including the operation count used by shutdown.

- **4.01** `_context` → `NavigationEntry`. Own the context for this mount.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.01, reread this plan from the beginning through 4.01, inclusive.

- **4.02** `_runtime` → `NavigationEntry`. Construct it from this entry’s context.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.02, reread this plan from the beginning through 4.02, inclusive.

- **4.03** `_observationLifetime` → `NavigationEntry`. Keep diagnostic subscriptions local.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.03, reread this plan from the beginning through 4.03, inclusive.

- **4.04** `_bootstrapLifetime` → `NavigationEntry`. Own the native resources and timers.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.04, reread this plan from the beginning through 4.04, inclusive.

- **4.05** `_lifecycleSync` → `NavigationEntry`. Synchronize that binding’s lifecycle transitions.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.05, reread this plan from the beginning through 4.05, inclusive.

- **4.06** `_shutdownTask` → `NavigationEntry`. Share one completion among concurrent shutdown callers for this binding.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.06, reread this plan from the beginning through 4.06, inclusive.

- **4.07** `_shuttingDown` → `NavigationEntry`. Close admission only for the affected binding.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.07, reread this plan from the beginning through 4.07, inclusive.

- **4.08** `_activeRuntimeOperations` → `NavigationEntry`. Count work admitted by that owner.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.08, reread this plan from the beginning through 4.08, inclusive.

- **4.09** `_runtimeOperationsDrained` → `NavigationEntry`. Signal only that owner’s drain.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.09, reread this plan from the beginning through 4.09, inclusive.

- **4.10** Event subscribers → the public host instance. Removing one host leaves other subscriptions intact.

  **Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

  **Resume:** Before working on 4.10, reread this plan from the beginning through 4.10, inclusive.

### 4.A · Operation admission and release

**Status:** Verified on both targets by NavigationServiceLifecycleTests and HostSelectionTests in selection.

**Resume:** Before working on item 4.A, reread this plan from the beginning through item 4.A, inclusive.

Bind `RuntimeLease` exclusively to the entry that admitted the request. Release the lease against that same entry on success, failure or cancellation.

```text
External request
       ↓
Resolve binding
       ↓
Acquire local lease
       ↓
Runtime operation
       ↓
Release local lease
```

After admission, the operation never consults the resolver again. If the selected binding has stopped accepting work, reject the attempt. Do not fall back to a different binding.

[NavigationService.cs](../../../src/Navigation/NekoLib.Navigation/NavigationService.cs) forwards unqualified calls to the one [NavigationTarget](../../../src/Navigation/NekoLib.Navigation/NavigationTarget.cs). The target owns selection and selected subscriptions. [NavigationEntry](../../../src/Navigation/NekoLib.Navigation/Runtime/Core/NavigationEntry.cs) owns admission and lease accounting. [NavigationRuntime.cs](../../../src/Navigation/NekoLib.Navigation/Runtime/Core/NavigationRuntime.cs) owns `Current`, the page caches, the navigation gate and the lifecycle callbacks.

## 5. Phase 4 — Remove static shortcuts

**Status:** Verified. Nine legacy sites removed. No operational resolver access in compiled code.

**Resume:** Before working on item 5, reread this plan from the beginning through item 5, inclusive.

Account for all nine access sites identified by the audit. Eight belong to normal operation and one belongs to mounting. Event wiring and lease disposal are tracked separately.

- **5.R.01** `IsCurrentContext()` × 5. Replace the idle check and the four session-timeout checks with state local to the owning binding.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.R.01, reread this plan from the beginning through 5.R.01, inclusive.

- **5.R.02** `NavigationService.Current` × 1. Ask the owner whether its idle page is current. Keep the page instance private to the runtime.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.R.02, reread this plan from the beginning through 5.R.02, inclusive.

- **5.R.03** `ExpireIdleAsync()` × 2. Admit both idle and session expiry through their own binding.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.R.03, reread this plan from the beginning through 5.R.03, inclusive.

- **5.R.04** `UseContext()` × 1. Register and activate the binding during construction.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.R.04, reread this plan from the beginning through 5.R.04, inclusive.

### 5.A · Internal timeout contract

**Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

**Resume:** Before working on item 5.A, reread this plan from the beginning through item 5.A, inclusive.

```csharp
internal interface INavigationTimeoutOwner
{
    NavigationSession Session { get; }

    bool IsActive { get; }

    bool IsIdlePageCurrent();

    Task ExpireIdleAsync(Func<bool> tryBegin);
}
```

This interface stays internal to `NekoLib.Navigation`. Give the timer a single owner that supplies session access and expiry admission. Keep the callback tied to the same binding.

- [x] **5.01** Give each timer only its own `INavigationTimeoutOwner`.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.01, reread this plan from the beginning through 5.01, inclusive.

- [x] **5.02** Prevent callers from independently injecting a context and an expiry target. A timer for A must never sign out A while navigating B.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.02, reread this plan from the beginning through 5.02, inclusive.

- [x] **5.03** Preserve checks for the current session generation, pending timeout and interaction generation.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.03, reread this plan from the beginning through 5.03, inclusive.

- [x] **5.04** Validate expiry admission atomically. Shutdown may start after `IsActive` is read and before the request is admitted.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.04, reread this plan from the beginning through 5.04, inclusive.

- [x] **5.05** Keep UI work on the owning dispatcher.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.05, reread this plan from the beginning through 5.05, inclusive.

- [x] **5.06** Prevent callbacks from a former binding from reaching a replacement mount.

  **Status:** Verified by SessionTimeoutLifetimeTests, PageNavBootstrapLifetimeTests and the IL audit on both targets.

  **Resume:** Before working on 5.06, reread this plan from the beginning through 5.06, inclusive.

Trace the affected paths in [NavigationBootstrapLifetime.cs](../../../src/Navigation/NekoLib.Navigation/Bootstrap/NavigationBootstrapLifetime.cs) and [SessionTimeoutLifetime.cs](../../../src/Navigation/NekoLib.Navigation/Bootstrap/SessionTimeoutLifetime.cs).

## 6. Phase 5 — Event bubble-up

**Status:** Verified. Operational events travel through one instance stream, including optional selected-facade subscriptions.

**Resume:** Before working on item 6, reread this plan from the beginning through item 6, inclusive.

Use a single propagation path for operational events. The runtime and entry publish only through the fixed host. The target can subscribe to the selected host's public instance events on behalf of external callers. Each forwarder checks its own selection identity, takes a subscriber snapshot and releases the selection lock before invoking application code.

```text
NavigationRuntime
        │
        │ Instance event
        ▼
NavigationEntry
        │
        │ Instance forwarding
        ▼
Public Navigation Host
        │
        ├── Consumer subscribers
        ├── Inspection
        ├── Selected subscriptions shared by TargetHost and the static facade
        └── Optional consumer-supplied multi-host observer
```

### 6.A · Events to forward

**Status:** Verified in HostSelectionTests and NavigationServiceSubscriberIsolationTests.

**Resume:** Before working on item 6.A, reread this plan from the beginning through item 6.A, inclusive.

- [x] **6.E.01** `Navigating`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.01, reread this plan from the beginning through 6.E.01, inclusive.

- [x] **6.E.02** `Navigated`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.02, reread this plan from the beginning through 6.E.02, inclusive.

- [x] **6.E.03** `NavigationFailed`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.03, reread this plan from the beginning through 6.E.03, inclusive.

- [x] **6.E.04** `CurrentChanged`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.04, reread this plan from the beginning through 6.E.04, inclusive.

- [x] **6.E.05** `HistoryChanged`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.05, reread this plan from the beginning through 6.E.05, inclusive.

- [x] **6.E.06** `OnFirstPageAttached`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.06, reread this plan from the beginning through 6.E.06, inclusive.

- [x] **6.E.07** `OnNoPageAttached`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.07, reread this plan from the beginning through 6.E.07, inclusive.

- [x] **6.E.08** `OnNoPageVisible`

  **Status:** Verified in full-release and full-debug. Fixed and selected subscriptions use the same event data.

  **Resume:** Before working on 6.E.08, reread this plan from the beginning through 6.E.08, inclusive.

### 6.B · Event identity

**Status:** Verified. Runtime stamps binding ID, UTC timestamp and per-binding sequence at emission.

**Resume:** Before working on item 6.B, reread this plan from the beginning through item 6.B, inclusive.

Capture immutable metadata at the point of emission. Preserve the binding ID and UTC timestamp at every hop. Sequence orders events from a single binding even when their timestamps coincide.

```csharp
Guid BindingId
DateTime TimestampUtc
long Sequence
```

### 6.C · Propagation rules

**Status:** Verified by focused tests and the native consumer with mixed owner types.

**Resume:** Before working on item 6.C, reread this plan from the beginning through item 6.C, inclusive.

- [x] **6.P.01** Use the originating public host instance as `sender`.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.01, reread this plan from the beginning through 6.P.01, inclusive.

- [x] **6.P.02** Allow one handler to observe hosts with different owner types.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.02, reread this plan from the beginning through 6.P.02, inclusive.

- [x] **6.P.03** Deliver the event without looking up the currently selected host.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.03, reread this plan from the beginning through 6.P.03, inclusive.

- [x] **6.P.04** Keep the original identity unchanged through forwarding.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.04, reread this plan from the beginning through 6.P.04, inclusive.

- [x] **6.P.05** Invoke synchronous handlers on the originating dispatcher.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.05, reread this plan from the beginning through 6.P.05, inclusive.

- [x] **6.P.06** Isolate each subscriber exception so later subscribers still run.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.06, reread this plan from the beginning through 6.P.06, inclusive.

- [x] **6.P.07** Preserve the original lifecycle event order.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.07, reread this plan from the beginning through 6.P.07, inclusive.

- [x] **6.P.08** Eliminate duplicate delivery through parallel forwarding paths.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.08, reread this plan from the beginning through 6.P.08, inclusive.

- [x] **6.P.09** Detach event subscriptions deterministically during teardown.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.09, reread this plan from the beginning through 6.P.09, inclusive.

- [x] **6.P.10** Allow normal operation without a global observer.

  **Status:** Verified. See HostSelectionTests, subscriber isolation and consumer-one native results.

  **Resume:** Before working on 6.P.10, reread this plan from the beginning through 6.P.10, inclusive.

An optional multi-host observer can subscribe to individual public hosts. Hosts have no obligation to create one.

### 6.D · Inspection and Telemetry

**Status:** Verified. Inspection providers and cleanup are local. The telemetry and trace suites passed.

**Resume:** Before working on item 6.D, reread this plan from the beginning through item 6.D, inclusive.

- **6.D.01** Move the six subscriptions and six matching removals in [InspectionNavigationObserver](../../../src/Navigation/NekoLib.Navigation/Diagnostics/InspectionNavigationObserver.cs) from the static facade to the corresponding instance. The original wiring starts at baseline line 209.

  **Status:** Verified. Inspection subscribes and unsubscribes through the local instance stream.

  **Resume:** Before working on 6.D.01, reread this plan from the beginning through 6.D.01, inclusive.

- **6.D.02** Give Inspection providers binding-specific identities so multiple hosts can share a recorder without key collisions.

  **Status:** Verified. Two hosts sharing a recorder published 16 providers each, then detached independently.

  **Resume:** Before working on 6.D.02, reread this plan from the beginning through 6.D.02, inclusive.

- **6.D.03** Keep diagnostics separate from lifecycle event propagation. Preserve correlation, terminal ordering and the disabled behavior of the diagnostics and telemetry channels.

  **Status:** Verified in full-debug and full-release. Trace correlation and subscriber isolation passed.

  **Resume:** Before working on 6.D.03, reread this plan from the beginning through 6.D.03, inclusive.

## 7. Phase 6 — Deterministic teardown

**Status:** Verified in the exercised fault matrix. Incomplete cleanup preserves the matching reservation.

**Resume:** Before working on item 7, reread this plan from the beginning through item 7, inclusive.

### 7.A · Binding state machine

**Status:** Verified by HostConstructionTests, NativeBindingRecoveryTests and NavigationServiceLifecycleTests.

**Resume:** Before working on item 7.A, reread this plan from the beginning through item 7.A, inclusive.

```text
             Reserved
                │
                ▼
           Constructing
                │
                ▼
              Active
                │
                ▼
             Stopping
                │
                ▼
             Draining
                │
                ▼
             Disposing
              /     \
             /       \
        Disposed    Faulted
            │           │
         Release      Retain
```

On a construction failure, roll back the incomplete mount under the same cleanup confirmation rules. A stalled operation keeps cleanup incomplete. Neither a timeout nor an unavailable dispatcher establishes that a resource was released.

### 7.B · Shutdown order

**Status:** Verified. The native pilot, delayed load and modal tests cover shutdown and disposal order.

**Resume:** Before working on item 7.B, reread this plan from the beginning through item 7.B, inclusive.

Keep the window and its dispatcher alive until cleanup completes. A callback can request shutdown and return. The owner waiting for completion must be outside the operation being drained. Keep the [pilot’s shutdown dependency findings](../../history/nekolib-3-pilot-closeout-2026-12-26.md#shutdown-requests-and-dependencies) in scope.

1. **7.B.01** Mark the binding unavailable to new requests.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.01, reread this plan from the beginning through 7.B.01, inclusive.

2. **7.B.02** Close admission. Coordinate this with the preceding transition so that no new lease can enter through an old reference.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.02, reread this plan from the beginning through 7.B.02, inclusive.

3. **7.B.03** Disable the idle and session timers.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.03, reread this plan from the beginning through 7.B.03, inclusive.

4. **7.B.04** Drain previously admitted operations. Preserve [operation-specific admission boundaries](REFERENCE.md#cancellation-and-operation-admission). A modal lease ends once its surface is registered so teardown can close the pending modal.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.04, reread this plan from the beginning through 7.B.04, inclusive.

5. **7.B.05** Discard late background-load results. Stop waiting on the runtime wrapper, close its mask and observe late failures. Arbitrary page-owned work may outlive the wrapper.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.05, reread this plan from the beginning through 7.B.05, inclusive.

6. **7.B.06** Close surfaces and complete pending modal operations.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.06, reread this plan from the beginning through 7.B.06, inclusive.

7. **7.B.07** Tear down pages on the owner’s dispatcher in the canonical lifecycle order.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.07, reread this plan from the beginning through 7.B.07, inclusive.

8. **7.B.08** Clear the applicable history and caches.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.08, reread this plan from the beginning through 7.B.08, inclusive.

9. **7.B.09** Publish terminal diagnostics while observers are still attached.

   **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

   **Resume:** Before working on 7.B.09, reread this plan from the beginning through 7.B.09, inclusive.

10. **7.B.10** Disconnect event forwarding and detach subscribers belonging to this binding.

    **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

    **Resume:** Before working on 7.B.10, reread this plan from the beginning through 7.B.10, inclusive.

11. **7.B.11** Unregister observers and state providers.

    **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

    **Resume:** Before working on 7.B.11, reread this plan from the beginning through 7.B.11, inclusive.

12. **7.B.12** Dispose of the bootstrap resources.

    **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

    **Resume:** Before working on 7.B.12, reread this plan from the beginning through 7.B.12, inclusive.

13. **7.B.13** Confirm cleanup of all resources owned by this binding. Keep a record of any outstanding resource.

    **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

    **Resume:** Before working on 7.B.13, reread this plan from the beginning through 7.B.13, inclusive.

14. **7.B.14** Release the registry entry only if it still matches this reservation. An old release must never remove a newer mount.

    **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

    **Resume:** Before working on 7.B.14, reread this plan from the beginning through 7.B.14, inclusive.

15. **7.B.15** Complete the shared shutdown task with the verified outcome.

    **Status:** Verified in pilot-3 by lifecycle, admission, late background, modal, event and recovery tests.

    **Resume:** Before working on 7.B.15, reread this plan from the beginning through 7.B.15, inclusive.

### 7.C · Failure handling

**Status:** Verified in the delayed, unavailable dispatcher, combined failure and remount scenarios.

**Resume:** Before working on item 7.C, reread this plan from the beginning through item 7.C, inclusive.

- **7.C.01** **Concurrent shutdown requests.** Share the same shutdown operation for the affected binding.

  **Status:** Verified in pilot-3 with delayed teardown, same-surface retries and faulted subscriptions. Exercise unavailable dispatch separately.

  **Resume:** Before working on 7.C.01, reread this plan from the beginning through 7.C.01, inclusive.

- **7.C.02** **Repeated disposal.** Make disposal idempotent.

  **Status:** Verified in pilot-3 with delayed teardown, same-surface retries and faulted subscriptions. Exercise unavailable dispatch separately.

  **Resume:** Before working on 7.C.02, reread this plan from the beginning through 7.C.02, inclusive.

- **7.C.03** **Cleanup exception.** Continue every remaining safe cleanup step and propagate the failures to the consumer.

  **Status:** Verified in pilot-3 with delayed teardown, same-surface retries and faulted subscriptions. Exercise unavailable dispatch separately.

  **Resume:** Before working on 7.C.03, reread this plan from the beginning through 7.C.03, inclusive.

- **7.C.04** **Unavailable dispatcher.** Report the failure and block recreation. UI-affine cleanup stays on the owner’s UI thread.

  **Status:** Verified. An unavailable dispatcher faults shutdown and leaves the native reservation held.

  **Resume:** Before working on 7.C.04, reread this plan from the beginning through 7.C.04, inclusive.

- **7.C.05** **Stalled disposer.** Report incomplete cleanup and keep recreation blocked while the disposer has not returned.

  **Status:** Verified. The late case timed out only the wait. Shutdown remained pending and rejected recreation until release.

  **Resume:** Before working on 7.C.05, reread this plan from the beginning through 7.C.05, inclusive.

- **7.C.06** **Incomplete teardown.** Retain ownership of unresolved resources. Do not publish successful completion.

  **Status:** Verified in pilot-3 with delayed teardown, same-surface retries and faulted subscriptions. Exercise unavailable dispatch separately.

  **Resume:** Before working on 7.C.06, reread this plan from the beginning through 7.C.06, inclusive.

- **7.C.07** **Late disposal after remount.** Reject an attempt to remove a replacement binding with the old reservation.

  **Status:** Verified in pilot-3 with delayed teardown, same-surface retries and faulted subscriptions. Exercise unavailable dispatch separately.

  **Resume:** Before working on 7.C.07, reread this plan from the beginning through 7.C.07, inclusive.

- **7.C.08** **Confirmed teardown.** Release the matching registration and allow a fresh mount.

  **Status:** Verified in pilot-3 with delayed teardown, same-surface retries and faulted subscriptions. Exercise unavailable dispatch separately.

  **Resume:** Before working on 7.C.08, reread this plan from the beginning through 7.C.08, inclusive.

### 7.D · Cleanup paths that currently absorb errors

**Status:** Verified in full-release and full-debug, including timer, observer and provider cleanup.

**Resume:** Before working on item 7.D, reread this plan from the beginning through item 7.D, inclusive.

- **7.D.01** Review [NavigationService.DisposeMountHandles](../../../src/Navigation/NekoLib.Navigation/NavigationService.cs), baseline line 610. Propagate observer and bootstrap cleanup failures.

  **Status:** Verified. Observer and bootstrap errors reach the caller, individually and combined.

  **Resume:** Before working on 7.D.01, reread this plan from the beginning through 7.D.01, inclusive.

- **7.D.02** Review [NavigationBootstrapLifetime.DisposeCore](../../../src/Navigation/NekoLib.Navigation/Bootstrap/NavigationBootstrapLifetime.cs), baseline line 394. Preserve timer and interaction observer disposal failures.

  **Status:** Verified by timer, observer, detach and disposal fault injection in HostConstructionTests.

  **Resume:** Before working on 7.D.02, reread this plan from the beginning through 7.D.02, inclusive.

- **7.D.03** Review [NavigationObservationLifetime.Dispose](../../../src/Navigation/NekoLib.Navigation/Diagnostics/NavigationObservationLifetime.cs). Preserve errors from individual handles while continuing cleanup in reverse order.

  **Status:** Verified. Combined failures retain original exception identities in execution order.

  **Resume:** Before working on 7.D.03, reread this plan from the beginning through 7.D.03, inclusive.

- **7.D.04** Review [InspectionNavigationObserver.DisposeRegistrations](../../../src/Navigation/NekoLib.Navigation/Diagnostics/InspectionNavigationObserver.cs), baseline line 1570. Report incomplete removal of providers.

  **Status:** Verified. All 16 unregister calls were attempted, errors were propagated and remount was blocked.

  **Resume:** Before working on 7.D.04, reread this plan from the beginning through 7.D.04, inclusive.

## 8. Phase 7 — Consumer migration

**Status:** Verified. The consumer migration guide and examples reflect the shared target and fixed host APIs. See the hybrid target verification below.

**Resume:** Before working on item 8, reread this plan from the beginning through item 8, inclusive.

### 8.A · Single-window consumer

**Status:** Verified. Both ID overloads invoke the corresponding Start once. Both targets passed success, duplicate mount, failed startup and remount checks.

**Resume:** Before working on item 8.A, reread this plan from the beginning through item 8.A, inclusive.

```csharp
var host = PageNavBootstrap
    .Use<WinFormsPlatformAdapter>(mainPanel)
    .ConfigurePages(p => p.Register<DashboardPage>())
    .Start(out var bindingId);

host.Navigated += OnNavigated;

await NavigationService.TargetHost.SwitchPage<DashboardPage>();
```

Use `Start()` if no separate ID is needed. Keep `host` for the window's own operations and shutdown. The direct target call above follows the selected binding and needs no indexer.

### 8.B · Multiple hosts

**Status:** Verified. A stored target followed selections across two native dispatchers while captured hosts retained their identity. See consumer-hybrid7.

**Resume:** Before working on item 8.B, reread this plan from the beginning through item 8.B, inclusive.

```csharp
var primary = PageNavBootstrap
    .Use<WinFormsPlatformAdapter>(primaryPanel)
    .ConfigurePages(p => p.Register<DashboardPage>())
    .Start(primaryWindow, out var primaryId);

var secondary = PageNavBootstrap
    .Use<WinFormsPlatformAdapter>(secondaryPanel)
    .ConfigurePages(p => p.Register<DashboardPage>())
    .Start(out var secondaryId);

primary.Navigated += OnNavigated;
secondary.Navigated += OnNavigated;

var target = NavigationService.TargetHost;
var captured = NavigationService.CurrentHost;       // secondary
await target[primaryId].SwitchPage<DashboardPage>();
var page = NavigationService.CurrentPage;           // primary.Current
await target[secondaryId].SwitchPage<DashboardPage>();
await primary.SwitchPage<DashboardPage>();          // leaves secondary selected
```

### 8.C · Consumer-facing contract

**Status:** Verified. CurrentHost and CurrentPage are per-read snapshots. The target and static facade share selection, events and shutdown. See HostSelectionTests and the migration guide.

**Resume:** Before working on item 8.C, reread this plan from the beginning through item 8.C, inclusive.

The [migration guide](migrations/host-binding.md) records the consumer contract implemented in the working tree. Public API acceptance remains a separate review.

- `Start()` and `Start(owner)` return fixed references. Each `out Guid bindingId` overload calls its original overload exactly once and copies the returned host's ID on success. A failed call leaves any previous output value untouched.
- `NavigationService.TargetHost` is stable across mounts. Its unindexed commands, events and shutdown share the static facade's selection. The last successful start or explicit selection wins. A command captures one host at invocation.
- `TargetHost[id]` selects and returns a fixed reference. An unknown or stopping binding throws without changing selection. `TargetHost.TryGetHost` performs a neutral lookup. An indexed call such as `target[id].SwitchPage<T>()` uses the fixed reference even if another thread changes selection.
- `CurrentHost` and `CurrentPage` return the selected host and its page at each read. Either can be null. To read a matching pair across concurrent selection changes, capture the host once and use `host?.Current`. The example above assumes no concurrent selection changes.
- On removal, the most recently active surviving binding becomes selected. Removing the last binding clears the selection and its shared subscriptions. Keep the fixed reference for repeated shutdown requests.

**Clarification recorded after the plan.** `OnNavigated` is an optional method supplied by the consumer. The host exposes the event and the library supplies the sender and event data. The handler in these examples can subscribe to more than one host. Navigation works without subscribers. The following signature illustrates the consumer side of the candidate API.

```csharp
private void OnNavigated(
    INavigationHost sender,
    NavigatedEventArgs e)
{
    Debug.WriteLine(e.BindingId);
}
```

## 9. Phase 8 — Qualification

**Status:** Automated checks complete. Human interaction, designer review and release-duration qualification remain open in 9.C.

**Resume:** Before working on item 9, reread this plan from the beginning through item 9, inclusive.

### 9.A · Required platform matrix

**Status:** Verified. The four isolated binding.7 consumers and four accelerated native recovery runs passed. See hybrid target verification.

**Resume:** Before working on item 9.A, reread this plan from the beginning through item 9.A, inclusive.

| Adapter | `net481` | `net9.0-windows` |
|---|:---:|:---:|
| WinForms | 9.A.01 | 9.A.02 |
| WPF | 9.A.03 | 9.A.04 |

- **9.A.01** WinForms on `net481`.

  **Status:** Verified. See consumer-hybrid7 and hybrid-e3 for the corresponding adapter and target.

  **Resume:** Before working on 9.A.01, reread this plan from the beginning through 9.A.01, inclusive.

- **9.A.02** WinForms on `net9.0-windows`.

  **Status:** Verified. See consumer-hybrid7 and hybrid-e3 for the corresponding adapter and target.

  **Resume:** Before working on 9.A.02, reread this plan from the beginning through 9.A.02, inclusive.

- **9.A.03** WPF on `net481`.

  **Status:** Verified. See consumer-hybrid7 and hybrid-e3 for the corresponding adapter and target.

  **Resume:** Before working on 9.A.03, reread this plan from the beginning through 9.A.03, inclusive.

- **9.A.04** WPF on `net9.0-windows`.

  **Status:** Verified. See consumer-hybrid7 and hybrid-e3 for the corresponding adapter and target.

  **Resume:** Before working on 9.A.04, reread this plan from the beginning through 9.A.04, inclusive.

### 9.B · Acceptance scenarios

**Status:** Verified. All 18 automated scenarios passed within the scope documented in the execution log.

**Resume:** Before working on item 9.B, reread this plan from the beginning through item 9.B, inclusive.

- [x] **9.B.01** Run two hosts on the same dispatcher.

  **Status:** Verified. Five owners shared each STA loop in all four package runs.

  **Resume:** Before working on 9.B.01, reread this plan from the beginning through 9.B.01, inclusive.

- [x] **9.B.02** Run two hosts on different dispatchers.

  **Status:** Verified. The consumer used two independent native dispatchers per run.

  **Resume:** Before working on 9.B.02, reread this plan from the beginning through 9.B.02, inclusive.

- [x] **9.B.03** Exercise ten hosts with different owner types.

  **Status:** Verified. Ten different generic shell types implemented one consumer interface.

  **Resume:** Before working on 9.B.03, reread this plan from the beginning through 9.B.03, inclusive.

- [x] **9.B.04** Subscribe one consumer handler to multiple hosts. Check the identity of each sender.

  **Status:** Verified. A single handler accessed the correct typed owner and dispatcher for every event, including duplicate add/remove.

  **Resume:** Before working on 9.B.04, reread this plan from the beginning through 9.B.04, inclusive.

- [x] **9.B.05** Transfer the external destination while navigation is in progress. The admitted operation stays with its original host.

  **Status:** Verified. Fixed operations and selected route changes passed in HostSelectionTests and native consumers.

  **Resume:** Before working on 9.B.05, reread this plan from the beginning through 9.B.05, inclusive.

- [x] **9.B.06** Change the destination during a redirect. Preserve the binding and correlation for the entire redirect chain.

  **Status:** Verified in the redirect selection and trace correlation tests.

  **Resume:** Before working on 9.B.06, reread this plan from the beginning through 9.B.06, inclusive.

- [x] **9.B.07** Expire independent sessions simultaneously. Check each host’s history, current page and timer.

  **Status:** Verified with two controlled clocks and independent sessions, history and timers on both targets.

  **Resume:** Before working on 9.B.07, reread this plan from the beginning through 9.B.07, inclusive.

- [x] **9.B.08** Request shutdown during both `LoadBeforeShow` and `ShowImmediately`. Keep the UI loop alive while admitted operations drain.

  **Status:** Verified. Native consumers held each foreground load across admission cutoff and observed one application.

  **Resume:** Before working on 9.B.08, reread this plan from the beginning through 9.B.08, inclusive.

- [x] **9.B.09** Request shutdown while a background load never completes. Check wrapper cleanup and suppression of late results.

  **Status:** Verified. Wrapper cancellation discarded late work. Mask removal failure now also faults shutdown.

  **Resume:** Before working on 9.B.09, reread this plan from the beginning through 9.B.09, inclusive.

- [x] **9.B.10** Request shutdown during event propagation and check delivery order and subscriber cleanup.

  **Status:** Verified. In-handler shutdown request allowed remaining subscribers and unrelated host work to complete.

  **Resume:** Before working on 9.B.10, reread this plan from the beginning through 9.B.10, inclusive.

- [x] **9.B.11** Inject a failure at every construction step. Verify rollback and exclusive reservation behavior.

  **Status:** Verified for the 16 injectable startup points and five rollback failure combinations in HostConstructionTests.

  **Resume:** Before working on 9.B.11, reread this plan from the beginning through 9.B.11, inclusive.

- [x] **9.B.12** Inject a failure at every teardown step. Check the observed exception and the ownership of pending resources.

  **Status:** Verified across native recovery, synthetic timer, dispatcher, provider, modal, page and mask failures.

  **Resume:** Before working on 9.B.12, reread this plan from the beginning through 9.B.12, inclusive.

- [x] **9.B.13** Allow remount after successful cleanup and block it after failed or unconfirmed cleanup.

  **Status:** Verified with delayed and failed cleanup, stale reservation release and successful remount.

  **Resume:** Before working on 9.B.13, reread this plan from the beginning through 9.B.13, inclusive.

- [x] **9.B.14** Use `WeakReference` and garbage collection to check retained pages, windows, handlers and host-owned objects after releasing test references.

  **Status:** Verified. All 31 monitored references were collected per final consumer, including owners, pages, hosts and listener.

  **Resume:** Before working on 9.B.14, reread this plan from the beginning through 9.B.14, inclusive.

- [x] **9.B.15** Repeat all 28 recovery scenarios from the earlier investigation. Include the eight previously silent failures.

  **Status:** Verified. Release pilot-3 ran seven teardown modes on each adapter and target. No retained subscription was reported as success.

  **Resume:** Before working on 9.B.15, reread this plan from the beginning through 9.B.15, inclusive.

- [x] **9.B.16** Audit compiled IL in Debug and Release on both targets, including generated state machines, delegates and callbacks. Verify that internal singleton access is confined to construction and teardown.

  **Status:** Verified. hybrid-final-il.log audits twelve binaries in Debug and Release. Seven lifecycle edges per core target, zero operational edges and zero adapter references.

  **Resume:** Before working on 9.B.16, reread this plan from the beginning through 9.B.16, inclusive.

- [x] **9.B.17** Check the entire [canonical lifecycle order](REFERENCE.md#canonical-lifecycle-order-do-not-change), including load modes, redirects, rollback and event order.

  **Status:** Verified by the focused canonical lifecycle, trace, rollback and load suites on both targets.

  **Resume:** Before working on 9.B.17, reread this plan from the beginning through 9.B.17, inclusive.

- [x] **9.B.18** Validate isolated consumers using only the candidate NuGet packages for all four desktop combinations.

  **Status:** Verified. Four fresh-cache consumers passed with binding.7. The rejected mixed-version binding.5 package is documented below.

  **Resume:** Before working on 9.B.18, reread this plan from the beginning through 9.B.18, inclusive.

### 9.C · Evidence and qualification

**Status:** Automated evidence recorded under hybrid target verification. Human native and designer runs, full duration qualification and public API acceptance remain open.

**Resume:** Before working on item 9.C, reread this plan from the beginning through item 9.C, inclusive.

Follow the [Navigation validation requirements](VALIDATION_REQUIREMENTS.md). Cover the six assembly builds, explicit API compatibility and migration review, focused automated regressions, interactive native qualification, recovery and resource evidence, design-time checks when applicable, isolated packages, diagnostics and XML documentation. Record the platform, target, configuration, inputs, observed result and unresolved gaps separately. The earlier pilot does not qualify the new implementation.

Use the [focused unit test project](../../../tests/NekoLib.Navigation.Tests/Unit/NekoLib.Navigation.Tests.Unit.csproj), [WinForms smoke scenarios](../../../runtime_tests/Navigation/WinFormsSmoke/README.md), [WPF smoke scenarios](../../../runtime_tests/Navigation/WpfSmoke/README.md) and [long-running recovery scenarios](../../../runtime_tests/Navigation/LongRunningRecovery/README.md) as starting points.

## G. Final approval criteria

**Status:** Observed zero violations in the stated automated checks. Formal approval pending item 9.C.

**Resume:** Before working on item G, reread this plan from the beginning through item G, inclusive.

Every target below is zero. Record the measured result and evidence for each item before claiming approval.

- **G.01** Internal operational accesses to the singleton — **0**.

  **Status:** Verified. Zero operational resolver calls across the twelve binaries in hybrid-final-il.log.

  **Resume:** Before working on G.01, reread this plan from the beginning through G.01, inclusive.

- **G.02** Static event shortcuts — **0**.

  **Status:** Verified. Zero direct runtime-to-static event paths in compiled IL. The target subscribes through the selected host instance.

  **Resume:** Before working on G.02, reread this plan from the beginning through G.02, inclusive.

- **G.03** Events delivered to the wrong host — **0**.

  **Status:** Verified. Zero wrong senders or dispatchers in consumer-hybrid7 and HostSelectionTests.

  **Resume:** Before working on G.03, reread this plan from the beginning through G.03, inclusive.

- **G.04** Partially published bindings — **0**.

  **Status:** Verified. Zero early provider lookups succeeded during startup fault injection.

  **Resume:** Before working on G.04, reread this plan from the beginning through G.04, inclusive.

- **G.05** Duplicate mounts — **0**.

  **Status:** Verified. Zero simultaneous mounts of one native object. Duplicate rejection precedes adapter construction.

  **Resume:** Before working on G.05, reread this plan from the beginning through G.05, inclusive.

- **G.06** Recreations after incomplete teardown — **0**.

  **Status:** Verified. Zero remounts during incomplete or failed teardown in the recovery and reservation tests.

  **Resume:** Before working on G.06, reread this plan from the beginning through G.06, inclusive.

- **G.07** Host-owned resources retained after confirmed teardown — **0**.

  **Status:** Verified for tracked objects. All 124 monitored references cleared across four consumer-hybrid7 processes. All four hybrid-e3 runs reconciled owned resources. See process samples below.

  **Resume:** Before working on G.07, reread this plan from the beginning through G.07, inclusive.

- **G.08** Silently swallowed cleanup exceptions — **0**.

  **Status:** Verified for injected cleanup errors. Zero silent successes in the 28-case matrix, including the eight historical cases.

  **Resume:** Before working on G.08, reread this plan from the beginning through G.08, inclusive.

**Recommended execution order.** Work incrementally through the phases and keep the single-host application operational throughout the refactor. Enable simultaneous mounts only after per-instance isolation and teardown have been established.

**State at capture.** The design and implementation plan was prepared before any implementation file was changed. This record documents the plan and the consumer-handler clarification. No feature has been implemented, no item has been promoted to the scheduler and no release has been committed.

**Source integrity.** SHA-256 of the original 411-line plan message, preserved as UTF-8 without a byte order mark or an added final newline, is `7AE8394156D1A26CA603E312575D1EE33312D22DB50BCCF823F5BA1655AADB49`. The digest covers the source message alone. The English guide adds item identifiers, status and resume lines, the consumer clarification and verification pointers.

### Execution log

- Baseline at `a4472d2`. Preserved the existing working copy, including the Navigation documentation and long-running recovery changes. Before changes to the product, `dotnet test tests/NekoLib.Navigation.Tests/Unit/NekoLib.Navigation.Tests.Unit.csproj -c Release` passed 349 tests per target with zero skipped on net481 and net9.0-windows. Local results are in `artifacts/navigation-host-binding/baseline/`. Next, exercise the previously observed defects with focused tests.

- Regression baseline in `artifacts/navigation-host-binding/regression-before/`. `HostBindingRegressionTests` on both targets reproduced reentry, late same-surface rejection, stale navigation, duplicate runtime acceptance, inability to mount two destinations and swallowed disposal failure. Cross-context expiry and basic subscriber collection passed. Keep these eight tests during API migration.

- Owner decision during execution. `Start(A)` returns a fixed host A. After `Start(B)`, the fixed reference still targets A. The static facade uses the last activated host for calls without an ID, including events and shutdown. The draft `NavigationService.Instance[id]`, now `NavigationService.TargetHost[id]`, selects that binding and returns its fixed host. Rebind the selection observer through public instance events. A fixed host and its internal operations never follow selection. The owner can keep the fixed reference to close its own window. This clarifies items 1.05, 6.P.03 and 8.C.

- `artifacts/navigation-host-binding/selection/` passed 363 tests on each target in Release. Inspection shared-recorder isolation, fixed references, selection changes, redirection, event identity and shutdown from a callback passed. The follow-up `cleanup` run surfaced the existing Reset test's single-error assumption when both hide and leave fail. Verify both causes and repeat the native pilot matrix. No Watchdog behavior is under test here.

- `pilot-3` passed 377 tests per target with zero skipped. The seven recovered modes were `ok`, `exit`, `page`, `observer`, `bootstrap`, `multi` and `late` on real STA WinForms and WPF panels on both targets. Replayed host teardown and GC checks, excluding the separate Watchdog and IPC experiment. The first run found multi-error reordering in AggregateException.Flatten. After depth-first collection, the four simultaneous faults retained original order and identity. Historical eight silent failures now fault the shared completion and block reuse. Snapshots of existing recovery edits are in `artifacts/navigation-host-binding/inputs/`.

- `full-release` and `full-debug` passed 409/409 on each target with no skips, including 29 startup and cleanup cases. The IL audit (`tests/NekoLib.Navigation.Tests/verify-host-boundary.ps1`) found only reservation and lifetime calls. Four 2-minute development smokes passed 11 checks each (`dev1`, seed 20260810), distinct from a qualifying human or endurance run. The package consumer passed all four combinations with binding.2. Public API tool output is isolated under `artifacts/navigation-host-binding/api/`. Preserve approved manifests. Finish XML coverage and repeat packaging after the asynchronous timer stop and background-mask cleanup changes.

- The selected facade follows the latest explicit selection or successful mount. Removal of the selected binding selects the most recently active survivor. The fixed reference from Start never follows selection. A diagnostic hub is fixed at property access. See the [consumer migration](migrations/host-binding.md) for all eight events, page access, typed owners and closure. The adapter constructor now runs after reservation. A rejected duplicate cannot instantiate it. The WPF smoke project also builds on net481.
- Final evidence for 2026-12-26 is local to this checkout. The baseline working tree, previous red tests, intermediate runs, isolated API comparison and package hashes are under `artifacts/navigation-host-binding/`. The plan and guide are source records. No approved API files, warning baselines, scheduler entries or package feeds outside the local artifacts directory were updated.

### Earlier candidate qualification record (binding.4)

| Check | Observed result | Evidence under `artifacts/navigation-host-binding/` |
|---|---|---|
| Debug and Release focused tests | 410 passed, zero failed, zero skipped for each of net481 and net9.0-windows in each configuration | `final-debug/`, `final-release/` |
| Resolver and event boundary | Seven allowed lifecycle edges per core binary and none in adapters. No operational calls | `il.log`, produced by [the IL audit](../../../tests/NekoLib.Navigation.Tests/verify-host-boundary.ps1) |
| Build and XML | Six Release assets built. No new normalized Navigation warning. Zero XML gaps across 1,510 declarations. Each of six DLLs has matching XML | `final-release.log`, `xml.log`, `feed-3.0.0-binding.4/` |
| API compatibility | All six accepted manifests differ as expected for the candidate. See the migration guide for the breaking changes and their disposition | `api/*/*.delta.txt` |
| Isolated desktop packages | Four runs passed with a fresh cache, two STA loops, ten different shell types and all three load modes. All 31 weak references cleared in each process | `consumer-binding4/`, `binding4-sha256.txt` |
| Recovery harness | 11/11 harness checks per target. Each accelerated native run passed 25/25, including all 14 planned faults. Zero failed or skipped checks. Each worker exited with code 0 | `harness-*.log`, `candidate4-*.out`, `candidate4-*.err` |
| Design and UI | Automatic checks verified both desktop bases before bootstrap, handle-less parenting and hidden, read-only host metadata. Both smoke projects build on both targets | `final-release/`, `wpf-both.log`, `NekoLib.Navigation.RuntimeTests.WinFormsSmoke.log` |

The final accelerated rehearsal used Release, seed 20260810, a 100-second schedule and a 1,600 ms idle timeout. All four completed after the final scheduled fault at about 86 seconds. Each worker reported zero attached, visible or live pages, zero live or modal surfaces, zero native children and zero Inspection providers or actions. The corresponding Phase E directories start with `e3nav-` and end with the timestamps below under `artifacts/validation/phase-e/`.

| Platform | Run timestamp | Threads | Handles | Private bytes | Managed heap bytes |
|---|---|---:|---:|---:|---:|
| WinForms net481 | 20261226T204641076Z | 22 → 26 | 395 → 455 | 28,794,880 → 35,876,864 | 3,108,104 → 5,214,392 |
| WinForms net9.0-windows | 20261226T204641287Z | 21 → 14 | 353 → 362 | 14,647,296 → 20,250,624 | 1,789,616 → 3,892,200 |
| WPF net481 | 20261226T204641291Z | 22 → 29 | 600 → 674 | 99,966,976 → 107,106,304 | 4,529,056 → 6,436,664 |
| WPF net9.0-windows | 20261226T204641514Z | 24 → 18 | 618 → 629 | 82,763,776 → 89,219,072 | 3,061,696 → 5,722,400 |

These post-warm-up to final process samples increased in handles and private bytes. Repeat the longer workload before drawing conclusions about growth. A passing ownership check establishes only the observed object and resource counts. The accelerated runs do not satisfy the specified release durations.

**Remaining qualification.** Obtain human-driven checks on the four native combinations under NAV-VALREQ-004 and real consumer designer verification under NAV-VALREQ-006. Review the public API changes before accepting new manifests. Retain the current accepted files until that review. The [validation requirements](VALIDATION_REQUIREMENTS.md) and [recovery procedure](../../../runtime_tests/Navigation/LongRunningRecovery/README.md) govern the separate interactive and duration evidence. No automatic restart, external supervisor or all-host subscription service was added.

### Hybrid target verification

Final consumer decision, 2026-12-26. `NavigationService.TargetHost` follows selection and its indexer selects and returns a fixed host. `CurrentHost` and `CurrentPage` are snapshots at property access. `Start(out Guid bindingId)` and `Start(owner, out Guid bindingId)` return the same fixed reference as the original overloads and copy its ID after successful startup. The following results supersede the earlier candidate for this contract.

Evidence is local under `artifacts/navigation-host-binding/`. The working tree and the accepted compatibility baseline remain separate.

| Check | Observed result | Evidence |
|---|---|---|
| Focused startup, selection and regression | 48 passed per target in Release | `hybrid-focused/` |
| Full Navigation suite | 413 passed, zero failed, zero skipped per configuration and target in Debug and Release, net481 and .NET 9 | `hybrid-final-debug/`, `hybrid-final-release/` |
| Selected and fixed access | Both ID overloads, unchanged output on failure, remount with a fresh ID, lookup, selection, old snapshots, subscriber removal through either API, redirect and shutdown while selection changes | [HostSelectionTests](../../../tests/NekoLib.Navigation.Tests/Unit/HostSelectionTests.cs) |
| Compiled references | 12 binaries, seven allowed lifecycle references per core binary and zero operational resolver calls. No adapter reaches either singleton entry point | `hybrid-final-il.log` |
| Compatibility and XML | Per target, 191 added and 10 removed core manifest lines. Each adapter changed by four added and one removed line. No approved manifests changed. Zero XML gaps across 1,570 declarations in six assets | `hybrid-final-api/`, `hybrid-final-xml.log` |
| Package consumers | Four isolated WinForms and WPF processes passed on net481 and net9.0-windows. Each exercised both ID overloads, one untyped start, ten typed hosts, two STA dispatchers and three load modes. All 31 monitored references per process cleared | `consumer-hybrid7/`, `binding7-sha256.txt`, [native probe](../../../tests/NekoLib.PackageConsumers/NavigationHosts/Program.cs) |
| Recovery | Harness 11/11 per target. Four accelerated workers each passed 25/25 including all 14 injected faults, zero skips, exit 0. Both smoke applications and the farm database consumer built successfully | `hybrid-harness-*.log`, `hybrid-e3-*.out`, `hybrid-NekoLib.*.log` |

**Package isolation.** Reject the earlier local build `3.0.0-binding.5`. Its .NET 9 Navigation DLL had assembly version `1.0.0.0`, while WinForms requested `3.0.0.0`. The consumer failed before startup in `consumer-hybrid/WinForms-net9.0-windows.log`. Repack the four projects with one new package version and an isolated `--artifacts-path` for intermediate and final output. The recheck used `build-3.0.0-binding.6/`, `feed-3.0.0-binding.6/` and a fresh cache. All eight managed assets including Core had assembly version `3.0.0.0` and matching XML files. The documentation check then caught an ambiguous XML reference to Start after adding the overloads. Qualifying it as `Start()` removed CS0419. The final isolated rebuild used `3.0.0-binding.7` with another fresh cache. All four consumers passed again, all eight assemblies matched and the six public API outputs stayed byte-for-byte identical. See `hybrid-final-pack.log` and `hybrid-final-docs.log`. No packages were published.

**Recovery scope.** Release, seed 20260810, 100-second schedule, 1,600 ms idle timeout. The last fault completed at 86 seconds on each worker. After shutdown, page, surface, native child and Inspection counts were zero. The process samples below span post-warm-up to final measurement. Run timestamps identify the corresponding directories under `artifacts/validation/phase-e/`.

| Platform | Run timestamp | Threads | Handles | Private bytes | Managed heap bytes |
|---|---|---:|---:|---:|---:|
| WinForms net481 | 20261226T211836805Z | 19 → 26 | 380 → 455 | 28,495,872 → 35,770,368 | 3,031,936 → 5,070,184 |
| WinForms net9.0-windows | 20261226T211837007Z | 20 → 14 | 348 → 357 | 14,356,480 → 18,681,856 | 1,761,240 → 3,876,048 |
| WPF net481 | 20261226T211836996Z | 22 → 29 | 600 → 670 | 99,684,352 → 106,725,376 | 4,478,352 → 6,255,288 |
| WPF net9.0-windows | 20261226T211837102Z | 24 → 18 | 618 → 629 | 81,809,408 → 88,932,352 | 3,044,064 → 5,726,512 |

**Next verification.** Handles and private bytes increased in all four short runs. During longer testing, compare successive samples after equivalent cleanup cycles to distinguish stabilization from continued growth. Human-driven UI and designer verification, duration evidence and API approval remain separate under 9.C.
