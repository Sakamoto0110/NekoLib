using System;
using System.Data.SqlTypes;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;
using Xunit;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class FilteredTemplateTests
    {
        [Fact]
        public async Task Update_BindsNewAndOldValuesForTheSameColumnInSqlOrder()
        {
            var factory = CreateFactory();
            var options = new DatabaseGatewayOptions { ParameterBindingMode = DbParameterBindingMode.Positional };
            using var context = new QueryExecutionContext(factory, new SqlServerQueryTranslator(), options);
            var gateway = new DatabaseGateway(context);
            var template = gateway.CompileUpdate<Row>("Inventory", map => map
                .Set("Quantity", row => row.New)
                .WhereEqual("Quantity", row => row.Old, p => p.AllowPromotion(TypePromotions.StringToInt32))
                .WhereEqual("Id", row => row.Id)
                .WhereNull("Removed")
                .CommandTimeout(13));

            var rows = new[] { new Row { Id = 27, Old = "8", New = 12 } };
            Assert.Equal(1, await gateway.ExecuteBatchAsync(template, rows, DbBatchMode.PreferNative));

            var command = factory.LastConnection.LastCommand;
            Assert.Equal("UPDATE Inventory SET Quantity = ? WHERE Quantity = ? AND Id = ? AND Removed IS NULL",
                command.CommandText);
            Assert.Equal(13, command.CommandTimeout);
            Assert.Equal(3, command.Parameters.Count);
            Assert.Equal(12, command.Parameters[0].Value);
            Assert.Equal(8, command.Parameters[1].Value);
            Assert.Equal(27, command.Parameters[2].Value);

            rows[0].New = null;
            Assert.Equal(1, await gateway.ExecuteBatchAsync(template, rows));
            Assert.Same(DBNull.Value, factory.LastConnection.LastCommand.Parameters[0].Value);
        }

        [Fact]
        public void Compilation_RequiresEqualityFiltersAndUniqueUpdateAssignments()
        {
            using var context = new QueryExecutionContext(CreateFactory(), new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);

            Assert.Throws<InvalidOperationException>(() => gateway.CompileDelete<Row>("Inventory", _ => { }));
            Assert.Throws<InvalidOperationException>(() => gateway.CompileDelete<Row>("Inventory",
                map => map.WhereNotNull("Removed")));
            Assert.Throws<InvalidOperationException>(() => gateway.CompileUpdate<Row>("Inventory",
                map => map.Set("Quantity", row => row.New).WhereNull("Removed")));
            Assert.Throws<InvalidOperationException>(() => gateway.CompileUpdate<Row>("Inventory",
                map => map.WhereEqual("Id", row => row.Id)));
            Assert.Throws<ArgumentException>(() => gateway.CompileUpdate<Row>("Inventory",
                map => map.Set("Quantity", row => row.New).Set("Quantity", row => row.Old)
                    .WhereEqual("Id", row => row.Id)));
        }

        [Fact]
        public async Task NullEqualityOnALaterRow_PreventsAllWritesAndLeavesTheCallerInControl()
        {
            var factory = CreateFactory();
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var delete = gateway.CompileDelete<Row>("Inventory", map => map
                .WhereEqual("Id", row => row.Id).WhereNotNull("Removed"));
            using var session = await gateway.OpenSessionAsync();
            session.BeginTransaction();
            var transaction = session.Transaction;
            int dispatched = 0;
            context.OnSqlDispatch += _ => dispatched++;

            foreach (object invalid in new object[]
            {
                null, DBNull.Value, SqlInt32.Null,
                new DbParameterSpec(null), new DbParameterSpec(DBNull.Value), new DbParameterSpec(SqlInt32.Null)
            })
            {
                var rows = new[] { new Row { Id = 1 }, new Row { Id = invalid } };
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    gateway.ExecuteBatchAsync(delete, rows, session: session));
            }

            Assert.Equal(0, dispatched);
            Assert.Same(transaction, session.Transaction);
            Assert.Equal(0, factory.LastConnection.LastTransaction.CommitCalls);
            session.Rollback();
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
        }

        [Fact]
        public async Task Delete_ProviderFailureRollsBackTheGatewayTransaction()
        {
            var failure = new InvalidOperationException("Delete failed.");
            int commands = 0;
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand
            {
                Result = 1,
                ExecuteException = ++commands == 2 ? failure : null
            });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var delete = gateway.CompileDelete<Row>("Inventory", map => map
                .WhereEqual("Id", row => row.Id).WhereNotNull("Removed"));
            var rows = new[] { new Row { Id = 1 }, new Row { Id = 2 }, new Row { Id = 3 } };

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                gateway.ExecuteBatchAsync(delete, rows));

            Assert.Same(failure, error);
            Assert.Equal(2, commands);
            var command = factory.LastConnection.LastCommand;
            Assert.Equal("DELETE FROM Inventory WHERE Id = @p1 AND Removed IS NOT NULL", command.CommandText);
            Assert.Equal(2, command.Parameters["@p1"].Value);
            Assert.Equal(1, factory.LastConnection.LastTransaction.RollbackCalls);
            Assert.Equal(0, factory.LastConnection.LastTransaction.CommitCalls);
        }

        private static FakeNonQueryConnectionFactory CreateFactory() =>
            new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 1 });

        private sealed class Row
        {
            public object Id { get; set; }
            public object Old { get; set; }
            public object New { get; set; }
        }
    }
}
