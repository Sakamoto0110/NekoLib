using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;
using Xunit;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class DtoPlanConcurrencyTests
    {
        private const int Readers = 8;

        [Fact]
        public async Task ConcurrentColdReads_PublishEachProjectionOnceAndKeepBothAvailable()
        {
            Assert.Equal(-1, LastPublication<InventoryRow>());

            await ReadConcurrently(firstId: 1, includeRevision: false);
            Assert.Equal(0, LastPublication<InventoryRow>());

            await ReadConcurrently(firstId: 101, includeRevision: true);
            Assert.Equal(1, LastPublication<InventoryRow>());

            await ReadItem(201, includeRevision: false);
            await ReadItem(202, includeRevision: true);
            Assert.Equal(1, LastPublication<InventoryRow>());
        }

        [Fact]
        public async Task ConcurrentSchemasOfEqualWidth_KeepOrderTypeAndColumnCaseDistinct()
        {
            Assert.Equal(-1, LastPublication<ProjectionRow>());
            var rows = await ColdWave<ProjectionRow>(ReadProjection);
            Assert.Equal(Enumerable.Range(1, Readers), rows.Select(row => row.Id));
            Assert.Equal(3, LastPublication<ProjectionRow>());

            for (int i = 0; i < 4; i++)
                await ReadProjection(i, null);
            Assert.Equal(3, LastPublication<ProjectionRow>());
        }

        [Fact]
        public async Task CyclicProjections_ReusePlansEvenWhenMoreThanEightShapesCompete()
        {
            for (int i = 0; i < 64; i++)
                await ReadShape<CyclicRow>(i, i % 8);
            Assert.Equal(7, LastPublication<CyclicRow>());

            const int reads = 576;
            foreach (int shapes in new[] { 9, 12, 16, 24 })
            {
                int before = LastPublication<CyclicRow>();
                for (int i = 0; i < reads; i++)
                    await ReadShape<CyclicRow>(i, i % shapes);

                int builds = LastPublication<CyclicRow>() - before;
                Assert.InRange(builds, 1, shapes == 9 ? reads / 2 : reads - 1);
            }
        }

        [Fact]
        public async Task FullCache_ConcurrentReadersPublishTheNinthShapeOnce()
        {
            for (int i = 0; i < 8; i++)
                await ReadShape<OverflowRow>(i, i);
            Assert.Equal(7, LastPublication<OverflowRow>());

            await ColdWave((i, wait) => ReadShape<OverflowRow>(i, 8, wait));
            Assert.Equal(8, LastPublication<OverflowRow>());
            await ReadShape<OverflowRow>(42, 8);
            Assert.Equal(8, LastPublication<OverflowRow>());
        }

        private static async Task<T> ReadShape<T>(int id, int shape, Action wait = null)
            where T : ProjectionRow, new()
        {
            string alias = "Extra" + shape;
            bool idFirst = (shape & 1) == 0;
            var columns = idFirst ? new[] { "Id", alias } : new[] { alias, "Id" };
            var values = idFirst ? new object[] { id, -1 } : new object[] { -1, id };
            var reader = new FakeDataReader(columns, new[] { typeof(int), typeof(int) }, values)
            {
                OnFirstGetName = wait
            };
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Reader = reader });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var row = Assert.Single(await gateway.GetDto<T>(new QueryBuilder().Select(columns).From("Inventory")));
            Assert.Equal(id, row.Id);
            return row;
        }

        public sealed class CyclicRow : ProjectionRow { }
        public sealed class OverflowRow : ProjectionRow { }

        private static async Task<ProjectionRow> ReadProjection(int index, Action wait)
        {
            int id = index + 1;
            string name = "row-" + id;
            var reader = (index % 4) switch
            {
                0 => new FakeDataReader(new[] { "Id", "Name" }, new[] { typeof(int), typeof(string) },
                    new object[] { id, name }),
                1 => new FakeDataReader(new[] { "Name", "Id" }, new[] { typeof(string), typeof(int) },
                    new object[] { name, id }),
                2 => new FakeDataReader(new[] { "Id", "Name" }, new[] { typeof(long), typeof(string) },
                    new object[] { (long)id, name }),
                _ => new FakeDataReader(new[] { "ID", "Name" }, new[] { typeof(int), typeof(string) },
                    new object[] { id, name })
            };
            reader.OnFirstGetName = wait;
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Reader = reader });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var row = Assert.Single(await gateway.GetDto<ProjectionRow>(new QueryBuilder().Select().From("Inventory")));
            Assert.Equal(id, row.Id);
            Assert.Equal(name, row.Name);
            return row;
        }

        private static async Task ReadConcurrently(int firstId, bool includeRevision)
        {
            var rows = await ColdWave((index, wait) => ReadItem(firstId + index, includeRevision, wait));
            Assert.Equal(Enumerable.Range(firstId, Readers), rows.Select(row => row.Id));
        }

        private static async Task<T[]> ColdWave<T>(Func<int, Action, Task<T>> read)
        {
            // All participants reach the first schema name before any can publish.
            using var barrier = new Barrier(Readers);
            void WaitForOtherReaders()
            {
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("The cold readers did not reach the first column together.");
            }

            var tasks = new Task<T>[Readers];
            for (int i = 0; i < Readers; i++)
            {
                int index = i;
                tasks[i] = Task.Factory.StartNew(
                    () => read(index, WaitForOtherReaders),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
            }

            var pending = Task.WhenAll(tasks);
            Assert.Same(pending, await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(30))));
            T[] rows = await pending;
            Assert.Equal(1L, barrier.CurrentPhaseNumber);
            Assert.Equal(Readers, rows.Distinct().Count());
            return rows;
        }

        private static async Task<InventoryRow> ReadItem(int id, bool includeRevision, Action onFirstName = null)
        {
            string name = "item-" + id;
            string[] columns = includeRevision ? new[] { "Id", "Name", "Revision" } : new[] { "Id", "Name" };
            Type[] types = includeRevision
                ? new[] { typeof(int), typeof(string), typeof(int) }
                : new[] { typeof(int), typeof(string) };
            object[] values = includeRevision ? new object[] { id, name, id + 1 } : new object[] { id, name };
            var reader = new FakeDataReader(columns, types, values) { OnFirstGetName = onFirstName };
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Reader = reader });
            using var context = new QueryExecutionContext(factory, new SqliteQueryTranslator());
            var gateway = new DatabaseGateway(context);
            var query = new QueryBuilder().Select(columns).From("Inventory");

            var row = Assert.Single(await gateway.GetDto<InventoryRow>(query));
            Assert.Equal(id, row.Id);
            Assert.Equal(name, row.Name);
            Assert.Equal(includeRevision ? id + 1 : 0, row.Revision);
            return row;
        }

        private static int LastPublication<T>()
        {
            // A cold build and a cache hit can both inspect the schema exactly once.
            // Read the publication cursor for this test's private DTO cache only.
            var cache = typeof(DatabaseGateway).Assembly
                .GetType("NekoLib.Data.Mapping.ReaderDtoMapper+PlanCache`1", throwOnError: true)
                .MakeGenericType(typeof(T));
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            Assert.Equal(8, ((Array)cache.GetField("Plans", flags).GetValue(null)).Length);
            return (int)cache.GetField("_next", flags).GetValue(null);
        }

        public class ProjectionRow
        {
            public int Id { get; set; }
            public string Name { get; set; }
        }

        public sealed class InventoryRow : ProjectionRow
        {
            public int Revision { get; set; }
        }
    }
}
