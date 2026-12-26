using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Runtime;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Tests.Unit.Fakes;
using Xunit;
using Adapter = NekoLib.Navigation.Tests.Unit.PageNavBootstrapLifetimeTests.TrackingPlatformAdapter;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class HostBindingRegressionTests
    {
        private static PageNavBootstrap Build(object surface) =>
            PageNavBootstrap.Use<Adapter>(surface)
                .ConfigurePages(p =>
                {
                    p.Register<StubA>();
                    p.Register<StubB>();
                    p.Register<StubBlockingShutdownPage>();
                });

        [Fact]
        public async Task Start_ReentrantSameSurface_OnlyOuterCanAllocate()
        {
            var surface = new object();
            var innerConfigured = false;
            try
            {
                var outer = Build(surface).ConfigureServices((_, __) =>
                {
                    Assert.Throws<InvalidOperationException>(() =>
                        Build(surface).ConfigureServices((s, p) => innerConfigured = true).Start());
                }).Start();
                Assert.False(innerConfigured);
                Assert.Same(outer.Session, NavigationService.Session);
            }
            finally { await NavigationService.Shutdown(); }
        }

        [Fact]
        public async Task Start_DuringAdmittedOperation_RejectsBeforeCallbacks()
        {
            var surface = new object();
            var configured = false;
            Build(surface).Start();
            StubBlockingShutdownPage page = null;
            try
            {
                await NavigationService.SwitchPage<StubBlockingShutdownPage>();
                page = Assert.IsType<StubBlockingShutdownPage>(NavigationService.CurrentPage);
                var operation = NavigationService.SwitchPage<StubA>();
                Assert.Same(page.LeaveStarted, await Task.WhenAny(page.LeaveStarted, Task.Delay(5000)));
                Assert.Throws<InvalidOperationException>(() =>
                    Build(surface).ConfigureServices((_, __) => configured = true).Start());
                page.ReleaseLeave();
                await operation;
                Assert.False(configured);
            }
            finally
            {
                page?.ReleaseLeave();
                await NavigationService.Shutdown();
            }
        }

        [Fact]
        public async Task OldCallback_AfterRemount_CannotReachReplacement()
        {
            var surface = new object();
            var first = Build(surface).Start();
            var resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task DelayedRequest()
            {
                await resume.Task;
                await first.SwitchPage<StubA>();
            }
            var delayed = DelayedRequest();
            await NavigationService.Shutdown();
            var next = Build(surface).Start();
            try
            {
                await NavigationService.SwitchPage<StubB>();
                resume.SetResult(true);
                await Assert.ThrowsAnyAsync<InvalidOperationException>(() => delayed);
                Assert.IsType<StubB>(NavigationService.CurrentPage);
                Assert.False(next.History.CanGoBack);
            }
            finally { await NavigationService.Shutdown(); }
        }

        [Fact]
        public async Task Expiry_WrongContextCannotRunCallbackOrNavigate()
        {
            var a = RuntimeTestFixture.Build<StubIdle>();
            var b = RuntimeTestFixture.Build<StubIdle>();
            var timer = new PageNavBootstrapLifetimeTests.TrackingTimer();
            var life = timer.CreateLifetime(new PageNavBootstrapLifetimeTests.TrackingObserver());
            await using var hostA = a.Mount(life);
            await using var hostB = b.Mount();
            Assert.Throws<InvalidOperationException>(() => life.ConfigureIdle(TimeSpan.FromSeconds(1), b.Entry));
            Assert.Throws<InvalidOperationException>(() => life.ConfigureSessionTimeout(TimeSpan.FromSeconds(1), b.Entry));
            Assert.Null(hostA.Current);
            Assert.Null(hostB.Current);
        }

        [Fact]
        public async Task Context_CannotBeConsumedByTwoRuntimes()
        {
            var fixture = RuntimeTestFixture.Build<StubIdle>();
            try { Assert.Throws<InvalidOperationException>(() => new NavigationRuntime(fixture.Context)); }
            finally { await fixture.Runtime.DisposeAsync(); }
        }

        [Fact]
        public async Task DestinationChange_OriginalOperationReportsOrigin()
        {
            var first = Build(new object()).Start();
            try
            {
                var seen = 0;
                first.Navigated += (sender, e) =>
                {
                    if (ReferenceEquals(sender, first) && e.BindingId == first.BindingId)
                        seen++;
                };
                var second = Build(new object()).Start();
                try
                {
                    Assert.NotSame(first.Session, second.Session);
                    Assert.Same(second, NavigationService.CurrentHost);
                    await first.SwitchPage<StubA>();
                    Assert.Equal(1, seen);
                    Assert.IsType<StubA>(first.Current);
                    Assert.Null(second.Current);
                }
                finally { await second.Shutdown(); }
            }
            finally { await first.Shutdown(); }
        }

        [Fact]
        public async Task Shutdown_DisposalFailureIsObservableAndPreventsRemount()
        {
            var surface = new object();
            Build(surface).UseInteractionObserver(() => new FailingObserver()).Start();
            var error = await Record.ExceptionAsync(() => NavigationService.Shutdown());
            Assert.NotNull(error);
            Assert.Contains("observer disposal", error.ToString());
            Assert.Throws<InvalidOperationException>(() => Build(surface).Start());
        }

        [Fact]
        public async Task Shutdown_DetachesAndReleasesSubscriber()
        {
            Build(new object()).Start();
            var weak = Subscribe();
            await NavigationService.Shutdown();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(weak.IsAlive);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference Subscribe()
        {
            var marker = new object();
            NavigationService.HistoryChanged += (_, _) => GC.KeepAlive(marker);
            return new WeakReference(marker);
        }

        [Fact]
        public async Task DiscardedBackgroundMask_FailedRemovalStillBlocksSurfaceReuse()
        {
            var f = RuntimeTestFixture.Build<StubIdle>(typeof(StubControllableBackground), typeof(StubLoadingMask));
            var host = f.Mount();
            await host.SwitchPage<StubControllableBackground>();
            var page = Assert.IsType<StubControllableBackground>(host.Current);
            await page.Started;
            var error = f.Host.RemoveViewException = new InvalidOperationException("mask removal");
            Assert.Same(error, await Record.ExceptionAsync(() => host.Shutdown()));
            Assert.True(page.IsDisposed);
            Assert.Throws<InvalidOperationException>(() => NavigationService.TargetHost.Reserve(f.Host));
        }

        [Fact]
        public async Task RuntimeCannotBeAttachedToTwoEntries()
        {
            var f = RuntimeTestFixture.Build<StubIdle>();
            await using var original = f.Mount();
            var duplicate = NavigationService.TargetHost.Reserve(new object());
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    new NavigationEntry(duplicate, f.Runtime, e => new NavigationHost(e), null));
                await original.GoIdleAsync();
                Assert.IsType<StubIdle>(original.Current);
            }
            finally { duplicate.Release(); }
        }

        private sealed class FailingObserver : IInteractionObserverService, IDisposable
        {
            public event Action InteractionDetected { add { } remove { } }
            public void Dispose() => throw new InvalidOperationException("observer disposal");
        }
    }
}
