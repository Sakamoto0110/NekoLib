using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Mapping;
using NekoLib.Data.Query;
using Xunit;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class DtoPlanReuseTests
    {
        [Fact]
        public async Task BufferedAndCallbackReads_CheckTheSchemaOncePerNonemptyResult()
        {
            var empty = Rows(0);
            var buffered = Rows(32);
            var callback = Rows(32);
            using var context = CreateContext(Rows(1), empty, buffered, callback);
            var gateway = new DatabaseGateway(context);
            var query = new QueryBuilder().Select().From("Inventory");
            await gateway.GetDto<Item>(query);

            Assert.Empty(await gateway.GetDto<Item>(query));
            Assert.Equal(0, empty.GetNameCalls);
            Assert.Equal(0, empty.GetFieldTypeCalls);

            var items = await gateway.GetDto<Item>(query);
            AssertMappedOnce(buffered, items);

            var observed = new List<Item>();
            await gateway.ReadDto<Item>(query, observed.Add);
            AssertMappedOnce(callback, observed);
            Assert.NotSame(items[0], observed[0]);
        }

#if NET9_0_OR_GREATER
        [Fact]
        public async Task Streaming_ChecksTheSchemaOnceAndYieldsIndependentRows()
        {
            var reader = Rows(32);
            using var context = CreateContext(Rows(1), reader);
            var gateway = new DatabaseGateway(context);
            var query = new QueryBuilder().Select().From("Inventory");
            await gateway.GetDto<Item>(query);

            var items = new List<Item>();
            await foreach (var item in gateway.StreamDto<Item>(query))
                items.Add(item);

            AssertMappedOnce(reader, items);
        }
#endif

        [Fact]
        public async Task RepeatedTemplateReads_MapTheCurrentColumnOrderEvenWhenAnEarlierSchemaReturns()
        {
            var reversed = new FakeDataReader(new[] { "Name", "Id" }, new[] { typeof(string), typeof(int) },
                new object[] { "middle", 22 });
            var restored = new FakeDataReader(new[] { "Id", "Name" }, new[] { typeof(int), typeof(string) },
                new object[] { 33, "last" });
            using var context = CreateContext(Rows(1), reversed, restored);
            var lookup = new DatabaseGateway(context).CompileSelect<int>("Inventory",
                q => q.Select("*").WhereEqual("Id", id => id));

            var first = Assert.Single(await lookup.GetDto<Item>(1));
            var middle = Assert.Single(await lookup.GetDto<Item>(22));
            var last = Assert.Single(await lookup.GetDto<Item>(33));

            Assert.Equal(1, first.Id);
            Assert.Equal("item-1", first.Name);
            Assert.Equal(22, middle.Id);
            Assert.Equal("middle", middle.Name);
            Assert.Equal(33, last.Id);
            Assert.Equal("last", last.Name);
            Assert.Equal(restored.FieldCount, restored.GetNameCalls);
            Assert.Equal(restored.FieldCount, restored.GetFieldTypeCalls);
        }

        [Fact]
        public async Task NullMappingErrors_UseTheCurrentFieldTypeAndExecutionPolicy()
        {
            using var context = CreateContext(NullId(typeof(long)), NullId(typeof(string)),
                NullId(typeof(string)), NullId(typeof(long)));
            var gateway = new DatabaseGateway(context);
            var query = new QueryBuilder().Select("Id").From("Inventory");

            var first = await Assert.ThrowsAsync<DataMappingException>(() => gateway.GetDto<Item>(query));
            Assert.Equal(typeof(long), first.SourceType);
            context.Options.MappingFailureMode = DataMappingFailureMode.Lenient;
            Assert.Equal(0, Assert.Single(await gateway.GetDto<Item>(query)).Id);

            context.Options.MappingFailureMode = DataMappingFailureMode.Strict;
            var changed = await Assert.ThrowsAsync<DataMappingException>(() => gateway.GetDto<Item>(query));
            Assert.Equal("ID", changed.ColumnName);
            Assert.Equal("Id", changed.PropertyName);
            Assert.Equal(typeof(string), changed.SourceType);
            Assert.Equal(typeof(int), changed.TargetType);
            Assert.IsType<InvalidCastException>(changed.InnerException);
            var restored = await Assert.ThrowsAsync<DataMappingException>(() => gateway.GetDto<Item>(query));
            Assert.Equal(typeof(long), restored.SourceType);
        }

        [Fact]
        public async Task CachedBindings_UseTheCurrentExecutionForReadAdaptationEvents()
        {
            using var context = CreateContext(TemporalRow(), TemporalRow());
            var gateway = new DatabaseGateway(context);
            var events = new List<TypeAdaptationEventArgs>();
            gateway.OnTypeAdaptation += events.Add;
            var query = new QueryBuilder().Select("OccurredAt").From("History");

            await gateway.GetDto<HistoryEntry>(query);
            await gateway.GetDto<HistoryEntry>(query);

            Assert.Equal(2, events.Count);
            Assert.NotEqual(events[0].CorrelationId, events[1].CorrelationId);
        }

        [Fact]
        public async Task ChangingRulesDuringRead_AffectsOnlyTheNextExecution()
        {
            var first = TemporalRow();
            using var context = CreateContext(first, TemporalRow());
            var gateway = new DatabaseGateway(context);
            var query = new QueryBuilder().Select("OccurredAt").From("History");
            var rules = context.Options.AutomaticMaterializationRules;
            rules.Clear();
            rules.Add(TypeMaterializations.StringToDateTimeOffsetRoundTrip);
            var current = new List<HistoryEntry>();
            first.BeforeReadAsync = rules.Clear;

            await gateway.ReadDto<HistoryEntry>(query, current.Add);

            Assert.Single(current);
            var error = await Assert.ThrowsAsync<DataMappingException>(
                () => gateway.GetDto<HistoryEntry>(query));
            Assert.Equal(TypeAdaptationReasonCode.MaterializationRuleMissing,
                error.AdaptationFailure.ReasonCode);
        }

#if NET9_0_OR_GREATER
        [Fact]
        public async Task SchemaEviction_DoesNotChangeAnActiveReader()
        {
            var original = new FakeDataReader(new[] { "Id" }, new[] { typeof(int) },
                new object[] { 1 }, new object[] { 2 });
            using var outer = CreateContext(original);
            var query = new QueryBuilder().Select().From("Inventory");
            var seen = new List<int>();
            var gateway = new DatabaseGateway(outer);
            await foreach (var item in gateway.StreamDto<EvictionRow>(query))
            {
                seen.Add(item.Id);
                if (item.Id != 1)
                    continue;
                for (int i = 0; i < 16; i++)
                {
                    var reader = new FakeDataReader(new[] { "Extra" + i, "Id" },
                        new[] { typeof(string), typeof(int) }, new object[] { "ignored", i });
                    using var nested = CreateContext(reader);
                    var result = await new DatabaseGateway(nested).GetDto<EvictionRow>(query);
                    Assert.Equal(i, Assert.Single(result).Id);
                }
            }
            Assert.Equal(new[] { 1, 2 }, seen);
        }

        public sealed class EvictionRow
        {
            public int Id { get; set; }
        }

#endif

        private static QueryExecutionContext CreateContext(params FakeDataReader[] readers)
        {
            var pending = new Queue<FakeDataReader>(readers);
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Reader = pending.Dequeue() });
            return new QueryExecutionContext(factory, new SqliteQueryTranslator());
        }

        private static FakeDataReader Rows(int count)
        {
            var rows = new object[count][];
            for (int i = 0; i < count; i++)
                rows[i] = new object[] { i + 1, "item-" + (i + 1) };
            return new FakeDataReader(new[] { "Id", "Name" }, new[] { typeof(int), typeof(string) }, rows);
        }

        private static FakeDataReader NullId(Type type) =>
            new FakeDataReader(new[] { "ID" }, new[] { type }, new object[] { DBNull.Value });

        private static FakeDataReader TemporalRow() =>
            new FakeDataReader(new[] { "OccurredAt" }, new[] { typeof(string) },
                new object[] { "2026-08-27T10:30:00.0000000-03:00" });

        private static void AssertMappedOnce(FakeDataReader reader, List<Item> items)
        {
            Assert.Equal(reader.FieldCount, reader.GetNameCalls);
            Assert.Equal(reader.FieldCount, reader.GetFieldTypeCalls);
            Assert.Equal(32, items.Count);
            Assert.Equal(items.Count, new HashSet<Item>(items).Count);
            for (int i = 0; i < items.Count; i++)
            {
                Assert.Equal(i + 1, items[i].Id);
                Assert.Equal("item-" + (i + 1), items[i].Name);
            }
        }

        public sealed class Item
        {
            public int Id { get; set; }
            public string Name { get; set; }
        }

        public sealed class HistoryEntry
        {
            public DateTimeOffset OccurredAt { get; set; }
        }
    }
}
