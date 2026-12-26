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
        private enum LookupPath
        {
            RawSql,
            NewBuilderRaw,
            ResetBuilderRaw,
            TemplateRaw,
            NewBuilderDto,
            ResetBuilderDto,
            TemplateDto
        }

        public sealed class LookupPayload
        {
            public int Id { get; set; }
            public string? Payload { get; set; }
        }

        private const int Reads = 1024;
        private const string LookupSql = "SELECT Id, Payload FROM #BatchPilot WHERE Id = @p1";

        private static SelectTemplate<int> CompileLookup(DatabaseGateway gateway) =>
            gateway.CompileSelect<int>("#BatchPilot", q => q.Select("Id", "Payload")
                .WhereEqual("Id", id => id));

        private static async Task SelectBenchmarkAsync()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
            AppDomain.MonitoringIsEnabled = true;
#else
            using (var context = CreateContext())
            {
                var gateway = new DatabaseGateway(context);
                for (int i = 0; i < 1000; i++)
                    GC.KeepAlive(CompileLookup(gateway));
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++)
                    GC.KeepAlive(CompileLookup(gateway));
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Console.Error.WriteLine($"SELECT compilation B/compile = {bytes / 10000.0:F1}");
            }
#endif
            var cases = (from LookupPath path in Enum.GetValues(typeof(LookupPath))
                         from diagnostics in new[] { false, true }
                         select (path, diagnostics)).ToArray();

            Console.WriteLine("Runtime,Server,Path,Diagnostics,Repeat,Reads,WallMs,AllocatedBytes," +
                "BytesPerRead,Gen0,Gen1,Gen2,Dispatches,Successes,KeySum,TempTableDropped");
            for (int repeat = 0; repeat < 6; repeat++)
            {
                for (int i = 0; i < cases.Length; i++)
                {
                    var (path, diagnostics) = cases[(i + repeat) % cases.Length];
                    string sample = await MeasureLookupsAsync(path, diagnostics, repeat + 1);
                    Console.WriteLine(sample + ",True");
                }
            }
        }

        private static async Task<string> MeasureLookupsAsync(LookupPath path, bool diagnostics, int repeat)
        {
            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            using DbSession session = await gateway.OpenSessionAsync();
            await ExecuteScalarAsync(session, CreateTable);
            try
            {
                await ExecuteScalarAsync(session, @"
                    WITH keys AS (
                        SELECT 1 AS id
                        UNION ALL SELECT id + 1 FROM keys WHERE id < 256
                    )
                    INSERT INTO #BatchPilot (Id, Payload)
                    SELECT id, N'O''Neil' FROM keys OPTION (MAXRECURSION 256);");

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
                var template = path == LookupPath.TemplateRaw || path == LookupPath.TemplateDto
                    ? CompileLookup(gateway) : null;
                var reset = path == LookupPath.ResetBuilderRaw || path == LookupPath.ResetBuilderDto
                    ? new QueryBuilder() : null;
                await LookupRowsAsync(gateway, session, path, template, reset, 128);
                dispatches = successes = 0;

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long allocationStart = AllocatedBytes();
                long start = Stopwatch.GetTimestamp();
                int sum = await LookupRowsAsync(gateway, session, path, template, reset, Reads);
                double elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                long bytes = AllocatedBytes() - allocationStart;
                g0 = GC.CollectionCount(0) - g0;
                g1 = GC.CollectionCount(1) - g1;
                g2 = GC.CollectionCount(2) - g2;

                Require(sum == 131584 && await CountRowsAsync(session) == 256, "Unexpected lookup results.");
                Require(dispatches == (diagnostics ? Reads : 0) && successes == dispatches &&
                    !exposed && context.GetObserverFailures().Count == 0, "Unexpected lookup diagnostics.");

                return $"{Environment.Version},{session.Connection.ServerVersion},{path},{diagnostics},{repeat}," +
                    $"{Reads},{elapsed:F3},{bytes},{(double)bytes / Reads:F2},{g0},{g1},{g2},{dispatches},{successes},{sum}";
            }
            finally
            {
                await DropTableAsync(session);
            }
        }

        private static async Task<int> LookupRowsAsync(
            DatabaseGateway gateway, DbSession session, LookupPath path,
            SelectTemplate<int>? template, QueryBuilder? reset, int count)
        {
            int sum = 0;
            for (int i = 0; i < count; i++)
            {
                int id = i % 256 + 1;
                QueryBuilder? builder = template == null && path != LookupPath.RawSql
                    ? (reset ?? new QueryBuilder()).Select("Id", "Payload").From("#BatchPilot")
                        .Where("Id", QueryOperator.Equal, id)
                    : null;
                if (path == LookupPath.NewBuilderDto || path == LookupPath.ResetBuilderDto ||
                    path == LookupPath.TemplateDto)
                {
                    var rows = template == null
                        ? await gateway.GetDto<LookupPayload>(builder!, session)
                        : await template.GetDto<LookupPayload>(id, session);
                    Require(rows.Count == 1 && rows[0].Id == id && rows[0].Payload == "O'Neil",
                        "Unexpected DTO or stale parameters.");
                    sum += rows[0].Id;
                }
                else
                {
                    var rows = path == LookupPath.RawSql
                        ? await gateway.GetRaw(LookupSql, new Dictionary<string, object?> { ["@p1"] = id }, session)
                        : template == null
                            ? await gateway.GetRaw(builder!, session)
                            : await template.GetRaw(id, session);
                    Require(rows.Count == 1 && rows[0]["Payload"].Value == "O'Neil", "Unexpected raw row.");
                    int actual = rows[0]["Id"].As<int>();
                    Require(actual == id, "Unexpected raw key or stale parameters.");
                    sum += actual;
                }
            }
            return sum;
        }
    }
}
