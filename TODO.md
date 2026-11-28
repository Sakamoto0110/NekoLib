# NekoLib Promoted Work

**Document ID:** GLOBAL-TODO

**Schema version:** 1

**Kind:** roadmap/status

**Lifecycle:** current

**Subject:** formally promoted work, execution gates, dependencies, and completion criteria

**Surface:** work-scheduler

**Boundary:** global

**Authority role:** scheduler

**Mutation:** authored

**Indexing:** include

**Last promotion decision:** 2026-11-28

## Purpose and admission rule

This file owns only work that has been formally promoted. It may describe an
accepted implementation scope in enough detail to execute and close it, but it
does not store unpromoted ideas, historical completion narratives, package
hashes, or general product direction.

Use [`ROADMAP.md`](ROADMAP.md) for direction, intentions, guardrails, and
planning horizons. Use [`docs/proposals/`](docs/proposals/README.md) for concise
unpromoted ideas. Completed work moves to [`docs/history/`](docs/history/README.md)
or another appropriate evidence owner.

Promotion does not have to originate in `docs/proposals/`. A proposal, finding,
confirmed issue, audit, external-consumer record, or direct owner decision may
enter this file when all of the following are true:

1. the relevant current authority and evidence have been inspected;
2. the direction and boundary are formalized;
3. the owner has accepted the work intentionally;
4. dependencies, gates, and completion criteria are explicit; and
5. the source decision or evidence is linked without being copied here in full.

Unchecked items are not automatically authorized to start. An entry may retain
an explicit implementation gate after promotion.

## Current promoted work

### 2.0.0 release documentation

The [GitHub README](README.md) is the primary entry point for the 2.0.0 delivery. It should let a new developer install one package and see a result, let a 1.x consumer find the migration, and give an external reviewer a direct route to the demos and release evidence.

The [documentation delivery plan](docs/documentation-delivery-2.0.md) defines the HTML API reference, the Markdown-authored PDF tutorial, the visual identity, and the handoff between the two demo revisions.

#### First priority: the GitHub README

1. Open with the unattended-terminal use case, supported targets and adapters, then show how to choose a published package. Move installation ahead of the long module inventory.
2. Put a minimal WinForms or WPF quickstart immediately after installation. State the project prerequisite, show where the bootstrap call belongs, and describe what the reader will see on startup and after one action. Verify it from a fresh package-only consumer.
3. Follow the quickstart with the two demo entry points and a short upgrade route. Link the four removed QueryBuilder signatures to the [migration guide](docs/modules/Data/migrations/querybuilder-structured-api.md). Add demo links when the destinations are runnable.
4. Close with short routes to [module references](docs/README.md), [build and contribution instructions](docs/development.md), [test coverage](tests/README.md), [license](LICENSE.txt) and [roadmap](ROADMAP.md). Keep detailed package production and maintainer procedures at their owning documents.
5. Read the rendered GitHub page as a first-time visitor. The installation command, expected quickstart outcome, 1.x upgrade path and release status must each be findable without reading through the module reference tables.

#### Parallel documentation work

| Front | Deliverable | Completion check |
|---|---|---|
| Runnable demos and migration | Preserve the original app using only 1.x packages and deliver the same app migrated to 2.0.0. Record exact versions, restore and launch commands, shared input and expected output. | Run the same scenario in both apps and publish the actual diff. Show where the four removed overloads affect this app. Identify optional adoption separately, including the absolute session limit. Compare five minutes of idle time expressed as `300_000` and `TimeSpan.FromMinutes(5)`. |
| Module references and XML | Check changed public contracts against the delivered assemblies. Cover Navigation idle versus session expiry, prompt and popover lifetime, Watchdog stop acceptance versus process exit, and Diagnostics dump defaults. | Compare examples, units, defaults and return values with packaged APIs and focused regression evidence. Keep confirmed defects in module issue records and unresolved observations in findings or validation records. |
| NuGet | Reuse the root README embedded in all 16 main packages. Check that installation examples use consistent family versions and that primary links work when opened outside GitHub. | Inspect each final archive for the approved README and verify the quickstart with a clean restore from the candidate feed. |
| Release and provenance | Keep [versioned release notes](docs/release-notes-2.0.0.md) as the migration and limitations record, the [changelog](CHANGELOG.md) as the family summary, and a short GitHub Release pointing to the tagged notes. | Reconcile the five observations recorded for `b418aa6` with subsequent evidence and identify the owner's reported remaining failure. Record the independent verdict, approved commit and hashes for the actual candidate. Add public-download evidence after distribution. |
| External review | Prepare a short Codex for Open Source handoff using the README, paired demos, one concrete regression, public evidence and work planned for 2.x. | Follow every link as an external reader. Use the tested commit or release tag for claims about delivered behavior. |

#### Delivery order

The NekoLib 2.0.0 release is scheduled for November 28, 2026. The release-day documentation includes the GitHub README, release notes, module references, migration guides, and XML documentation shipped with the managed packages. Tutorial chapters follow during the week as their demo scenarios are verified.

The 1.x demo is in development. Start the GitHub README, its standalone quickstart and the module reference checks now. When the chosen scenario runs on 1.x, record its commit, package versions, inputs and expected output. Migrate that baseline to 2.0, run the same scenario, then write the walkthrough from the actual diff and link both demos from the README.

Before requesting publication, verify links and anchors, run `eng/verify-docs.ps1`, and check the packed documentation against the approved baseline. Fill in the public release date, tag and distribution links after publication. A successful CI run covers the build and test results for its commit; package qualification has its own evidence.

### Other promoted work

`WDG-UIHANG-001` completed with the coordinated 1.4.0 release. Its
[completion history](docs/history/watchdog-ui-hang-2026-11-24.md) routes the
delivered policy, public evidence and remaining boundaries.

`WDG-AUTOBOOT-001` completed with the coordinated 1.3.0 release. Its
[completion record](docs/history/watchdog-auto-bootstrap-2026-11-24.md) owns
the integrated scope, published evidence and remaining boundaries.

`NEKOMKT-F026` implementation and local validation completed on 2026-11-27
for the unreleased `2.0.0` family. The owner extended the original Join scope
to all four QueryBuilder overloads deprecated since `1.1.0`. The
[completion history](docs/modules/Data/HISTORY.md)
preserves the decision and scope. The
[validation record](docs/modules/Data/VALIDATIONS.md#data-valevid-20261128-001)
records solution tests, API review, disposable packages and four package-only
desktop consumers. Expanded regression qualification completed on 2026-11-28
with all eight legacy-call compiler checks and the complete 168-case
recovery/bootstrap matrix. Public release qualification and publication remain
pending.

`NEKOMKT-F009` completed on 2026-08-28. Its five-family documentation campaign,
package-delivery correction, immutable package evidence, consumer validation,
and closure are preserved in the historical
[`public API documentation and extensibility review`](docs/audit/public-api-documentation-extensibility-review-2026-08-27.md).

`DATA-ADAPT-QB-001` completed on 2026-08-27. Its accepted decisions,
implementation reconciliation, provider/package evidence, and closure are
preserved in the historical
[`Data type-adaptation and QueryBuilder review`](docs/modules/Data/audits/type-adaptation-querybuilder-api-review-2026-08-26.md).

Items in [`docs/proposals/`](docs/proposals/README.md), module findings or
issues, audit recommendations, and [`ROADMAP.md`](ROADMAP.md) intentions remain
outside this scheduler until their own formal promotion.
