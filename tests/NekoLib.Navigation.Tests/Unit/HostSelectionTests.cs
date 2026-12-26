using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NekoLib.Inspection;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Tests.Unit.Fakes;
using Xunit;
using Adapter = NekoLib.Navigation.Tests.Unit.PageNavBootstrapLifetimeTests.TrackingPlatformAdapter;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class HostSelectionTests
    {
        private static PageNavBootstrap Build(object surface) => PageNavBootstrap.Use<Adapter>(surface)
            .ConfigurePages(p =>
            {
                p.Register<StubIdle>();
                p.Register<StubA>();
                p.Register<StubB>();
                p.Register<StubRoleRedirect>();
                p.Register<StubBlockingShutdownPage>();
            });

        [Fact]
        public async Task StoredTarget_FollowsSelectionWhileHostAndPageReadsRemainFixed()
        {
            var target = NavigationService.TargetHost;
            Assert.Null(NavigationService.CurrentHost);
            Assert.Null(NavigationService.CurrentPage);
            await target.Shutdown();
            await Assert.ThrowsAsync<InvalidOperationException>(() => target.SwitchPage<StubA>());

            var starts = 0;
            var primary = Build(new object()).ConfigureServices((_, __) => starts++);
            var secondary = Build(new object()).ConfigureServices((_, __) => starts++);
            await using var first = primary.Start(out var firstId);
            Assert.Equal(first.BindingId, firstId);
            Assert.NotEqual(Guid.Empty, firstId);
            Assert.Same(first, target.CurrentHost);
            Assert.Null(target.CurrentPage);
            await target.SwitchPage<StubA>();

            var capturedHost = NavigationService.CurrentHost;
            var capturedPage = NavigationService.CurrentPage;
            var owner = new Version(3, 0);
            await using var second = secondary.Start(owner, out var secondId);
            Version typedOwner = second.Owner;
            Assert.Same(owner, typedOwner);
            Assert.Equal(2, starts);
            Assert.Equal(second.BindingId, secondId);
            Assert.NotEqual(firstId, secondId);
            Assert.Same(target, NavigationService.TargetHost);
            Assert.Same(first, capturedHost);
            Assert.Same(second, NavigationService.CurrentHost);
            Assert.Null(NavigationService.CurrentPage);
            await target.SwitchPage(typeof(StubB));
            Assert.Same(capturedPage, capturedHost.Current);
            Assert.Same(second.Current, NavigationService.CurrentPage);
            Assert.IsType<StubB>(target.CurrentPage);
            Assert.Same(second.History, target.History);
            Assert.Same(second.Session, target.Session);
            var capturedHub = target.Events;

            var selected = target[firstId];
            Assert.Same(first, selected);
            Assert.Same(capturedPage, NavigationService.CurrentPage);
            Assert.Same(first.Events, target.Events);
            Assert.Same(second.Events, capturedHub);
            Assert.Same(second, target[secondId]);
            await selected.SwitchPage<StubB>();
            Assert.True(first.CanGoBack);
            Assert.False(target.CanGoBack);
            Assert.Same(second, target.CurrentHost);
            await target.ResetAsync();
            Assert.Null(second.Current);
            Assert.NotNull(first.Current);
            await target[secondId].Shutdown();
            Assert.Same(first, NavigationService.CurrentHost);
            Assert.Same(first.Current, NavigationService.CurrentPage);
            await target.Shutdown();
            Assert.Null(NavigationService.CurrentHost);
            Assert.Null(NavigationService.CurrentPage);
        }

        [Fact]
        public async Task FailedStart_DoesNotWriteAnIdOrChangeTheTarget()
        {
            var surface = new object();
            var bootstrap = Build(surface);
            await using var first = bootstrap.Start(out var originalId);
            var untouched = Guid.NewGuid();
            var output = untouched;
            Assert.Throws<InvalidOperationException>(() => bootstrap.Start(out output));
            Assert.Equal(untouched, output);
            Assert.Throws<ArgumentNullException>(() => bootstrap.Start<object>(null, out output));
            Assert.Equal(untouched, output);
            var failure = new InvalidOperationException("Startup failed.");
            var failing = Build(new object()).ConfigureServices((_, __) => throw failure);
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => failing.Start(this, out output)));
            Assert.Equal(untouched, output);
            Assert.Same(first, NavigationService.CurrentHost);
            await first.Shutdown();
            await using var replacement = bootstrap.Start(this, out var newId);
            Assert.NotEqual(originalId, newId);
            Assert.Same(replacement, NavigationService.TargetHost[newId]);
            Assert.Throws<KeyNotFoundException>(() => NavigationService.TargetHost[originalId]);
            Assert.Same(replacement, NavigationService.CurrentHost);
        }

        [Fact]
        public async Task TargetAndFacade_ShareEventSubscriptionsAndCaptureShutdownOnce()
        {
            var target = NavigationService.TargetHost;
            var origins = new List<Guid>();
            void Observe(INavigationHost sender, NavigatedEventArgs args) => origins.Add(sender.BindingId);
            target.Navigated += Observe;
            await using var first = Build(new object()).Start(out var a);
            await using var second = Build(new object()).Start(this, out var b);
            await target.SwitchPage<StubA>();
            await target[a].SwitchPage<StubB>();
            await second.SwitchPage<StubA>();
            NavigationService.Navigated -= Observe;
            await target.SwitchPage<StubA>();
            Assert.Equal(new[] { b, a }, origins);
            NavigationService.Navigated += Observe;
            await target[b].SwitchPage<StubBlockingShutdownPage>();
            var blocking = Assert.IsType<StubBlockingShutdownPage>(target.CurrentPage);
            var stop = target.Shutdown();
            try
            {
                Assert.Same(blocking.LeaveStarted, await Task.WhenAny(blocking.LeaveStarted, Task.Delay(5000)));
                Assert.Same(second.WhenStopped, stop);
                Assert.Same(second, target.CurrentHost);
                Assert.Throws<KeyNotFoundException>(() => target[b]);
                await Assert.ThrowsAsync<InvalidOperationException>(() => target.SwitchPage<StubA>());
                await target[a].GoBackAsync();
                Assert.Equal(new[] { b, a, b, a }, origins);
                target.Navigated -= Observe;
            }
            finally { blocking.ReleaseLeave(); }
            await stop;
            Assert.Same(first, NavigationService.CurrentHost);
            await target.SwitchPage<StubB>();
            Assert.Equal(4, origins.Count);
            target.RequestShutdown();
            await first.WhenStopped;
        }

        [Fact]
        public async Task Selection_OnlyReroutesNewExternalCallsIncludingShutdown()
        {
            await using var first = Build(new object()).Start("primary");
            var local = new List<INavigationHost>();
            var selected = new List<INavigationHost>();
            first.Navigated += (host, e) => local.Add(host);
            NavigationService.Navigated += (host, e) => selected.Add(host);
            await NavigationService.SwitchPage<StubA>();
            await using var next = Build(new object()).Start(new Version(1, 0));
            Assert.Same(next, NavigationService.CurrentHost);
            Assert.True(NavigationService.TargetHost.TryGetHost(first.BindingId, out var found));
            Assert.Same(first, found);
            Assert.Same(next, NavigationService.CurrentHost);
            await first.SwitchPage<StubB>();
            await NavigationService.SwitchPage<StubA>();
            Assert.Equal(new INavigationHost[] { first, first }, local);
            Assert.Equal(new INavigationHost[] { first, next }, selected);
            Assert.IsType<StubB>(first.Current);
            Assert.IsType<StubA>(next.Current);
            Assert.True(first.CanGoBack);
            Assert.False(next.CanGoBack);
            Assert.Same(first, NavigationService.TargetHost[first.BindingId]);
            await NavigationService.GoBackAsync();
            Assert.IsType<StubA>(first.Current);
            Assert.Same(first, selected.Last());
            Assert.Equal(3, selected.Count);
            Assert.Equal(3, local.Count);
            var stopped = NavigationService.Shutdown();
            Assert.Same(first.WhenStopped, stopped);
            await stopped;
            Assert.False(first.IsActive);
            Assert.Same(next, NavigationService.CurrentHost);
            Assert.True(next.IsActive);
            Assert.Throws<ObjectDisposedException>(() => first.Owner);
            Assert.Throws<KeyNotFoundException>(() => NavigationService.TargetHost[first.BindingId]);
            Assert.Same(next, NavigationService.CurrentHost);
            await NavigationService.SwitchPage<StubB>();
            Assert.Same(next, selected.Last());
            Assert.Equal(4, selected.Count);
        }

        [Fact]
        public async Task RepeatedSelection_PreservesOriginTimestampAndOrderingForAllEvents()
        {
            await using var fixedHost = Build(new object()).Start();
            var events = new List<(INavigationHost Host, NavigationHostEventArgs Args)>();
            var relay = new List<(INavigationHost Host, NavigationHostEventArgs Args)>();
            void Local(INavigationHost host, NavigationHostEventArgs args) => events.Add((host, args));
            void Selected(INavigationHost host, NavigationHostEventArgs args) => relay.Add((host, args));
            fixedHost.Navigating += Local;
            NavigationService.Navigating += Selected;
            fixedHost.Navigated += Local;
            NavigationService.Navigated += Selected;
            fixedHost.NavigationFailed += Local;
            NavigationService.NavigationFailed += Selected;
            fixedHost.CurrentChanged += Local;
            NavigationService.CurrentChanged += Selected;
            fixedHost.HistoryChanged += Local;
            NavigationService.HistoryChanged += Selected;
            fixedHost.OnFirstPageAttached += Local;
            NavigationService.OnFirstPageAttached += Selected;
            fixedHost.OnNoPageAttached += Local;
            NavigationService.OnNoPageAttached += Selected;
            fixedHost.OnNoPageVisible += Local;
            NavigationService.OnNoPageVisible += Selected;
            var before = DateTime.UtcNow;
            for (var i = 0; i < 10; i++)
                Assert.Same(fixedHost, NavigationService.TargetHost[fixedHost.BindingId]);
            await fixedHost.SwitchPage<StubA>();
            await fixedHost.SwitchPage<StubB>();
            await Assert.ThrowsAnyAsync<Exception>(() => fixedHost.SwitchPage<StubC>());
            await fixedHost.ResetAsync();
            Assert.NotEmpty(events);
            Assert.Equal(events, relay);
            Assert.All(events, pair =>
            {
                Assert.Same(fixedHost, pair.Host);
                Assert.Equal(fixedHost.BindingId, pair.Args.BindingId);
                Assert.Equal(DateTimeKind.Utc, pair.Args.TimestampUtc.Kind);
                Assert.InRange(pair.Args.TimestampUtc, before, DateTime.UtcNow);
            });
            Assert.Equal(Enumerable.Range(1, events.Count).Select(i => (long)i), events.Select(x => x.Args.Sequence));
            Assert.Contains(events, item => item.Args is NavigationFailedEventArgs);
            Assert.Equal(2, events.Count(item => item.Args is NavigatedEventArgs));
        }

        [Fact]
        public async Task RedirectAndQueuedNavigation_KeepTheOriginalAdmission()
        {
            await using var a = Build(new object()).Start();
            await using var b = Build(new object()).Start();
            _ = NavigationService.TargetHost[a.BindingId];
            var target = NavigationService.TargetHost;
            var attempts = new List<INavigationHost>();
            a.Navigating += (sender, e) =>
            {
                attempts.Add(sender);
                if (e.Target == typeof(StubRoleRedirect))
                    _ = NavigationService.TargetHost[b.BindingId];
            };
            await target.SwitchPage<StubRoleRedirect>();
            Assert.IsType<StubIdle>(a.Current);
            Assert.Null(b.Current);
            Assert.Equal(new INavigationHost[] { a, a }, attempts);
            Assert.Same(b, NavigationService.CurrentHost);
            _ = NavigationService.TargetHost[a.BindingId];
            await a.SwitchPage<StubBlockingShutdownPage>();
            var blocking = Assert.IsType<StubBlockingShutdownPage>(a.Current);
            try
            {
                var first = NavigationService.SwitchPage<StubA>();
                Assert.Same(blocking.LeaveStarted, await Task.WhenAny(blocking.LeaveStarted, Task.Delay(5000)));
                var queued = target.SwitchPage<StubB>();
                _ = NavigationService.TargetHost[b.BindingId];
                await NavigationService.SwitchPage<StubA>();
                blocking.ReleaseLeave();
                await Task.WhenAll(first, queued);
                Assert.IsType<StubB>(a.Current);
                Assert.IsType<StubA>(b.Current);
            }
            finally { blocking.ReleaseLeave(); }
        }

        [Fact]
        public async Task SelectionChangeInsideEvent_SnapshotCannotForwardToNewSelection()
        {
            await using var a = Build(new object()).Start();
            await using var b = Build(new object()).Start();
            _ = NavigationService.TargetHost[a.BindingId];
            var selected = new List<Guid>();
            a.Navigated += (sender, e) =>
            {
                _ = NavigationService.TargetHost[b.BindingId];
                _ = NavigationService.TargetHost[a.BindingId];
            };
            NavigationService.Navigated += (sender, e) => selected.Add(e.BindingId);
            await a.SwitchPage<StubA>();
            Assert.Empty(selected);
            _ = NavigationService.TargetHost[b.BindingId];
            await b.SwitchPage<StubA>();
            Assert.Equal(new[] { b.BindingId }, selected);
        }

        [Fact]
        public async Task Inspection_TwoBindingsShareRecorderAndDetachIndependently()
        {
            var recorder = new InspectionRuntime();
            await using var a = Build(new object()).UseInspection(recorder).Start();
            await using var b = Build(new object()).UseInspection(recorder).Start();
            var prefixA = $"Navigation::{a.BindingId:N}.";
            var prefixB = $"Navigation::{b.BindingId:N}.";
            Assert.Equal(16, recorder.StateKeys().Count(k => k.StartsWith(prefixA, StringComparison.Ordinal)));
            Assert.Equal(16, recorder.StateKeys().Count(k => k.StartsWith(prefixB, StringComparison.Ordinal)));
            await a.SwitchPage<StubA>();
            await b.SwitchPage<StubB>();
            var snapshot = recorder.CaptureState();
            object ReadType(string prefix)
            {
                var current = snapshot[prefix + "current"];
                return current.GetType().GetProperty("pageType")?.GetValue(current)
                    ?? current.GetType().GetProperty("type")?.GetValue(current);
            }
            Assert.Equal(typeof(StubA).FullName, ReadType(prefixA));
            Assert.Equal(typeof(StubB).FullName, ReadType(prefixB));
            await a.Shutdown();
            Assert.All(recorder.StateKeys(), k => Assert.StartsWith(prefixB, k));
            Assert.Equal(16, recorder.StateKeys().Count());
            await b.Shutdown();
            Assert.Empty(recorder.StateKeys());
        }

        [Fact]
        public async Task EventCallback_RequestShutdown_DrainsAndPreservesOtherHost()
        {
            await using var a = Build(new object()).Start();
            await using var b = Build(new object()).Start();
            var observed = 0;
            a.Navigated += (host, e) => host.RequestShutdown();
            a.Navigated += (host, e) => observed++;
            await a.SwitchPage<StubA>();
            Assert.Same(a.WhenStopped, await Task.WhenAny(a.WhenStopped, Task.Delay(5000)));
            await a.WhenStopped;
            Assert.Equal(1, observed);
            Assert.True(b.IsActive);
            Assert.Throws<ObjectDisposedException>(() => a.Navigated += (_, __) => { });
            await b.SwitchPage<StubA>();
        }
    }
}
