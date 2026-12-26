# NekoLib.Navigation Findings

**Document ID:** NAV-FINDINGS

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** unconfirmed and non-normative observations about the NekoLib.Navigation family

**Surface:** findings

**Boundary:** navigation

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

## NAV-FINDING-001

**Status:** confirmed

**Confidence:** high

**Observation:** Historical alias `NAV-EXT-001`: `GuardAttribute.RedirectTo` is public, but the wrapper that applies it to built-in attributes is internal. A custom guard attribute must implement redirect behavior in its returned `IGuard`; merely assigning `RedirectTo` does not change its result.

**Evidence:** `src/Navigation/NekoLib.Navigation/Metadata/Attributes/GuardAttribute.cs`, the accepted core API baselines, `GuardAttributeContractTests`, and [`../../audit/public-api-documentation-extensibility-review-2026-08-27.md`](../../audit/public-api-documentation-extensibility-review-2026-08-27.md)

**Hypothesis:** A consumer may infer behavioral parity with built-in guard attributes from the public property and accidentally ship a deny-only custom attribute.

**Disposition:** Keep the implemented asymmetry explicit in [`REFERENCE.md`](REFERENCE.md). Any helper or behavior change still requires a separate public API decision. None is scheduled.

**Outcome link:** [`REFERENCE.md#writing-a-custom-guard-attribute`](REFERENCE.md#writing-a-custom-guard-attribute)

## NAV-FINDING-002

**Status:** open

**Confidence:** low

**Observation:** During the clean 20-minute WPF `net9.0-windows` E3-NAV smoke, private bytes moved from 152.6 MiB at sustained-phase entry to 170.8 MiB while handles oscillated, managed heap was non-monotonic, and scenario-owned state returned to zero at cleanup.

**Evidence:** [`../../../runtime_tests/Navigation/LongRunningRecovery/README.md`](../../../runtime_tests/Navigation/LongRunningRecovery/README.md), qualifying commit `897e17b5e9000af4e90a1cc3783e271216cc9b9f`

**Hypothesis:** The movement may be native/WPF warm-up, allocator retention, measurement noise, or slow resource growth; the single short window cannot distinguish these explanations.

**Disposition:** Do not classify a leak. A targeted longer WPF run with repeated samples and the same clean cleanup assertions is recommended only when resource-risk evidence is requested or a new adapter-specific symptom appears.

**Outcome link:** none

## NAV-FINDING-003

**Status:** confirmed

**Confidence:** high

**Observation:** Visual Studio's WinForms designer cannot open a consumer surface whose direct base remains generic. A prompt based on `PromptViewBase<TResult>` therefore needs a consumer-owned, non-generic closed shim such as `ReasonPromptBase : PromptViewBase<string>`.

**Evidence:** [`audits/design-time-2026-08-06.md`](audits/design-time-2026-08-06.md) and `runtime_tests/Data/FarmDatabase`

**Hypothesis:** Moving the result type off the view could remove the shim, but that would change the stable prompt public contract and introduce runtime casting.

**Disposition:** Preserve the current typed contract and document the shim. No public-API change is accepted or scheduled.

**Outcome link:** [`REFERENCE.md#design-time-authoring`](REFERENCE.md#design-time-authoring)

## NAV-FINDING-004

**Status:** open

**Confidence:** medium

**Observation:** Explicit sign-out closes prompts but does not explicitly dismiss popovers. Explicit sign-out and automatic expiry both omit dialog and toast dismissal. An application may have displayed session-specific content or left a confirmation pending on one of those surfaces.

**Evidence:** [NavigationRuntime](../../../src/Navigation/NekoLib.Navigation/Runtime/Core/NavigationRuntime.cs) subscribes `ClosePromptsOnSignOut` to the session event. `TryBeginIdleTimeoutAsync` additionally closes popovers. The reset and shutdown paths perform the full surface cleanup. [NAV-ISSUE-003](ISSUES.md#nav-issue-003) covers the automatic popover path.

**Hypothesis:** An open surface or pending confirmation might remain visible or actionable across an account change. Native focus loss or a toast's own timer can dismiss it independently.

**Disposition:** Verify explicit sign-out with an open popover and both sign-out paths with an open dialog or toast. Use synthetic content, check visibility and input immediately after sign-out, and check whether a second account can settle the previous account's confirmation.

**Outcome link:** [Idle system](REFERENCE.md#idle-system)

## NAV-FINDING-005

**Status:** confirmed

**Confidence:** high for the demonstrated limitation

**Observation:** In the 3.0 pilot, cross-host shutdown waits could stall navigation while both dispatchers remained responsive. Tracking a request's origin did not expose dependencies hidden by ordinary async tasks, and the last-resort heartbeat measured route availability without identifying the cause. Fault-injected teardown also showed that some cleanup failures can be absorbed before the shutdown result reaches the caller.

**Evidence:** [Navigation shutdown and recovery limits](../../history/nekolib-3-pilot-closeout-2026-12-26.md#navigation-shutdown-and-recovery-limits) records the local prototypes, the fault-injection result, and the reviewed shutdown source paths.

**Hypothesis:** A process-local supervisor with host resource ownership information could coordinate cooperative cleanup and report pending resources. Its behavior with a stalled disposer or dispatcher remains untested.

**Disposition:** Record the architectural limit. Keep the request for shutdown separate from waiting for completion in the multi-host design. Require confirmed teardown before recreating a host and surface cleanup failure to the consumer.

**Outcome link:** [NekoLib 3.0 pilot closeout](../../history/nekolib-3-pilot-closeout-2026-12-26.md)
