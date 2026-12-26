using System;
using System.Threading.Tasks;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.History;
using NekoLib.Navigation.Runtime.Session;

namespace NekoLib.Navigation
{
    /// <summary>Application-wide navigation through the selected host.</summary>
    public static class NavigationService
    {
        /// <summary>
        /// The shared navigation target. Keep it to follow selection, or index it by
        /// binding ID to select and return a fixed host.
        /// </summary>
        public static NavigationTarget TargetHost { get; } = new NavigationTarget();

        /// <summary>The fixed host selected at the time of this read, or null when none is selected.</summary>
        public static NavigationHost? CurrentHost => TargetHost.CurrentHost;

        /// <summary>The current page of the selected host.</summary>
        public static IPageView? CurrentPage => TargetHost.CurrentPage;
        /// <summary>Stop the host selected at this call. Repeated calls on that host share its completion.</summary>
        public static Task Shutdown() => TargetHost.Shutdown();
        /// <summary>Request shutdown without waiting inside a navigation callback.</summary>
        public static void RequestShutdown() => TargetHost.RequestShutdown();

        /// <summary>The session belonging to this host.</summary>
        public static NavigationSession Session =>
            TargetHost.Session;
        /// <summary>The history maintained by this host.</summary>
        public static NavigationHistory History =>
            TargetHost.History;
        /// <summary>Whether a history entry can be restored.</summary>
        public static bool CanGoBack =>
            TargetHost.CanGoBack;
        /// <summary>The diagnostics hub of the host selected at access time. A retained hub stays with its origin.</summary>
        public static NavigationEventHub Events =>
            TargetHost.Events;
        /// <summary>Navigate to a registered page on this host.</summary>
        public static Task<NavigationResult> SwitchPage<T>(NavigationArgs? args = null) where T : IPageView =>
            TargetHost.SwitchPage<T>(args);
        /// <summary>Navigate to the specified registered type.</summary>
        public static Task<NavigationResult> SwitchPage(Type type, NavigationArgs? args = null) =>
            TargetHost.SwitchPage(type, args);
        /// <summary>Navigate to the configured idle page.</summary>
        public static Task GoIdleAsync() =>
            TargetHost.GoIdleAsync();
        /// <summary>Renew the idle deadline for input outside the observed surface.</summary>
        public static void NotifyUserInteraction() =>
            TargetHost.NotifyUserInteraction();
        /// <summary>Restore the previous page when available.</summary>
        public static Task<bool> GoBackAsync() =>
            TargetHost.GoBackAsync();
        /// <summary>Clear pages, history, overlays and caches while keeping the binding and session alive.</summary>
        public static Task ResetAsync() =>
            TargetHost.ResetAsync();
        /// <summary>Show a toast on this surface.</summary>
        public static void ShowToast<TToast>(object? payload = null, int durationMs = 3000) where TToast : class, IToastView =>
            TargetHost.ShowToast<TToast>(payload, durationMs);
        /// <summary>Dismiss the visible toast, if any.</summary>
        public static void DismissCurrentToast() =>
            TargetHost.DismissCurrentToast();
        /// <summary>Show a modal dialog without holding the navigation gate.</summary>
        public static Task<bool> ShowDialogAsync<TDialog>(object? payload = null) where TDialog : class, IDialogView =>
            TargetHost.ShowDialogAsync<TDialog>(payload);
        /// <summary>Show a typed prompt and await its result.</summary>
        public static Task<TResult?> ShowPromptAsync<TPrompt, TResult>(object? payload = null) where TPrompt : class, IPromptView<TResult> =>
            TargetHost.ShowPromptAsync<TPrompt, TResult>(payload);
        /// <summary>Show a light-dismiss popover.</summary>
        public static Task<bool> ShowPopoverAsync<TPopover>(object? payload = null) where TPopover : class, IPopoverView =>
            TargetHost.ShowPopoverAsync<TPopover>(payload);

#if DEBUG
        /// <summary>Assert that no navigation host remains mounted.</summary>
        public static void AssertFrameworkIsDown() => TargetHost.AssertFrameworkIsDown();
#endif

        /// <summary>Raised before evaluating guards for a navigation attempt. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigatingEventArgs>? Navigating
        {
            add => TargetHost.Navigating += value;
            remove => TargetHost.Navigating -= value;
        }

        /// <summary>Raised after the navigation and history update succeed. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigatedEventArgs>? Navigated
        {
            add => TargetHost.Navigated += value;
            remove => TargetHost.Navigated -= value;
        }

        /// <summary>Raised when a navigation attempt fails. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigationFailedEventArgs>? NavigationFailed
        {
            add => TargetHost.NavigationFailed += value;
            remove => TargetHost.NavigationFailed -= value;
        }

        /// <summary>Raised when the current page changes. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigationPageEventArgs>? CurrentChanged
        {
            add => TargetHost.CurrentChanged += value;
            remove => TargetHost.CurrentChanged -= value;
        }

        /// <summary>Raised when the history changes. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigationHostEventArgs>? HistoryChanged
        {
            add => TargetHost.HistoryChanged += value;
            remove => TargetHost.HistoryChanged -= value;
        }

        /// <summary>Raised for the first attached page of this host. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigationPageEventArgs>? OnFirstPageAttached
        {
            add => TargetHost.OnFirstPageAttached += value;
            remove => TargetHost.OnFirstPageAttached -= value;
        }

        /// <summary>Raised when the host has no attached pages. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageAttached
        {
            add => TargetHost.OnNoPageAttached += value;
            remove => TargetHost.OnNoPageAttached -= value;
        }

        /// <summary>Raised when the host has no visible pages. Follows the selected host.</summary>
        public static event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageVisible
        {
            add => TargetHost.OnNoPageVisible += value;
            remove => TargetHost.OnNoPageVisible -= value;
        }
    }
}
