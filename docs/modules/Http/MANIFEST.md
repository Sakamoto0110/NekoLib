# NekoLib.Http Manifest

**Document ID:** HTTP-MANIFEST

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** identity and documentation routing for the NekoLib.Http boundary

**Surface:** manifest

**Boundary:** http

**Authority role:** normative

**Mutation:** authored

**Indexing:** include

**Projects:** `src/Http/NekoLib.Http/NekoLib.Http.csproj`, `src/Http/NekoLib.Http.Contracts/NekoLib.Http.Contracts.csproj`, `src/Http/NekoLib.Http.AspNetCore/NekoLib.Http.AspNetCore.csproj`

**Packages:** `NekoLib.Http`, `NekoLib.Http.Contracts`, `NekoLib.Http.AspNetCore`

**Targets:** `net481`, `net9.0`, `net10.0`

**Project dependencies:** `NekoLib.Http`, `NekoLib.Http.Contracts`

**Package dependencies:** `Newtonsoft.Json`

**Solution membership:** included

**Distribution:** shipped-library

**Stability:** stable

**Experimental APIs:** none

**API baselines:** `eng/public-api/NekoLib.Http/net481.approved.txt`, `eng/public-api/NekoLib.Http/net9.0.approved.txt`, `eng/public-api/NekoLib.Http.Contracts/net481.approved.txt`, `eng/public-api/NekoLib.Http.Contracts/net9.0.approved.txt`, `eng/public-api/NekoLib.Http.AspNetCore/net10.0.approved.txt`

**Profiles:** `standard-library`, `external-provider`

**Technical reference:** `docs/modules/Http/REFERENCE.md`

**Related boundaries:** none

**Source:** `src/Http/NekoLib.Http`, `src/Http/NekoLib.Http.Contracts`, `src/Http/NekoLib.Http.AspNetCore`

**Tests:** `tests/NekoLib.Http.Tests`

**Runtime scenarios:** `runtime_tests/Http/TheCatApi`, `runtime_tests/Http/Streaming`, `runtime_tests/Http/Hosting`, `runtime_tests/Http/FrameworkClient`

**Package evidence:** `docs/stable-release-1.0.0.md`, `docs/audit/public-api-documentation-extensibility-review-2026-08-27.md`

The base client uses a consumer-owned `HttpClient` and exposes an overload
that accepts Newtonsoft.Json settings. It has no NekoLib project dependencies.
The 3.1.0 candidate includes the client, the optional contracts and ASP.NET
Core hosting packages. The contracts reference the client, and the host
references the contracts. The listed baselines capture the accepted candidate
API. The 3.0.0 release includes the original buffered client.

The [hosting guide](HOSTING.md) covers contracts and server-sent events.
[Loopback tests](../../../runtime_tests/Http/Hosting/README.md) exercise the host.
The [composition check](../../../runtime_tests/Mcp/TransportComposition/README.md)
runs HTTP routes and MCP endpoints together without a package dependency
between the two families.

## Current surfaces

| Need | Owner |
|---|---|
| Consumer introduction | [`README.md`](README.md) |
| Technical contract | [`REFERENCE.md`](REFERENCE.md) |
| Chronological module history | [`HISTORY.md`](HISTORY.md) |
| Consumer-visible module evolution | [`CHANGELOG.md`](CHANGELOG.md) |
| Confirmed issues | [`ISSUES.md`](ISSUES.md) |
| Unconfirmed findings | [`FINDINGS.md`](FINDINGS.md) |
| Unpromoted ideas | [`docs/proposals/`](../../proposals/README.md), filtered by `Boundary: http` |
| Evidence requirements | [`VALIDATION_REQUIREMENTS.md`](VALIDATION_REQUIREMENTS.md) |
| Executed evidence | [`VALIDATIONS.md`](VALIDATIONS.md) |
| Historical module audits | [`audits/`](audits/) |
| Consumer migrations | [`migrations/`](migrations/) |
| Accepted compiled API | [`eng/public-api/NekoLib.Http/`](../../../eng/public-api/NekoLib.Http) |

## Repository evidence routes

- Project and source: [`src/Http/NekoLib.Http/`](../../../src/Http/NekoLib.Http/)
- Deterministic tests: [`tests/NekoLib.Http.Tests/`](../../../tests/NekoLib.Http.Tests/)
- External provider scenario: [`runtime_tests/Http/TheCatApi/`](../../../runtime_tests/Http/TheCatApi/README.md)
- Package consumers: [`tests/NekoLib.PackageConsumers/`](../../../tests/NekoLib.PackageConsumers/)
- Coordinated changelog: [`CHANGELOG.md`](../../../CHANGELOG.md)
- Product direction and freezes: [`ROADMAP.md`](../../../ROADMAP.md)
- Promoted work: [`TODO.md`](../../../TODO.md)
- Stable release provenance: [`stable-release-1.0.0.md`](../../stable-release-1.0.0.md)
- XML package-delivery evidence: [`public-api-documentation-extensibility-review-2026-08-27.md`](../../audit/public-api-documentation-extensibility-review-2026-08-27.md)
- Public API and release policy: [`public-api-release-policy.md`](../../public-api-release-policy.md)
- Dated design input citing this boundary: [`payments-pix-design-review-2026-08-16.md`](../../audit/payments-pix-design-review-2026-08-16.md)

The deterministic tests use a controlled `HttpMessageHandler` and reach no
network. The TheCatAPI scenario is the only source of provider evidence, needs a
maintainer-owned key, and proves provider behavior only for the run it records.
The two are separate evidence layers and neither substitutes for the other.
Requirements describe the qualification contract; validation records identify
only evidence that actually ran, with its recorded gaps.
