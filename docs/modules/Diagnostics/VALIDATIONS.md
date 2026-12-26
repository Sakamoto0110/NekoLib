# NekoLib.Diagnostics Validation Evidence

**Document ID:** DIAG-VALIDATION-EVIDENCE

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** executed validation evidence for the NekoLib.Diagnostics family boundary

**Surface:** validation-evidence

**Boundary:** diagnostics

**Authority role:** evidence

**Mutation:** authored

**Indexing:** include

These records curate preserved evidence; they do not re-run it. The source
audit, package record, or external review remains the detailed owner.

## DIAG-VALEVID-20260817-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-004`, `DIAG-VALREQ-005`, `DIAG-VALREQ-006`, `DIAG-VALREQ-007`

**Version:** pre-1.0.0

**Commit:** `89f05b667be10104e8ef966ac9bebba7b7f13a23`, `ef533e2bca9ae8f86a8ecec7ae4d7bcf778077bf`

**Tree state:** committed core and Windows implementations recorded by their reconciled audits

**Environment:** Windows focused build and test environment

**Targets:** Diagnostics `net481`/`net9.0`; Diagnostics.Windows `net481`/`net9.0-windows`; tests `net481`/`net9.0-windows`

**Command or scenario:** project builds, focused Diagnostics suite, and four scoped public-API comparisons recorded in the audits

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `docs/modules/Diagnostics/audits/public-api-review-2026-08-17.md`, `docs/modules/Diagnostics/audits/windows-public-api-review-2026-08-17.md`, four accepted API manifests

**Gaps:** No real minidump, WER-dialog, live WinForms message-loop, long-running, package, or external-consumer execution.

**Supersedes:** the proposal-only portions of the two F1 audit snapshots

## DIAG-VALEVID-20260818-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-005`, `DIAG-VALREQ-008`, `DIAG-VALREQ-009`, `DIAG-VALREQ-015`

**Version:** `1.0.0-local.20`

**Commit:** `291f5010a16914fe13a6167271569bb8fc59df18`

**Tree state:** clean

**Environment:** Windows canonical local package flow with isolated PackageReference probes

**Targets:** both Diagnostics packages within the coordinated family

**Command or scenario:** canonical immutable package campaign recorded in both F1 audit reconciliations

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `docs/modules/Diagnostics/audits/public-api-review-2026-08-17.md`, `docs/modules/Diagnostics/audits/windows-public-api-review-2026-08-17.md`, immutable `1.0.0-local.20` packages

**Gaps:** Package probes loaded type identities and dependency graphs; they did not generate a crash bundle, native dump, WER suppression, or WinForms dispatch through the package boundary. XML package delivery was not yet a gate.

**Supersedes:** pre-package F1 qualification

## DIAG-VALEVID-20260821-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-008`, `DIAG-VALREQ-009`, `DIAG-VALREQ-015`

**Version:** `1.0.0` qualified by `1.0.0-local.22`

**Commit:** `7090e40eed7c6b888ce8da732f21cbe10f1a936c`

**Tree state:** clean qualifying candidate and separately materialized stable packages

**Environment:** Windows canonical package flow and approved release-asset publication

**Targets:** both packages and all supported target assets within the stable coordinated family

**Command or scenario:** `eng/pack-local.ps1 -PackageVersion 1.0.0-local.22` plus the recorded stable materialization/publication flow

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `docs/stable-release-1.0.0.md`, four accepted API manifests, stable package hashes

**Gaps:** The release campaign did not execute a real native dump, WER/WinForms interactive scenario, long-running crash soak, or the later XML-package-content gate.

**Supersedes:** `1.0.0-local.20` as coordinated stable qualification, while preserving its Diagnostics-specific evidence

## DIAG-VALEVID-20260827-001

**Requirement IDs:** `DIAG-VALREQ-013`

**Version:** published `1.0.0` review baseline

**Commit:** `78d8ce0061b9e8cfab87ab88db5c8ed1832eb4bd`

**Tree state:** committed repository plus external NekoMarketplace evidence corpus

**Environment:** source-first external boundary review

**Targets:** crash-bundle consumption and deployment-policy horizon

**Command or scenario:** F-017/F-022/V-012 review in the external NekoMarketplace evidence intake

**Execution:** manual

**Evidence level:** interactive

**Result:** PARTIAL

**Artifacts:** `docs/audit/nekomarketplace-external-consumer-evidence-intake-2026-08-26.md`, `docs/audit/public-api-documentation-extensibility-review-2026-08-27.md`

**Gaps:** The review identified policy ownership and validation needs; it did not define or execute application-specific encryption, retention, deletion, ACL, upload, or dump-access controls.

**Supersedes:** none

## DIAG-VALEVID-20260828-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-008`, `DIAG-VALREQ-009`, `DIAG-VALREQ-010`

**Version:** `1.1.0-local.8`

**Commit:** `d6f2efdbe99f4a827293cdf4e8ed27c4096d134a`

**Tree state:** clean

**Environment:** Windows documentation-enabled builds and canonical local package flow with isolated consumers

**Targets:** both Diagnostics packages and all four target assemblies

**Command or scenario:** documentation builds, scoped API comparisons, focused tests, and `eng/pack-local.ps1 -PackageVersion 1.1.0-local.8`

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `docs/audit/public-api-documentation-extensibility-review-2026-08-27.md`, immutable local-feed packages with aggregate SHA-256 `b56451a1ee8eb7ef4de0d32de143f9488b09f00b25fc300572bcbeb2ee34e9f2`

**Gaps:** This candidate proved the prior XML bytes and PackageReference delivery; it was not a stable release, real native/interactive run, or long-running crash soak.

**Supersedes:** `1.1.0-local.7`, retained as negative immutable evidence because managed packages omitted XML files

## DIAG-VALEVID-20260829-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-004`, `DIAG-VALREQ-005`, `DIAG-VALREQ-006`, `DIAG-VALREQ-007`, `DIAG-VALREQ-010`

**Version:** unreleased documentation source

**Commit:** working tree based on `ebb6b2f7e93e061863f34dcc3f42e205287250eb`

**Tree state:** authorized documentation migration working tree before its final commit

**Environment:** Windows local checkout

**Targets:** all four library targets; focused tests on `net481` and `net9.0-windows`

**Command or scenario:** Four Release target builds with `--no-restore`; focused Release tests with `-m:1`; both scoped public-API verifiers with `-NoBuild`; `eng/verify-docs.ps1`; `git diff --check`

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** Four generated XML files; 0 warnings and 0 errors on every target build; 22/22 tests passed with 0 skipped on each test target; all four accepted API manifests verified; documentation verification and diff check passed

**Gaps:** No package candidate, PackageReference consumer, real native minidump, WER/WinForms interactive scenario, long-running crash soak, or deployment-specific security-policy validation is authorized in this pass.

**Supersedes:** none

## DIAG-VALEVID-20261124-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-005`, `DIAG-VALREQ-008`, `DIAG-VALREQ-009`, `DIAG-VALREQ-010`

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

**Observed:** Both focused test targets passed 25 tests each. Scoped WPF forwarding tests cover policy, compatible/conflicting leases, owner-thread disposal and prehandled events. Real native package recovery cases assert fatal report de-duplication, terminating flag/source, application-owned exit 71, one finalized incident bundle and recoverable UI continuation without restart.

**Gaps:** Reporting never terminates a process. WinForms fatal qualification uses an application-owned forwarder, not the legacy nonterminating hook alongside it. No new full WER, real-minidump-level, human interactive or long-soak campaign is claimed.

**Supersedes:** older package/runtime coverage only at this exact version and observed boundary; earlier human, provider and long-duration exclusions remain historical evidence

## DIAG-VALEVID-20261127-001

**Requirement IDs:** `DIAG-VALREQ-001`, `DIAG-VALREQ-002`, `DIAG-VALREQ-003`, `DIAG-VALREQ-004`

**Version:** unreleased 2.0 source

**Commit:** working tree based on `fa412d98e51ed0b24af211e7656d087c5c67c32d`

**Tree state:** local documentation correction and regression tests

**Environment:** Windows, SDK 10.0.403, Release

**Targets:** Diagnostics test suite on `net481` and `net9.0-windows`, covering the platform-neutral and Windows adapters

**Command or scenario:** `dotnet test tests/NekoLib.Diagnostics.Tests/Unit/NekoLib.Diagnostics.Tests.Unit.csproj -c Release -m:1`, followed by all 30 family API comparisons

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** ignored `artifacts/v2-regression-Diagnostics.log` and `artifacts/v2-regression-api.log`

**Observed:** All 28 tests pass on each target. Default external-crash reporting creates text without a dump. An explicitly supplied writer produces its fixture artifact with the captured default level even after the options object is mutated. The native writer returns false for `CrashDumpLevel.None` and creates no file. The four Diagnostics API baselines remain unchanged.

**Gaps:** The supplied-writer test writes a fixture artifact. Actual native dump formats, every native dump level, WER dialogs, long-duration behavior and deployment access controls keep their separate qualification requirements.

**Supersedes:** earlier focused coverage for default dump configuration and writer capture, for this source only

## DIAG-VALEVID-20261128-001

**Requirement IDs:** `DIAG-VALREQ-011`

**Version:** Local NekoLib `2.0.0` release packages

**Commit:** `8f3184371148d70fe65736f74718adef05059fc7`

**Tree state:** External package consumers used the staged 2.0.0 archives. Each deployed NekoLib DLL matched its NuGet entry byte for byte. The test used the writer installed by `UseMiniDump()`.

**Environment:** Windows x64, Release, SDK 10.0.403. A separate bounded WSL 2 memory filesystem provided each destination through a Windows UNC path.

**Targets:** `net481` and `net9.0-windows`

**Command or scenario:** One disposable Windows child per target and capacity. Each child reported a synthetic incident with `CrashDumpLevel.WithDataSegs`. The control had a 64 MiB volume. The failure case had a 256 KiB volume. A read-only observer opened the empty dump before writing and kept its descriptor through the writer's return to identify the same file after unlink.

**Execution:** automated

**Evidence level:** automated-runtime

**Result:** PASS

**Artifacts:** `artifacts/diag011-8f31843-mx0slmgp/matrix.json` indexes all four receipts, deployed DLL hashes and package hashes. Each case directory contains the writer return, filesystem observations and bundle event. The launcher, observer and consumer source are alongside the matrix.

**Observed:** Both constrained runs reached zero free blocks. Each partial dump held a native `MDMP` header and 258,048 allocated bytes. The observer saw data while the file still had a name, then saw the same file with zero links after the packaged writer returned `false`. Windows enumeration at `CrashBundleWritten` found `crash.txt` and no `crash.dmp`. The event reported `DumpWritten == false`. The path was still absent after exit. Each healthy control returned `true`, reported `DumpWritten == true`, and retained its named dump. All four children exited 0.

| Target | Control dump length | Partial logical length | Partial allocated bytes | Dump present at failure event |
|---|---:|---:|---:|---|
| `net481` | 9,114,532 bytes | 282,624 bytes | 258,048 | No |
| `net9.0-windows` | 1,571,224 bytes | 290,816 bytes | 258,048 | No |

**Gaps:** This run covers capacity exhaustion during native writing. The existing human dump inspections on both target families and the earlier level, fallback and disabled-dump checks supply the rest of DIAG-011. The Diagnostics source tree matched across those package baselines (`2150c47f6772a0d9ee8bf2b128ecdf0e05943ead`).

**Supersedes:** The open mid-write cleanup question in the 2.0.0 qualification for `8f31843`. The earlier invalid-destination result remains evidence of failure before native writing.
