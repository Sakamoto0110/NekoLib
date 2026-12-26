using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using NekoLib.Core.Logging;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Tests.Unit.Fakes;
using Xunit;
using Xunit.Abstractions;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class NavigationSuccessLogDemandTests
    {
#if NET9_0_OR_GREATER
        private readonly ITestOutputHelper _output;
#endif

        public NavigationSuccessLogDemandTests(ITestOutputHelper output)
        {
#if NET9_0_OR_GREATER
            _output = output;
#endif
        }

        [Fact]
        public async Task FacadeSuccessLog_FollowsHubSubscriptionsAcrossShutdownAndRemount()
        {
            await NavigationService.Shutdown();
            var fixture = RuntimeTestFixture.Build<StubIdle>(typeof(StubA), typeof(StubB));
            var replacement = RuntimeTestFixture.Build<StubIdle>(typeof(StubA));
            var observations = new List<PageLogEntry>();
            int lifecycleCalls = 0;
            try
            {
                fixture.Mount();
                var hub = NavigationService.Events;
                Assert.Same(fixture.Runtime.Events, hub);
                Assert.False(fixture.Context.Diagnostics.IsTracingEnabled);
                await NavigationService.SwitchPage<StubA>();

                NavigationService.Navigated += (_, __) => lifecycleCalls++;
                Assert.False(fixture.Context.Diagnostics.IsTracingEnabled);
                await NavigationService.SwitchPage<StubB>();
                Assert.Equal(1, lifecycleCalls);

                // Both public access paths refer to the mounted runtime's hub.
                hub.NavigationLogged += _ => throw new InvalidOperationException("Observer failed.");
                fixture.Context.Events.NavigationLogged += observations.Add;
                await NavigationService.SwitchPage<StubA>();
                var outcome = Assert.Single(observations);
                Assert.True(outcome.Success);
                Assert.Equal(typeof(StubA), outcome.ToPageType);
                Assert.False(string.IsNullOrEmpty(outcome.RequestId));

                fixture.Context.Events.NavigationLogged -= observations.Add;
                await NavigationService.SwitchPage<StubB>();
                Assert.Single(observations);

                hub.NavigationLogged += observations.Add;
                await NavigationService.Shutdown();
                Assert.Throws<InvalidOperationException>(() => { _ = NavigationService.Events; });
                replacement.Mount();
                Assert.False(replacement.Context.Diagnostics.IsTracingEnabled);
                await NavigationService.SwitchPage<StubA>();
                Assert.Single(observations);
                Assert.Equal(3, lifecycleCalls);
            }
            finally
            {
                await NavigationService.Shutdown();
                await fixture.Runtime.DisposeAsync();
                await replacement.Runtime.DisposeAsync();
            }
        }

        [Fact]
        public async Task Shutdown_AdmittedNavigationUsesLatestSuccessLogSubscriber()
        {
            await NavigationService.Shutdown();
            var fixture = RuntimeTestFixture.Build<StubIdle>(typeof(StubBlockingShutdownPage), typeof(StubA));
            var removed = new List<PageLogEntry>();
            var added = new List<PageLogEntry>();
            StubBlockingShutdownPage page = null;
            try
            {
                fixture.Mount();
                await NavigationService.SwitchPage<StubBlockingShutdownPage>();
                page = Assert.IsType<StubBlockingShutdownPage>(NavigationService.CurrentPage);
                var hub = NavigationService.Events;
                hub.NavigationLogged += removed.Add;

                var navigation = NavigationService.SwitchPage<StubA>();
                var signaled = await Task.WhenAny(page.LeaveStarted, Task.Delay(TimeSpan.FromSeconds(5)));
                Assert.Same(page.LeaveStarted, signaled);
                var shutdown = NavigationService.Shutdown();
                Assert.False(shutdown.IsCompleted);
                hub.NavigationLogged -= removed.Add;
                hub.NavigationLogged += added.Add;

                page.ReleaseLeave();
                await navigation;
                await shutdown;
                Assert.Empty(removed);
                var outcome = Assert.Single(added);
                Assert.True(outcome.Success);
                Assert.Equal(typeof(StubA), outcome.ToPageType);
            }
            finally
            {
                page?.ReleaseLeave();
                await NavigationService.Shutdown();
                await fixture.Runtime.DisposeAsync();
            }
        }

        [Fact]
        public async Task RuntimeSuccessLog_ConfiguredSinkReceivesOutcomeAndMayThrow()
        {
            var fixture = RuntimeTestFixture.Build<StubIdle>(typeof(StubA));
            var logger = new ThrowingLogger();
            var silentContext = new NavigationContext(
                fixture.Host,
                fixture.Services,
                fixture.Registry,
                fixture.Context.Platform,
                NullLogger.Instance);
            Assert.False(silentContext.Diagnostics.IsTracingEnabled);

            var context = new NavigationContext(
                fixture.Host,
                fixture.Services,
                fixture.Registry,
                fixture.Context.Platform,
                logger);
            var runtime = new NavigationRuntime(context);
            try
            {
                Assert.True(context.Diagnostics.IsTracingEnabled);
                await runtime.NavigateAsync(typeof(StubA));
                Assert.IsType<StubA>(runtime.Current);
                Assert.Equal(1, logger.SuccessCalls);
            }
            finally
            {
                await runtime.DisposeAsync();
                await fixture.Runtime.DisposeAsync();
            }
        }

#if NET9_0_OR_GREATER
        [Fact]
        public async Task SuccessLogEmitter_AllocationsFollowMountedConsumerDemand()
        {
            await NavigationService.Shutdown();
            var fixture = RuntimeTestFixture.Build<StubIdle>();
            var page = new StubA();
            Action emit = () => fixture.Context.Diagnostics.EmitSuccess(null, page, NavigationArgs.Empty);
            try
            {
                var disabled = Measure("disabled", emit);
                fixture.Mount();
                var forwardingOnly = Measure("mounted with no log consumer", emit);

                var hub = NavigationService.Events;
                hub.NavigationTrace += IgnoreTrace;
                var traceOnly = Measure("trace consumer only", emit);
                hub.NavigationTrace -= IgnoreTrace;

                int received = 0;
                Action<PageLogEntry> observer = _ => received++;
                hub.NavigationLogged += observer;
                var active = Measure("active facade hub consumer", emit);
                hub.NavigationLogged -= observer;
                var removed = Measure("after unsubscribe", emit);

                Assert.Equal(WarmupCount + IterationCount, received);
                Assert.Equal(0, disabled);
                Assert.Equal(disabled, forwardingOnly);
                Assert.Equal(disabled, traceOnly);
                Assert.Equal(disabled, removed);
                Assert.True(active > forwardingOnly);
            }
            finally
            {
                await NavigationService.Shutdown();
                await fixture.Runtime.DisposeAsync();
            }
        }

        private static void IgnoreTrace(NavigationTraceEvent entry)
        {
        }

        private const int WarmupCount = 4000;
        private const int IterationCount = 50000;

        private double Measure(string mode, Action emit)
        {
            for (int iteration = 0; iteration < WarmupCount; iteration++)
                emit();

            int gen0Before = GC.CollectionCount(0);
            int gen1Before = GC.CollectionCount(1);
            int gen2Before = GC.CollectionCount(2);
            long start = Stopwatch.GetTimestamp();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < IterationCount; iteration++)
                emit();

            double bytesPerOperation = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) /
                (double)IterationCount;
            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            _output.WriteLine(
                $"{mode}: {bytesPerOperation:F1} B/outcome, {elapsed.TotalMilliseconds:F1} ms, " +
                $"GC deltas {GC.CollectionCount(0) - gen0Before}/{GC.CollectionCount(1) - gen1Before}/{GC.CollectionCount(2) - gen2Before}");
            return bytesPerOperation;
        }
#endif

        private sealed class ThrowingLogger : ILogger
        {
            internal int SuccessCalls { get; private set; }

            public void Log(LogLevel level, string message, Exception exception = null, string category = null)
            {
                if (level == LogLevel.Info && category == "Navigation" && message.Contains("StubA"))
                    SuccessCalls++;

                throw new InvalidOperationException("Sink failed.");
            }
        }
    }
}
