using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using NekoLib.Data;
using NekoLib.Data.Connection;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;

namespace NekoLib.RuntimeTests.Data;

internal static class QueueWorkload
{
    private const string ItemKind = "O'Neil / synthetic queue item";

    internal static async Task<string> MeasureAsync(
        Storage storage, WritePath path, ObservationMode mode, int rows, int batchSize, int repeat, string workspace)
    {
        var file = storage == Storage.SqliteFile
            ? Path.Combine(workspace, $"queue-{Guid.NewGuid():N}.sqlite")
            : null;
        try
        {
            using var context = CreateContext(storage, file);
            var gateway = new DatabaseGateway(context);
            using var session = await gateway.OpenSessionAsync().ConfigureAwait(false);
            var table = storage == Storage.SqlServerTempDb ? "#QueueQualification" : "QueueQualification";
            var storageDetails = storage == Storage.SqlServerTempDb
                ? "connection-local-tempdb-table"
                : $"journal={await ScalarAsync(session, "PRAGMA journal_mode").ConfigureAwait(false)}" +
                  $"/synchronous={await ScalarAsync(session, "PRAGMA synchronous").ConfigureAwait(false)}";
            await ScalarAsync(session, $"CREATE TABLE {table} (Id int PRIMARY KEY, ItemKind nvarchar(64) NOT NULL)")
                .ConfigureAwait(false);
            var insert = $"INSERT INTO {table} (Id, ItemKind) VALUES (@id, @kind)";
            var observation = new QueryObservation(context, mode);

            // Warm the exact execution path and subscriber topology before measuring.
            await DrainAsync(gateway, session, path, insert, batchSize, batchSize).ConfigureAwait(false);
            await ScalarAsync(session, $"DELETE FROM {table}").ConfigureAwait(false);
            observation.Reset();

            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            var allocatedBefore = AllocatedBytes();
            var timer = Stopwatch.GetTimestamp();
            int affected = await DrainAsync(gateway, session, path, insert, rows, batchSize).ConfigureAwait(false);
            var elapsedMs = (Stopwatch.GetTimestamp() - timer) * 1000.0 / Stopwatch.Frequency;
            var allocated = AllocatedBytes() - allocatedBefore;
            gen0 = GC.CollectionCount(0) - gen0;
            gen1 = GC.CollectionCount(1) - gen1;
            gen2 = GC.CollectionCount(2) - gen2;

            int committed = Convert.ToInt32(await ScalarAsync(session, $"SELECT COUNT(*) FROM {table}").ConfigureAwait(false));
            long idSum = Convert.ToInt64(await ScalarAsync(session, $"SELECT SUM(CAST(Id AS BIGINT)) FROM {table}")
                .ConfigureAwait(false));
            var storedKind = await ScalarAsync(session, $"SELECT ItemKind FROM {table} WHERE Id = 1")
                .ConfigureAwait(false);
            Require(affected == rows && committed == rows && idSum == rows * (rows + 1L) / 2 && Equals(storedKind, ItemKind),
                "The affected rows, committed rows, key sum or bound text failed validation.");
            Require(context.GetObserverFailures().Count == 0, "A query subscriber failed.");

            bool native = false;
#if NET9_0_OR_GREATER
            native = storage == Storage.SqlServerTempDb && path == WritePath.PreferNative;
            Require(!native || session.Connection.CanCreateBatch, "SqlClient does not expose native DbBatch.");
#endif
            int dispatches = native ? (rows + batchSize - 1) / batchSize : rows;
            observation.Verify(mode == ObservationMode.Active ? dispatches : 0);

            string provider = storage == Storage.SqlServerTempDb ? "Microsoft.Data.SqlClient" : "Microsoft.Data.Sqlite";
            string version = storage == Storage.SqlServerTempDb ? "6.1.6" : "8.0.11";
            string execution = native ? "NativeDbBatch" : "IndividualProviderCommands";
#if NETFRAMEWORK
            const string counter = "AppDomainMonitoring";
#else
            const string counter = "ProcessManagedAllocation";
#endif
            return $"{provider},{version},{session.Connection.ServerVersion},{storage},{storageDetails}," +
                $"{path},{execution},{mode},{rows},{batchSize},{repeat},{elapsedMs:F3},{counter}," +
                $"{allocated},{(double)allocated / rows:F2},{gen0},{gen1},{gen2}," +
                $"{observation.Dispatches},{observation.Successes},{committed},{idSum}";
        }
        finally
        {
            // Pooling is disabled. Only the uniquely named synthetic database and its sidecars are touched.
            if (file is not null)
            {
                foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" })
                    File.Delete(file + suffix);
            }
        }
    }

    private static QueryExecutionContext CreateContext(Storage storage, string? file)
    {
        if (storage == Storage.SqlServerTempDb)
        {
            var settings = new SqlConnectionStringBuilder
            {
                DataSource = "localhost",
                InitialCatalog = "tempdb",
                IntegratedSecurity = true,
                TrustServerCertificate = true,
                Pooling = false,
                ConnectTimeout = 5,
                ApplicationName = "NekoLib Queue Qualification"
            };
            return new QueryExecutionContext(
                new DbConnectionAbstractFactory<SqlConnection>(settings.ConnectionString), new SqlServerQueryTranslator());
        }

        var sqlite = new SqliteConnectionStringBuilder
        {
            DataSource = file ?? ":memory:",
            Mode = file is null ? SqliteOpenMode.Memory : SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };
        return new QueryExecutionContext(
            new DbConnectionAbstractFactory<SqliteConnection>(sqlite.ConnectionString), new SqliteQueryTranslator());
    }

    private static async Task<int> DrainAsync(
        DatabaseGateway gateway, DbSession session, WritePath path, string insert, int rows, int batchSize)
    {
        int affected = 0;
        for (int first = 1; first <= rows; first += batchSize)
        {
            int length = Math.Min(batchSize, rows - first + 1);
            session.BeginTransaction();
            try
            {
                int written = await WriteChunkAsync(gateway, session, path, insert, first, length).ConfigureAwait(false);
                Require(written == length, "A chunk did not affect the expected number of rows.");
                session.Commit();
                affected += written;
            }
            catch
            {
                session.Rollback();
                throw;
            }
        }
        return affected;
    }

    private static async Task<int> WriteChunkAsync(
        DatabaseGateway gateway, DbSession session, WritePath path, string insert, int first, int length)
    {
#if QUALIFICATION_BATCH
        if (path != WritePath.Individual)
        {
            var statements = new DbBatchStatement[length];
            for (int offset = 0; offset < length; offset++)
                statements[offset] = new DbBatchStatement(insert, Parameters(first + offset));

            var batchMode = path == WritePath.Portable ? DbBatchMode.Portable : DbBatchMode.PreferNative;
            return await gateway.ExecuteBatchAsync(statements, batchMode, session).ConfigureAwait(false);
        }
#endif
        int written = 0;
        for (int offset = 0; offset < length; offset++)
            written += await gateway.Insert(insert, Parameters(first + offset), session).ConfigureAwait(false);

        return written;
    }

    private static Dictionary<string, object?> Parameters(int id) => new()
    {
        ["@id"] = id,
        ["@kind"] = new DbParameterSpec(ItemKind) { DbType = DbType.String, Size = 64 }
    };

    private static async Task<object?> ScalarAsync(DbSession session, string sql)
    {
        using var command = session.Connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = session.Transaction;
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private static long AllocatedBytes()
    {
#if NETFRAMEWORK
        return AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
#else
        return GC.GetTotalAllocatedBytes(precise: true);
#endif
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
