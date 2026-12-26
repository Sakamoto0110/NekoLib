using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;

namespace NekoLib.Data.BatchPilot
{
    internal static partial class Program
    {
        private const int BatchSize = 64;
        private const int Rows = 8192;
        private const string Text = "O'Neil / synthetic queue item";

        private enum Input { Raw, QueryBuilder, Template }

        private static InsertTemplate<int> CompileRows(DatabaseGateway gateway) =>
            gateway.CompileInsert<int>("#BatchPilot", map =>
                map.Value("Id", id => id).Value("Payload", _ => Payload()));

#if NET9_0_OR_GREATER
        private static void MeasureCompilation()
        {
            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            for (int i = 0; i < 1000; i++)
                GC.KeepAlive(CompileRows(gateway));
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
                GC.KeepAlive(CompileRows(gateway));
            long total = GC.GetAllocatedBytesForCurrentThread() - start;
            Console.Error.WriteLine($"Template compilation B/compile = {total / 10000.0:F1}");
        }
#endif

        private static async Task BenchmarkAsync()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
            AppDomain.MonitoringIsEnabled = true;
            var paths = new[] { ExecutionPath.Baseline, ExecutionPath.Portable };
#else
            MeasureCompilation();
            var paths = new[] { ExecutionPath.Baseline, ExecutionPath.Portable, ExecutionPath.RequireNative };
#endif
            var cases = (from path in paths
                         from input in new[] { Input.Raw, Input.QueryBuilder, Input.Template }
                         where path != ExecutionPath.Baseline || input != Input.Template
                         from diagnostics in new[] { false, true }
                         select (path, input, diagnostics)).ToArray();

            Console.WriteLine("Runtime,Server,Input,Path,Diagnostics,Repeat,Rows,BatchSize,WallMs," +
                "AllocatedBytes,BytesPerWrite,Gen0,Gen1,Gen2,Dispatches,Successes,Committed,IdSum,TempTableDropped");
            for (int repeat = 0; repeat < 6; repeat++)
            {
                // Rotate case order, with a fresh connection and table for every sample.
                for (int index = 0; index < cases.Length; index++)
                {
                    var (path, input, diagnostics) = cases[(index + repeat) % cases.Length];
                    string sample = await MeasureAsync(path, input, diagnostics, repeat + 1);
                    Console.WriteLine(sample + ",True");
                }
            }
        }

        private static async Task<string> MeasureAsync(
            ExecutionPath path, Input input, bool diagnostics, int repeat)
        {
            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            using DbSession session = await gateway.OpenSessionAsync();
            await ExecuteScalarAsync(session, CreateTable);
            try
            {
                int dispatches = 0, successes = 0;
                bool exposed = false;
                if (diagnostics)
                {
                    context.OnSqlDispatch += args =>
                    {
                        dispatches++;
                        exposed |= args.RawSqlQuery != "[SQL redacted]";
                    };
                    context.OnSuccess += args =>
                    {
                        successes++;
                        exposed |= args.RawSqlQuery != "[SQL redacted]" || args.Result != null;
                    };
                }

                var template = input == Input.Template ? CompileRows(gateway) : null;
                await WriteRowsAsync(gateway, session, path, input, template, 8 * BatchSize);
                await ExecuteScalarAsync(session, "TRUNCATE TABLE #BatchPilot");
                dispatches = successes = 0;

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                long startBytes = AllocatedBytes();
                long startTime = Stopwatch.GetTimestamp();
                await WriteRowsAsync(gateway, session, path, input, template, Rows);
                double elapsed = (Stopwatch.GetTimestamp() - startTime) * 1000.0 / Stopwatch.Frequency;
                long bytes = AllocatedBytes() - startBytes;
                gen0 = GC.CollectionCount(0) - gen0;
                gen1 = GC.CollectionCount(1) - gen1;
                gen2 = GC.CollectionCount(2) - gen2;

                int count = await CountRowsAsync(session, " WHERE Payload = N'O''Neil / synthetic queue item'");
                long sum = (long)(await ExecuteScalarAsync(session, "SELECT SUM(CAST(Id AS bigint)) FROM #BatchPilot"))!;
                Require(count == Rows && sum == Rows * (Rows + 1L) / 2, "Committed payloads or keys differ.");
                int operations = path == ExecutionPath.RequireNative ? Rows / BatchSize : Rows;
                int expected = diagnostics ? operations : 0;
                Require(dispatches == expected && successes == expected && !exposed &&
                    context.GetObserverFailures().Count == 0, "Unexpected diagnostics, redaction or subscriber failure.");

                return $"{Environment.Version},{session.Connection.ServerVersion},{input},{path},{diagnostics}," +
                    $"{repeat},{Rows},{BatchSize},{elapsed:F3},{bytes},{(double)bytes / Rows:F2}," +
                    $"{gen0},{gen1},{gen2},{dispatches},{successes},{count},{sum}";
            }
            finally
            {
                await DropTableAsync(session);
            }
        }

        private static long AllocatedBytes()
        {
#if NETFRAMEWORK
            return AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
#else
            return GC.GetTotalAllocatedBytes(precise: true);
#endif
        }

        private static async Task WriteRowsAsync(
            DatabaseGateway gateway, DbSession session, ExecutionPath path, Input input, InsertTemplate<int>? template, int rows)
        {
            for (int first = 1; first <= rows; first += BatchSize)
            {
                session.BeginTransaction();
                try
                {
                    int written = await WriteChunkAsync(gateway, session, path, input, template, first);
                    Require(written == BatchSize, "Unexpected affected-row count.");
                    session.Commit();
                }
                catch
                {
                    session.Rollback();
                    throw;
                }
            }
        }

        private static async Task<int> WriteChunkAsync(
            DatabaseGateway gateway, DbSession session, ExecutionPath path, Input input, InsertTemplate<int>? template, int first)
        {
            if (path == ExecutionPath.Baseline)
            {
                int affected = 0;
                for (int id = first; id < first + BatchSize; id++)
                {
                    affected += input == Input.QueryBuilder
                        ? await gateway.Insert(BuildRow(id), session)
                        : await gateway.Insert(Insert, RowParameters(id), session);
                }
                return affected;
            }

            if (input == Input.Template)
            {
                var ids = new int[BatchSize];
                for (int i = 0; i < ids.Length; i++)
                    ids[i] = first + i;
                return await gateway.ExecuteBatchAsync(template!, ids, GetBatchMode(path), session);
            }

            if (input == Input.QueryBuilder)
            {
                var writes = new QueryBuilder[BatchSize];
                for (int i = 0; i < writes.Length; i++)
                    writes[i] = BuildRow(first + i);
                return await gateway.ExecuteBatchAsync(writes, GetBatchMode(path), session);
            }

            var statements = new DbBatchStatement[BatchSize];
            for (int i = 0; i < statements.Length; i++)
                statements[i] = new DbBatchStatement(Insert, RowParameters(first + i));
            return await gateway.ExecuteBatchAsync(statements, GetBatchMode(path), session);
        }

        private static QueryBuilder BuildRow(int id) =>
            new QueryBuilder().InsertInto("#BatchPilot").Value("Id", id).Value("Payload", Payload());

        private static Dictionary<string, object?> RowParameters(int id) =>
            new Dictionary<string, object?> { ["@id"] = id, ["@payload"] = Payload() };

        private static DbParameterSpec Payload() => new DbParameterSpec(Text) { DbType = DbType.String, Size = 64 };
    }
}
