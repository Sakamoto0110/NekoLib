using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NekoLib.Core.Inspection;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Contracts.Platform;
using NekoLib.Navigation.Contracts.Runtime;
using NekoLib.Navigation.Tests.Unit.Fakes;
using Xunit;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class HostConstructionTests
    {
        public static IEnumerable<object[]> StartupStages =>
            new[] { "validate", "pages", "default-mask", "host", "dispatcher", "blocker", "observer",
                "timer", "subscriber", "focus", "services", "inspection", "interval", "interaction-add",
                "tick-add", "start" }.Select(stage => new object[] { stage });

        private static NavigationHost Start(Probe probe) =>
            PageNavBootstrap.Use<Adapter>(probe)
                .ConfigurePages(p =>
                {
                    probe.Hit("pages");
                    p.Register<StubA>();
                })
                .SetIdle<StubIdle>()
                .UseInspection(probe)
                .UseIdleTimeout(1000)
                .UseSessionTimeout(TimeSpan.FromHours(1))
                .ConfigureServices((_, __) => probe.Hit("services"))
                .Start();

        [Theory]
        [MemberData(nameof(StartupStages))]
        public async Task FailedStart_RollsBackBeforeRetryAndPreservesSelection(string fault)
        {
            await using var original = Start(new Probe());
            var probe = new Probe(fault);
            var error = Assert.Throws<InvalidOperationException>(() => Start(probe));
            Assert.Equal(fault, error.Message);
            Assert.Same(original, NavigationService.CurrentHost);
            Assert.True(original.IsActive);
            Assert.False(probe.PublishedEarly);
            Assert.Equal(0, probe.Providers);
            Assert.Equal(0, probe.Subscribers);
            Assert.Equal(probe.CreatedTimer ? 1 : 0, probe.Calls.Count(s => s == "timer-dispose"));
            Assert.Equal(probe.CreatedObserver ? 1 : 0, probe.Calls.Count(s => s == "observer-dispose"));
            probe.Faults.Clear();
            await using var retry = Start(probe);
            Assert.False(probe.PublishedEarly);
            Assert.Same(retry, NavigationService.CurrentHost);
            Assert.Null(retry.Current);
            await original.SwitchPage<StubA>();
            Assert.Null(retry.Current);
        }

        [Theory]
        [InlineData("inspection", "unregister")]
        [InlineData("start", "timer-dispose")]
        [InlineData("start", "observer-dispose")]
        [InlineData("timer", "observer-dispose")]
        [InlineData("tick-add", "interaction-remove")]
        public void FailedRollback_PreservesBothErrorsAndBlocksRetry(string startup, string disposal)
        {
            var probe = new Probe(startup, disposal);
            var errors = Assert.ThrowsAny<AggregateException>(() => Start(probe)).Flatten().InnerExceptions;
            Assert.Contains(errors, error => error.Message == startup);
            Assert.Contains(errors, error => error.Message == disposal);
            Assert.False(probe.PublishedEarly);
            probe.Faults.Clear();
            Assert.Throws<InvalidOperationException>(() => Start(probe));
            Assert.Equal(1, probe.Calls.Count(s => s == "validate"));
        }

        [Theory]
        [InlineData("unregister")]
        [InlineData("interaction-remove")]
        [InlineData("tick-remove")]
        [InlineData("stop")]
        [InlineData("timer-dispose")]
        [InlineData("observer-dispose")]
        [InlineData("dispatch")]
        public async Task FailedCleanup_ContinuesSafeStepsAndKeepsTheReservation(string fault)
        {
            var probe = new Probe();
            var host = Start(probe);
            await host.SwitchPage<StubA>();
            probe.Faults.Add(fault);
            var error = await Record.ExceptionAsync(() => host.Shutdown());
            Assert.NotNull(error);
            Assert.Contains(fault, error.ToString());
            Assert.Same(error, await Record.ExceptionAsync(() => host.Shutdown()));
            Assert.False(NavigationService.TargetHost.TryGetHost(host.BindingId, out _));
            Assert.Equal(16, probe.Calls.Count(s => s == "unregister"));
            if (fault == "dispatch")
            {
                Assert.DoesNotContain("timer-dispose", probe.Calls);
                Assert.DoesNotContain("observer-dispose", probe.Calls);
            }
            else
            {
                Assert.Equal(1, probe.Calls.Count(s => s == "timer-dispose"));
                Assert.Equal(1, probe.Calls.Count(s => s == "observer-dispose"));
            }
            probe.Faults.Clear();
            Assert.Throws<InvalidOperationException>(() => Start(probe));
        }

        [Fact]
        public async Task ConcurrentSelectionAndStop_DoNotPoisonTheRemainingHost()
        {
            await using var remaining = Start(new Probe());
            var history = remaining.History;
            await remaining.GoIdleAsync();
            await remaining.SwitchPage<StubA>();
            for (int i = 0; i < 20; i++)
            {
                var candidate = Start(new Probe());
                void Observe(INavigationHost sender, NavigatedEventArgs e) { }
                await Task.WhenAll(
                    Task.Run(() => candidate.Shutdown()),
                    Task.Run(() =>
                    {
                        NavigationService.Navigated += Observe;
                        _ = NavigationService.TargetHost[remaining.BindingId];
                        NavigationService.Navigated -= Observe;
                    }));
                Assert.Same(remaining, NavigationService.CurrentHost);
            }
            Assert.True(history.CanGoBack);
            await remaining.Shutdown();
            Assert.False(history.HasHistory);
        }

        // Separate surfaces intentionally compare equal. Reservations must use reference identity.
        private sealed class Probe : IInspectionRecorder
        {
            internal readonly HashSet<string> Faults;
            internal readonly List<string> Calls = new List<string>();
            internal int Providers, Subscribers;
            internal bool PublishedEarly, CreatedTimer, CreatedObserver;
            public Probe(params string[] faults) => Faults = new HashSet<string>(faults);
            public override bool Equals(object obj) => obj is Probe;
            public override int GetHashCode() => 7;

            public void Hit(string stage)
            {
                Calls.Add(stage);
                if (Faults.Contains(stage)) throw new InvalidOperationException(stage);
            }

            public bool IsEnabled => true;
            public void Record(string module, string operation, Func<object> payload = null) { }
            public IDisposable RegisterStateProvider(string module, string key, Func<object> snapshot)
            {
                var id = Guid.ParseExact(key.Split('.')[0], "N");
                PublishedEarly |= NavigationService.TargetHost.TryGetHost(id, out _);
                if (Providers == 3) Hit("inspection");
                Providers++;
                return new Registration(this);
            }

            public IDisposable RegisterAction(string module, string name, Func<object, object> action)
                => throw new NotSupportedException();

            private sealed class Registration : IDisposable
            {
                private readonly Probe _probe;
                public Registration(Probe probe) => _probe = probe;
                public void Dispose()
                {
                    _probe.Hit("unregister");
                    _probe.Providers--;
                }
            }
        }

        private sealed class Adapter : IPlatformAdapter, IEventDispatcherAdapter, ITimerAdapter
        {
            private Probe _probe;
            private Action _tick;
            private int _interval;
            public bool CanHandle(object host)
            {
                _probe = (Probe)host;
                _probe.Hit("validate");
                return true;
            }
            public Type GetDefaultLoadingMaskType() { _probe.Hit("default-mask"); return null; }
            public IPageHost CreateHost(object host) { _probe.Hit("host"); return new FakePageHost(); }
            public IEventDispatcherAdapter CreateEventDispatcher(object host) { _probe.Hit("dispatcher"); return this; }
            public IInteractionBlocker CreateInteractionBlocker(object host) { _probe.Hit("blocker"); return null; }
            public IEventSubscriptionAdapter CreateEventSubscriber(object host) { _probe.Hit("subscriber"); return null; }
            public IFocusObserverAdapter CreateFocusObserver(object host) { _probe.Hit("focus"); return null; }
            public IInteractionObserverService CreateInteractionObserverAdapter(object host)
            {
                _probe.Hit("observer");
                _probe.CreatedObserver = true;
                return new Observer(_probe);
            }
            public ITimerAdapter CreateTimerAdapter()
            {
                _probe.Hit("timer");
                _probe.CreatedTimer = true;
                return this;
            }
            public void Invoke(Action action) { _probe.Hit("dispatch"); action(); }
            public void BeginInvoke(Action action) => Invoke(action);
            public int IntervalMilliseconds
            {
                get => _interval;
                set { _probe.Hit("interval"); _interval = value; }
            }
            public event Action Tick
            {
                add { _tick += value; _probe.Subscribers++; _probe.Hit("tick-add"); }
                remove
                {
                    _probe.Hit("tick-remove");
                    if (_tick != null) _probe.Subscribers--;
                    _tick -= value;
                }
            }
            public void Start() { _tick?.Invoke(); _probe.Hit("start"); }
            public void Stop() => _probe.Hit("stop");
            public void Dispose() => _probe.Hit("timer-dispose");
        }

        private sealed class Observer : IInteractionObserverService, IDisposable
        {
            private readonly Probe _probe;
            public Observer(Probe probe) => _probe = probe;
            public event Action InteractionDetected
            {
                add { _probe.Subscribers++; _probe.Hit("interaction-add"); }
                remove { _probe.Hit("interaction-remove"); _probe.Subscribers--; }
            }
            public void Dispose() => _probe.Hit("observer-dispose");
        }
    }
}
