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
    public sealed class QueryBuilderBatchTests
    {
        [Fact]
        public async Task MixedWrites_TranslateInOrderAndPreservePositionalBindingAndCommandTimeouts()
        {
            var commands = new List<FakeNonQueryCommand>();
            var factory = new FakeNonQueryConnectionFactory(() =>
            {
                var command = new FakeNonQueryCommand { Result = 1 };
                commands.Add(command);
                return command;
            });
            var options = new DatabaseGatewayOptions
            {
                ParameterBindingMode = DbParameterBindingMode.Positional,
                DefaultCommandTimeoutSeconds = 11
            };
            using var context = new QueryExecutionContext(factory, new TaggedTranslator(), options);
            IDatabaseGateway database = new DatabaseGateway(context);
            var events = new List<string>();
            context.OnSqlGenerated += _ => events.Add("generated");
            context.OnSqlDispatch += _ => events.Add("dispatch");
            context.OnSuccess += _ => events.Add("success");
            var writes = new[]
            {
                new QueryBuilder().InsertInto("Inventory").Value("Id", 7),
                new QueryBuilder().Update("Inventory").Set("Quantity", 12)
                    .Where("Id", QueryOperator.Equal, 7).CommandTimeout(23),
                new QueryBuilder().DeleteFrom("Inventory").Where("Id", QueryOperator.Equal, 8)
            };

            int affected = await database.ExecuteBatchAsync(writes, DbBatchMode.PreferNative);

            Assert.Equal(3, affected);
            Assert.Equal(new[]
            {
                "generated", "generated", "generated",
                "dispatch", "success", "dispatch", "success", "dispatch", "success"
            }, events);
            Assert.Equal(3, commands.Count);
            Assert.Equal("INSERT INTO Inventory (Id) VALUES (?) /* translated */", commands[0].CommandText);
            Assert.Equal("UPDATE Inventory SET Quantity = ? WHERE Id = ? /* translated */", commands[1].CommandText);
            Assert.Equal("DELETE FROM Inventory WHERE Id = ? /* translated */", commands[2].CommandText);
            Assert.Equal(12, commands[1].Parameters[0].Value);
            Assert.Equal(7, commands[1].Parameters[1].Value);
            Assert.Equal(11, commands[0].CommandTimeout);
            Assert.Equal(23, commands[1].CommandTimeout);
            Assert.Equal(11, commands[2].CommandTimeout);
            Assert.All(commands, command => Assert.Same(factory.LastConnection.LastTransaction, command.Transaction));
            Assert.Equal(1, factory.LastConnection.LastTransaction.CommitCalls);
        }

        [Fact]
        public async Task ExplicitPromotion_AdaptsEachOccurrenceWithoutMutatingTheReusableBuilder()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var adaptations = new List<TypeAdaptationEventArgs>();
            gateway.OnTypeAdaptation += adaptations.Add;
            var insert = new QueryBuilder().InsertInto("Inventory")
                .Value("Quantity", "54", parameter => parameter.AllowPromotion(TypePromotions.StringToInt32));
            var values = new List<object>();
            context.OnSqlDispatch += _ => values.Add(factory.LastConnection.LastCommand.Parameters["@p1"].Value);

            int affected = await gateway.ExecuteBatchAsync(new[] { insert, insert });

            Assert.Equal(2, affected);
            Assert.Equal(new object[] { 54, 54 }, values);
            Assert.Equal(2, adaptations.Count);
            Assert.All(adaptations, adaptation =>
            {
                Assert.Equal(TypeAdaptationKind.Promotion, adaptation.Kind);
                Assert.Equal("Inventory", adaptation.Table);
                Assert.Equal("Quantity", adaptation.Column);
            });
            Assert.Equal("54", insert.Build().Parameters["@p1"]);
        }

        [Fact]
        public async Task InvalidLaterBuilder_PreventsAnEarlierWriteInTheCallerTransaction()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            using var session = await gateway.OpenSessionAsync();
            session.BeginTransaction();
            var transaction = session.Transaction;
            var insert = new QueryBuilder().InsertInto("Inventory").Value("Id", 7);
            var unguardedDelete = new QueryBuilder().DeleteFrom("Inventory");
            var select = new QueryBuilder().Select("Id").From("Inventory");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                gateway.ExecuteBatchAsync(new[] { insert, unguardedDelete }, session: session));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                gateway.ExecuteBatchAsync(new[] { insert, select }, session: session));

            Assert.Equal(0, factory.LastConnection.CreateCommandCalls);
            Assert.Same(transaction, session.Transaction);
            session.Rollback();
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
        }

        [Fact]
        public async Task OutputParameterFromCustomPromotion_IsRejectedBeforeAnyWrite()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var promotion = new TypePromotionRule("output-only", typeof(string), typeof(DbParameterSpec),
                value => new DbParameterSpec(value) { Direction = ParameterDirection.Output });
            var writes = new[]
            {
                new QueryBuilder().InsertInto("Inventory").Value("Id", 1),
                new QueryBuilder().InsertInto("Inventory").Value("Id", "2", p => p.AllowPromotion(promotion))
            };
            var errors = new List<DbQueryFailureEventArgs>();
            context.OnError += _ => throw new InvalidOperationException("Observer failed.");
            context.OnError += errors.Add;

            await Assert.ThrowsAsync<ArgumentException>(() => gateway.ExecuteBatchAsync(writes));

            Assert.Equal(0, factory.LastConnection.CreateCommandCalls);
            Assert.Equal("[SQL redacted]", Assert.Single(errors).RawSqlQuery);
            Assert.Single(context.GetObserverFailures());
            Assert.True(factory.LastConnection.WasDisposed);
        }

        [Fact]
        public async Task CancellationAfterFirstWrite_RollsBackTheOwnedTransactionAndStopsDispatch()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            IBatchGateway database = new DatabaseGateway(context);
            using var cancellation = new CancellationTokenSource();
            int dispatches = 0;
            context.OnSqlDispatch += _ => dispatches++;
            context.OnSuccess += _ => cancellation.Cancel();
            var writes = new[]
            {
                new QueryBuilder().InsertInto("QueueItems").Value("Id", 1),
                new QueryBuilder().InsertInto("QueueItems").Value("Id", 2)
            };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                database.ExecuteBatchAsync(writes, ct: cancellation.Token));

            Assert.Equal(1, dispatches);
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
            Assert.Equal(0, factory.LastConnection.LastTransaction.CommitCalls);
            Assert.True(factory.LastConnection.WasDisposed);
        }

        private sealed class TaggedTranslator : IDbQueryTranslator
        {
            public DatabaseQuery Translate(QueryModel model)
            {
                return DatabaseQuery.FromLogicalParameters(
                    model.Sql + " /* translated */", model.LogicalParameters, model.CommandPolicy);
            }
        }
    }
}
