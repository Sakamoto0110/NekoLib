# Public API and Release Stability Policy

**Kind:** reference

**Lifecycle:** current

**Subject:** public API classification, compatibility, versioning, deprecation,
and release evidence

**Policy decision date:** 2026-08-16

This policy is the accepted foundation for `TODO.md` Phase F1. It defines how
NekoLib turns the current package surfaces into a stable release contract and
how that contract may evolve afterwards. `TODO.md` remains the sole owner of
active work, ordering, and completion state. Source, project files, and compiled
assemblies remain authoritative for the API that actually exists.

## Scope

The 3.1 family has 24 packages. Nineteen libraries supply two runtime targets
each. The HTTP and MCP ASP.NET Core hosts each supply a .NET 10 target.
All 21 libraries have symbol packages. The Navigation and MCP generators
each supply a `netstandard2.0` analyzer without a runtime assembly or separate symbols. `NekoLib.Watchdog.Host` shares the family version but
is a deployment package: its supported surface is its payload layout, build
targets, bootstrap arguments, and Host/application protocol rather than a
compile-time library API.

Tests, runtime scenarios, BundlerTool, generated artifacts, and the
constants-only `src/Hosting/NekoLib` project are not public package surfaces.
Public types do not become internal merely because their namespace or source
path contains `Internal`.

The repository's `1.0.0-local.*` packages are immutable candidate artifacts.
They provide package and consumer evidence but do not, by themselves, declare
a stable support line. F1 may make intentional candidate-surface corrections
before the first stable family release, subject to an accepted module decision
and migration guidance.

## Stability classes

| Class | Contract |
|---|---|
| **Candidate** | A pre-stable API being evaluated by F1. It may change only through an accepted module item with a recorded API diff and migration. |
| **Stable** | A supported public or protected contract. Compatibility follows the SemVer and deprecation rules below. After the first stable baseline, an unmarked public API is stable by default. |
| **Experimental** | An explicitly identified opt-in API whose design may still change. Its marker and documentation must work across every target that exposes it; a namespace, naming convention, or audit note is not enough. Changes still require changelog entries and migration guidance. |
| **Implementation detail** | Code that is not externally visible in the compiled package. `internal`, private, and package-excluded code may evolve without public API compatibility promises, while runtime behavior must still preserve supported contracts. |

The F1 baseline covers public and protected types and members, including
extension and implementation contracts intended for consumer customization.
`InternalsVisibleTo` access for tests does not promote an internal member into
the supported public API.

## Coordinated versioning

NekoLib uses one coordinated family version. Every package produced by one
release run is built, tested, and published together. Consumers should align
NekoLib package versions; compatibility of arbitrary mixed family versions is
not promised unless a release record explicitly says otherwise.

After the first stable release:

- a **patch** may fix defects and documentation without removing or changing a
  stable source or binary contract;
- a **minor** may add compatible stable APIs, introduce deprecations, and evolve
  explicitly experimental APIs;
- a **major** may contain approved breaking changes with migration guidance;
- a bug fix that changes observable behavior must identify the documented
  contract it restores. A behavior change is not automatically compatible just
  because the method signature is unchanged.

NekoLib currently supports one active stable family line at a time. Immutable
older packages may remain available, but no parallel maintenance or backport
window is promised. Supporting multiple active lines requires a separate
roadmap decision that names their support and security windows.

## Compatibility boundary

A compatibility review must consider source, binary, behavioral, and package
compatibility. Breaking changes include, but are not limited to:

- removing, renaming, moving, or reducing the accessibility of a public or
  protected type or member;
- changing signatures, generic constraints, base types, implemented
  interfaces, virtuality, abstract requirements, nullability contracts, or
  contract-significant attributes;
- changing an inlined public constant or a default value on which consumers
  compile or rely;
- changing documented ownership, disposal, ordering, threading, cancellation,
  exception, serialization, protocol, or lifecycle behavior;
- changing package IDs, target assets, dependency requirements, build targets,
  or deployment layout in a way that invalidates a supported consumer.

The absence of repository references does not prove that a public member is
unused. A removal decision must describe the intended consumer boundary,
impact, rejected alternatives, and migration path.

## Deprecation and breaking-change approval

Once a stable baseline exists, a stable API is normally marked with
`[Obsolete(message, error: false)]` for at least one released minor version and
removed only in the next major version. The message must name the replacement
or explain that there is none. Changing an obsolete warning to
`error: true` is removal-equivalent and follows the same approval rule.

Before the first stable baseline, a candidate API may be corrected without a
deprecation release when the accepted F1 module decision records the break and
provides migration guidance. Compatibility shims are not automatic: retain one
only when an actual consumer or a declared support window justifies its cost.

An exceptional stable break requires an explicit roadmap decision, a concrete
reason such as security or an impossible-to-preserve contract, affected-package
and target details, migration guidance, and a coordinated major release unless
the decision documents why that is impossible.

## Automated API baseline

F1.1 uses the versioned `NekoLib.PublicApiTool`, backed by
`PublicApiGenerator` 11.5.4, to reflect each built library assembly. The
accepted candidate manifests live under `eng/public-api/<PackageId>/` with one
`*.approved.txt` file per target framework. Source searches and syntax catalogs
may help discovery, but these assembly-derived manifests are the public API
oracle.

The check must:

- compare the accepted surface separately for each package and target;
- capture public and protected signatures plus compatibility-significant
  metadata such as nullability, attributes, constants, inheritance, interface
  implementation, and virtuality;
- distinguish an intentional target-specific API from an accidental target
  mismatch;
- emit a reviewable diff and fail when an unapproved baseline change occurs;
- update a baseline only in the same narrow change that carries the accepted
  decision, implementation, tests, changelog, and migration record.

Run the complete build and comparison from the repository root:

```powershell
.\eng\verify-public-api.ps1
```

During one accepted module block, scope the comparison explicitly:

```powershell
.\eng\verify-public-api.ps1 -PackageId NekoLib.Data
```

When that block intentionally changes the accepted surface, review the
generated files under `artifacts/public-api/` and update only the affected
baseline in the same change:

```powershell
.\eng\verify-public-api.ps1 -UpdateBaseline -PackageId NekoLib.Data
```

`-UpdateBaseline` is not a fix for a failing check. It is an approval operation
and is valid only after the API decision, implementation, tests, changelog, and
migration record exist. The initial 30-file candidate snapshot records what
exists before the module reviews; it does not classify every current member as
an accepted stable API.

The existing `EnablePackageValidation` setting remains part of packaging. It
validates package structure and cross-target compatibility, but without a
historical baseline it does not replace the F1 compatibility check against an
accepted prior surface.

## Experimental API marker

No API is experimental merely because of its namespace, name, age, or audit
status. An experimental public or protected type or member must use this
cross-target marker on every target that exposes it:

```csharp
[Obsolete("Experimental API NEKOEXP0001: compatibility is not guaranteed.", error: false)]
```

The `NEKOEXP####` identifier is stable for the lifetime of that experiment.
The `Experimental API <id>:` prefix distinguishes this marker from normal
stable deprecation. It deliberately uses `ObsoleteAttribute` because the
attribute and its compiler warning work on both `net481` and `net9.0`; the
warning is part of the reflected API manifest. The stable deprecation window
does not apply while the API remains explicitly experimental.

The owning module's current documentation must contain an **Experimental
APIs** section that names the identifier, exact symbols, exposed targets,
supported entry point, instability boundary, and migration or removal path.
`CHANGELOG.md` must record introduction, incompatible evolution, promotion to
stable, or removal. Promotion removes the marker through a reviewed API diff;
removal or incompatible evolution still requires migration guidance. No
current NekoLib API is classified experimental by F1.1 itself.

## Module finalization workflow

Each module is completed as a small, independently reviewable block:

1. Establish the exact commit and working-tree scope, then inventory the
   compiled public surface on both target families.
2. Identify supported consumer entry points, extension contracts, ownership,
   lifecycle, and package boundaries. Do not decide from public-type counts.
3. Classify the candidate surface and record proposed keeps, additions,
   removals, moves, or replacements in a read-only review.
4. Promote only accepted decisions to `TODO.md`. A facade is introduced only
   when it expresses a real ownership or lifecycle boundary; Navigation's
   static facade is not a repository-wide template.
5. Implement the accepted delta narrowly, preserving project references,
   target-specific contracts, and unrelated supported modes.
6. Validate both targets, focused tests, relevant external PackageReference
   consumers, API diff, documentation links, and a new immutable candidate
   package version when package bits change.
7. Update the current module documentation, `CHANGELOG.md`, migration guidance,
   and the accepted API baseline before marking the module complete.

Navigation follows the same review and promotion process as other modules.
Inventory and review alone grant no authority to change runtime behavior.
The [roadmap](../ROADMAP.md#navigation-stability-sensitive-core) records the
owner's decision to lift the Navigation qualification freeze.

## Release records

[`CHANGELOG.md`](../CHANGELOG.md) records consumer-visible changes. Each public
API entry identifies the affected package, compatibility class, release target,
and migration link or inline migration. Historical audits remain evidence
snapshots and are not rewritten as release notes.

A stable family release requires:

- every shipped module to have an accepted API classification and baseline;
- no unexplained API or cross-target diff;
- current changelog and migration guidance;
- a clean, immutable package-family build from an identified commit;
- passing package validation and external PackageReference consumer probes;
- the validation evidence required by the existing repository release flow.

F1 defines local, manual release stability. CI evaluation remains gated under
F2 and is not activated by this policy.

## First stable family baseline

NekoLib `1.0.0` was declared the first stable coordinated family support
baseline on 2026-08-21. The qualifying immutable package candidate is
`1.0.0-local.22`, produced by the canonical clean package flow from source
commit `7090e40eed7c6b888ce8da732f21cbe10f1a936c`.

The coordinated stable `1.0.0` package set was subsequently materialized in the
local feed by the same complete canonical flow from clean source commit
`db63529cafce11690a18a595e4abc6c0610b9b8e`. All package nuspecs record that
version and source commit. This local materialization is distinct from remote
distribution.

The 30 accepted compiled API manifests and the accepted Watchdog Host
deployment contract at qualifying source commit
`7090e40eed7c6b888ce8da732f21cbe10f1a936c` are the initial stable baselines.
From `1.0.0` onward, every accepted unmarked public or protected API follows the
stable compatibility rules in this policy. The
`IInspectionRecorder.RegisterAction` extension remains experimental under
`NEKOEXP0001` and is not promoted by this declaration.

The complete candidate provenance, package hashes, validation results, and
evidence boundaries are recorded in the
[`1.0.0` stable release record](stable-release-1.0.0.md). The annotated
`v1.0.0` tag identifies the materialized package-source commit. The coordinated
stable family was subsequently published to NuGet.org through trusted
publishing and independently restored by the tracked external consumers; that
remote evidence does not replace the source, API-baseline, or local package
qualification recorded here.

## Preceding compatible minor release

NekoLib `1.1.0` was released on 2026-08-31 as the first compatible minor of the
coordinated stable family. Its SemVer-minor basis is the additive stable Data
surface for structured QueryBuilder operations and explicit write/read type
adaptation. The former QueryBuilder overloads remain available with
warning-only deprecations and retain their `2.0.0` removal boundary.

The exact stable family was produced from clean source commit
`1147f76beb412c3ae6368088bc0c22eb4653daa8`, published through the manual
trusted-publication workflow, independently downloaded from NuGet.org, and
restored by the tracked external consumers on both target families. The
accepted 30 compiled API manifests remain the compatibility authority; the
release operation did not update them. Complete artifact hashes, commands,
runtime/package probes, publication attempts, repository-signature evidence,
and unexecuted layers are recorded in the
[`1.1.0` stable release record](stable-release-1.1.0.md).

## Preceding desktop family

NekoLib `1.2.1`, released on 2026-11-24, was the preceding coordinated stable family.
The 1.2 minor added scoped WPF crash forwarding, explicit interaction observer
policies and a bootstrap observer factory without removing stable APIs. The
compatible 1.2.1 patch restores modal ownership during enabled-state binding
refreshes; it changes no compiled public API or accepted manifest. Existing
defaults, warning-only deprecations, experimental markers and the closed 2.0
removal boundary remain in force.

The clean tagged package source is
`85c1fc8227edc7b5c6ba643bb48dc4afc88922c0`. The
[stable release record](stable-release-1.2.1.md) identifies all 31 original
artifact hashes, trusted publication, independent signed public-package
verification and package-only runtime evidence on all four desktop/target
combinations. Version 1.2.0 remains immutable and superseded for desktop
readiness. Align Watchdog and its directly referenced Host deployment package
with the rest of the family.

## Preceding Watchdog hosting family

NekoLib `1.3.0`, released on 2026-11-24, was the preceding coordinated stable family.
Its compatible minor adds opt-in automatic same-executable Watchdog hosting,
portable startup configuration and global Disable/Enable/Shutdown controls.
Only the two accepted Watchdog manifests add reviewed declarations; the other
28 remain unchanged. Legacy manual sidecar startup and target-terminating Stop
retain their contracts. Existing deprecations, experimental markers and the
closed 2.0 removal boundary remain in force.

The clean tagged package source is `39450335adfb007a13123d331399e84e7048f314`.
The [stable release record](stable-release-1.3.0.md) owns exact artifact hashes,
trusted publication, independent signed public-package verification and isolated
four-way desktop qualification. Automatic UI-hang detection remains a separate
next step: heartbeat reports process existence. Align the family versions;
Sidecar mode requires a direct same-version Host reference, while the default
SameExecutable mode deploys no Host payload.

## Current stable family

NekoLib `1.4.0`, released on 2026-11-24, is the active coordinated stable family.
Its minor adds the three reviewed WatchdogOptions UI-hang properties. Automatic
desktop bootstrap enables the new configurable recovery policy; manual runtime
defaults remain opt-in. Prior declarations, other 28 manifests, deprecations and
experimental boundaries remain unchanged. The new automatic policy and its
migration/limits are explicit in the [accepted contract](watchdog-ui-hang-detection.md).

The clean tagged source is `86340ab27ade1322225a3ae2005b6a32c59ab005`. The
[stable release record](stable-release-1.4.0.md) owns exact artifacts, trusted
publication, independent signed downloads and isolated four-way native package
qualification. UI message responsiveness is distinct from the existing process
heartbeat and from business-operation or all-worker health. Align the complete
family; optional Sidecar requires a direct same-version Host reference.

## 2.0.0 major release

The owner opened the `2.0.0` API window on 2026-11-27 and authorized removal of
four QueryBuilder overloads deprecated in `1.1.0`. The released Data manifests
record those four removals on both targets. Existing `1.x` package bytes
retain their release-specific contracts.

Source callers migrate to `Value`, `Set`, structured `Where` or `WhereTrusted`,
and `JoinOn` or `JoinTrusted`. Binaries compiled against a removed member
require source migration and a rebuild. The
[migration guide](modules/Data/migrations/querybuilder-structured-api.md) owns
the exact signatures and examples.

The [family changelog](../CHANGELOG.md#200) records the `2.0.0` scope. The [release notes](release-notes-2.0.0.md) link the published packages and describe qualification limits. The [roadmap](../ROADMAP.md#nav-multi-host-2--independently-addressable-navigation-hosts)
places Navigation multi-host in the `3.0` window.
Public release qualification and publication remain separate from local
implementation and disposable package validation.

The [2.0 regression matrix](../tests/README.md#20-regression-coverage) maps each
changed contract to its versioned tests. The canonical package gate also
compiles each retired QueryBuilder call independently against the produced
package on both targets and checks the expected compiler rejection.

## 3.0 local API decision

On 2026-12-26 the owner authorized the local 3.0 contract review. The 37
compiled references cover 36 runtime targets and the analyzer. Of the 30
previous references, 22 are unchanged. The seven new references cover
`NekoLib.Mcp`, the two Navigation Design packages and the analyzer.

| Existing package | Reviewed change on both targets | Consumer action |
| --- | --- | --- |
| Data | `DatabaseGateway` adds `IBatchGateway`. Statements, templates and batch extensions are additive. | Existing commands remain valid. Check provider support and transaction ownership before choosing native dispatch. |
| Navigation | `Start()` returns a host. The selected page property and eight static event signatures change. The global mask marker inherits the new neutral mask contract. | Rebuild consumers. Use the [host migration guide](modules/Navigation/migrations/host-binding.md) for routing, mask selection and shutdown. |
| Navigation.WinForms and Navigation.Wpf | Page views receive their fixed host. Default masks retain the global marker and inherit the neutral contract. | Keep adapters and core on the same version. Review derived members named `NavigationHost`. |

The [family changelog](../CHANGELOG.md#300) covers the optional packages.
This approval covers the local API references. Publishing requires a separate
release decision and an immutable, verified package set.

## 3.1 local API decision

The owner approved nine reviewed references on 2026-12-28. The four
existing HTTP and MCP client references gain members on net481 and net9.0
without removing any 3.0 signatures. Five new references cover the two
targets of `NekoLib.Http.Contracts`, the two .NET 10 server adapters and
the MCP analyzer. The other 33 references remain unchanged.

The [3.1 migration notes](../CHANGELOG.md#310) explain the dependency update,
deployment on .NET Framework and opt-in hosting. The 42 references cover
40 managed runtime targets and two analyzers. Approval of these references
is independent of publishing the 24 packages.
