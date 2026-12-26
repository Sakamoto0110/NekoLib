using System;
using System.Collections.Generic;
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
        private const string Seed = "seed";
        private const string Replacement = "O'Neil / updated";
        private const string Match = " WHERE Id = @id AND Payload = @old";
        private const string UpdateSql = "UPDATE #BatchPilot SET Payload = @value" + Match;
        private const string DeleteSql = "DELETE FROM #BatchPilot" + Match;

        private static async Task FilteredBenchmarkAsync()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
            AppDomain.MonitoringIsEnabled = true;
            const DbBatchMode mode = DbBatchMode.Portable;
#else
            const DbBatchMode mode = DbBatchMode.RequireNative;
#endif
            var cases = (from update in new[] { true, false }
                         from input in new[] { Input.Raw, Input.QueryBuilder, Input.Template }
                         from diagnostics in new[] { false, true }
                         select (update, input, diagnostics)).ToArray();
            Console.WriteLine("Runtime,Server,Operation,Input,Path,Diagnostics,Repeat,Rows,BatchSize,WallMs," +
                "AllocatedBytes,BytesPerWrite,Gen0,Gen1,Gen2,Dispatches,Successes,Matched,ControlRows,TempTableDropped");
            for (int repeat = 0; repeat < 6; repeat++)
            {
                for (int index = 0; index < cases.Length; index++)
                {
                    var (update, input, diagnostics) = cases[(index + repeat) % cases.Length];
                    string sample = await MeasureFilteredAsync(update, input, mode, diagnostics, repeat + 1);
                    Console.WriteLine(sample + ",True");
                }
            }
        }

        private static async Task SeedAsync(DbSession session, int count)
        {
            // ID zero has the same old payload as all test rows and must remain untouched.
            await ExecuteScalarAsync(session, $@"
                TRUNCATE TABLE #BatchPilot;
                WITH d(n) AS (SELECT n FROM (VALUES (0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) AS x(n))
                INSERT INTO #BatchPilot (Id, Payload)
                SELECT TOP ({count + 1}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1, N'seed'
                FROM d AS a CROSS JOIN d AS b CROSS JOIN d AS c CROSS JOIN d AS e;");
            Require(await CountRowsAsync(session) == count + 1, "Incomplete seed.");
        }

        private static async Task<string> MeasureFilteredAsync(
            bool update, Input input, DbBatchMode mode, bool diagnostics, int repeat)
        {
            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            using var session = await gateway.OpenSessionAsync();
            await ExecuteScalarAsync(session, CreateTable);
            try
            {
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
                WriteTemplate<int>? template = null;
                if (input == Input.Template)
                {
                    template = update
                        ? gateway.CompileUpdate<int>("#BatchPilot", m => m.Set("Payload", _ => Replacement)
                            .WhereEqual("Id", id => id).WhereEqual("Payload", _ => Seed))
                        : gateway.CompileDelete<int>("#BatchPilot", m => m
                            .WhereEqual("Id", id => id).WhereEqual("Payload", _ => Seed));
                }

                await SeedAsync(session, BatchSize * 8);
                await FilterRowsAsync(gateway, session, update, input, mode, template, BatchSize * 8);
                await SeedAsync(session, Rows);
                dispatches = successes = 0;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                long startBytes = AllocatedBytes();
                long start = Stopwatch.GetTimestamp();
                await FilterRowsAsync(gateway, session, update, input, mode, template, Rows);
                double elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                long bytes = AllocatedBytes() - startBytes;
                gen0 = GC.CollectionCount(0) - gen0;
                gen1 = GC.CollectionCount(1) - gen1;
                gen2 = GC.CollectionCount(2) - gen2;

                int controls = await CountRowsAsync(session, " WHERE Id = 0 AND Payload = N'seed'");
                int matched = update
                    ? await CountRowsAsync(session, " WHERE Id > 0 AND Payload = N'O''Neil / updated'")
                    : Rows + 1 - await CountRowsAsync(session);
                Require(matched == Rows && controls == 1, "The modified rows or the control row differ.");
                int events = mode == DbBatchMode.RequireNative ? Rows / BatchSize : Rows;
                Require(dispatches == (diagnostics ? events : 0) && successes == dispatches &&
                    !exposed && context.GetObserverFailures().Count == 0, "Unexpected diagnostics.");
                string operation = update ? "UPDATE" : "DELETE";
                return $"{Environment.Version},{session.Connection.ServerVersion},{operation},{input},{mode}," +
                    $"{diagnostics},{repeat},{Rows},{BatchSize},{elapsed:F3},{bytes},{(double)bytes / Rows:F2}," +
                    $"{gen0},{gen1},{gen2},{dispatches},{successes},{matched},{controls}";
            }
            finally
            {
                await DropTableAsync(session);
            }
        }

        private static async Task FilterRowsAsync(
            DatabaseGateway gateway, DbSession session, bool update, Input input,
            DbBatchMode mode, WriteTemplate<int>? template, int count)
        {
            for (int first = 1; first <= count; first += BatchSize)
            {
                session.BeginTransaction();
                try
                {
                    int affected;
                    if (input == Input.Template)
                    {
                        var keys = new int[BatchSize];
                        for (int i = 0; i < BatchSize; i++)
                            keys[i] = first + i;
                        affected = await gateway.ExecuteBatchAsync(template!, keys, mode, session);
                    }
                    else if (input == Input.QueryBuilder)
                    {
                        var writes = new QueryBuilder[BatchSize];
                        for (int i = 0; i < BatchSize; i++)
                        {
                            var builder = update
                                ? new QueryBuilder().Update("#BatchPilot").Set("Payload", Replacement)
                                : new QueryBuilder().DeleteFrom("#BatchPilot");
                            writes[i] = builder.Where("Id", QueryOperator.Equal, first + i)
                                .Where("Payload", QueryOperator.Equal, Seed);
                        }
                        affected = await gateway.ExecuteBatchAsync(writes, mode, session);
                    }
                    else
                    {
                        var writes = new DbBatchStatement[BatchSize];
                        for (int i = 0; i < BatchSize; i++)
                        {
                            var values = new Dictionary<string, object?> { ["@id"] = first + i, ["@old"] = Seed };
                            if (update)
                                values.Add("@value", Replacement);
                            writes[i] = new DbBatchStatement(update ? UpdateSql : DeleteSql, values);
                        }
                        affected = await gateway.ExecuteBatchAsync(writes, mode, session);
                    }
                    Require(affected == BatchSize, "A predicate failed to match.");
                    session.Commit();
                }
                catch
                {
                    session.Rollback();
                    throw;
                }
            }
        }
    }
}
