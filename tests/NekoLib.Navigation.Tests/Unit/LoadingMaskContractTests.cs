using System;
using System.Reflection;
using System.Threading.Tasks;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Contracts.Platform;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Registry;
using NekoLib.Navigation.Tests.Unit.Fakes;
using NekoLib.Navigation.WinForms.Adapters;
using NekoLib.Navigation.Wpf.Adapters;
using Xunit;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class LoadingMaskContractTests
    {
        [Fact]
        public void GlobalMask_InheritsLoadingMask_AndOverlayCallbacks()
        {
            Assert.True(typeof(ILoadingMask).IsAssignableFrom(typeof(IGlobalLoadingMask)));
            Assert.True(typeof(IPageOverlay).IsAssignableFrom(typeof(ILoadingMask)));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Start_ResolvesGlobalMaskForEachAdapter(bool includeGlobal, bool externalRegistry)
        {
            AdapterParityTests.RunSta(() =>
            {
                using (var panel = new System.Windows.Forms.Panel())
                    VerifyDiscovery<WinFormsPlatformAdapter>(
                        panel, typeof(WinForms.Defaults.DefaultLoadingMask), includeGlobal, externalRegistry);

                try
                {
                    VerifyDiscovery<WpfPlatformAdapter>(
                        new System.Windows.Controls.Grid(), typeof(Wpf.Defaults.DefaultLoadingMask), includeGlobal, externalRegistry);
                }
                finally
                {
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        private static void VerifyDiscovery<TAdapter>(object host, Type defaultMask, bool includeGlobal, bool externalRegistry)
            where TAdapter : IPlatformAdapter, new()
        {
            var bootstrap = PageNavBootstrap.Use<TAdapter>(host);
            var original = externalRegistry ? PageRegistry.Create(p =>
            {
                p.Register<LocalMask>();
                if (includeGlobal) p.Register<StubLoadingMask>();
            }) : null;
            if (original != null)
                bootstrap.UseRegistry(original);
            else
                bootstrap.RegisterPagesFromAssembly(new MaskAssembly(includeGlobal));

            var binding = bootstrap.Start();
            try
            {
                // The runtime test assembly can inspect the binding. Applications use the fixed host only.
                var registry = binding.Entry.Context.Registry;
                Assert.True(registry.TryGetDescriptor(typeof(LocalMask), out _));
                var global = Assert.Single(registry.AllDescriptors(),
                    d => typeof(IGlobalLoadingMask).IsAssignableFrom(d.PageType));
                Assert.Equal(includeGlobal ? typeof(StubLoadingMask) : defaultMask, global.PageType);
                Assert.Equal(global.PageType, binding.Entry.Context.GlobalLoadingMaskType);
                Assert.True(registry.TryGetDescriptor(global.PageType, out _));
                if (original != null)
                {
                    Assert.True(original.TryGetDescriptor(typeof(LocalMask), out _));
                    Assert.Equal(includeGlobal, original.TryGetDescriptor(typeof(StubLoadingMask), out _));
                    if (!includeGlobal) Assert.Single(original.AllDescriptors());
                    Assert.False(original.TryGetDescriptor(defaultMask, out _));
                }
            }
            finally
            {
                // WPF posts teardown to the owning dispatcher, even on its STA.
                var shutdown = binding.Shutdown();
                AdapterParityTests.PumpUntil(() => shutdown.IsCompleted);
                shutdown.GetAwaiter().GetResult();
            }
        }

        [Fact]
        public async Task NavigateAsync_OnlyNonGlobalMaskRegistered_LoadsWithoutShowingIt()
        {
            var fixture = RuntimeTestFixture.Build<StubIdle>(
                typeof(LocalMask), typeof(StubConditionalLoadBefore));
            try
            {
                await fixture.Runtime.NavigateAsync(typeof(StubConditionalLoadBefore), NavigationArgs.Default());

                Assert.IsType<StubConditionalLoadBefore>(fixture.Runtime.Current);
                Assert.DoesNotContain(fixture.CreatedPages, page => page is LocalMask);
                Assert.Empty(fixture.Host.AddedViews);
            }
            finally
            {
                await fixture.Runtime.DisposeAsync();
            }
        }

        // Isolate discovery from other global masks in the test assembly.
        private sealed class MaskAssembly : Assembly
        {
            private readonly bool _includeGlobal;

            public MaskAssembly(bool includeGlobal) => _includeGlobal = includeGlobal;

            public override Type[] GetTypes() => _includeGlobal
                ? new[] { typeof(LocalMask), typeof(StubLoadingMask) }
                : new[] { typeof(LocalMask) };
        }

        private sealed class LocalMask : StubPageView, ILoadingMask
        {
            Task IPageOverlay.OnOverlayOpenedAsync(object payload) => Task.CompletedTask;
            Task IPageOverlay.OnOverlayClosingAsync() => Task.CompletedTask;
        }
    }
}
