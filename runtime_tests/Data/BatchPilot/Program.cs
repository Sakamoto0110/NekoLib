using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using NekoLib.Data;
using NekoLib.Data.Connection;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;

namespace NekoLib.Data.BatchPilot
{
    internal static partial class Program
    {
        private const string Insert = "INSERT INTO #BatchPilot (Id, Payload) VALUES (@id, @payload)";

        private delegate Task<int> WriteRows(params int[] ids);

        // SQL Server cannot convert the prefixed key to int on its own.
        private static readonly TypePromotionRule ParseKey = new TypePromotionRule(
            "batch-pilot-key-to-int32",
            typeof(string),
            typeof(int),
            value => int.Parse(((string)value).Substring("key-".Length), CultureInfo.InvariantCulture));

        private enum ExecutionPath
        {
            Baseline,
            Portable,
            PreferNative,
            RequireNative
        }

        private const string CreateTable = "CREATE TABLE #BatchPilot (Id int PRIMARY KEY, Payload nvarchar(64) NOT NULL)";

        private static QueryExecutionContext CreateContext()
        {
            const string connectionString =
                "Server=localhost;Database=tempdb;Integrated Security=true;TrustServerCertificate=true;" +
                "Connect Timeout=5;Pooling=false;Application Name=NekoLib Data Batch Pilot";
            return new QueryExecutionContext(
                new DbConnectionAbstractFactory<SqlConnection>(connectionString),
                new SqlServerQueryTranslator());
        }

        private static async Task DropTableAsync(DbSession session)
        {
            session.Rollback();
            await ExecuteScalarAsync(session, "DROP TABLE #BatchPilot");
            Require(await ExecuteScalarAsync(session, "SELECT OBJECT_ID(N'tempdb..#BatchPilot')") is DBNull,
                "The session-local batch table must be dropped.");
        }

        private static async Task<int> Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "projection-benchmark")
            {
                await ProjectionBenchmarkAsync();
                return 0;
            }

            if (args.Length == 1 && args[0] == "multi-read")
            {
                await MultiReadBenchmarkAsync();
                return 0;
            }

            if (args.Length == 1 && args[0] == "select-benchmark")
            {
                await SelectBenchmarkAsync();
                return 0;
            }

            if (args.Length == 1 && args[0] == "filtered-benchmark")
            {
                await FilteredBenchmarkAsync();
                return 0;
            }

            if (args.Length == 1 && args[0] == "benchmark")
            {
                await BenchmarkAsync();
                return 0;
            }

            if (args.Length != 1 || !Enum.TryParse(args[0], ignoreCase: true, out ExecutionPath path) ||
                !string.Equals(args[0], path.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Usage: <baseline|portable|prefernative|requirenative|benchmark|filtered-benchmark|select-benchmark|multi-read|projection-benchmark>");
                return 2;
            }

            using var context = CreateContext();
            var gateway = new DatabaseGateway(context);
            using DbSession session = await gateway.OpenSessionAsync();
            await ExecuteScalarAsync(session, CreateTable);
            try
            {
                await VerifySelectTemplateAsync(gateway, context, session);
                await VerifyAsync(gateway, context, session, path);
            }
            finally
            {
                await DropTableAsync(session);
            }

            Console.WriteLine("PASS batch contract and verified temporary table removal");
            return 0;
        }

        private sealed class SelectContractDto
        {
            public int Id { get; set; }
            public string Payload { get; set; } = string.Empty;
        }

        private static async Task VerifySelectTemplateAsync(
            DatabaseGateway gateway, QueryExecutionContext context, DbSession session)
        {
            await ExecuteScalarAsync(session,
                "INSERT INTO #BatchPilot (Id, Payload) VALUES (1, N'alpha'), (2, N'O''Neil')");
            var generated = new List<DbQueryEventArgs>();
            context.OnSqlGenerated += generated.Add;
            try
            {
                var lookup = gateway.CompileSelect<int>("#BatchPilot", query => query
                    .Select("Id", "Payload").WhereEqual("Id", id => id).Top(1).CommandTimeout(12));
                Require(generated.Count == 1 && generated[0].RawSqlQuery == "[SQL redacted]",
                    "Compiling the SELECT must emit one redacted SQL event.");

                var raw = (await lookup.GetRaw(1, session)).Single();
                Require(raw["Id"].Value == "1" && raw["Payload"].Value == "alpha", "Unexpected raw row.");
                var dto = (await lookup.GetDto<SelectContractDto>(2, session)).Single();
                Require(dto.Id == 2 && dto.Payload == "O'Neil", "The DTO must reflect the second key.");
                Require((await lookup.GetRaw(3, session)).Count == 0 &&
                    (await lookup.GetDto<SelectContractDto>(3, session)).Count == 0,
                    "An unknown key must return empty raw and DTO lists.");

                session.BeginTransaction();
                var caller = session.Transaction;
                await ExecuteScalarAsync(session, "UPDATE #BatchPilot SET Payload = N'pending' WHERE Id = 2");
                var pending = (await lookup.GetDto<SelectContractDto>(2, session)).Single();
                Require(pending.Payload == "pending" && ReferenceEquals(caller, session.Transaction),
                    "The lookup must participate in the caller's pending transaction.");
                session.Rollback();
                var restored = (await lookup.GetDto<SelectContractDto>(2, session)).Single();
                Require(restored.Payload == "O'Neil", "A fresh read must reflect caller rollback.");
                Require(generated.Count == 1, "Reusing the SELECT must not regenerate SQL.");
            }
            finally
            {
                context.OnSqlGenerated -= generated.Add;
            }

            await ExecuteScalarAsync(session, "TRUNCATE TABLE #BatchPilot");
            Console.WriteLine("PASS reusable SELECT, raw and DTO reads, missing keys and caller rollback");
        }

        private static async Task VerifyAsync(
            DatabaseGateway templateGateway,
            QueryExecutionContext context,
            DbSession session,
            ExecutionPath path)
        {
            IDatabaseGateway gateway = templateGateway;
            var connection = (SqlConnection)session.Connection;
            string target = ((TargetFrameworkAttribute)Attribute.GetCustomAttribute(
                typeof(Program).Assembly, typeof(TargetFrameworkAttribute))!).FrameworkName;
            int expectedDispatches = 3;
            string transport = "individual commands";
#if NET9_0_OR_GREATER
            if (path == ExecutionPath.PreferNative || path == ExecutionPath.RequireNative)
            {
                Require(connection.CanCreateBatch, "SqlClient does not expose native DbBatch on this target.");
                expectedDispatches = 1;
                transport = "native DbBatch";
            }
#else
            if (path == ExecutionPath.RequireNative)
            {
                await VerifyRejectedNativeAsync(gateway, context, session);
                await VerifyInsertTemplateAsync(templateGateway, context, session,
                    DbBatchMode.RequireNative, expectedDispatches: 0);
                await VerifyFilteredTemplatesAsync(templateGateway, context, session, DbBatchMode.RequireNative, rejectNative: true);
                Console.WriteLine($"target={target} path={path} rejected before dispatch");
                return;
            }
#endif
            string provider = typeof(SqlConnection).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
            Console.WriteLine(
                $"target={target} provider=Microsoft.Data.SqlClient/{provider} " +
                $"server={connection.ServerVersion} storage=tempdb local temporary table " +
                $"path={path} transport={transport} batch_size=3");

            if (path == ExecutionPath.RequireNative)
            {
                context.Options.ParameterBindingMode = DbParameterBindingMode.Positional;
                await VerifyRejectedNativeAsync(gateway, context, session);
                context.Options.ParameterBindingMode = DbParameterBindingMode.Automatic;
            }

            await VerifyWritesAsync(gateway, context, session,
                ids => RunAsync(gateway, session, path, ids), expectedDispatches, expectedGenerated: 0);
            await VerifiesLateOptInSuccessSubscriberAsync(gateway, context, session, path, expectedDispatches);
            if (path == ExecutionPath.Baseline)
                return;

            await ExecuteScalarAsync(session, "TRUNCATE TABLE #BatchPilot");
            DbBatchMode mode = GetBatchMode(path);
            await VerifyBuilderTimeoutsAsync(gateway, context, session, mode, expectedDispatches);
            await VerifyWritesAsync(gateway, context, session,
                ids => gateway.ExecuteBatchAsync(ids.Select(BuildInsert).ToArray(), mode, session),
                expectedDispatches, expectedGenerated: 3);
            Console.WriteLine("PASS QueryBuilder DML, explicit key promotion, timeouts and transaction ownership");

            await ExecuteScalarAsync(session, "TRUNCATE TABLE #BatchPilot");
            await VerifyInsertTemplateAsync(templateGateway, context, session, mode, expectedDispatches);
            Console.WriteLine("PASS reusable INSERT template, single SQL generation, key promotion and transaction ownership");

            await ExecuteScalarAsync(session, "TRUNCATE TABLE #BatchPilot");
            await VerifyFilteredTemplatesAsync(templateGateway, context, session, mode);
            Console.WriteLine("PASS filtered UPDATE and DELETE, stale predicates, control row and rollback");
        }

        private static async Task VerifyFilteredTemplatesAsync(
            DatabaseGateway gateway, QueryExecutionContext context, DbSession session,
            DbBatchMode mode, bool rejectNative = false)
        {
            var update = gateway.CompileUpdate<(int Key, string Old, string Value)>("#BatchPilot", map => map
                .Set("Payload", row => row.Value)
                .WhereEqual("Id", row => row.Key)
                .WhereEqual("Payload", row => row.Old));
            var delete = gateway.CompileDelete<(int Key, string Old)>("#BatchPilot", map => map
                .WhereEqual("Id", row => row.Key)
                .WhereEqual("Payload", row => row.Old));

            // Row 3 shares a payload with a matching row, but its own old value is stale.
            var changes = new[] { (1, "alpha", "O'Neil"), (2, "beta", "alpha"), (3, "beta", "wrong") };
            var removals = new[] { (1, "O'Neil"), (2, "alpha"), (3, "beta") };
            Task<int> UpdateAsync() => gateway.ExecuteBatchAsync(update, changes, mode, session);
            Task<int> DeleteAsync() => gateway.ExecuteBatchAsync(delete, removals, mode, session);
            if (rejectNative)
            {
                await VerifyNoDispatchAsync(context, session, UpdateAsync);
                await VerifyNoDispatchAsync(context, session, DeleteAsync);
                return;
            }

            await ExecuteScalarAsync(session,
                "INSERT INTO #BatchPilot (Id, Payload) VALUES (1, N'alpha'), (2, N'beta'), (3, N'alpha')");
            var rekey = gateway.CompileUpdate<(int Key, int Value)>("#BatchPilot", map => map
                .Set("Id", row => row.Value)
                .WhereEqual("Id", row => row.Key));
            await ExpectDuplicateKeyAsync(() =>
                gateway.ExecuteBatchAsync(rekey, new[] { (1, 4), (2, 4) }, mode, session));
            Require(session.Transaction == null && await CountRowsAsync(session, " WHERE Id IN (1, 2, 3)") == 3,
                "The second key collision must roll back the first key change.");

            session.BeginTransaction();
            var callerTransaction = session.Transaction;
            Require(await UpdateAsync() == 2, "UPDATE must match both the key and the old payload.");
            Require(await UpdateAsync() == 0, "Replaying stale UPDATE values must affect no rows.");
            Require(await DeleteAsync() == 2, "DELETE must match the two updated payloads.");
            Require(ReferenceEquals(session.Transaction, callerTransaction) && await CountRowsAsync(session) == 1,
                "Filtered writes must remain pending in the caller's transaction.");
            session.Rollback();

            Require(await UpdateAsync() == 2, "Caller rollback must restore both original payloads.");
            Require(await DeleteAsync() == 2 && await DeleteAsync() == 0, "Only the first DELETE may match.");
            Require(await CountRowsAsync(session) == 1 &&
                await CountRowsAsync(session, " WHERE Id = 3 AND Payload = N'alpha'") == 1,
                "The control row must survive both operations unchanged.");
        }

        private static async Task VerifyInsertTemplateAsync(
            DatabaseGateway gateway, QueryExecutionContext context, DbSession session,
            DbBatchMode mode, int expectedDispatches)
        {
            var generated = new List<DbQueryEventArgs>();
            context.OnSqlGenerated += generated.Add;
            try
            {
                var template = gateway.CompileInsert<int>("#BatchPilot", map => map
                    .Value("Id", id => "key-" + id.ToString(CultureInfo.InvariantCulture),
                        parameter => parameter.AllowPromotion(ParseKey))
                    .Value("Payload", id => "O'Neil")
                    .CommandTimeout(15));
                Require(generated.Count == 1, "Compiling the INSERT template must generate SQL once.");
                Require(generated[0].RawSqlQuery == "[SQL redacted]", "Template SQL must be redacted by default.");

                Task<int> ExecuteAsync(params int[] ids) => gateway.ExecuteBatchAsync(template, ids, mode, session);
                if (expectedDispatches == 0)
                    await VerifyNoDispatchAsync(context, session, () => ExecuteAsync(1, 2));
                else
                    await VerifyWritesAsync(gateway, context, session, ExecuteAsync, expectedDispatches, expectedGenerated: 0);

                Require(generated.Count == 1, "Reusing a compiled INSERT template must never regenerate SQL.");
            }
            finally
            {
                context.OnSqlGenerated -= generated.Add;
            }
        }

        private static QueryBuilder BuildInsert(int id)
        {
            return new QueryBuilder().InsertInto("#BatchPilot")
                .Value("Id", "key-" + id.ToString(CultureInfo.InvariantCulture),
                    parameter => parameter.AllowPromotion(ParseKey))
                .Value("Payload", "O'Neil")
                .CommandTimeout(15);
        }

        private static async Task VerifyBuilderTimeoutsAsync(
            IDatabaseGateway gateway, QueryExecutionContext context, DbSession session,
            DbBatchMode mode, int expectedDispatches)
        {
            var statements = new[]
            {
                BuildInsert(7),
                new QueryBuilder().Update("#BatchPilot")
                    .Set("Payload", "updated")
                    .Where("Id", QueryOperator.Equal, 7)
                    .CommandTimeout(15),
                new QueryBuilder().DeleteFrom("#BatchPilot")
                    .Where("Id", QueryOperator.Equal, 7)
                    .CommandTimeout(15)
            };
            Task<int> ExecuteAsync() => gateway.ExecuteBatchAsync(statements, mode, session);

            await VerifyOrderedDmlAsync(context, session, ExecuteAsync, expectedDispatches);

            // A single native batch cannot represent two different timeout policies.
            statements[1].CommandTimeout(20);
            if (mode == DbBatchMode.RequireNative)
                await VerifyNoDispatchAsync(context, session, ExecuteAsync);
            else
                await VerifyOrderedDmlAsync(context, session, ExecuteAsync, statements.Length);
        }

        private static async Task VerifyOrderedDmlAsync(
            QueryExecutionContext context, DbSession session, Func<Task<int>> execute, int expectedDispatches)
        {
            int dispatches = 0;
            void RecordDispatch(DbQueryEventArgs args) => dispatches++;
            context.OnSqlDispatch += RecordDispatch;
            try
            {
                Require(await execute() == 3, "The ordered INSERT, UPDATE and DELETE must each affect one row.");
                Require(dispatches == expectedDispatches, "Unexpected dispatch count for the builder timeouts.");
                Require(await CountRowsAsync(session) == 0, "The DELETE must remove the inserted row.");
            }
            finally
            {
                context.OnSqlDispatch -= RecordDispatch;
            }
        }

        private static async Task VerifyRejectedNativeAsync(
            IDatabaseGateway gateway, QueryExecutionContext context, DbSession session)
        {
            await VerifyNoDispatchAsync(context, session,
                () => RunAsync(gateway, session, ExecutionPath.RequireNative, 1, 2));
            await VerifyNoDispatchAsync(context, session,
                () => gateway.ExecuteBatchAsync(new[] { BuildInsert(1), BuildInsert(2) },
                    DbBatchMode.RequireNative, session));
        }

        private static async Task VerifyNoDispatchAsync(
            QueryExecutionContext context, DbSession session, Func<Task<int>> execute)
        {
            int dispatches = 0;
            void RecordDispatch(DbQueryEventArgs args) => dispatches++;
            context.OnSqlDispatch += RecordDispatch;
            try
            {
                await execute();
                throw new InvalidOperationException("An unsupported native request must fail.");
            }
            catch (NotSupportedException)
            {
                Require(dispatches == 0, "An unsupported request was dispatched.");
                Require(session.Transaction == null, "The owned transaction must end after rejection.");
                Require(await CountRowsAsync(session) == 0, "An unsupported request wrote data.");
            }
            finally
            {
                context.OnSqlDispatch -= RecordDispatch;
            }
        }

        private static async Task VerifyWritesAsync(
            IDatabaseGateway gateway,
            QueryExecutionContext context,
            DbSession session,
            WriteRows writeRows,
            int expectedDispatches,
            int expectedGenerated)
        {
            var notifications = new List<DbQueryEventArgs>();
            context.OnSqlGenerated += notifications.Add;
            context.OnSqlDispatch += notifications.Add;
            context.OnSuccess += notifications.Add;
            try
            {
                int count = await writeRows(10, 11, 12);
                Require(count == 3, "Expected three affected rows.");
                Require(session.Transaction == null, "The owned transaction must end after commit.");
                Require(await CountRowsAsync(session) == 3, "Committed rows must be visible.");
                int payloads = await CountRowsAsync(session, " WHERE Payload = N'O''Neil'");
                Require(payloads == 3, "The quoted parameter must round-trip as data.");
                Require(notifications.Count(entry => entry.EventType == DbQueryEventType.SqlGenerated) == expectedGenerated,
                    "Unexpected generated SQL event count.");
                Require(notifications.Count(entry => entry.EventType == DbQueryEventType.SqlDispatched) == expectedDispatches,
                    "Unexpected provider dispatch count.");
                Require(notifications.OfType<DbQuerySuccessEventArgs>().Count() == expectedDispatches,
                    "Each dispatch must have one success notification.");
                Require(notifications.All(entry => entry.RawSqlQuery == "[SQL redacted]"),
                    "Batch SQL must be redacted by default.");
                Require(notifications.OfType<DbQuerySuccessEventArgs>().All(entry => entry.Result == null),
                    "Batch results must be redacted by default.");
            }
            finally
            {
                context.OnSqlGenerated -= notifications.Add;
                context.OnSqlDispatch -= notifications.Add;
                context.OnSuccess -= notifications.Add;
            }

            await RollsBackOwnedTransactionAfterDuplicateKeyAsync(session, writeRows);
            await PreservesCallerTransactionAfterDuplicateKeyAsync(gateway, session, writeRows);
        }

        private static async Task RollsBackOwnedTransactionAfterDuplicateKeyAsync(
            DbSession session, WriteRows writeRows)
        {
            // Row 20 succeeds before the duplicate. A native provider may also run
            // the trailing command before surfacing the failure to the gateway.
            await ExpectDuplicateKeyAsync(() => writeRows(20, 11, 21));
            Require(session.Transaction == null, "An owned transaction must end after rollback.");
            Require(await CountRowsAsync(session) == 3, "No rows from the failed owned batch may survive.");
        }

        private static async Task PreservesCallerTransactionAfterDuplicateKeyAsync(
            IDatabaseGateway gateway, DbSession session, WriteRows writeRows)
        {
            session.BeginTransaction();
            var callerTransaction = session.Transaction;
            await gateway.Insert(Insert, Parameters(30), session);
            await ExpectDuplicateKeyAsync(() => writeRows(31, 11, 32));
            Require(ReferenceEquals(callerTransaction, session.Transaction),
                "The failing batch must leave caller ownership intact.");
            Require(await CountRowsAsync(session, " WHERE Id IN (30, 31)") == 2,
                "The caller's existing write and the successful prefix must still be pending.");
            session.Rollback();
            Require(session.Transaction == null, "The caller must be able to end the transaction.");
            Require(await CountRowsAsync(session) == 3, "Caller rollback must undo all pending writes.");
        }

        private static async Task VerifiesLateOptInSuccessSubscriberAsync(
            IDatabaseGateway gateway,
            QueryExecutionContext context,
            DbSession session,
            ExecutionPath path,
            int expectedDispatches)
        {
            var observed = new List<DbQuerySuccessEventArgs>();
            Action<DbQueryEventArgs> subscribe = null!;
            subscribe = _ =>
            {
                context.OnSqlDispatch -= subscribe;
                context.Options.EmitRawSqlInEvents = true;
                context.Options.IncludeCommandResultInSuccessEvents = true;
                context.OnSuccess += observed.Add;
            };
            context.OnSqlDispatch += subscribe;
            try
            {
                await RunAsync(gateway, session, path, 40, 41, 42);
                Require(observed.Count == expectedDispatches, "A subscriber added at dispatch must receive success.");
                string expectedSql = string.Join(Environment.NewLine, Enumerable.Repeat(Insert, 3 / expectedDispatches));
                int expectedRowCount = 3 / expectedDispatches;
                Require(observed.All(entry => entry.RawSqlQuery == expectedSql),
                    "Opt-in SQL must include all commands in the dispatched unit.");
                Require(observed.All(entry => entry.Result is int count && count == expectedRowCount),
                    "Opt-in results must report the count for the dispatched unit.");
            }
            finally
            {
                context.OnSqlDispatch -= subscribe;
                context.OnSuccess -= observed.Add;
                context.Options.EmitRawSqlInEvents = false;
                context.Options.IncludeCommandResultInSuccessEvents = false;
            }
        }

        private static DbBatchMode GetBatchMode(ExecutionPath path)
        {
            return path switch
            {
                ExecutionPath.Portable => DbBatchMode.Portable,
                ExecutionPath.PreferNative => DbBatchMode.PreferNative,
                ExecutionPath.RequireNative => DbBatchMode.RequireNative,
                _ => throw new ArgumentOutOfRangeException(nameof(path))
            };
        }

        private static async Task<int> RunAsync(
            IDatabaseGateway gateway, DbSession session, ExecutionPath path, params int[] ids)
        {
            if (path != ExecutionPath.Baseline)
            {
                DbBatchStatement[] statements = ids.Select(id => new DbBatchStatement(Insert, Parameters(id))).ToArray();
                return await gateway.ExecuteBatchAsync(statements, GetBatchMode(path), session);
            }

            bool ownsTransaction = session.Transaction == null;
            if (ownsTransaction)
                session.BeginTransaction();

            try
            {
                int count = 0;
                foreach (int id in ids)
                    count += await gateway.Insert(Insert, Parameters(id), session);
                if (ownsTransaction)
                    session.Commit();
                return count;
            }
            catch
            {
                if (ownsTransaction)
                    session.Rollback();
                throw;
            }
        }

        private static Dictionary<string, object?> Parameters(int id)
        {
            return new Dictionary<string, object?>
            {
                ["@id"] = id,
                ["@payload"] = new DbParameterSpec("O'Neil") { DbType = DbType.String, Size = 40 }
            };
        }

        private static async Task ExpectDuplicateKeyAsync(Func<Task<int>> execute)
        {
            try
            {
                await execute();
            }
            catch (SqlException failure) when (failure.Number == 2627 || failure.Number == 2601)
            {
                return;
            }

            throw new InvalidOperationException("Expected SQL Server to reject the duplicate key.");
        }

        private static async Task<int> CountRowsAsync(DbSession session, string filter = "")
        {
            return (int)(await ExecuteScalarAsync(session, "SELECT COUNT(*) FROM #BatchPilot" + filter))!;
        }

        private static async Task<object?> ExecuteScalarAsync(DbSession session, string sql)
        {
            using var command = session.Connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = session.Transaction;
            return await command.ExecuteScalarAsync();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
