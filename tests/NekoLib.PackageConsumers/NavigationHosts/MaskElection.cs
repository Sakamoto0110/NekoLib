using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Navigation;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Factories;
using NekoLib.Navigation.Runtime.Registry;
#if WINFORMS
using DefaultMask = NekoLib.Navigation.WinForms.Defaults.DefaultLoadingMask;
using Page = NekoLib.Navigation.WinForms.Hosting.PageView;
#else
using DefaultMask = NekoLib.Navigation.Wpf.Defaults.DefaultLoadingMask;
using Page = NekoLib.Navigation.Wpf.Hosting.PageView;
#endif

namespace NavigationHosts
{
    internal static class MaskElection
    {
        private abstract class TrackedMask : Page, IGlobalLoadingMask
        {
            public int Opened;
            public int Closed;
            public int ThreadId;
            public Guid BindingId;

            public Task OnOverlayOpenedAsync(object? payload)
            {
                Check(Parent != null && NavigationHost != null, "Mask opened before attachment.");
                BindingId = NavigationHost!.BindingId;
                ThreadId = Thread.CurrentThread.ManagedThreadId;
                Opened++;
                return Task.CompletedTask;
            }

            public Task OnOverlayClosingAsync()
            {
                Check(Parent != null && ThreadId == Thread.CurrentThread.ManagedThreadId,
                    "Mask closed outside the owning dispatcher or after detach.");
                Closed++;
                return Task.CompletedTask;
            }
        }

        private sealed class StoreMask : TrackedMask { }
        private sealed class OtherMask : TrackedMask { }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class Probe
        {
            private readonly List<IPageView> _instances = new List<IPageView>();
            private int _thread;

            internal NavigationHost Start(PageNavBootstrap bootstrap)
            {
                _thread = Thread.CurrentThread.ManagedThreadId;
                return bootstrap.ConfigureServices((services, _) =>
                {
                    var factory = services.Get<PageFactory>();
                    factory.Register(typeof(StoreMask), () => Track(new StoreMask()));
                    factory.Register(typeof(OtherMask), () => Track(new OtherMask()));
                    factory.Register(typeof(DefaultMask), () => Track(new DefaultMask()));
                }).Start();
            }

            private IPageView Track(IPageView mask)
            {
                Check(_thread == Thread.CurrentThread.ManagedThreadId, "Mask created on another dispatcher.");
                _instances.Add(mask);
                return mask;
            }

            internal async Task Load(NavigationHost host, Type expected)
            {
                var before = _instances.Count;
                var gate = new Gate();
                gate.Release.SetResult(true);
                await host.SwitchPage<Before>(NavigationArgs.Default(gate));
                Check(gate.Applied == 1 && _instances.Count == before + 1, "Expected one mask per load.");
                var mask = _instances[before];
                Check(mask.GetType() == expected && mask.IsDisposed, "Incorrect mask choice or cleanup.");
                if (mask is TrackedMask custom)
                    Check(custom.Opened == 1 && custom.Closed == 1 && custom.BindingId == host.BindingId &&
                        custom.ThreadId == _thread, "Incorrect mask callbacks or host identity.");
            }
        }

        private static void ExpectFailure(PageNavBootstrap bootstrap, params string[] details)
        {
            var selected = NavigationService.CurrentHost;
            try { bootstrap.Start(); }
            catch (InvalidOperationException error)
            {
                foreach (var detail in details) Check(error.Message.Contains(detail), error.Message);
                Check(ReferenceEquals(selected, NavigationService.CurrentHost), "A failed mount changed the target.");
                return;
            }
            throw new InvalidOperationException("An invalid mask configuration started successfully.");
        }

        internal static async Task Exercise(Loop first, Loop second)
        {
            var shared = PageRegistry.Create(p =>
            {
                p.Register<Before>();
                p.Register<StoreMask>();
                p.Register<OtherMask>();
            });
            var a = new Probe();
            var b = new Probe();
            await using (var left = await first.StartMaskHost(builder =>
            {
                builder.UseRegistry(shared);
                ExpectFailure(builder, nameof(StoreMask), nameof(OtherMask), "UseGlobalLoadingMask");
                return a.Start(builder.UseGlobalLoadingMask<OtherMask>());
            }))
            await using (var right = await second.StartMaskHost(builder =>
                b.Start(builder.UseGlobalLoadingMask<StoreMask>().UseRegistry(shared))))
            {
                await Task.WhenAll(a.Load(left, typeof(OtherMask)), b.Load(right, typeof(StoreMask)));
                _ = NavigationService.TargetHost[left.BindingId];
                await Task.WhenAll(a.Load(left, typeof(OtherMask)), b.Load(right, typeof(StoreMask)));
            }

            var manual = new Probe();
            await using (var host = await first.StartMaskHost(builder =>
            {
                builder.ConfigurePages(p => { p.Register<Before>(); p.Register<StoreMask>(); });
                ExpectFailure(builder.UseGlobalLoadingMask<OtherMask>(), nameof(OtherMask), "registered");
                // Retry on the same panel after correcting the explicit choice.
                return manual.Start(builder.UseGlobalLoadingMask<StoreMask>());
            }))
                await manual.Load(host, typeof(StoreMask));

            var automatic = new Probe();
            await using (var host = await first.StartMaskHost(builder => automatic.Start(
                builder.ConfigurePages(p => { p.Register<Before>(); p.Register<StoreMask>(); }))))
                await automatic.Load(host, typeof(StoreMask));

            var fallback = new Probe();
            var plain = PageRegistry.Create(p => p.Register<Before>());
            await using (var host = await second.StartMaskHost(builder => fallback.Start(builder.UseRegistry(plain))))
                await fallback.Load(host, typeof(DefaultMask));
            Check(!plain.TryGetDescriptor(typeof(DefaultMask), out _), "Bootstrap mutated the external registry.");

            var explicitDefault = new Probe();
            await using (var host = await second.StartMaskHost(builder =>
            {
                builder.RegisterPagesFromAssembly(typeof(StoreMask).Assembly);
                ExpectFailure(builder, nameof(StoreMask), nameof(OtherMask), "UseGlobalLoadingMask");
                return explicitDefault.Start(builder.UseGlobalLoadingMask<DefaultMask>());
            }))
                await explicitDefault.Load(host, typeof(DefaultMask));

            Console.WriteLine("PASS mask election, rejected starts, retries, adapter fallback, two hosts and two dispatchers.");
        }
    }
}
