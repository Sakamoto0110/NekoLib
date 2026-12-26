using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;

namespace NekoLib.Data.BatchPilot
{
    internal static partial class Program
    {
        private static async Task MultiReadBenchmarkAsync()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
#if NETFRAMEWORK
            AppDomain.MonitoringIsEnabled = true;
#endif
            Console.WriteLine("Runtime,Server,Path,Diagnostics,Repeat,Reads,RowsPerRead,Rows,WallMs,AllocatedBytes," +
                "BytesPerRead,BytesPerRow,Gen0,Gen1,Gen2,Dispatches,Successes,KeySum,TempTableDropped");
            for (int repeat = 1; repeat <= 6; repeat++)
            {
                // Alternate which diagnostics case runs first.
                for (int index = 0; index < 2; index++)
                {
                    bool diagnostics = (repeat + index) % 2 == 0;
                    string sample = await MeasureMultiReadAsync(diagnostics, repeat);
                    Console.WriteLine(sample + ",True");
                }
            }
        }

        private static async Task<string> MeasureMultiReadAsync(bool diagnostics, int repeat)
        {
            const int reads = 128, rowsPerRead = 128, totalRows = reads * rowsPerRead;
            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            using var session = await gateway.OpenSessionAsync();
            await ExecuteScalarAsync(session, CreateTable);
            try
            {
                await ExecuteScalarAsync(session, @"
                    WITH keys AS (
                        SELECT 1 AS id
                        UNION ALL SELECT id + 1 FROM keys WHERE id < 128
                    )
                    INSERT INTO #BatchPilot (Id, Payload)
                    SELECT id, N'Row-' + CONVERT(nvarchar(3), id) FROM keys OPTION (MAXRECURSION 128);");

                var expected = new string[rowsPerRead];
                for (int i = 0; i < expected.Length; i++)
                    expected[i] = "Row-" + (i + 1).ToString(CultureInfo.InvariantCulture);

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

                var template = gateway.CompileSelect<int>("#BatchPilot",
                    q => q.Select("Id", "Payload").OrderBy("Id").Top(rowsPerRead));
                async Task<int> ReadAsync(int count)
                {
                    int sum = 0;
                    for (int query = 0; query < count; query++)
                    {
                        var rows = await template.GetDto<LookupPayload>(0, session);
                        Require(rows.Count == rowsPerRead, "Unexpected DTO row count.");
                        for (int i = 0; i < rows.Count; i++)
                        {
                            var row = rows[i];
                            Require(row.Id == i + 1 && row.Payload == expected[i], "Unexpected DTO order or payload.");
                            sum += row.Id;
                        }
                    }
                    return sum;
                }

                await ReadAsync(16);
                dispatches = successes = 0;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long before = AllocatedBytes();
                long start = Stopwatch.GetTimestamp();
                int keySum = await ReadAsync(reads);
                double elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                long bytes = AllocatedBytes() - before;
                g0 = GC.CollectionCount(0) - g0;
                g1 = GC.CollectionCount(1) - g1;
                g2 = GC.CollectionCount(2) - g2;

                Require(keySum == totalRows * (rowsPerRead + 1) / 2, "Unexpected DTO key sum.");
                Require(dispatches == (diagnostics ? reads : 0) && successes == dispatches &&
                    !exposed && context.GetObserverFailures().Count == 0, "Unexpected DTO diagnostics.");
                return $"{Environment.Version},{session.Connection.ServerVersion},TemplateDto,{diagnostics},{repeat}," +
                    $"{reads},{rowsPerRead},{totalRows},{elapsed:F3},{bytes},{(double)bytes / reads:F2}," +
                    $"{(double)bytes / totalRows:F2},{g0},{g1},{g2},{dispatches},{successes},{keySum}";
            }
            finally
            {
                await DropTableAsync(session);
            }
        }
    }
}
