# NekoLib.Navigation Validation Evidence

**Document ID:** NAV-VALIDATION-EVIDENCE

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** executed validation evidence for the NekoLib.Navigation family boundary

**Surface:** validation-evidence

**Boundary:** navigation

**Authority role:** evidence

**Mutation:** authored

**Indexing:** include

These records curate preserved evidence; they do not re-run it. The source
audit, scenario, and release record remains the detailed owner of each result.

## NAV-VALEVID-20260804-001

**Requirement IDs:** `NAV-VALREQ-004`

**Version:** pre-1.0.0

**Commit:** `7e26b878aec560081a1133ba875a609a0955703c`

**Tree state:** clean committed source for the final recorded passes

**Environment:** Windows interactive desktop with the native WinForms and WPF scenario applications

**Targets:** WinForms `net481` and `net9.0-windows`; WPF `net9.0-windows`

**Command or scenario:** Human-driven procedures in `runtime_tests/Navigation/WinFormsSmoke` and `runtime_tests/Navigation/WpfSmoke`

**Execution:** manual

**Evidence level:** interactive

**Result:** PARTIAL

**Artifacts:** `runtime_tests/Navigation/WinFormsSmoke/README.md`, `runtime_tests/Navigation/WpfSmoke/README.md`, `docs/modules/Navigation/audits/adapter-review-2026-08-03.md`

**Gaps:** No WPF `net481` interactive run; WinForms step 6 and WPF step 4 were not performable as written, and the WPF handled-child toast case remained framework-semantic rather than directly observed.

**Supersedes:** none

## NAV-VALEVID-20260806-001

**Requirement IDs:** `NAV-VALREQ-006`

**Version:** pre-1.0.0

**Commit:** `73ddbdbe50fa134ecb3793b7219c8e21672ed228`

**Tree state:** committed implementation with later documentation reconciliation at `5418cb27f8da669a060ac382fa277c59d2322769`

**Environment:** Visual Studio 2026 WinForms designer on Windows plus the dual-target Navigation test project

**Targets:** WinForms designer consumer; automated `net481` and `net9.0-windows`

**Command or scenario:** Opened the FarmDatabase `ReasonPrompt` and `ConnectionPage` in the designer; ran `dotnet test tests/NekoLib.Navigation.Tests/Unit/NekoLib.Navigation.Tests.Unit.csproj`

**Execution:** manual

**Evidence level:** interactive

**Result:** PARTIAL

**Artifacts:** `docs/modules/Navigation/audits/design-time-2026-08-06.md`, `tests/NekoLib.Navigation.Tests/Unit/SurfaceBaseDesignTimeTests.cs`, `runtime_tests/Data/FarmDatabase/README.md`

**Gaps:** The real designer observation covered WinForms; WPF loadability was protected by source shape and automated tests, not a recorded interactive WPF designer pass. Generic WinForms prompts still require a non-generic consumer shim.

**Supersedes:** none

## NAV-VALEVID-20260811-001

**Requirement IDs:** `NAV-VALREQ-005`

**Version:** pre-1.0.0

**Commit:** `897e17b5e9000af4e90a1cc3783e271216cc9b9f`, `9f8f7813dde52069b3c21d947058c95a35d934e1`

**Tree state:** clean for both qualifying records

**Environment:** Windows interactive desktop; unattended native scenario with deterministic seed `20260810`

**Targets:** 20-minute smoke on WinForms `net481`, WinForms `net9.0-windows`, and WPF `net9.0-windows`; 70-minute fourteen-fault recovery rehearsal on WinForms `net481`

**Command or scenario:** E3-NAV `--smoke` matrix and WinForms `net481 --recovery-rehearsal --rehearsal-duration 70m`

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PARTIAL

**Artifacts:** `runtime_tests/Navigation/LongRunningRecovery/README.md`, `artifacts/validation/phase-e/` as recorded by the scenario

**Gaps:** No WPF `net481` scenario; the complete recovery fault matrix ran only on WinForms `net481`; WPF private-byte movement remains an unclassified short-window observation; pixel, focus, accessibility, DPI, first-paint, package, crash, and physical-input behavior were outside this evidence.

**Supersedes:** earlier two-minute development probes and build-only schedule previews recorded in the scenario README

## NAV-VALEVID-20260821-001

**Requirement IDs:** `NAV-VALREQ-001`, `NAV-VALREQ-002`, `NAV-VALREQ-003`

**Version:** `1.0.0-local.22`

**Commit:** `7090e40eed7c6b888ce8da732f21cbe10f1a936c`

**Tree state:** clean

**Environment:** Windows canonical local package flow

**Targets:** all six Navigation target assemblies within the full coordinated solution and package family

**Command or scenario:** `eng/pack-local.ps1 -PackageVersion 1.0.0-local.22`

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `docs/stable-release-1.0.0.md`, six accepted manifests under `eng/public-api/NekoLib.Navigation*`

**Gaps:** The canonical package flow proved build, tests, APIs, packages, consumers, and Host probes; it did not execute the Navigation interactive or long-running native scenarios. The 1.0.0 packages predated the later XML-package-content requirement.

**Supersedes:** pre-stable F1 validation recorded in the three public-API audits

## NAV-VALEVID-20260828-001

**Requirement IDs:** `NAV-VALREQ-001`, `NAV-VALREQ-002`, `NAV-VALREQ-003`, `NAV-VALREQ-009`

**Version:** post-1.0.0 documentation source, before package closure

**Commit:** `8eea9440391c96a4537edb569d46ef350dc83c37`

**Tree state:** committed documentation-only source

**Environment:** Windows Release documentation-enabled builds and focused tests

**Targets:** all six Navigation target assemblies; tests on `net481` and `net9.0-windows`

**Command or scenario:** Documentation-enabled Release builds, six scoped public-API comparisons, and the focused Navigation suite with `-m:1`

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `docs/audit/public-api-documentation-extensibility-review-2026-08-27.md`, generated XML build outputs, six accepted manifests

**Gaps:** 292 tests passed on each test target and XML diagnostics were zero, but no package, PackageReference consumer, interactive UI, or runtime soak ran in this record.

**Supersedes:** the Navigation `CS1591` planning baseline and targeted-extension-only documentation pass recorded earlier in the audit

## NAV-VALEVID-20260828-002

**Requirement IDs:** `NAV-VALREQ-007`

**Version:** `1.1.0-local.8`

**Commit:** `d6f2efdbe99f4a827293cdf4e8ed27c4096d134a`

**Tree state:** clean

**Environment:** Windows canonical local package flow with isolated PackageReference consumers

**Targets:** all three Navigation packages and both package-owned target assets per package within the coordinated managed family

**Command or scenario:** `eng/pack-local.ps1 -PackageVersion 1.1.0-local.8`

**Execution:** automated

**Evidence level:** build-only

**Result:** PASS

**Artifacts:** `docs/audit/public-api-documentation-extensibility-review-2026-08-27.md`; immutable local-feed packages with aggregate SHA-256 `b56451a1ee8eb7ef4de0d32de143f9488b09f00b25fc300572bcbeb2ee34e9f2`

**Gaps:** This was immutable local package and consumer evidence, not a public stable release, native interactive run, or long-running recovery run.

**Supersedes:** `1.1.0-local.7`, which is retained as negative immutable evidence because its managed packages omitted XML files

## NAV-VALEVID-20261124-001

**Requirement IDs:** `NAV-VALREQ-001`, `NAV-VALREQ-002`, `NAV-VALREQ-003`, `NAV-VALREQ-007`, `NAV-VALREQ-009`

**Version:** coordinated stable family `1.2.1`

**Commit:** clean package source `85c1fc8227edc7b5c6ba643bb48dc4afc88922c0`

**Tree state:** clean canonical source; independent signed downloads and fresh isolated consumer caches

**Environment:** Windows x64; modern consumers on .NET 9.0.22 and net481 consumers on CLR 4.0.30319.42000

**Targets:** WPF and WinForms, each on `net481` and `net9.0-windows`; matching module package assets

**Command or scenario:** `eng/pack-local.ps1 -PackageVersion 1.2.1`; all 30 API checks; `eng/verify-published-packages.ps1`; `eng/test-local-packages.ps1` against the downloaded feed

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** [stable release record](../../stable-release-1.2.1.md), public release evidence archive, canonical/published package logs and their 24-case recovery result sets

**Observed:** All six Navigation assemblies and 312 tests per test target passed. Four package-only native consumers exercise actual pages, toast routing/auto-dismiss/focus/geometry, prompt/popover completion, modal enabled-binding refresh/restoration, InputOnly activity and awaited owner-thread teardown.

**Gaps:** Automated native behavior is not human evidence for NAV-VALREQ-004. Designer interaction, human visual/accessibility approval, multi-monitor DPI and new long soaks were not run; the desktop decision records the unattended release exception.

**Supersedes:** older package/runtime coverage only at this exact version and observed boundary; earlier human, provider and long-duration exclusions remain historical evidence

## NAV-VALEVID-20261127-001

**Requirement IDs:** `NAV-VALREQ-001`, `NAV-VALREQ-002`, `NAV-VALREQ-003`

**Version:** `2.0.0-local.2`

**Commit:** working tree based on `fa412d98e51ed0b24af211e7656d087c5c67c32d`

**Tree state:** authorized local exception-message correction and regression tests

**Environment:** Windows, SDK 10.0.403, Release

**Targets:** Navigation tests on `net481` and `net9.0-windows`, with both adapter families built

**Command or scenario:** the full solution tests in `eng/pack-local.ps1 -PackageVersion 2.0.0-local.2 -AllowDirty -KeepIntermediateArtifacts` and all 30 family API comparisons

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** ignored `artifacts/v2-regression-package-gate.log` and `artifacts/v2-regression-api.log`

**Observed:** All 313 tests pass on each target. The public-bootstrap regression reads Session, History, CanGoBack and Events before Start and after awaited Shutdown. Every exception names PageNavBootstrap.Start and awaited NavigationService.Shutdown. The duplicate-bootstrap case checks those public entry points. All six Navigation API baselines remain unchanged.

**Gaps:** This entry records automated source regressions. Human designer, visual/accessibility, multi-monitor DPI and long-soak acceptance retain their separate evidence requirements.

**Supersedes:** earlier mounted-context error-message coverage for this source only

## NAV-VALEVID-20261128-001

**Requirement IDs:** `NAV-VALREQ-002`, `NAV-VALREQ-003`, `NAV-VALREQ-007`

**Version:** `2.0.0-sessiontimeout.2`

**Commit:** Working tree based on `b418aa69184b1006f006f13f114f3951c1597db7`

**Tree state:** Local 2.0.0 candidate with the promoted maximum session lifetime and the preceding Navigation corrections

**Environment:** Windows, SDK 10.0.403, Release

**Targets:** `net481` and `net9.0-windows`

**Command or scenario:** Focused Navigation suite, scoped API comparison, and isolated NuGet consumers exercising `UseSessionTimeout(TimeSpan)`

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `artifacts/navigation-session-timeout/final-unit.log`, `api-final.log`, `final-consumer-net481.log`, `final-consumer-net9.0-windows.log`, `wpf-consumer-build.log`, and `package-identity.log`

**Observed:** Each focused target passed 341 tests, and all six Navigation API baselines passed with the one additive bootstrap method. The WinForms consumer observed ten input events on each target and still reached signed-out Idle at 2,011 ms on `net481` and 2,012 ms on `net9.0-windows` for a two-second session. The old prompt was detached and its result had settled to `null`. A worker-thread sign-in also expired through the live dispatcher on each target. The isolated WPF consumer built from the local feed on both targets.

**Gaps:** The native runtime proof covers WinForms. WPF has package build evidence. Broader publication qualification remains tracked in the release work.

**Supersedes:** The `2.0.0-sessiontimeout.1` probe that failed to dispatch expiry before the native WinForms host handle was created

## NAV-VALEVID-20261128-002

**Requirement IDs:** `NAV-VALREQ-005`

**Version:** Local NekoLib `2.0.0` release packages

**Commit:** `8f3184371148d70fe65736f74718adef05059fc7` (packaged product)

**Tree state:** The four hosts used uncommitted scenario corrections on this commit. Each loaded NekoLib product DLL matched its staged NuGet entry byte for byte.

**Environment:** Windows x64, Release, isolated local NuGet cache. Each process owned a separate Windows desktop and native UI message loop.

**Targets:** WinForms and WPF, each on `net481` and `net9.0-windows`

**Command or scenario:** E3-NAV with `--smoke --smoke-duration 20m --idle-timeout-ms 120000 --seed 20260810`. The release owner accepted these four runs for the 2.0.0 decision.

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** Local bundle `artifacts/nav005-20261128-154004/`. Its `README.md` indexes the diagnostic controls. `qualified-results.json` identifies each raw result, timings, cleanup counters and resource samples. `final-identity.json` records the 16 product DLL comparisons. The package-set manifest SHA-256 is `7DFE108B34D68BAE9A3E77D21E2D9BB1D401E86E1CF06450EA28DAC1A363342F`.

**Observed:** Each host received a premature tick after a fresh interaction. The denied idle attempt preserved the current page and rearmed the timer. After a second full interval, the admitted transition reached Idle and signed out the session. Times below are elapsed at observation. All four processes exited 0 with zero skipped checks, unexpected failures, live page probes, attached pages, native children or cleanup problems.

| Host | Target | Elapsed seconds | Denied idle (ms) | Admitted idle (ms) | Checks |
|---|---|---:|---:|---:|---:|
| WinForms | `net481` | 1203.1 | 120024 | 120086 | 11/11 |
| WinForms | `net9.0-windows` | 1203.3 | 120038 | 120076 | 11/11 |
| WPF | `net481` | 1201.3 | 120013 | 120027 | 11/11 |
| WPF | `net9.0-windows` | 1201.1 | 120058 | 120040 | 11/11 |

WinForms traces on both targets separated the overlapping application and timer requests by runtime ID, request ID and trigger. Each request had one start and one terminal. WPF traces on both targets followed the same weak page across a blocked collection, its `Unloaded` event and collection after dispatcher progress. The next visit created a new instance. The same dispatcher control at shutdown reduced the remaining live probe count from two to zero on `net481` and from four to zero on .NET 9.

**Gaps:** The release owner stopped the 70-minute rehearsals. Neither supplied a completed recovery result or contributed to this verdict. The four smokes cover native runtime behavior and cleanup. Human visual observations are tracked under `NAV-VALREQ-004`.

**Supersedes:** The NAV-005 preflight findings for this package set concerning early ticks, overlapping WinForms request counts and collection timing on WPF.

## NAV-VALEVID-20261128-003

**Requirement IDs:** `NAV-VALREQ-004`

**Version:** Local NekoLib `2.0.0` release packages

**Commit:** `8f3184371148d70fe65736f74718adef05059fc7` (packaged product)

**Tree state:** External copies of the WinForms and WPF smoke projects referenced the staged packages and mirrored their UI logs to disk. The WPF smoke copy included a `net481` target and recorded changes to the Dashboard counter's effective `IsEnabled` value. All twelve deployed NekoLib DLLs across the four hosts matched their package entries.

**Environment:** Windows x64 interactive desktop, Release, local NuGet feed.

**Targets:** WinForms and WPF on `net481` and `net9.0-windows`

**Command or scenario:** An operator drove one native window at a time using the WinForms and WPF smoke walkthroughs, then closed each window with its X. The launcher captured each process exit. A read-only observer sampled native WinForms buttons while the operator opened and closed the dialog.

**Execution:** manual

**Evidence level:** interactive

**Result:** PASS

**Artifacts:** Local bundle `artifacts/nav004-8f31843-mx0ssdxx/`. Its `matrix.json` maps each target to its human receipt, UI log line numbers, process receipts and evidence hashes. The WinForms directories also contain `modal-enabled.jsonl`.

**Observed:** The operator verified page visibility and Back navigation, keyboard focus and text entry in the prompt, modal blocking and restored input, toast dismissal, popover dismissal, session controls, and idle navigation with the popover gone when Idle appeared. Each log records history cleared on Reset, awaited Shutdown, expected rejection while unmounted, and successful navigation after Start.

| Host | Target | Verified prompt return | Modal evidence | Window-X exit |
|---|---|---|---|---:|
| WinForms | `net481` | `teste481` on the visually checked repeat | Native counter disabled, then re-enabled | 0 |
| WinForms | `net9.0-windows` | `teste9` | Native counter disabled, then re-enabled | 0 |
| WPF | `net481` | `wpf481` | Effective counter state changed on both modal runs | 0 |
| WPF | `net9.0-windows` | `wpf9` | Effective counter state changed for the dialog and prompt | 0 |

On the final WPF target the operator repeated several actions. Both logged unmounted-call errors occurred after Shutdown and before Start. The new bootstrap reached Idle and the next navigation reached Dashboard. The operator reported a normal window close, and the same process exited 0.

**Gaps:** Focus, visual placement and toast disappearance rely on human observation. The WinForms .NET 9 log records dialog confirmation and the modal block/restore cycle. It does not contain a separate cancellation result. On WinForms `net481`, the earlier prompt attempt returned `teste` and the visually verified repeat returned `teste481`. Both attempts are preserved.

**Supersedes:** The missing current four-target interactive evidence for NAV-004 in the 2.0.0 qualification at `8f31843`.
