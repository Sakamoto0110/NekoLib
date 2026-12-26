# Synthetic Data queue qualification

**Kind:** guide

**Lifecycle:** current

**Subject:** Synthetic cross-provider queue comparison and source provenance

This Windows x64 lab replays a queue drain with generated IDs and a fixed
synthetic item kind. Every write binds parameters through NekoLib.Data. Each
chunk uses a caller-owned transaction on one open session. The baseline issues
individual inserts. A candidate snapshot exercises individual inserts and the
batch API with the same transaction boundaries. SQLite exercises the portable
batch path in memory and in a fresh on-disk database. SQL Server exercises the
portable path and native preference against a connection-local temporary
table in `tempdb`. The SQL Server run uses a local default instance with Windows
integrated authentication.

## Run

Use a .NET SDK with the .NET Framework 4.8.1 targeting pack and .NET 9 support,
and install the corresponding runtimes. Run from the repository root.

```powershell
$lab = 'runtime_tests/Data/QueueQualification'
$candidate = '053c713cecc3506d9fabe988dff864fe688e9a1b'
& "$lab/Measure-Queue.ps1" -CandidateCommit $candidate -Rows 12000 -BatchSize 64 -Repeats 3
& "$lab/Measure-Queue.ps1" -CandidateCommit $candidate -Storage SqlServerTempDb -Rows 6000 -BatchSize 64 -Repeats 3
```

Omit `-CandidateCommit` for a baseline-only run. The script takes full commit
IDs, uses Git archives to copy the exact Data source into separate ignored
snapshots, copies the harness into each snapshot, and builds using locked NuGet
dependencies. The script writes
one CSV per commit role, target, and storage mode, plus a provenance manifest
under `.local/queue-qualification/`. On normal cleanup SQLite files and
sidecars are removed and session-owned SQL Server tables disappear when
their connections close. Build and measurement outputs remain local.

## Measurement

Each path and observation configuration gets its own fresh session and table.
The harness warms one batch, clears the table, and measures the sustained
drain with row input construction, parameter binding, all inserts, and commits.
It verifies affected and committed row counts, the sum of unique row IDs,
and round-trip of the parameterized item kind after measurement.

- **Disabled** installs no subscribers.
- **Forwarding** installs internal dispatch and success forwarders with empty
  destinations. Data sees these forwarders as subscribers at both source commits.
- **Active** installs the same forwarders and two in-process consumers. The
  consumers count events and verify default redaction in memory. Active
  dispatch and success counts verify the
  difference between one provider command per row and one native batch per
  chunk.

The CSV reports elapsed wall time, allocated bytes per inserted row, and
generation 0, 1, and 2 collection deltas. .NET 9 uses the precise process-wide
managed allocation counter. .NET Framework uses the application-domain
allocation monitor. Interpret allocations within a target and compare
collection counts separately. The allocation counters exclude native provider
memory, and the wall time includes synchronous subscriber work. Setup, warmup,
invariant reads, and output are outside the timed section.

These measurements are synthetic queue-drain evidence. They cover one
transaction shape and the named provider and storage configurations.

## Verified 2026-12-26 UTC

The Release comparison ran on Windows 11 x64 with harness commit `210e256`,
baseline `a4472d2`, and complete Data candidate `053c713`. Both targets built
cleanly. All 180 samples passed the committed-row, key-sum, parameter and
diagnostic checks. Each sample used a batch size of 64. SQLite 3.41.2
(Microsoft.Data.Sqlite 8.0.11) drained 12,000 rows in both memory and file
modes. SQL Server 17.00.1000 (Microsoft.Data.SqlClient 6.1.6) drained 6,000
rows per sample in a connection-local table in `tempdb`.

The table compares individual writes and each batch route on `053c713`.
Each cell shows the three-run medians for wall milliseconds, managed bytes
per row, and Gen0/Gen1/Gen2 collections, in that order.

| Target | Storage | Batch route | Disabled | Forwarding | Active |
| --- | --- | --- | --- | --- | --- |
| `net481` | SQLite memory | Portable | 146.4 → 153.6 / 1934.7 → 2001.6 / 4/0/0 → 4/0/0 | 175.2 → 136.3 / 2071.2 → 2138.1 / 4/0/0 → 4/0/0 | 172.8 → 148.8 / 2071.2 → 2138.1 / 4/0/0 → 4/0/0 |
| `net481` | SQLite file | Portable | 1922.2 → 1909.3 / 1934.7 → 2001.7 / 4/0/0 → 4/0/0 | 1972.1 → 1981.1 / 2071.2 → 2138.2 / 4/0/0 → 4/0/0 | 2000.8 → 1941.5 / 2071.2 → 2138.1 / 4/0/0 → 4/1/0 |
| `net481` | SQL Server tempdb | Portable | 1556.9 → 1464.7 / 6480.0 → 6556.4 / 6/0/0 → 6/0/0 | 1845.7 → 1884.7 / 6612.4 → 6692.9 / 6/0/0 → 6/0/0 | 1122.3 → 2032.8 / 6612.4 → 6694.4 / 6/0/0 → 6/0/0 |
| `net481` | SQL Server tempdb | Native preference, portable fallback | 1556.9 → 1436.6 / 6480.0 → 6556.5 / 6/0/0 → 6/0/0 | 1845.7 → 1260.7 / 6612.4 → 6688.9 / 6/0/0 → 6/0/0 | 1122.3 → 1825.3 / 6612.4 → 6699.8 / 6/0/0 → 7/0/0 |
| `net9.0` | SQLite memory | Portable | 97.7 → 92.8 / 1638.0 → 1704.7 / 1/0/0 → 2/0/0 | 172.1 → 103.3 / 1823.5 → 1841.7 / 2/0/0 → 1/0/0 | 187.7 → 100.1 / 1808.8 → 1840.6 / 1/0/0 → 1/0/0 |
| `net9.0` | SQLite file | Portable | 2111.5 → 1887.9 / 1638.0 → 1704.6 / 1/0/0 → 1/0/0 | 1902.1 → 1872.8 / 1774.0 → 1840.6 / 1/0/0 → 1/0/0 | 2097.0 → 1934.9 / 1774.0 → 1840.6 / 1/0/0 → 1/0/0 |
| `net9.0` | SQL Server tempdb | Portable | 3037.1 → 1932.5 / 4178.0 → 4247.8 / 1/0/0 → 2/0/0 | 1122.2 → 1223.7 / 4314.1 → 4383.7 / 2/0/0 → 1/0/0 | 2564.0 → 2059.0 / 4314.3 → 4383.8 / 1/0/0 → 2/0/0 |
| `net9.0` | SQL Server tempdb | Native | 3037.1 → 330.6 / 4178.0 → 1817.9 / 1/0/0 → 1/0/0 | 1122.2 → 211.7 / 4314.1 → 1820.3 / 2/0/0 → 0/0/0 | 2564.0 → 174.9 / 4314.3 → 1820.4 / 1/0/0 → 1/0/0 |

With active consumers, SQL Server on `net9.0` reported 94 native dispatches
and successes for 6,000 rows. The portable paths reported one dispatch and
success per row. Native SQL Server execution lowered median wall time and
allocation in all three measured modes. Portable execution used more managed
bytes per row in every paired comparison, with wall-time results varying
by case.

For the individual SQLite memory path on `net9.0`, disabled allocation fell
from 1,783.5 to 1,638.0 bytes per row from baseline to candidate. The candidate
still allocated 1,823.5 bytes per row with an empty forwarding destination.
Data sees the relay subscriptions and constructs the diagnostic events.

The local SQL Server evidence is in run `05f1d3d620794b5d97b462259bc8afa1`.
The SQLite evidence is in run `0b62ff5b78ac4cc9aedd006abfeaafd1`. Both retain
per-sample CSVs, exact source commits, and harness hashes. Earlier local runs
against batch-only candidate `2068990` have separate provenance. The table
uses only the two complete runs against `053c713`.
