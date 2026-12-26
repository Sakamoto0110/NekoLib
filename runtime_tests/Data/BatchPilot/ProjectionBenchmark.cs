using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;

namespace NekoLib.Data.BatchPilot
{
    internal static partial class Program
    {
        public class ProjectedItem
        {
            public int Id { get; set; }
            public string? Payload { get; set; }
            public int LeftValue { get; set; }
            public int RightValue { get; set; }
        }

        public sealed class OtherItem : ProjectedItem { }

        // Test-only observation of actual publication counts. Every plan construction
        // increments it exactly once. No reflection runs inside the timed loop.
        private static (int Capacity, int Cursor) ProjectionState(bool other = false, int resetSeed = 0)
        {
            var type = typeof(DatabaseGateway).Assembly.GetType(
                "NekoLib.Data.Mapping.ReaderDtoMapper+PlanCache`1", throwOnError: true)!
                .MakeGenericType(other ? typeof(OtherItem) : typeof(ProjectedItem));
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var entries = (Array)type.GetField("Plans", flags)!.GetValue(null)!;
            // Only the single-threaded benchmark owns these two DTO caches. Priming
            // with eight new shapes no longer guarantees a cold cache for every policy.
            if (resetSeed != 0)
            {
                Array.Clear(entries, 0, entries.Length);
                type.GetField("_next", flags)!.SetValue(null, -1);
                type.GetField("_hand", flags)?.SetValue(null, 0);
                type.GetField("_refresh", flags)?.SetValue(null, 0);
                type.GetField("_state", flags)?.SetValue(null, unchecked(0x85ebca6bu * (uint)resetSeed));
            }
            var cursor = (int)type.GetField("_next", flags)!.GetValue(null)!;
            return (entries.Length, cursor);
        }

        private static async Task ProjectionBenchmarkAsync()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
            AppDomain.MonitoringIsEnabled = true;
#endif
            var workloads = new (string Pattern, int Count)[]
            {
                ("Cycle", 1), ("Cycle", 4), ("Cycle", 7), ("Cycle", 8), ("Cycle", 9),
                ("Cycle", 12), ("Cycle", 16), ("Cycle", 17), ("Cycle", 24),
                ("Uniform", 9), ("Uniform", 16), ("Skew", 16), ("Groups", 16),
                ("Mixed", 16), ("Stable", 16), ("Split", 16),
                ("Shift", 14), ("Shift", 16), ("Scan", 24)
            };
            var cases = (from workload in workloads
                         from diagnostics in new[] { false, true }
                         select (workload, diagnostics)).ToArray();
            Console.WriteLine("Runtime,Server,Capacity,Pattern,Projections,Diagnostics,Repeat,Reads,PlanBuilds," +
                "WarmupBuilds,WallMs,AllocatedBytes,BytesPerRead,Gen0,Gen1,Gen2,Dispatches,Successes,KeySum,TempTableDropped");
            for (int repeat = 1; repeat <= 4; repeat++)
            {
                for (int i = 0; i < cases.Length; i++)
                {
                    var (workload, diagnostics) = cases[(i + repeat * 7) % cases.Length];
                    var result = await MeasureProjectionAsync(
                        workload.Pattern, workload.Count, diagnostics, repeat);
                    Console.WriteLine(result + ",True");
                }
            }
        }

        private static string[] ProjectionColumns(string pattern, int index)
        {
            if (pattern == "Stable")
            {
                // Different SQL and returned IDs, identical names, CLR types and order.
                return new[] { "Id + " + index + " AS Id", "Payload", "LeftValue", "RightValue" };
            }
            if (pattern == "Mixed")
            {
                // Eight column subsets, each with either Int32 or Int64 source IDs.
                var subset = new List<string>
                {
                    index < 8 ? "Id" : "CAST(Id AS bigint) AS Id"
                };
                if ((index & 1) != 0) subset.Add("Payload");
                if ((index & 2) != 0) subset.Add("LeftValue");
                if ((index & 4) != 0) subset.Add("RightValue");
                return subset.ToArray();
            }
            var options = new List<string> { "Id", "Payload", "LeftValue", "RightValue" };
            var columns = new string[4];
            for (int i = 0; i < columns.Length; i++)
            {
                int pick = index % options.Count;
                index /= options.Count;
                columns[i] = options[pick];
                options.RemoveAt(pick);
            }
            return columns;
        }

        private static int[] ProjectionSequence(string pattern, int count, int repeat, int length)
        {
            // Fixed sequence on both target frameworks, with different seeds per repetition.
            uint state = (uint)(repeat * 7919 + 19);
            int Next(int max)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                return (int)((state >> 8) % max);
            }
            var sequence = new int[length];
            for (int i = 0; i < length; i++)
            {
                sequence[i] = pattern switch
                {
                    "Shift" => (i / 128 % 2) * (count / 2) + i % (count / 2),
                    "Scan" => i % 8 == 7 ? 7 + (i / 8) % (count - 7) : i % 8,
                    "Uniform" => Next(count),
                    "Groups" => (i / 12) % count,
                    "Skew" => Next(10) < 9 ? Next(2) : 2 + Next(count - 2),
                    _ => i % count
                };
            }
            return sequence;
        }

        private static async Task<string> MeasureProjectionAsync(
            string pattern, int count, bool diagnostics, int repeat)
        {
            const int warmup = 192, reads = 576;
            int capacity = ProjectionState(resetSeed: repeat).Capacity;
            if (pattern == "Split") ProjectionState(other: true, resetSeed: repeat);
            bool split = pattern == "Split";
            int Cursor() => ProjectionState().Cursor + (split ? ProjectionState(true).Cursor : 0);
            int[] sequence = ProjectionSequence(pattern, count, repeat, warmup + reads);
            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            using var session = await gateway.OpenSessionAsync();
            await ExecuteScalarAsync(session, @"CREATE TABLE #BatchPilot
                (Id int PRIMARY KEY, Payload nvarchar(64) NOT NULL, LeftValue int NOT NULL, RightValue int NOT NULL)");
            try
            {
                await ExecuteScalarAsync(session, @"
                    WITH keys AS (
                        SELECT 1 AS id
                        UNION ALL SELECT id + 1 FROM keys WHERE id < 32
                    )
                    INSERT INTO #BatchPilot (Id, Payload, LeftValue, RightValue)
                    SELECT id, N'O''Neil', 1000 + id, -id FROM keys;");
                var queries = new SelectTemplate<int>[count];
                for (int i = 0; i < count; i++)
                {
                    string[] columns = ProjectionColumns(pattern, i);
                    queries[i] = gateway.CompileSelect<int>("#BatchPilot", b => b.Select(columns)
                        .WhereEqual("Id", x => x));
                }

                int dispatches = 0, successes = 0;
                bool exposed = false;
                if (diagnostics)
                {
                    context.OnSqlDispatch += e =>
                    {
                        dispatches++;
                        exposed |= e.RawSqlQuery != "[SQL redacted]";
                    };
                    context.OnSuccess += e =>
                    {
                        successes++;
                        exposed |= e.RawSqlQuery != "[SQL redacted]" || e.Result != null;
                    };
                }

                async Task<int> ReadAsync(int start, int length)
                {
                    int sum = 0;
                    for (int i = start; i < start + length; i++)
                    {
                        int shape = sequence[i];
                        int id = i % 32 + 1;
                        IReadOnlyList<ProjectedItem> rows = split && shape >= 8
                            ? await queries[shape].GetDto<OtherItem>(id, session)
                            : await queries[shape].GetDto<ProjectedItem>(id, session);
                        Require(rows.Count == 1, "Row missing.");
                        var row = rows[0];
                        int mask = pattern == "Mixed" ? shape : 7;
                        Require(row.Id == (pattern == "Stable" ? id + shape : id) &&
                            row.Payload == ((mask & 1) != 0 ? "O'Neil" : null) &&
                            row.LeftValue == ((mask & 2) != 0 ? id + 1000 : 0) &&
                            row.RightValue == ((mask & 4) != 0 ? -id : 0), "Stale or incorrect DTO binding.");
                        sum += row.Id - (pattern == "Stable" ? shape : 0);
                    }
                    return sum;
                }

                int initial = Cursor();
                await ReadAsync(0, warmup);
                int cursor = Cursor();
                dispatches = successes = 0;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long before = AllocatedBytes();
                long start = Stopwatch.GetTimestamp();
                int sum = await ReadAsync(warmup, reads);
                double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                long bytes = AllocatedBytes() - before;
                g0 = GC.CollectionCount(0) - g0;
                g1 = GC.CollectionCount(1) - g1;
                g2 = GC.CollectionCount(2) - g2;
                int builds = Cursor() - cursor;
                Require(sum == 9504 && await CountRowsAsync(session) == 32, "Unexpected projection totals.");
                int shapes = pattern == "Stable" ? 1 : count;
                int warmBuilds = cursor - initial;
                Require(capacity == 8 && warmBuilds >= 1 && warmBuilds <= warmup && builds >= 0 && builds <= reads,
                    "Invalid plan capacity or publication count.");
                if (shapes <= capacity || split)
                    Require(warmBuilds == shapes && builds == 0, "An in-capacity plan was rebuilt.");
                else if (pattern == "Cycle" || pattern == "Mixed")
                    Require(builds > 0 && builds < reads, "Cyclic projections have no plan reuse.");
                Require(dispatches == (diagnostics ? reads : 0) && successes == dispatches &&
                    !exposed && context.GetObserverFailures().Count == 0, "Unexpected projection diagnostics.");
                return $"{Environment.Version},{session.Connection.ServerVersion},{capacity},{pattern},{count}," +
                    $"{diagnostics},{repeat},{reads},{builds},{cursor-initial},{ms:F3},{bytes}," +
                    $"{(double)bytes / reads:F2},{g0},{g1},{g2},{dispatches},{successes},{sum}";
            }
            finally
            {
                await DropTableAsync(session);
            }
        }
    }
}
