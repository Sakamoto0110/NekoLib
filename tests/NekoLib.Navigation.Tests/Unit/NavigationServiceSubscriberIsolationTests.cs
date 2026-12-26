using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Tests.Unit.Fakes;
using System;
using System.Threading.Tasks;
using Xunit;

namespace NekoLib.Navigation.Tests.Unit
{
    [Collection("NavigationServiceFacade")]
    public class NavigationServiceSubscriberIsolationTests
    {
        [Fact]
        public async Task FacadeEvents_ThrowingSubscriber_DoesNotSuppressLaterSubscribers()
        {
            await NavigationService.Shutdown();
            var fixture = RuntimeTestFixture.Build<StubIdle>(
                typeof(StubA),
                typeof(StubB));
            fixture.Mount();

            int navigating = 0;
            int navigated = 0;
            int failed = 0;
            int currentChanged = 0;
            int historyChanged = 0;
            int firstAttached = 0;
            int noAttached = 0;
            int noVisible = 0;

            NavigationService.Navigating += ThrowSubscriber;
            NavigationService.Navigating += (_, _) => navigating++;
            NavigationService.Navigated += ThrowSubscriber;
            NavigationService.Navigated += (_, _) => navigated++;
            NavigationService.NavigationFailed += ThrowSubscriber;
            NavigationService.NavigationFailed += (_, _) => failed++;
            NavigationService.CurrentChanged += ThrowSubscriber;
            NavigationService.CurrentChanged += (_, _) => currentChanged++;
            NavigationService.HistoryChanged += ThrowSubscriber;
            NavigationService.HistoryChanged += (_, _) => historyChanged++;
            NavigationService.OnFirstPageAttached += ThrowSubscriber;
            NavigationService.OnFirstPageAttached += (_, _) => firstAttached++;
            NavigationService.OnNoPageAttached += ThrowSubscriber;
            NavigationService.OnNoPageAttached += (_, _) => noAttached++;
            NavigationService.OnNoPageVisible += ThrowSubscriber;
            NavigationService.OnNoPageVisible += (_, _) => noVisible++;

            try
            {
                await NavigationService.SwitchPage<StubA>();

                Assert.Equal(1, navigating);
                Assert.Equal(1, navigated);
                Assert.Equal(1, currentChanged);
                Assert.Equal(1, firstAttached);

                await NavigationService.SwitchPage<StubB>();
                Assert.Equal(2, currentChanged);

                // Reset the blank-shell counters so this assertion covers the
                // intentional teardown transition rather than a transient gap
                // between two pages.
                noAttached = 0;
                noVisible = 0;
                await NavigationService.ResetAsync();

                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => NavigationService.SwitchPage(typeof(string)));

                Assert.Equal(2, navigating);
                Assert.Equal(2, navigated);
                Assert.Equal(1, failed);
                Assert.True(historyChanged >= 1);
                Assert.Equal(1, noAttached);
                Assert.Equal(1, noVisible);
            }
            finally
            {
                await NavigationService.Shutdown();
            }
        }

        private static void ThrowSubscriber(INavigationHost sender, NavigationHostEventArgs e)
            => throw new InvalidOperationException("subscriber failed");
    }
}
