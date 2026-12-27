using System;
using System.Linq;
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
using Adapter = NekoLib.Navigation.Tests.Unit.PageNavBootstrapLifetimeTests.TrackingPlatformAdapter;
using DefaultMask = NekoLib.Navigation.WinForms.Defaults.DefaultLoadingMask;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public sealed class GlobalLoadingMaskTests
    {
        private sealed class Catalog : Assembly
        {
            private readonly Type[] _types;
            internal int Scans { get; private set; }
            internal Catalog(params Type[] types) => _types = types;

            public override Type[] GetTypes()
            {
                Scans++;
                return _types;
            }
        }

        private sealed class LocalOverlay : StubPageView, IPageOverlay
        {
            public Task OnOverlayOpenedAsync(object payload) => Task.CompletedTask;
            public Task OnOverlayClosingAsync() => Task.CompletedTask;
        }

        private static void RegisterPages(PageMetadataBuilder pages)
        {
            pages.Register<StubLoadingMask>();
            pages.Register<StubConditionalLoadBefore>();
        }

        [Theory]
        [InlineData("manual")]
        [InlineData("catalog")]
        [InlineData("external")]
        [InlineData("mixed")]
        public void DesktopAdapters_OneCustomMask_DoesNotInjectTheDefault(string source)
        {
            AdapterParityTests.RunSta(() =>
            {
                try
                {
                    using (var panel = new System.Windows.Forms.Panel())
                        Verify<WinFormsPlatformAdapter>(panel);
                    Verify<WpfPlatformAdapter>(new System.Windows.Controls.Grid());
                }
                finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });

            void Verify<TAdapter>(object root) where TAdapter : IPlatformAdapter, new()
            {
                var bootstrap = PageNavBootstrap.Use<TAdapter>(root);
                switch (source)
                {
                    case "manual": bootstrap.ConfigurePages(p => p.Register<StubLoadingMask>()); break;
                    case "catalog": bootstrap.ConfigurePages(RegisterPages); break;
                    case "external": bootstrap.UseRegistry(PageRegistry.Create(RegisterPages)); break;
                    case "mixed":
                        bootstrap.RegisterPagesFromAssembly(new Catalog(typeof(StubLoadingMask)))
                            .ConfigurePages(RegisterPages);
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(source));
                }

                var host = bootstrap.Start();
                try
                {
                    var context = host.Entry.Context;
                    var descriptor = Assert.Single(context.Registry.AllDescriptors(),
                        d => typeof(IGlobalLoadingMask).IsAssignableFrom(d.PageType));
                    Assert.Equal(typeof(StubLoadingMask), descriptor.PageType);
                    Assert.Equal(descriptor.PageType, context.GlobalLoadingMaskType);
                }
                finally
                {
                    var stop = host.Shutdown();
                    var deadline = DateTime.UtcNow.AddSeconds(5);
                    while (!stop.IsCompleted && DateTime.UtcNow < deadline) AdapterParityTests.Pump();
                    Assert.True(stop.IsCompleted);
                    stop.GetAwaiter().GetResult();
                }
            }
        }

        [Fact]
        public async Task NoDefaultOrGlobal_DoesNotPromoteAnOrdinaryOverlay()
        {
            await using var host = PageNavBootstrap.Use<Adapter>(new object())
                .ConfigurePages(p => p.Register<LocalOverlay>())
                .Start();
            Assert.Null(host.Entry.Context.GlobalLoadingMaskType);
        }

        [Fact]
        public async Task ReflectedAndExplicitRegistrations_ShareOneDescriptorAndScanOnce()
        {
            var catalog = new Catalog(typeof(StubLoadingMask), typeof(LocalOverlay), typeof(StubConditionalLoadBefore));
            var overrides = 0;
            await using var host = PageNavBootstrap.Use<Adapter>(new object())
                .RegisterPagesFromAssembly(catalog)
                .ConfigurePages(RegisterPages)
                .ConfigurePages(p => p.Register<StubLoadingMask>(d => d.Name = "store"))
                .ConfigurePages(p => p.Register<StubConditionalLoadBefore>(d =>
                {
                    overrides++;
                    d.Name = "orders";
                }))
                .Start();

            Assert.Equal(1, catalog.Scans);
            var context = host.Entry.Context;
            Assert.Equal(typeof(StubLoadingMask), context.GlobalLoadingMaskType);
            Assert.Equal(typeof(StubLoadingMask), context.Registry.GetDescriptor("store").PageType);
            Assert.Single(context.Registry.AllDescriptors(), d => d.PageType == typeof(StubLoadingMask));
            Assert.True(context.Registry.TryGetDescriptor(typeof(LocalOverlay), out _));
            Assert.Equal(1, overrides);
            var page = Assert.Single(context.Registry.AllDescriptors(), d => d.PageType == typeof(StubConditionalLoadBefore));
            Assert.Equal("orders", page.Name);
            Assert.Equal(NavigationLoadMode.LoadBeforeShow, page.LoadMode);
            Assert.Equal(PageReusePolicy.StrongSingleton, page.ReusePolicy);
            await host.SwitchPage<StubConditionalLoadBefore>();
            Assert.Single(((FakePageHost)context.Host).AddedViews.OfType<StubLoadingMask>());
            Assert.Equal(1, catalog.Scans);
        }

        [Fact]
        public async Task LastExplicitChoiceBeforeStart_WinsForThisHost()
        {
            await using var host = PageNavBootstrap.Use<Adapter>(new object())
                .ConfigurePages(RegisterPages)
                .ConfigurePages(p => p.Register<DefaultMask>())
                .UseGlobalLoadingMask<DefaultMask>()
                .UseGlobalLoadingMask<StubLoadingMask>()
                .Start();

            Assert.Equal(typeof(StubLoadingMask), host.Entry.Context.GlobalLoadingMaskType);
        }

        [Fact]
        public async Task AmbiguousGlobals_FailBeforeServicesAndReleaseTheSurfaceForRetry()
        {
            await using var original = PageNavBootstrap.Use<Adapter>(new object()).Start();
            var root = new object();
            var configured = 0;
            // This adapter has no default. Both types are custom candidates for this host.
            var bootstrap = PageNavBootstrap.Use<Adapter>(root)
                .RegisterPagesFromAssembly(new Catalog(typeof(DefaultMask)))
                .ConfigurePages(RegisterPages)
                .ConfigureServices((_, __) => configured++);

            var expected = Guid.NewGuid();
            var output = expected;
            var error = Assert.Throws<InvalidOperationException>(() => bootstrap.Start(out output));
            Assert.Contains(typeof(DefaultMask).FullName, error.Message);
            Assert.Contains(typeof(StubLoadingMask).FullName, error.Message);
            Assert.Contains("UseGlobalLoadingMask", error.Message);
            Assert.Equal(0, configured);
            Assert.Equal(expected, output);
            Assert.Same(original, NavigationService.CurrentHost);
            await using var retry = bootstrap.UseGlobalLoadingMask<StubLoadingMask>().Start();
            Assert.Equal(1, configured);
            Assert.Equal(typeof(StubLoadingMask), retry.Entry.Context.GlobalLoadingMaskType);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task MissingExplicitChoice_CannotRegisterItselfOrFallBack(bool prebuilt)
        {
            var bootstrap = PageNavBootstrap.Use<Adapter>(new object());
            if (prebuilt) bootstrap.UseRegistry(PageRegistry.Create(RegisterPages));
            else bootstrap.ConfigurePages(RegisterPages);
            bootstrap.UseGlobalLoadingMask<DefaultMask>();
            var error = Assert.Throws<InvalidOperationException>(() => bootstrap.Start());
            Assert.Contains(typeof(DefaultMask).FullName, error.Message);
            Assert.Contains("registered", error.Message);
            await using var retry = bootstrap.UseGlobalLoadingMask<StubLoadingMask>().Start();
            Assert.False(retry.Entry.Context.Registry.TryGetDescriptor(typeof(DefaultMask), out _));
        }

        [Fact]
        public async Task SharedRegistry_PreservesHostSpecificChoicesAndNeutralDescriptors()
        {
            var registry = PageRegistry.Create(p =>
            {
                RegisterPages(p);
                p.Register<DefaultMask>();
            });
            var first = PageNavBootstrap.Use<Adapter>(new object()).UseRegistry(registry);
            Assert.Throws<InvalidOperationException>(() => first.Start());
            await using var a = first.UseGlobalLoadingMask<StubLoadingMask>().Start();
            await using var b = PageNavBootstrap.Use<Adapter>(new object())
                .UseGlobalLoadingMask<DefaultMask>().UseRegistry(registry).Start();
            Assert.Same(registry, a.Entry.Context.Registry);
            Assert.Same(registry, b.Entry.Context.Registry);
            Assert.Equal(typeof(StubLoadingMask), a.Entry.Context.GlobalLoadingMaskType);
            Assert.Equal(typeof(DefaultMask), b.Entry.Context.GlobalLoadingMaskType);
            Assert.Equal(3, registry.AllDescriptors().Count());
        }

        [Fact]
        public void AdapterDefault_IsExcludedFromAutomaticCandidatesAndCanBeSelected()
        {
            var registry = PageRegistry.Create(p =>
            {
                p.Register<DefaultMask>();
                RegisterPages(p);
            });
            var pages = registry.AllDescriptors();
            Assert.Equal(typeof(StubLoadingMask), GlobalLoadingMaskSelector.Select(pages, typeof(DefaultMask), null));
            Assert.Equal(typeof(DefaultMask), GlobalLoadingMaskSelector.Select(pages, typeof(DefaultMask), typeof(DefaultMask)));
            Assert.Throws<InvalidOperationException>(() =>
                GlobalLoadingMaskSelector.Select(pages, typeof(DefaultMask), typeof(IGlobalLoadingMask)));
            Assert.Throws<InvalidOperationException>(() =>
                GlobalLoadingMaskSelector.Select(Array.Empty<Metadata.PageDescriptor>(), typeof(LocalOverlay), null));
        }
    }
}
