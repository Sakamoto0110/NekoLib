using System;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Tests.Unit.Fakes;
using Xunit;

namespace NekoLib.Navigation.Tests.Unit
{
    /// <summary>
    /// Pins the conflict-detection contract on <see cref="PageNavBootstrap.SetIdle{TPage}"/>.
    /// SetIdle is a top-level convenience equivalent to <c>ConfigurePages(cfg =&gt;
    /// cfg.Page&lt;T&gt;().AsIdle())</c>; the framework must fail loudly when the idle
    /// page is declared more than once or split across two different pages, so an
    /// ambiguous idle page never reaches the runtime's idle-resolver.
    /// </summary>
    public class PageNavBootstrapSetIdleTests
    {
        [Fact]
        public void SetIdle_called_twice_throws()
        {
            var bootstrap = PageNavBootstrap.Use<FakePlatformAdapter>(new object());
            bootstrap.SetIdle<StubIdle>();

            var ex = Assert.Throws<InvalidOperationException>(() => bootstrap.SetIdle<StubA>());
            Assert.Contains("SetIdle was already called", ex.Message);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SetIdle_and_ConfigurePages_AsIdle_on_different_pages_throws_on_start(bool explicitMask)
        {
            var bootstrap = PageNavBootstrap.Use<FakePlatformAdapter>(new object())
                .RegisterPagesFromAssembly(typeof(StubIdle).Assembly)
                .SetIdle<StubIdle>()
                .ConfigurePages(cfg => cfg.Page<StubA>().AsIdle());
            if (explicitMask) bootstrap.UseGlobalLoadingMask<StubLoadingMask>();

            var ex = Assert.Throws<InvalidOperationException>(() => bootstrap.Start());
            Assert.Contains("Multiple idle pages", ex.Message);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SetIdle_and_ConfigurePages_AsIdle_on_same_page_does_not_conflict(bool explicitMask)
        {
            var bootstrap = PageNavBootstrap.Use<FakePlatformAdapter>(new object())
                .RegisterPagesFromAssembly(typeof(StubIdle).Assembly)
                .SetIdle<StubIdle>()
                .ConfigurePages(cfg => cfg.Page<StubIdle>().AsIdle());
            if (explicitMask) bootstrap.UseGlobalLoadingMask<StubLoadingMask>();

            // Idle validation must succeed and reach the fake adapter's unimplemented CreateHost.
            Assert.Throws<NotImplementedException>(() => bootstrap.Start());
        }
    }
}
