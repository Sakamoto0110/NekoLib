using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;
using Xunit;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class BatchCapabilityTests
    {
        [Fact]
        public async Task RequireNative_UnsupportedProvider_RejectsBeforeWritingAndPreservesCallerTransaction()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            IDatabaseGateway database = new DatabaseGateway(context);
            using DbSession session = await database.OpenSessionAsync();
            session.BeginTransaction();
            var transaction = session.Transaction;
            int dispatches = 0;
            context.OnSqlDispatch += _ => dispatches++;

            await Assert.ThrowsAsync<NotSupportedException>(() =>
                database.ExecuteBatchAsync(Writes(), DbBatchMode.RequireNative, session));

            Assert.Equal(0, dispatches);
            Assert.Equal(0, factory.LastConnection.CreateCommandCalls);
            Assert.Same(transaction, session.Transaction);
            Assert.Equal(0, factory.LastConnection.LastTransaction.RollbackCalls);
            session.Rollback();
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
        }

        [Fact]
        public async Task PreferNative_UnsupportedProvider_UsesOneOwnedTransactionAndClosesTheConnection()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            IDmlGateway database = new DatabaseGateway(context);

            int affected = await database.ExecuteBatchAsync(Writes(), DbBatchMode.PreferNative);

            Assert.Equal(2, affected);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(2, factory.LastConnection.CreateCommandCalls);
            Assert.Equal(1, factory.LastConnection.LastTransaction.CommitCalls);
            Assert.Equal(0, factory.LastConnection.LastTransaction.RollbackCalls);
            Assert.True(factory.LastConnection.WasDisposed);
        }

        [Fact]
        public async Task InvalidSecondParameter_IsRejectedBeforeFirstWrite()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            IBatchGateway database = new DatabaseGateway(context);
            var writes = Writes();
            writes[1] = new DbBatchStatement("INSERT INTO QueueItems (Id) VALUES (@id)",
                new Dictionary<string, object> { ["@id"] = new DbParameterSpec(2) { Size = -2 } });

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                database.ExecuteBatchAsync(writes));

            Assert.Equal(0, factory.CreateCalls);
        }

        [Theory]
        [InlineData(ParameterDirection.InputOutput)]
        [InlineData(ParameterDirection.Output)]
        [InlineData(ParameterDirection.ReturnValue)]
        [InlineData((ParameterDirection)99)]
        public async Task NonInputDirection_IsRejectedBeforeOpeningTheSession(ParameterDirection direction)
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var database = new DatabaseGateway(context);
            var parameters = new Dictionary<string, object>
            {
                ["@id"] = new DbParameterSpec(1) { Direction = direction }
            };
            var statement = new DbBatchStatement("INSERT INTO QueueItems (Id) VALUES (@id)", parameters);

            await Assert.ThrowsAnyAsync<ArgumentException>(() => database.ExecuteBatchAsync(new[] { statement }));

            Assert.Equal(0, factory.CreateCalls);
        }

        [Fact]
        public async Task EmptyAndCancelledBatches_AvoidProviderWork()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            IDatabaseGateway database = new DatabaseGateway(context);

            Assert.Equal(0, await database.ExecuteBatchAsync(Array.Empty<DbBatchStatement>(), DbBatchMode.RequireNative));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                database.ExecuteBatchAsync(Writes(), DbBatchMode.PreferNative, ct: new CancellationToken(true)));
            Assert.Equal(0, factory.CreateCalls);
        }

        private static DbBatchStatement[] Writes()
        {
            const string sql = "INSERT INTO QueueItems (Id) VALUES (@id)";
            return new[]
            {
                new DbBatchStatement(sql, new Dictionary<string, object> { ["@id"] = 1 }),
                new DbBatchStatement(sql, new Dictionary<string, object> { ["@id"] = 2 })
            };
        }
    }
}
