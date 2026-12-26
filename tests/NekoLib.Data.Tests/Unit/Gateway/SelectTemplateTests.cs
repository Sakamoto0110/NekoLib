using System;
using System.Collections.Generic;
using System.Data.SqlTypes;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;
using Xunit;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class SelectTemplateTests
    {
        [Fact]
        public async Task OneCompilation_BindsFreshArgumentsAndMapsRawAndTypedRowsInTheCallerTransaction()
        {
            int id = 7;
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand
            {
                Reader = new FakeDataReader(new[] { "Id", "Detail" }, new[] { typeof(int), typeof(string) },
                    new object[] { id, id == 7 ? "first" : "second" })
            });
            using var context = new QueryExecutionContext(factory, new SqlServerQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var generated = new List<DbQueryEventArgs>();
            var dispatched = new List<DbQueryEventArgs>();
            var successes = new List<DbQuerySuccessEventArgs>();
            context.OnSqlGenerated += generated.Add;
            context.OnSqlDispatch += dispatched.Add;
            context.OnSuccess += _ => throw new InvalidOperationException("Observer failed.");
            context.OnSuccess += successes.Add;

            var lookup = gateway.CompileSelect<Args>("Inventory", q => q.Select("Id", "Detail")
                .WhereEqual("Id", a => a.Id, p => p.AllowPromotion(TypePromotions.StringToInt32))
                .WhereNotNull("Detail").WhereNull("Removed").OrderBy("Id").Top(1).CommandTimeout(13));

            Assert.Equal("[SQL redacted]", Assert.Single(generated).RawSqlQuery);
            Assert.Equal(0, factory.CreateCalls);
            using var session = await gateway.OpenSessionAsync();
            session.BeginTransaction();
            var args = new Args { Id = "7" };
            var raw = Assert.Single(await lookup.GetRaw(args, session));
            var first = factory.LastConnection.LastCommand;
            Assert.Equal("SELECT TOP (1) Id, Detail FROM Inventory WHERE Id = @p1 " +
                "AND Detail IS NOT NULL AND Removed IS NULL ORDER BY Id", first.CommandText);
            Assert.Equal(13, first.CommandTimeout);
            Assert.Equal(7, first.Parameters["@p1"].Value);
            Assert.Equal("7", raw["Id"].Value);
            Assert.Equal("first", raw["Detail"].Value);
            Assert.Same(session.Transaction, first.Transaction);

            id = 8;
            args.Id = "8";
            var dto = Assert.Single(await lookup.GetDto<InventoryDto>(args, session));
            var second = factory.LastConnection.LastCommand;
            Assert.Equal(8, dto.Id);
            Assert.Equal("second", dto.Detail);
            Assert.Equal(8, second.Parameters["@p1"].Value);
            Assert.Equal(7, first.Parameters["@p1"].Value);
            Assert.Same(session.Transaction, second.Transaction);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Single(generated);
            Assert.Equal(2, dispatched.Count);
            Assert.All(dispatched, e => Assert.Equal("[SQL redacted]", e.RawSqlQuery));
            Assert.Equal(2, successes.Count);
            Assert.All(successes, e =>
            {
                Assert.Equal("[SQL redacted]", e.RawSqlQuery);
                Assert.Null(e.Result);
            });
            Assert.Equal(2, context.GetObserverFailures().Count);
            session.Rollback();
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
        }

        [Fact]
        public async Task NullEquality_IsRejectedBeforeDispatchEvenAfterPromotion()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand());
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            int dispatched = 0;
            context.OnSqlDispatch += _ => dispatched++;
            var lookup = gateway.CompileSelect<Args>("Inventory", q => q.Select("Id").WhereEqual("Id", a => a.Id));

            foreach (object value in new object[] { null, DBNull.Value, SqlInt32.Null,
                new DbParameterSpec(null), new DbParameterSpec(DBNull.Value), new DbParameterSpec(SqlInt32.Null) })
            {
                await Assert.ThrowsAsync<ArgumentException>(() => lookup.GetRaw(new Args { Id = value }));
            }

            var rule = new TypePromotionRule("null-spec", typeof(string), typeof(DbParameterSpec),
                _ => new DbParameterSpec(null));
            var promoted = gateway.CompileSelect<Args>("Inventory", q => q.Select("Id")
                .WhereEqual("Id", a => a.Id, p => p.AllowPromotion(rule)));
            await Assert.ThrowsAsync<ArgumentException>(() => promoted.GetDto<InventoryDto>(new Args { Id = "7" }));
            Assert.Equal(0, dispatched);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CancellationDuringPromotion_StopsBeforeDispatch(bool useDto)
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand());
            using var context = new QueryExecutionContext(factory, new SqlServerQueryTranslator());
            var gateway = new DatabaseGateway(context);
            using var cancellation = new CancellationTokenSource();
            int dispatched = 0;
            context.OnSqlDispatch += _ => dispatched++;
            gateway.OnTypeAdaptation += _ => cancellation.Cancel();
            var lookup = gateway.CompileSelect<string>("Inventory", q => q.Select("Id")
                .WhereEqual("Id", id => id, p => p.AllowPromotion(TypePromotions.StringToInt32)));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                if (useDto)
                    await lookup.GetDto<InventoryDto>("7", ct: cancellation.Token);
                else
                    await lookup.GetRaw("7", ct: cancellation.Token);
            });

            Assert.True(cancellation.IsCancellationRequested);
            Assert.Equal(0, dispatched);
            Assert.Equal(0, factory.LastConnection.LastCommand.ExecuteReaderAsyncCalls);
        }

        [Fact]
        public async Task CancellationForeignSessionsAndDisposal_AreCheckedBeforeSelectors()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand());
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            using var other = new QueryExecutionContext(
                new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand()), new SqliteQueryTranslator());
            using var foreign = await new DatabaseGateway(other).OpenSessionAsync();
            int selected = 0;
            var lookup = new DatabaseGateway(context).CompileSelect<int>("Inventory", q => q
                .Select("Id").WhereEqual("Id", id => { selected++; return id; }));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                lookup.GetRaw(7, ct: new CancellationToken(true)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => lookup.GetDto<InventoryDto>(7, foreign));
            context.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => lookup.GetRaw(7));
            Assert.Equal(0, selected);
            Assert.Equal(0, factory.CreateCalls);
        }

        [Fact]
        public void Compilation_RequiresOneProjectionBeforeFiltersAndABuiltInTranslator()
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand());
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            using var custom = new QueryExecutionContext(
                new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand()), new CustomTranslator());
            var gateway = new DatabaseGateway(context);

            Assert.Throws<InvalidOperationException>(() => gateway.CompileSelect<int>("Inventory", _ => { }));
            Assert.Throws<InvalidOperationException>(() =>
                gateway.CompileSelect<int>("Inventory", q => q.WhereEqual("Id", id => id).Select("Id")));
            Assert.Throws<InvalidOperationException>(() =>
                gateway.CompileSelect<int>("Inventory", q => q.Select("Id").Select("Detail")));
            Assert.Throws<NotSupportedException>(() =>
                new DatabaseGateway(custom).CompileSelect<int>("Inventory", q => q.Select("Id")));
        }

        private sealed class Args { public object Id { get; set; } }

        public sealed class InventoryDto
        {
            public int Id { get; set; }
            public string Detail { get; set; }
        }

        private sealed class CustomTranslator : IDbQueryTranslator
        {
            public DatabaseQuery Translate(QueryModel model) => new SqliteQueryTranslator().Translate(model);
        }
    }
}
