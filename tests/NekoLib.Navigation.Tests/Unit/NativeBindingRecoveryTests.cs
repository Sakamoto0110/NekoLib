using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using NekoLib.Navigation.Contracts.Platform;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Runtime.Factories;
using NekoLib.Navigation.Runtime.Registry;
using NekoLib.Navigation.Runtime.Services;
using NekoLib.Navigation.WinForms.Adapters;
using NekoLib.Navigation.Wpf.Adapters;
using Xunit;
using Forms = System.Windows.Forms;
using Grid = System.Windows.Controls.Grid;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class NativeBindingRecoveryTests
    {
        public static IEnumerable<object[]> Cases()
        {
            foreach (var forms in new[] { false, true })
            foreach (var mode in new[] { "ok", "exit", "page", "observer", "bootstrap", "multi", "late" })
                yield return new object[] { forms, mode };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public async Task Shutdown_ReportsAllFailuresBeforeAllowingRemount(bool forms, string mode)
        {
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    if (forms)
                    {
                        using var form = new Forms.Form();
                        using var panel = new Forms.Panel();
                        form.Controls.Add(panel);
                        _ = panel.Handle;
                        panel.BeginInvoke(new Action(async () =>
                        {
                            try { await Exercise(new WinFormsPlatformAdapter(), panel, typeof(FormsPage), mode); }
                            catch (Exception error) { result.TrySetException(error); }
                            finally { Forms.Application.ExitThread(); }
                        }));
                        Forms.Application.Run();
                    }
                    else
                    {
                        var dispatcher = Dispatcher.CurrentDispatcher;
                        var window = new System.Windows.Window { Content = new Grid() };
                        dispatcher.BeginInvoke(new Action(async () =>
                        {
                            try { await Exercise(new WpfPlatformAdapter(), window.Content, typeof(WpfPage), mode); }
                            catch (Exception error) { result.TrySetException(error); }
                            finally
                            {
                                window.Close();
                                dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                            }
                        }));
                        Dispatcher.Run();
                    }
                    result.TrySetResult(true);
                }
                catch (Exception error) { result.TrySetException(error); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.Same(result.Task, await Task.WhenAny(result.Task, Task.Delay(15000)));
            Assert.True(thread.Join(5000));
            await result.Task;
        }

        private static async Task Exercise(IPlatformAdapter adapter, object panel, Type pageType, string mode)
        {
            var trial = new Trial(mode);
            var publisher = new Dictionary<string, Action>();
            var observer = new Subscription(publisher, "observer", trial);
            var bootstrap = new Subscription(publisher, "bootstrap", trial);
            var reservation = NavigationService.TargetHost.Reserve(panel);
            var services = new ServiceLocator();
            services.Register<IEventDispatcherAdapter>(adapter.CreateEventDispatcher(panel));
            services.Register(PageFactory.AutoWireFromRegistry(new[] { pageType }));
            services.Lock();
            var registry = PageRegistry.Create(b => b.RegisterType(pageType));
            var context = new NavigationContext(adapter.CreateHost(panel), services, registry, adapter);
            var entry = new NavigationEntry(reservation, new NavigationRuntime(context),
                e => new NavigationHost(e), bootstrap);
            var host = entry.Activate(NavigationObservationLifetime.Combine(observer));
            await host.SwitchPage(pageType);
            var page = host.Current;
            Assert.Same(host, ((Contracts.Pages.INavigationHostAware)page).NavigationHost);
            ((IProbe)page).Trial = trial;
            var stop = host.Shutdown();
            await trial.Started.Task;
            Assert.Same(stop, host.Shutdown());
            Assert.False(stop.IsCompleted);
            Assert.False(page.IsDisposed);
            Assert.Equal("HX", trial.Order);
            Assert.Throws<InvalidOperationException>(() => NavigationService.TargetHost.Reserve(panel));
            if (mode == "late")
            {
                var deadline = Task.Delay(20);
                Assert.Same(deadline, await Task.WhenAny(stop, deadline));
                Assert.False(host.IsActive);
                Assert.Throws<InvalidOperationException>(() => NavigationService.TargetHost.Reserve(panel));
            }
            trial.Resume.SetResult(true);
            var observed = await Record.ExceptionAsync(() => stop);
            Assert.True(page.IsDisposed);
            Assert.Null(host.Current);
            Assert.Equal("HXLD", trial.Order);
            Assert.Equal(1, observer.Calls);
            Assert.Equal(1, bootstrap.Calls);
            Assert.Same(stop, host.Shutdown());
            Assert.False(NavigationService.TargetHost.TryGetHost(host.BindingId, out _));
            var failures = observed is AggregateException aggregate
                ? aggregate.Flatten().InnerExceptions.ToArray()
                : observed == null ? Array.Empty<Exception>() : new[] { observed };
            Assert.Equal(trial.Errors, failures);
            Collect();
            Assert.Equal(trial.Fails("observer"), observer.Weak.IsAlive);
            Assert.Equal(trial.Fails("bootstrap"), bootstrap.Weak.IsAlive);
            if (observed == null)
            {
                Assert.Empty(publisher);
                var next = NavigationService.TargetHost.Reserve(panel);
                reservation.Release();
                Assert.Throws<InvalidOperationException>(() => NavigationService.TargetHost.Reserve(panel));
                next.Release();
            }
            else
            {
                Assert.Same(observed, await Record.ExceptionAsync(() => host.Shutdown()));
                Assert.Throws<InvalidOperationException>(() => NavigationService.TargetHost.Reserve(panel));
            }

            // Release only the synthetic publisher roots. A failed reservation stays quarantined.
            publisher.Clear();
            Collect();
            Assert.False(observer.Weak.IsAlive);
            Assert.False(bootstrap.Weak.IsAlive);
        }

        private static void Collect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        private sealed class Subscription : IDisposable
        {
            private sealed class Marker { public void Tick() { } }
            private readonly Dictionary<string, Action> _publisher;
            private readonly string _key;
            private readonly Trial _trial;
            public readonly WeakReference Weak;
            public int Calls;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public Subscription(Dictionary<string, Action> publisher, string key, Trial trial)
            {
                _publisher = publisher;
                _key = key;
                _trial = trial;
                var marker = new Marker();
                Weak = new WeakReference(marker);
                publisher.Add(key, marker.Tick);
            }

            public void Dispose()
            {
                Calls++;
                _trial.Check(_key);
                _publisher.Remove(_key);
            }
        }

        public sealed class Trial
        {
            private readonly string _mode;
            public readonly List<Exception> Errors = new List<Exception>();
            public readonly TaskCompletionSource<bool> Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<bool> Resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public string Order = "";

            public Trial(string mode) => _mode = mode;
            public bool Fails(string stage) => _mode == stage || _mode == "multi";
            public void Check(string stage)
            {
                if (!Fails(stage)) return;
                var error = new InvalidOperationException(stage);
                Errors.Add(error);
                throw error;
            }

            public async Task Leave()
            {
                Order += "X";
                Started.SetResult(true);
                await Resume.Task;
                Order += "L";
                Check("exit");
            }

            public void Disposed()
            {
                Order += "D";
                Check("page");
            }
        }

        private interface IProbe { Trial Trial { set; } }

        public sealed class WpfPage : Wpf.Hosting.PageView, IProbe
        {
            private Trial Trial { get; set; }
            Trial IProbe.Trial { set => Trial = value; }
            public override void HidePage() { base.HidePage(); if (Trial != null) Trial.Order += "H"; }
            public override Task OnNavigatedFromAsync() => Trial.Leave();
            public override void Dispose() { base.Dispose(); Trial?.Disposed(); }
        }

        public sealed class FormsPage : WinForms.Hosting.PageView, IProbe
        {
            private Trial Trial { get; set; }
            Trial IProbe.Trial { set => Trial = value; }
            public override void HidePage() { base.HidePage(); if (Trial != null) Trial.Order += "H"; }
            public override Task OnNavigatedFromAsync() => Trial.Leave();
            protected override void Dispose(bool disposing)
            {
                var first = !IsDisposed;
                base.Dispose(disposing);
                if (first && disposing) Trial?.Disposed();
            }
        }
    }
}
