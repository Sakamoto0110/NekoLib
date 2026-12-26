using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using NekoLib.Data.Gateway;
using NekoLib.Data.Query;
using Xunit;
using Xunit.Abstractions;

namespace NekoLib.Data.Tests.Unit.Gateway
{
    public sealed class QueryObservationDemandTests
    {
        private const string Sql = "INSERT INTO Customers (Name) VALUES (@name)";
#if NET9_0_OR_GREATER
        private readonly ITestOutputHelper _output;
#endif

        public QueryObservationDemandTests(ITestOutputHelper output)
        {
#if NET9_0_OR_GREATER
            _output = output;
#endif
        }

        [Fact]
        public async Task ValueResult_UsesCurrentSubscribersAndOptInPayload()
        {
            var options = new DatabaseGatewayOptions
            {
                EmitRawSqlInEvents = true,
                IncludeCommandResultInSuccessEvents = true
            };
            using var context = CreateContext(options);
            var gateway = new DatabaseGateway(context);
            var notifications = new List<DbQuerySuccessEventArgs>();
            Action<DbQueryEventArgs> subscribeDuringDispatch = _ => context.OnSuccess += notifications.Add;
            context.OnSqlDispatch += subscribeDuringDispatch;

            Assert.Equal(19, await gateway.Insert(Sql));
            DbQuerySuccessEventArgs first = Assert.Single(notifications);
            Assert.Equal(Sql, first.RawSqlQuery);
            Assert.Equal(19, Assert.IsType<int>(first.Result));

            options.EmitRawSqlInEvents = false;
            options.IncludeCommandResultInSuccessEvents = false;
            context.OnSqlDispatch -= subscribeDuringDispatch;
            Assert.Equal(19, await gateway.Insert(Sql));
            Assert.Equal("[SQL redacted]", notifications[1].RawSqlQuery);
            Assert.Null(notifications[1].Result);

            context.OnSuccess -= notifications.Add;
            Assert.Equal(19, await gateway.Insert(Sql));
            Assert.Equal(2, notifications.Count);
        }

#if NET9_0_OR_GREATER
        [Fact]
        public async Task ValueResult_AllocationsFollowDiagnosticDemand()
        {
            var options = new DatabaseGatewayOptions { EmitRawSqlInEvents = true };
            using var context = CreateContext(options);
            var gateway = new DatabaseGateway(context);
            using DbSession session = await gateway.OpenSessionAsync();
            var parameters = new Dictionary<string, object> { ["@name"] = "Synthetic" };
            Func<Task<int>> execute = () => gateway.Insert(Sql, parameters, session);

            var relay = new QuerySuccessRelay();
            var disabled = await MeasureAsync("disabled", execute);
            context.OnSuccess += relay.Forward;
            var forwardingOnly = await MeasureAsync("external forwarding only", execute);

            DbQuerySuccessEventArgs observed = null;
            int activeCalls = 0;
            relay.Destination += entry =>
            {
                observed = entry;
                activeCalls++;
            };
            var redacted = await MeasureAsync("active with result redacted", execute);
            Assert.Equal(Sql, observed.RawSqlQuery);
            Assert.Null(observed.Result);

            options.IncludeCommandResultInSuccessEvents = true;
            var enabled = await MeasureAsync("active with result enabled", execute);
            Assert.Equal(19, Assert.IsType<int>(observed.Result));
            Assert.Equal(2 * (WarmupCount + IterationCount), activeCalls);

            Assert.True(disabled < forwardingOnly);
            Assert.True(redacted < enabled, "A redacted value result should not be boxed.");
        }

        private const int WarmupCount = 4000;
        private const int IterationCount = 50000;

        private async Task<double> MeasureAsync(string mode, Func<Task<int>> execute)
        {
            for (int iteration = 0; iteration < WarmupCount; iteration++)
                await execute();

            int gen0Before = GC.CollectionCount(0);
            int gen1Before = GC.CollectionCount(1);
            int gen2Before = GC.CollectionCount(2);
            int thread = Environment.CurrentManagedThreadId;
            long start = Stopwatch.GetTimestamp();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < IterationCount; iteration++)
                await execute();

            double bytesPerOperation = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) /
                (double)IterationCount;
            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            Assert.Equal(thread, Environment.CurrentManagedThreadId);
            _output.WriteLine(
                $"{mode}: {bytesPerOperation:F1} B/write, {elapsed.TotalMilliseconds:F1} ms, " +
                $"GC deltas {GC.CollectionCount(0) - gen0Before}/{GC.CollectionCount(1) - gen1Before}/{GC.CollectionCount(2) - gen2Before}");
            return bytesPerOperation;
        }

        private sealed class QuerySuccessRelay
        {
            internal event Action<DbQuerySuccessEventArgs> Destination;

            internal void Forward(DbQuerySuccessEventArgs entry)
            {
                Destination?.Invoke(entry);
            }
        }
#endif

        private static QueryExecutionContext CreateContext(DatabaseGatewayOptions options)
        {
            var factory = new FakeNonQueryConnectionFactory(() => new FakeNonQueryCommand { Result = 19 });
            return new QueryExecutionContext(factory, new SqliteQueryTranslator(), options);
        }
    }
}
