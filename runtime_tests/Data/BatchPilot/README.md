# Data batch pilot

**Kind:** guide

**Lifecycle:** current

**Subject:** NekoLib 3.0 Data batching and diagnostic demand pilot

Run from the repository root on Windows against a default local SQL Server
instance accessible through Windows integrated authentication.

```powershell
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- baseline
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- portable
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- prefernative
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- requirenative
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- baseline
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- portable
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- prefernative
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- requirenative
```

The baseline opens a `DatabaseGateway.OpenSessionAsync` session and sends a
parameterized `Insert` for each row inside a `DbSession` transaction. The
candidate calls `DatabaseGateway.ExecuteBatchAsync(statements, mode, session)`.
Both use a connection-local temporary table in `tempdb` with synthetic values.
The runner drops the table and verifies its removal before closing the
unpooled connection. A three-command batch includes a duplicate primary key
in the middle. The runner verifies committed success, rollback of a
gateway-owned transaction and later explicit rollback of a caller-owned
transaction.

Microsoft.Data.SqlClient 6.1.6 supplies `DbBatch` on the modern target.
`net481` uses the portable path even when native batching is preferred. The
modern native check requires `CanCreateBatch` and verifies one dispatch for all
three statements. The portable comparison verifies three dispatches. Named
parameters belong to each command. Native provider command and batch limits
apply to the submitted work. The pilot uses two parameters per statement and
does not qualify maximum provider-specific sizes.

## Proposed batch capability

A consumer that needs batch support can take an `IBatchGateway`. Existing
`IDatabaseGateway` and `IDmlGateway` variables can call an extension method in
`NekoLib.Data.Gateway`. It checks for the optional capability. Implementations
without the capability receive a `NotSupportedException` before dispatch.

```csharp
IDatabaseGateway database = new DatabaseGateway(context);
int affected = await database.ExecuteBatchAsync(
    statements, DbBatchMode.RequireNative, ct: cancellationToken);
```

`Portable` sends individual commands and is the default. `PreferNative`
permits a portable route when native capabilities are absent. `RequireNative`
requires provider batching for a nonempty list. It rejects unsupported
targets, providers and positional binding before any write. Once dispatch
starts, provider failures propagate directly. Affected rows describe execution.
A caller that supplies an active transaction owns the commit or rollback.

### QueryBuilder writes

The same entry point accepts a list of write builders. For example, the
following call runs an insert and an update in order within one transaction.

```csharp
IDatabaseGateway database = new DatabaseGateway(context);
var writes = new[]
{
    new QueryBuilder().InsertInto("Inventory").Value("Id", 7).Value("Quantity", 1),
    new QueryBuilder().Update("Inventory").Set("Quantity", 2)
        .Where("Id", QueryOperator.Equal, 7)
};
int affected = await database.ExecuteBatchAsync(
    writes, DbBatchMode.PreferNative, ct: cancellationToken);
```

Only INSERT, UPDATE and DELETE builders are valid. Existing safeguards for
unfiltered updates and deletes still apply. Use trusted identifiers and
parameterized values. The gateway translates all builders and adapts their
logical parameters before sending the first write. Parameter specifications
must be input-only, including those returned by a custom conversion.
Schema discovery runs before a gateway-owned transaction. If the caller
already has a transaction, preload any required schema first.

Native execution requires named parameters and one effective timeout across
the batch. A builder override matching the context default is compatible.
With different timeouts, `PreferNative` uses individual commands and
`RequireNative` fails before writing. The portable path keeps per-command
timeouts and the provider's normal parameter binding, including positional
binding. Each translation raises one SQL generation event. Dispatch and
success notifications follow provider operations. SQL and results remain
redacted by default.

### Reusable INSERT templates

Compile a fixed column list once on a concrete `DatabaseGateway`. Reuse it
with different input rows and batches in the same query execution context.

```csharp
var gateway = new DatabaseGateway(context);
var insert = gateway.CompileInsert<InventoryRow>("Inventory", map => map
    .Value("Id", row => row.Id)
    .Value("Quantity", row => row.Quantity)
    .CommandTimeout(15));

foreach (var rows in chunks)
{
    await gateway.ExecuteBatchAsync(
        insert, rows, DbBatchMode.PreferNative, session, cancellationToken);
}
```

Use trusted identifiers and stable, side-effect-free selectors. Keep the rows
and selected values unchanged throughout each call. Each row receives a fresh
parameter dictionary. For explicit conversion rules, pass the same optional
logical parameter configuration accepted by `QueryBuilder.Value`. A selector
may also supply an input `DbParameterSpec`. The gateway validates and adapts
the entire batch before sending any writes.

The template retains SQL, selectors, metadata and the command policy.
Compilation raises one SQL generation event. Each execution uses the existing
transaction and diagnostic behavior. The template neither holds an open
connection nor prepares a statement on the server. It supports built-in
SQL Server, SQLite and Access translators. For custom translators or varying
column lists, supply ordinary builders. Only SQL Server was tested live.

### Reusable UPDATE and DELETE templates

Use these templates when the assignment columns and filters stay fixed.
For example, match both a key and the value that the caller last observed.

```csharp
var update = gateway.CompileUpdate<InventoryChange>("Inventory", map => map
    .Set("Quantity", row => row.NewQuantity)
    .WhereEqual("Id", row => row.Id)
    .WhereEqual("Quantity", row => row.ExpectedQuantity));

var delete = gateway.CompileDelete<InventoryRemoval>("Inventory", map => map
    .WhereEqual("Id", row => row.Id)
    .WhereEqual("Version", row => row.ExpectedVersion)
    .WhereNotNull("RemovedAt"));

int updated = await gateway.ExecuteBatchAsync(
    update, changes, DbBatchMode.PreferNative, session, cancellationToken);
int deleted = await gateway.ExecuteBatchAsync(
    delete, removals, DbBatchMode.PreferNative, session, cancellationToken);
```

Both operations require at least one `WhereEqual` selector. The filters
combine with AND. Fixed `WhereNull` and `WhereNotNull` predicates can further
restrict a row. A null equality value fails before any write, including
`DBNull`, SQL Server typed nulls and null-valued parameter specifications.
A SET assignment can be null. Specify assignments before predicates.
Each assigned column may appear once in SET and may also occur in WHERE.
Use separate builders if the set of predicates changes between rows.

Match a unique key when each action should affect at most one row. The
gateway cannot infer uniqueness. A stale condition can match zero rows.
The returned count is an aggregate across the batch. For an all-or-nothing
decision based on that count, start a caller-owned transaction and resolve
it explicitly after checking the result.

### Reusable SELECT templates

Compile a fixed projection and filters once per gateway context. Each call
binds the supplied arguments and reads fresh rows in the optional session.
The same template can return raw rows or map them to a DTO.

```csharp
var byId = gateway.CompileSelect<int>("Inventory", query => query
    .Select("Id", "Quantity")
    .WhereEqual("Id", id => id)
    .WhereNull("RemovedAt")
    .Top(1)
    .CommandTimeout(15));

var rows = await byId.GetDto<InventoryRow>(42, session, cancellationToken);
var raw = await byId.GetRaw(43, session, cancellationToken);
```

Call `Select` once before adding filters, `OrderBy`, `Top` or a timeout.
Use trusted identifiers and ordering expressions. Equality filters require
non-null values and accept explicit logical parameter rules. Use `WhereNull`
or `WhereNotNull` for fixed null checks. Use ordinary builders for changing
projections or predicates. The built-in translators support compilation.
Only SQL Server was exercised live.

Compilation raises one SQL generation event. Each successful read issues
a command and uses the existing result mapper, transaction and redacted
diagnostics. Cancellation during promotion stops execution before dispatch.
The template retains its gateway and belongs to its context. Dispose sessions
and contexts normally. This API buffers one result per call. It provides no
result cache, server-side preparation, streaming or batched reads.

### DTO mapping

The first row of each nonempty result determines the property bindings.
Buffered, callback and streaming paths reuse that plan for the remaining
rows. Providers must keep column ordinals and names stable within a result.
Each subsequent read checks the ordered column names and field types.
The pilot retains up to eight immutable plans per DTO type, shared across
contexts. A miss replaces the oldest plan in rotation. An active reader
keeps its own reference even if its plan is evicted. Varying projections
can therefore affect allocations without changing the data returned.

Each query captures its current conversion policies. Built-in immutable
rules are reused and custom rule lists are copied. Rows, sessions,
observers and correlation IDs stay outside the shared cache.

The mapper builds one case-insensitive lookup of writable public instance
properties for each DTO type. A cache hit takes no lock. On a miss, each
reader captures its column names and field types before taking the per-type
publication lock. A second comparison under the lock lets competing readers
reuse an identical plan. Only the first one creates bindings and consumes a
slot. Column order, exact name casing and field type still distinguish plans.

## Windows results

SQL Server 17.0.1000.7 and Microsoft.Data.SqlClient 6.1.6 passed all eight
runner cases. On `net9.0`, both native modes used one provider dispatch for
three writes. On `net481`, `PreferNative` used three commands and
`RequireNative` rejected the request before dispatch. Raw statements,
builders and templates passed the duplicate-key tests. The caller retained
its transaction and pending writes until explicit rollback. The runner also
verified ordered builder writes, explicit string-to-integer promotion and
mixed timeouts. Replaying stale filters affected zero rows. A collision on
the second UPDATE rolled back the first key change. The control row survived
both UPDATE and DELETE. SELECT verified changed keys, missing rows,
raw and typed values, pending changes inside a caller transaction and fresh
values after explicit rollback.

The full Data unit suite passed 238 tests on `net9.0` and 226 on `net481`.
The Navigation unit suite passed 353 tests on `net9.0-windows` and 352 on
`net481`. The Navigation checks included a subscriber change during shutdown
while an admitted navigation was still running.

## Local SQL Server benchmarks

### INSERT workload

Run each command separately from the repository root on Windows. Each command
prints one CSV row per completed sample.

```powershell
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- benchmark
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- benchmark
```

Each sample opens an unpooled connection, warms up with 512 inserts, truncates
the session-local table, and measures 8,192 inserts in caller-owned transactions
of 64 rows. The timed work includes building inputs, binding parameters and
committing. Baseline calls `Insert` once per row using the same input style.
Native uses `RequireNative` so an unsupported provider cannot silently fall
back. With diagnostics enabled, dispatch and success observers check SQL and
result redaction. Each receives 8,192 events for individual commands or 128
for native batches. SQL generation is checked separately in the functional
runner. The template cases compile once before warm-up, then measure binding
and executing fresh chunks, including constructing the arrays of row keys.
The .NET 9 runner writes the separate compilation allocation probe to stderr.

Every sample checks row counts, key totals and quoted text outside the timed
region. Cleanup rolls back any pending transaction, explicitly drops
`#BatchPilot` and checks `OBJECT_ID` before closing the connection. The runner
prints the CSV row only after cleanup succeeds.

### INSERT results on Windows x64

These local runs used SQL Server 17.0.1000.7, Microsoft.Data.SqlClient 6.1.6,
and .NET 9.0.23 or .NET Framework 4.8.1. Values are medians of six samples
per case. Ranges show minimum and maximum elapsed time in milliseconds.
GC columns sum the generation 0, 1 and 2 collection counts over the six timed
regions. Allocations cover all managed threads using `GC.GetTotalAllocatedBytes`
on .NET 9 and AppDomain monitoring on .NET Framework. The counters differ
between runtimes. Compare paths within each target.

| Target | Input | Path | Diagnostics | B/write | ms | Range (ms) | GC 0/1/2 |
| --- | --- | --- | --- | ---: | ---: | ---: | --- |
| net9.0 | Raw | Baseline | off | 3,946 | 1045.9 | 903–1398 | 6/0/0 |
| net9.0 | Raw | Baseline | on | 4,018 | 1081.5 | 934–1798 | 6/0/0 |
| net9.0 | QueryBuilder | Baseline | off | 6,091 | 1213.2 | 1043–1886 | 12/0/0 |
| net9.0 | QueryBuilder | Baseline | on | 6,163 | 1208.7 | 996–1765 | 18/0/0 |
| net9.0 | Raw | Portable | off | 4,002 | 1467.7 | 960–2916 | 6/0/0 |
| net9.0 | Raw | Portable | on | 4,074 | 1049.5 | 919–1564 | 6/0/0 |
| net9.0 | QueryBuilder | Portable | off | 6,100 | 1436.8 | 902–3892 | 12/0/0 |
| net9.0 | QueryBuilder | Portable | on | 6,172 | 1400.3 | 983–2517 | 18/5/0 |
| net9.0 | Template | Portable | off | 4,071 | 1264.9 | 892–2169 | 6/0/0 |
| net9.0 | Template | Portable | on | 4,143 | 1565.1 | 978–3859 | 12/0/0 |
| net9.0 | Raw | Native | off | 1,787 | 154.2 | 145–255 | 0/0/0 |
| net9.0 | Raw | Native | on | 1,786 | 175.2 | 141–214 | 0/0/0 |
| net9.0 | QueryBuilder | Native | off | 3,877 | 188.0 | 150–331 | 6/0/0 |
| net9.0 | QueryBuilder | Native | on | 3,878 | 179.0 | 144–326 | 6/0/0 |
| net9.0 | Template | Native | off | 1,848 | 165.5 | 149–1416 | 0/0/0 |
| net9.0 | Template | Native | on | 1,848 | 175.7 | 148–2327 | 0/0/0 |
| net481 | Raw | Baseline | off | 6,177 | 1387.1 | 1322–1492 | 48/0/0 |
| net481 | Raw | Baseline | on | 6,315 | 1380.3 | 1280–1918 | 48/0/0 |
| net481 | QueryBuilder | Baseline | off | 9,068 | 1494.4 | 1242–1999 | 66/0/0 |
| net481 | QueryBuilder | Baseline | on | 9,197 | 1469.0 | 1379–2232 | 67/1/0 |
| net481 | Raw | Portable | off | 6,244 | 1372.1 | 1233–1688 | 48/6/0 |
| net481 | Raw | Portable | on | 6,378 | 1491.6 | 1326–1665 | 48/6/0 |
| net481 | QueryBuilder | Portable | off | 8,868 | 1689.2 | 1502–1802 | 66/18/0 |
| net481 | QueryBuilder | Portable | on | 9,003 | 1550.9 | 1172–1793 | 66/18/0 |
| net481 | Template | Portable | off | 6,609 | 1515.7 | 1251–2073 | 48/6/0 |
| net481 | Template | Portable | on | 6,747 | 1531.3 | 1249–2593 | 48/6/0 |

The .NET 9 compilation probe measured 2,416 bytes per INSERT template
over 10,000 synchronous compilations after 1,000 warm-ups.

### UPDATE and DELETE workload

```powershell
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- filtered-benchmark
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- filtered-benchmark
```

Each sample matches on both ID and the old payload. UPDATE assigns a new
quoted payload. DELETE removes matching rows. The runner seeds the local
temporary table outside the timed region. A control row has the same payload
as the target rows and must survive unchanged. The runner checks affected
rows and verifies removal of the temporary table after every sample.

The same sampling and diagnostic settings apply as for INSERT. Each input
uses the same two comparisons. UPDATE has one additional parameter for
the assignment. Native execution is required on .NET 9. The .NET Framework
comparison uses portable execution.

| Target | Operation | Input | Diagnostics | B/write | ms | Range (ms) | GC 0/1/2 |
| --- | --- | --- | --- | ---: | ---: | ---: | --- |
| net9.0 | UPDATE | Raw | off | 2,058 | 174.5 | 138–423 | 6/0/0 |
| net9.0 | UPDATE | Raw | on | 2,059 | 195.8 | 154–597 | 6/0/0 |
| net9.0 | UPDATE | QueryBuilder | off | 5,691 | 247.1 | 169–535 | 12/5/0 |
| net9.0 | UPDATE | QueryBuilder | on | 5,695 | 231.8 | 191–394 | 12/5/0 |
| net9.0 | UPDATE | Template | off | 2,138 | 208.8 | 154–358 | 6/0/0 |
| net9.0 | UPDATE | Template | on | 2,137 | 179.1 | 143–532 | 6/0/0 |
| net9.0 | DELETE | Raw | off | 1,713 | 168.8 | 134–311 | 0/0/0 |
| net9.0 | DELETE | Raw | on | 1,712 | 157.8 | 119–179 | 0/0/0 |
| net9.0 | DELETE | QueryBuilder | off | 4,575 | 182.6 | 140–330 | 12/1/0 |
| net9.0 | DELETE | QueryBuilder | on | 4,574 | 173.0 | 135–612 | 12/1/0 |
| net9.0 | DELETE | Template | off | 1,788 | 155.0 | 126–238 | 0/0/0 |
| net9.0 | DELETE | Template | on | 1,792 | 162.5 | 122–219 | 0/0/0 |
| net481 | UPDATE | Raw | off | 6,568 | 1631.8 | 1451–3049 | 48/1/0 |
| net481 | UPDATE | Raw | on | 6,707 | 1724.2 | 1255–2971 | 48/0/0 |
| net481 | UPDATE | QueryBuilder | off | 11,143 | 1708.8 | 1303–2024 | 84/29/0 |
| net481 | UPDATE | QueryBuilder | on | 11,277 | 1410.2 | 1256–3176 | 84/26/0 |
| net481 | UPDATE | Template | off | 6,929 | 1340.5 | 1199–3035 | 51/3/0 |
| net481 | UPDATE | Template | on | 7,071 | 1593.8 | 1308–2211 | 54/5/0 |
| net481 | DELETE | Raw | off | 6,176 | 1358.9 | 1088–1652 | 48/0/0 |
| net481 | DELETE | Raw | on | 6,313 | 1373.0 | 1206–1625 | 48/0/0 |
| net481 | DELETE | QueryBuilder | off | 9,820 | 1344.4 | 1183–3863 | 72/23/0 |
| net481 | DELETE | QueryBuilder | on | 9,961 | 1672.9 | 1215–4504 | 72/20/0 |
| net481 | DELETE | Template | off | 6,548 | 2035.3 | 1125–10800 | 48/4/0 |
| net481 | DELETE | Template | on | 6,689 | 1752.1 | 1162–3539 | 48/1/0 |

With diagnostics off, native templates used 62% fewer bytes per UPDATE and
61% fewer per DELETE than fresh builders. Portable templates used 38% and
33% fewer bytes respectively on .NET Framework. Elapsed ranges overlap,
so lower managed allocation is the clearest improvement. All 144 filtered
samples and 156 INSERT samples verified temporary table removal.

### SELECT workload

```powershell
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- select-benchmark
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- select-benchmark
```

Each sample warms up 128 reads and measures 1,024 separate parameterized
lookups on a session-local table with 256 keys. The runner verifies every
ID and payload, redaction, event counts and explicit table removal.
`RawSql` passes a fresh parameter dictionary to `GetRaw`. `NewBuilder`
creates a builder for every key. `ResetBuilder` reuses a builder and
rebuilds the projection and predicate. `Template` compiles once before
warm-up. All paths use the same two columns and one equality predicate.
Raw results use RecordItem fields. DTO results map to a typed object.
Elapsed times cover all 1,024 reads. Medians, ranges and GC totals follow
the six-sample convention above.

| Target | Path | Diagnostics | B/read | ms | Range (ms) | GC 0/1/2 |
| --- | --- | --- | ---: | ---: | ---: | --- |
| net9.0 | RawSql | off | 6,434 | 170.5 | 129–1999 | 0/0/0 |
| net9.0 | RawSql | on | 6,506 | 175.2 | 141–195 | 0/0/0 |
| net9.0 | NewBuilderRaw | off | 9,291 | 193.8 | 123–226 | 0/0/0 |
| net9.0 | NewBuilderRaw | on | 9,363 | 186.7 | 130–873 | 0/0/0 |
| net9.0 | ResetBuilderRaw | off | 8,355 | 166.8 | 130–215 | 0/0/0 |
| net9.0 | ResetBuilderRaw | on | 8,427 | 170.9 | 124–256 | 0/0/0 |
| net9.0 | TemplateRaw | off | 6,563 | 159.9 | 144–3380 | 0/0/0 |
| net9.0 | TemplateRaw | on | 6,635 | 166.8 | 125–723 | 0/0/0 |
| net9.0 | NewBuilderDto | off | 8,339 | 173.2 | 129–457 | 0/0/0 |
| net9.0 | NewBuilderDto | on | 8,411 | 196.1 | 130–613 | 0/0/0 |
| net9.0 | ResetBuilderDto | off | 7,403 | 159.0 | 117–386 | 0/0/0 |
| net9.0 | ResetBuilderDto | on | 7,475 | 154.6 | 122–1348 | 0/0/0 |
| net9.0 | TemplateDto | off | 5,611 | 197.9 | 130–7232 | 0/0/0 |
| net9.0 | TemplateDto | on | 5,683 | 180.8 | 122–1000 | 0/0/0 |
| net481 | RawSql | off | 9,664 | 209.0 | 172–240 | 6/0/0 |
| net481 | RawSql | on | 9,792 | 180.9 | 168–229 | 6/0/0 |
| net481 | NewBuilderRaw | off | 13,600 | 211.6 | 163–255 | 12/0/0 |
| net481 | NewBuilderRaw | on | 13,728 | 212.4 | 177–375 | 12/0/0 |
| net481 | ResetBuilderRaw | off | 12,612 | 202.8 | 180–446 | 12/0/0 |
| net481 | ResetBuilderRaw | on | 12,752 | 192.4 | 173–290 | 12/0/0 |
| net481 | TemplateRaw | off | 10,304 | 192.9 | 171–243 | 6/0/0 |
| net481 | TemplateRaw | on | 10,440 | 205.8 | 166–479 | 6/0/0 |
| net481 | NewBuilderDto | off | 13,000 | 218.8 | 182–262 | 12/0/0 |
| net481 | NewBuilderDto | on | 13,152 | 195.6 | 178–236 | 12/0/0 |
| net481 | ResetBuilderDto | off | 12,004 | 193.8 | 186–334 | 6/0/0 |
| net481 | ResetBuilderDto | on | 12,132 | 200.2 | 189–223 | 6/0/0 |
| net481 | TemplateDto | off | 9,724 | 181.2 | 169–219 | 6/0/0 |
| net481 | TemplateDto | on | 9,860 | 191.0 | 174–230 | 6/0/0 |

The .NET 9 template compiled at an average cost of 3,280 bytes across
10,000 warm compilations. Both templated result types saved 2,728 bytes
per lookup against a fresh builder and 1,792 bytes against a reused one
with diagnostics off. Raw templates allocated 129 bytes above the
parameterized SQL path. The added dispatch and success observers cost
72 bytes per read on .NET 9. All 168 SELECT samples verified table removal.
The elapsed ranges overlap and do not establish a consistent speedup.

### DTO reads with 128 rows

```powershell
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- multi-read
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- multi-read
```

Each case warms up 16 queries and then runs 128 queries returning 128
ordered rows each. The runner verifies all 16,384 keys and payloads per
sample, redaction, dispatch and success counts, and temporary table
removal. All 24 samples passed. The table shows median bytes per query,
median bytes per row, median milliseconds for 128 queries, the full
elapsed range, and total collections across six samples.

| Target | Diagnostics | B/query | B/row | ms | Range (ms) | GC 0/1/2 |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| net9.0 | off | 19,072 | 149.0 | 64.6 | 57–153 | 0/0/0 |
| net9.0 | on | 19,144 | 149.6 | 69.0 | 56–71 | 0/0/0 |
| net481 | off | 43,608 | 340.7 | 66.7 | 64–72 | 0/0/0 |
| net481 | on | 43,808 | 342.3 | 71.2 | 57–92 | 0/0/0 |

With diagnostics off, a .NET 9 DTO lookup fell from 9,308 bytes in the
`7ed46df` pilot to 5,611 bytes. A 128-row read fell from 393,657 bytes
to 19,072 bytes. The comparison used the same multi-row benchmark applied
to the earlier code. These measurements cover a stable two-column result.
Timing varied across runs, so the main evidence is the change in managed
allocation.

### Projection changes and concurrent first reads

```powershell
dotnet test tests/NekoLib.Data.Tests/Unit -c Release --filter 'FullyQualifiedName~DtoPlanConcurrencyTests'
dotnet run -c Release -f net9.0 --project runtime_tests/Data/BatchPilot -- projection-benchmark
dotnet run -c Release -f net481 --project runtime_tests/Data/BatchPilot -- projection-benchmark
```

The concurrency tests synchronize eight independent fake readers at the
first column name. At `88cff19`, each wave built eight copies for a single
schema. A second wave for a different schema evicted all eight. With the
fix in `4b7f87f`, each wave built one plan and both schemas stayed available.
The tests also check four same-width schemas, publication of a ninth
schema by concurrent readers and reuse on cycles of 9 to 24 schemas.

The benchmark clears only its own DTO caches, resets the replacement seed
for each repetition and reads the publication counter outside the timed
interval. Each sample starts with an empty cache, warms up 192
queries, then measures 576 point lookups. The runner checks every property,
row count, redacted dispatch and success events when enabled, and removal
of the session-local table. Cycle permutes four columns. Uniform chooses
among the same permutations in a deterministic pseudorandom sequence.
Mixed varies the column subset and the ID source type. Stable varies the
SQL expression while preserving the result schema. Split distributes
sixteen permutations across two DTO types. Shift alternates between two
disjoint sets every 128 reads. Scan interleaves seven frequent shapes with
a different eighth shape drawn in turn from seventeen others.

#### Earlier FIFO comparison

The earlier single- and multi-row SELECT tables describe the stable-schema
pilot at `88cff19`. The following table compares that mapper with `4b7f87f`
using the FIFO benchmark from `4b7f87f`. Both kept the eight-slot limit.
The second pass ran the versions in reverse order.
Each row shows the percentage of timed queries that built a plan, median
bytes per query, median milliseconds per 576 queries, and GC counts summed
over eight samples. Each pair lists the earlier value first.

| Target | Pattern | Diags | Builds | B/read before → after | ms before → after | GC 0/1/2 before → after |
| --- | --- | --- | ---: | ---: | ---: | --- |
| net9.0 | Cycle 8 | off | 0% | 6,238 → 6,238 | 73.1 → 74.4 | 0/0/0 → 0/0/0 |
| net9.0 | Cycle 8 | on | 0% | 6,310 → 6,310 | 77.0 → 78.7 | 0/0/0 → 0/0/0 |
| net9.0 | Cycle 9 | off | 100% | 7,222 → 6,702 | 84.6 → 78.2 | 0/0/0 → 0/0/0 |
| net9.0 | Cycle 9 | on | 100% | 7,294 → 6,774 | 80.5 → 98.7 | 0/0/0 → 0/0/0 |
| net9.0 | Uniform 16 | off | 46.31% | 6,694 → 6,453 | 76.6 → 87.9 | 0/0/0 → 0/0/0 |
| net9.0 | Uniform 16 | on | 46.31% | 6,766 → 6,525 | 82.7 → 86.8 | 0/0/0 → 0/0/0 |
| net9.0 | Mixed 16 | off | 100% | 6,622 → 6,102 | 77.1 → 76.3 | 0/0/0 → 0/0/0 |
| net9.0 | Mixed 16 | on | 100% | 6,694 → 6,174 | 73.5 → 80.0 | 0/0/0 → 0/0/0 |
| net481 | Cycle 8 | off | 0% | 10,652 → 10,667 | 104.8 → 99.7 | 0/0/0 → 0/0/0 |
| net481 | Cycle 8 | on | 0% | 10,795 → 10,807 | 103.6 → 114.1 | 0/0/0 → 0/0/0 |
| net481 | Cycle 9 | off | 100% | 11,712 → 11,172 | 101.7 → 113.8 | 8/0/0 → 8/0/0 |
| net481 | Cycle 9 | on | 100% | 11,840 → 11,314 | 104.0 → 107.9 | 8/0/0 → 8/0/0 |
| net481 | Uniform 16 | off | 46.31% | 11,165 → 10,894 | 112.6 → 104.8 | 8/0/0 → 0/0/0 |
| net481 | Uniform 16 | on | 46.31% | 11,307 → 11,030 | 106.5 → 104.7 | 8/0/0 → 8/0/0 |
| net481 | Mixed 16 | off | 100% | 10,681 → 10,169 | 105.0 → 117.5 | 0/0/0 → 0/0/0 |
| net481 | Mixed 16 | on | 100% | 10,816 → 10,311 | 108.4 → 112.1 | 0/0/0 → 0/0/0 |

Across all sixteen patterns the sequential build counts were unchanged.
Cycling through nine schemas evicted the next required plan on every
read in both FIFO versions. Caching the property metadata saved 520 bytes
per read on .NET 9 with either diagnostic setting. The eight-schema cycle retained
all plans and had unchanged allocations on .NET 9. Median times varied in
both directions. With diagnostics on, the nine-schema median on .NET 9
rose from 80.5 to 98.7 ms. These results show lower allocation on misses
without establishing a latency improvement.

All 1,024 samples across the two versions and both targets checked explicit
table removal. The final tempdb check found no remaining pilot tables.

#### Second-chance replacement

The current mapper keeps eight plans per DTO. On a hit it marks the plan
as recently used. On a miss with all slots occupied, it usually tries the
previous replacement slot again. A one-in-eight chance of moving ahead
breaks the alignment between repeated scans and the eviction order.
The scan skips marked plans and clears their flags, checking at most
eight slots under the publication lock. After clearing seven or eight
flags, the next seven replacements advance through the cache.

The four focused tests passed three additional runs on both targets.
The SQL Server 17.0.1000.7 run covered 19 workloads, both diagnostics
settings, both targets and four repetitions. All 304 samples verified
the drop of their local temporary table. The measured build counts
agreed across targets and diagnostics settings. Each row reports the
share of the 2,304 timed reads that built a plan, median bytes per read,
median milliseconds per 576 reads and total collections over four runs.

| Target | Pattern | Diagnostics | Builds | B/read | ms | GC 0/1/2 |
| --- | --- | --- | ---: | ---: | ---: | --- |
| net9.0 | Cycle 8 | off | 0% | 6,238 | 79.4 | 0/0/0 |
| net9.0 | Cycle 8 | on | 0% | 6,310 | 100.9 | 0/0/0 |
| net9.0 | Cycle 9 | off | 33.16% | 6,400 | 93.3 | 0/0/0 |
| net9.0 | Cycle 9 | on | 33.16% | 6,472 | 99.5 | 0/0/0 |
| net9.0 | Cycle 16 | off | 67.19% | 6,556 | 91.2 | 0/0/0 |
| net9.0 | Cycle 16 | on | 67.19% | 6,628 | 96.6 | 0/0/0 |
| net9.0 | Scan 24 | off | 12.5% | 6,297 | 75.0 | 0/0/0 |
| net9.0 | Scan 24 | on | 12.5% | 6,369 | 73.6 | 0/0/0 |
| net481 | Cycle 8 | off | 0% | 10,667 | 98.0 | 0/0/0 |
| net481 | Cycle 8 | on | 0% | 10,795 | 102.0 | 0/0/0 |
| net481 | Cycle 9 | off | 33.16% | 10,823 | 103.2 | 0/0/0 |
| net481 | Cycle 9 | on | 33.16% | 10,973 | 108.4 | 3/0/0 |
| net481 | Cycle 16 | off | 67.19% | 11,001 | 113.0 | 4/0/0 |
| net481 | Cycle 16 | on | 67.19% | 11,165 | 120.8 | 4/0/0 |
| net481 | Scan 24 | off | 12.5% | 10,731 | 101.3 | 0/0/0 |
| net481 | Scan 24 | on | 12.5% | 10,859 | 104.4 | 0/0/0 |

For a cycle of nine schemas the mapper built 764 plans in 2,304 timed
reads, down from 2,304 under FIFO. On .NET 9 that saved 302 bytes per
read with either diagnostics setting. The miss rate reached 55.08% at
12 schemas and 79.99% at 24. When the workload alternated between two
sets of seven, misses rose from 4.86% in a separate FIFO control to
7.64%. Timings varied across runs, so these results do not establish
a consistent end-to-end speedup.

## Diagnostic allocation probes

```powershell
dotnet test tests/NekoLib.Data.Tests/Unit -c Release -f net9.0 --filter 'FullyQualifiedName~ValueResult_AllocationsFollowDiagnosticDemand' --logger 'console;verbosity=detailed'
dotnet test tests/NekoLib.Navigation.Tests/Unit -c Release -f net9.0-windows --filter 'FullyQualifiedName~SuccessLogEmitter_AllocationsFollowMountedConsumerDemand' --logger 'console;verbosity=detailed'
```

Each measurement used 4,000 warm-up calls and 50,000 measured calls on Windows
x64 with .NET 9.0.23. The first comparison used commit `2068990` with the
probes applied and the initial demand checks in `7d56ca2`. The Data probe
used parameterized inserts in one opened
session with a synchronous fake provider. The Navigation probe isolated the
success emitter, with routing, shutdown and configured sink behavior covered
by runtime tests. GC counts are process-wide generation 0/1/2 deltas.
Elapsed time is a single sample for each probe.

| Probe and demand | Before bytes/op | After bytes/op | Before / after ms | Before / after GC |
| --- | ---: | ---: | ---: | --- |
| Data, disabled | 1,000 | 904 | 112.3 / 127.3 | 3/1/0 → 3/1/0 |
| Data, external relay with no destination | 1,032 | 976 | 91.9 / 89.6 | 3/0/0 → 3/0/0 |
| Data, active with result redacted | 1,032 | 976 | 84.6 / 101.2 | 3/0/0 → 3/0/0 |
| Data, active with result enabled | 1,032 | 1,000 | 90.5 / 73.5 | 3/0/0 → 3/0/0 |
| Navigation, disabled | 136 | 0 | 26.5 / 11.3 | 0/0/0 → 0/0/0 |
| Navigation, static lifecycle forwarding only | 136 | 0 | 14.7 / 0.8 | 0/0/0 → 0/0/0 |
| Navigation, trace consumer only | — | 0 | — / 1.0 | — → 0/0/0 |
| Navigation, active facade hub consumer | 168 | 168 | 26.9 / 21.5 | 1/1/0 → 0/0/0 |
| Navigation, after unsubscribe | 136 | 0 | 18.0 / 0.8 | 0/0/0 → 0/0/0 |

Data treats the external relay as a subscriber while it is attached, even if
it has no destination. The Navigation facade returns the mounted runtime's
hub directly. Static lifecycle forwarding and trace events do not consume
`PageLogEntry`. A configured logger still receives success entries, and the
built-in `NullLogger` leaves the success sink absent. These probes isolate
diagnostic work. Database throughput and provider-specific batch size limits
require separate workload evidence.

### Parameter binding and subscriber enumeration

The follow-up passes parameters directly to binding for statements without
logical parameters. Both diagnostic publishers iterate subscribers without
allocating an invocation-list array on .NET 9. Subscriber order and exception
isolation are preserved.

| Probe and demand | Initial demand checks bytes/op | Follow-up bytes/op |
| --- | ---: | ---: |
| Data, disabled | 904 | 688 |
| Data, external relay with no destination | 976 | 728 |
| Data, active with result redacted | 976 | 728 |
| Data, active with result enabled | 1,000 | 752 |
| Navigation, active facade hub consumer | 168 | 136 |

Navigation's disabled, forwarding-only, and trace-only emitter paths measured
zero bytes per outcome again. Both Windows unit suites and all six SQL Server
runner cases passed after the follow-up.
