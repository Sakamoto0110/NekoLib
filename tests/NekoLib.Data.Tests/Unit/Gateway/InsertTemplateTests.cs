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
    public sealed class InsertTemplateTests
    {
        [Fact]
        public async Task ReusedTemplate_GeneratesOnceAndBindsEachRowInColumnOrder()
        {
            var factory = CreateFactory();
            var options = new DatabaseGatewayOptions { ParameterBindingMode = DbParameterBindingMode.Positional };
            using var context = new QueryExecutionContext(factory, new SqlServerQueryTranslator(), options);
            var gateway = new DatabaseGateway(context);
            int generated = 0;
            int selections = 0;
            var promotions = new List<TypeAdaptationEventArgs>();
            var quantities = new List<object>();
            var details = new List<object>();
            context.OnSqlGenerated += _ => generated++;
            gateway.OnTypeAdaptation += promotions.Add;
            context.OnSqlDispatch += _ =>
            {
                var parameters = factory.LastConnection.LastCommand.Parameters;
                quantities.Add(parameters[0].Value);
                details.Add(parameters[1].Value);
            };

            var template = gateway.CompileInsert<Row>("Inventory", map => map
                .Value("Quantity", row => row.Quantity, p => p.AllowPromotion(TypePromotions.StringToInt32))
                .Value("Detail", row => { selections++; return row.Detail; })
                .CommandTimeout(13));

            Assert.Equal(1, generated);
            Assert.Equal(0, selections);
            var first = new[] { new Row("7", null), new Row("8", 12), new Row("9", "blue") };
            Assert.Equal(3, await gateway.ExecuteBatchAsync(template, first, DbBatchMode.PreferNative));
            var spec = new DbParameterSpec("red") { DbType = DbType.String, Size = 20 };
            Assert.Equal(1, await gateway.ExecuteBatchAsync(template, new[] { new Row("10", spec) }));

            Assert.Equal(1, generated);
            Assert.Equal(4, selections);
            Assert.Equal(new object[] { 7, 8, 9, 10 }, quantities);
            Assert.Equal(new object[] { DBNull.Value, 12, "blue", "red" }, details);
            Assert.Equal(4, promotions.Count);
            Assert.All(promotions, promotion =>
            {
                Assert.Equal("Inventory", promotion.Table);
                Assert.Equal("Quantity", promotion.Column);
            });
            var command = factory.LastConnection.LastCommand;
            Assert.Equal("INSERT INTO Inventory (Quantity, Detail) VALUES (?, ?)", command.CommandText);
            Assert.Equal(13, command.CommandTimeout);
            Assert.Equal(DbType.String, command.Parameters[1].DbType);
            Assert.Equal(20, command.Parameters[1].Size);
        }

        [Fact]
        public async Task CancellationDuringBinding_StopsBeforeTheNextSelectorOrDispatch()
        {
            var factory = CreateFactory();
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            using var cancellation = new CancellationTokenSource();
            var gateway = new DatabaseGateway(context);
            int selections = 0;
            var template = gateway.CompileInsert<int>("Inventory", map => map
                .Value("Id", id => { cancellation.Cancel(); return id; })
                .Value("Quantity", id => ++selections));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                gateway.ExecuteBatchAsync(template, new[] { 1, 2 }, ct: cancellation.Token));

            Assert.Equal(0, selections);
            Assert.Equal(0, factory.LastConnection.CreateCommandCalls);
            Assert.True(factory.LastConnection.WasDisposed);
        }

        [Fact]
        public void BlankTableName_IsRejectedBeforeConfiguration()
        {
            using var context = new QueryExecutionContext(CreateFactory(), new SqliteQueryTranslator());
            bool configured = false;

            Assert.Throws<ArgumentException>(() =>
                new DatabaseGateway(context).CompileInsert<Row>("  ", _ => configured = true));

            Assert.False(configured);
        }

        [Fact]
        public async Task InvalidLaterPromotion_PreventsAllWritesAndLeavesCallerTransactionOpen()
        {
            var factory = CreateFactory();
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var template = gateway.CompileInsert<Row>("Inventory", map => map
                .Value("Quantity", row => row.Quantity, p => p.AllowPromotion(TypePromotions.StringToInt32)));
            using var session = await gateway.OpenSessionAsync();
            session.BeginTransaction();
            var transaction = session.Transaction;
            int dispatched = 0;
            context.OnSqlDispatch += _ => dispatched++;
            var rows = new[] { new Row("7", null), new Row("invalid", null) };

            var error = await Assert.ThrowsAsync<TypeAdaptationException>(() =>
                gateway.ExecuteBatchAsync(template, rows, session: session));

            Assert.Equal(TypeAdaptationReasonCode.ConversionRejected, error.ReasonCode);
            Assert.Equal(0, dispatched);
            Assert.Same(transaction, session.Transaction);
            session.Rollback();
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
        }

        [Fact]
        public void Compilation_RejectsDuplicateColumnsAndCustomTranslators()
        {
            using var context = new QueryExecutionContext(CreateFactory(), new SqliteQueryTranslator());
            using var custom = new QueryExecutionContext(CreateFactory(), new CustomTranslator());

            Assert.Throws<ArgumentException>(() => new DatabaseGateway(context).CompileInsert<Row>(
                "Inventory", map => map.Value("Id", row => row.Detail).Value("Id", row => row.Detail)));
            Assert.Throws<NotSupportedException>(() => new DatabaseGateway(custom).CompileInsert<Row>(
                "Inventory", map => map.Value("Id", row => row.Detail)));
        }

        [Fact]
        public async Task EmptyCancelledAndForeignBatches_DoNotReadRowsOrOpenConnections()
        {
            var factory = CreateFactory();
            var otherFactory = CreateFactory();
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            using var other = new QueryExecutionContext(otherFactory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            int selections = 0;
            var template = gateway.CompileInsert<Row>("Inventory", map => map
                .Value("Detail", row => { selections++; return row.Detail; }));
            var rows = new[] { new Row("7", 12) };

            Assert.Equal(0, await gateway.ExecuteBatchAsync(template, Array.Empty<Row>()));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                gateway.ExecuteBatchAsync(template, rows, ct: new CancellationToken(true)));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new DatabaseGateway(other).ExecuteBatchAsync(template, rows));

            Assert.Equal(0, selections);
            Assert.Equal(0, factory.CreateCalls);
            Assert.Equal(0, otherFactory.CreateCalls);
        }

        private static FakeNonQueryConnectionFactory CreateFactory() =>
            new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });

        private sealed class Row
        {
            public Row(string quantity, object detail) { Quantity = quantity; Detail = detail; }
            public string Quantity { get; }
            public object Detail { get; }
        }

        private sealed class CustomTranslator : IDbQueryTranslator
        {
            public DatabaseQuery Translate(QueryModel model) => new SqliteQueryTranslator().Translate(model);
        }
    }
}
