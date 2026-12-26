# NekoLib.Data Changelog

**Document ID:** DATA-CHANGELOG

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** consumer-visible evolution of the NekoLib.Data boundary

**Surface:** changelog

**Boundary:** data

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

The [coordinated family changelog](../../../CHANGELOG.md) remains the release
summary. This file records Data-specific consumer impact without duplicating
package hashes or treating local candidates as public releases.

## Unreleased

**Packages:** `NekoLib.Data`

**Compatibility class:** additive batch capability and reusable templates in the local 3.0 candidate

**Consumer impact:** Applications can execute a transaction of ordered writes, reuse compiled query shapes and benefit from bounded DTO binding-plan reuse. Query event payloads are prepared only for subscribed events. SQL stays redacted and results are omitted by default.

**Migration:** Existing gateway implementations can keep their interfaces. Implement `IBatchGateway` to support the batch extensions.

- The portable path is the default. `PreferNative` permits a portable fallback before dispatch. `RequireNative` fails when a native batch is unavailable.
- A gateway-owned transaction commits on success and rolls back on failure. A caller-owned transaction remains the caller's responsibility after either result.
- Templates are scoped to the originating context and work with the built-in translators. Continue using ordinary builders for custom translators. [Batch and template contract](REFERENCE.md#transactional-batches-and-templates)

## 2.0.0

**Packages:** `NekoLib.Data`

**Compatibility class:** breaking

**Consumer impact:** Four QueryBuilder overloads deprecated in `1.1.0` are removed on both targets. Migrate source callers and rebuild every binary that references a removed member.

**Migration:** [QueryBuilder migration guide](migrations/querybuilder-structured-api.md)

- Replace `InsertInto(string, Dictionary<string, object?>)` with `InsertInto(...).Value(...)`.
- Replace `Update(string, Dictionary<string, object?>)` with `Update(...).Set(...)`.
- Replace `Where(string, params object[])` with structured `Where(...)` or `WhereTrusted(...)`.
- Replace `Join(string, string, string)` with `JoinOn(...)` or `JoinTrusted(...)`.

## 1.1.0

**Packages:** `NekoLib.Data`

**Compatibility class:** additive

**Consumer impact:** Structured QueryBuilder APIs, explicit write/read type-adaptation policy, and complete XML member documentation are available in stable release `1.1.0`. Four legacy builder overloads remain warning-only compatibility shims; no current runtime contract or target surface was removed.

**Migration:** `docs/modules/Data/migrations/querybuilder-structured-api.md`, `docs/modules/Data/migrations/data-type-adaptation.md`

- Canonical `Value`, `Set`, structured `Where`, and `JoinOn` APIs separate
  parameterized values from caller-trusted identifiers and SQL fragments.
- Builder reuse resets statement state and subqueries retain isolated parameters.
  Empty `WhereIn` matches no rows; empty `WhereNotIn` excludes none. UPDATE
  and DELETE require a predicate or an explicit all-rows opt-in.
- Write promotion, provider decay, exact loss authorization, schema discovery,
  DTO temporal materialization, and value-free adaptation evidence are explicit
  policies rather than provider-call retries or implicit conversions.
- Documentation-enabled builds produce Data XML assets for both targets.
  Immutable candidate `1.1.0-local.9` is the qualifying package evidence for
  the stable release; earlier candidates remain historical evidence only.

## 1.0.0

**Packages:** `NekoLib.Data`

**Compatibility class:** mixed

**Consumer impact:** The pre-stable candidate gateway was corrected before the first stable contract. Consumers upgrading from an earlier candidate may need to choose an explicit result family, update session/cancellation argument order, and compile streaming use only for `net9.0`.

**Migration:** `docs/modules/Data/migrations/f1.md`

- `IDatabaseGateway` became a composition of narrower raw, DTO, dynamic, DML,
  transaction, and target-conditional streaming capability interfaces.
- Universal `Get<T>`/`Read<T>` calls were replaced by explicit raw, DTO, and
  dynamic methods; `RecordItem` remained an intentionally lossy compatibility
  result rather than the canonical DTO path.
- Async streaming became a real `net9.0` surface and is absent from the
  `net481` assembly. DTO reflection entry points gained modern-target trimming
  annotations without changing the legacy target.
- Context/factory ownership, session affinity and nested transactions, command
  timeout, cancellation, mapping failure, observer isolation, and bounded
  dynamic IL behavior were finalized before stable release.
