using System;
using System.Threading.Tasks;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Runtime.History;
using NekoLib.Navigation.Runtime.Session;

namespace NekoLib.Navigation
{
    /// <summary>Fixed reference to one mounted surface. Changing the selected host never redirects this reference.</summary>
    public interface INavigationHost : IAsyncDisposable
    {
        /// <summary>Unique identity of this mount. It remains readable after shutdown.</summary>
        Guid BindingId { get; }
        /// <summary>Whether the binding still accepts requests. Admission is checked again on use.</summary>
        bool IsActive { get; }
        /// <summary>The current page, or null when blank or stopped.</summary>
        IPageView? Current { get; }
        /// <summary>Completion of this host's teardown. Observe it outside work that shutdown must drain.</summary>
        Task WhenStopped { get; }
        /// <summary>Request teardown without waiting from inside a callback.</summary>
        void RequestShutdown();
        /// <summary>Close admission and await teardown while keeping the owning UI loop alive.</summary>
        Task Shutdown();

        /// <summary>The session belonging to this host.</summary>
        NavigationSession Session { get; }
        /// <summary>The history maintained by this host.</summary>
        NavigationHistory History { get; }
        /// <summary>Whether a history entry can be restored.</summary>
        bool CanGoBack { get; }
        /// <summary>The diagnostics hub of this mount.</summary>
        NavigationEventHub Events { get; }
        /// <summary>Navigate to a registered page on this host.</summary>
        Task<NavigationResult> SwitchPage<T>(NavigationArgs? args = null) where T : IPageView;
        /// <summary>Navigate to the specified registered type.</summary>
        Task<NavigationResult> SwitchPage(Type type, NavigationArgs? args = null);
        /// <summary>Navigate to the configured idle page.</summary>
        Task GoIdleAsync();
        /// <summary>Renew the idle deadline for input outside the observed surface.</summary>
        void NotifyUserInteraction();
        /// <summary>Restore the previous page when available.</summary>
        Task<bool> GoBackAsync();
        /// <summary>Clear pages, history, overlays and caches while keeping the binding and session alive.</summary>
        Task ResetAsync();
        /// <summary>Show a toast on this surface.</summary>
        void ShowToast<TToast>(object? payload = null, int durationMs = 3000) where TToast : class, IToastView;
        /// <summary>Dismiss the visible toast, if any.</summary>
        void DismissCurrentToast();
        /// <summary>Show a modal dialog without holding the navigation gate.</summary>
        Task<bool> ShowDialogAsync<TDialog>(object? payload = null) where TDialog : class, IDialogView;
        /// <summary>Show a typed prompt and await its result.</summary>
        Task<TResult?> ShowPromptAsync<TPrompt, TResult>(object? payload = null) where TPrompt : class, IPromptView<TResult>;
        /// <summary>Show a light-dismiss popover.</summary>
        Task<bool> ShowPopoverAsync<TPopover>(object? payload = null) where TPopover : class, IPopoverView;
        /// <summary>Raised before evaluating guards for a navigation attempt.</summary>
        event NavigationEventHandler<NavigatingEventArgs>? Navigating;
        /// <summary>Raised after the navigation and history update succeed.</summary>
        event NavigationEventHandler<NavigatedEventArgs>? Navigated;
        /// <summary>Raised when a navigation attempt fails.</summary>
        event NavigationEventHandler<NavigationFailedEventArgs>? NavigationFailed;
        /// <summary>Raised when the current page changes.</summary>
        event NavigationEventHandler<NavigationPageEventArgs>? CurrentChanged;
        /// <summary>Raised when the history changes.</summary>
        event NavigationEventHandler<NavigationHostEventArgs>? HistoryChanged;
        /// <summary>Raised for the first attached page of this host.</summary>
        event NavigationEventHandler<NavigationPageEventArgs>? OnFirstPageAttached;
        /// <summary>Raised when the host has no attached pages.</summary>
        event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageAttached;
        /// <summary>Raised when the host has no visible pages.</summary>
        event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageVisible;
    }

    /// <summary>A host with a typed application owner. The owner is distinct from the native page surface.</summary>
    public interface INavigationHost<out TOwner> : INavigationHost where TOwner : class
    {
        /// <summary>The application owner on its dispatcher. Access after teardown throws.</summary>
        TOwner Owner { get; }

        /// <summary>Raised before evaluating guards for a navigation attempt.</summary>
        new event NavigationEventHandler<TOwner, NavigatingEventArgs>? Navigating;
        /// <summary>Raised after the navigation and history update succeed.</summary>
        new event NavigationEventHandler<TOwner, NavigatedEventArgs>? Navigated;
        /// <summary>Raised when a navigation attempt fails.</summary>
        new event NavigationEventHandler<TOwner, NavigationFailedEventArgs>? NavigationFailed;
        /// <summary>Raised when the current page changes.</summary>
        new event NavigationEventHandler<TOwner, NavigationPageEventArgs>? CurrentChanged;
        /// <summary>Raised when the history changes.</summary>
        new event NavigationEventHandler<TOwner, NavigationHostEventArgs>? HistoryChanged;
        /// <summary>Raised for the first attached page of this host.</summary>
        new event NavigationEventHandler<TOwner, NavigationPageEventArgs>? OnFirstPageAttached;
        /// <summary>Raised when the host has no attached pages.</summary>
        new event NavigationEventHandler<TOwner, NavigationHostEventArgs>? OnNoPageAttached;
        /// <summary>Raised when the host has no visible pages.</summary>
        new event NavigationEventHandler<TOwner, NavigationHostEventArgs>? OnNoPageVisible;
    }

    /// <summary>Per-mount commands and synchronous event subscriptions returned by the bootstrap.</summary>
    public class NavigationHost : INavigationHost
    {
        internal readonly NavigationHostEvents _events;
        internal NavigationEntry Entry { get; }
        internal void SubscribeIfOpen(Action subscribe) => _events.SubscribeIfOpen(subscribe);
        internal NavigationHost(NavigationEntry entry)
        {
            Entry = entry;
            _events = entry.Context.Signals;
        }

        /// <inheritdoc/>
        public Guid BindingId => Entry.BindingId;
        /// <inheritdoc/>
        public bool IsActive => Entry.IsActive;
        /// <inheritdoc/>
        public IPageView? Current => Entry.Current;
        /// <inheritdoc/>
        public Task WhenStopped => Entry.WhenStopped;
        /// <inheritdoc/>
        public void RequestShutdown() => Entry.RequestShutdown();
        /// <inheritdoc/>
        public Task Shutdown()
        {
            RequestShutdown();
            return WhenStopped;
        }
        /// <inheritdoc/>
        public ValueTask DisposeAsync() => new ValueTask(Shutdown());

        /// <inheritdoc/>
        public NavigationSession Session =>
            Entry.Session;
        /// <inheritdoc/>
        public NavigationHistory History =>
            Entry.Context.History;
        /// <inheritdoc/>
        public bool CanGoBack =>
            History.CanGoBack;
        /// <inheritdoc/>
        public NavigationEventHub Events =>
            Entry.Context.Events;
        /// <inheritdoc/>
        public Task<NavigationResult> SwitchPage<T>(NavigationArgs? args = null) where T : IPageView =>
            SwitchPage(typeof(T), args);
        /// <inheritdoc/>
        public Task<NavigationResult> SwitchPage(Type type, NavigationArgs? args = null) =>
            Entry.Invoke(runtime => runtime.NavigateAsync(type, args));
        /// <inheritdoc/>
        public Task GoIdleAsync() =>
            Entry.Invoke(runtime => runtime.GoIdleAsync());
        /// <inheritdoc/>
        public void NotifyUserInteraction() =>
            Entry.NotifyUserInteraction();
        /// <inheritdoc/>
        public Task<bool> GoBackAsync() =>
            Entry.Invoke(runtime => runtime.GoBackAsync());
        /// <inheritdoc/>
        public Task ResetAsync() =>
            Entry.Invoke(runtime => runtime.ResetAsync());
        /// <inheritdoc/>
        public void ShowToast<TToast>(object? payload = null, int durationMs = 3000) where TToast : class, IToastView =>
            Entry.Admit((runtime, done) => runtime.ShowToast<TToast>(payload!, durationMs, done));
        /// <inheritdoc/>
        public void DismissCurrentToast() =>
            Entry.Admit((runtime, done) => runtime.DismissCurrentToast(done));
        /// <inheritdoc/>
        public Task<bool> ShowDialogAsync<TDialog>(object? payload = null) where TDialog : class, IDialogView =>
            Entry.Admit((runtime, done) => runtime.ShowDialogAsync<TDialog>(payload!, done));
        /// <inheritdoc/>
        public Task<TResult?> ShowPromptAsync<TPrompt, TResult>(object? payload = null) where TPrompt : class, IPromptView<TResult> =>
            Entry.Admit((runtime, done) => runtime.ShowPromptAsync<TPrompt, TResult>(payload!, done));
        /// <inheritdoc/>
        public Task<bool> ShowPopoverAsync<TPopover>(object? payload = null) where TPopover : class, IPopoverView =>
            Entry.Admit((runtime, done) => runtime.ShowPopoverAsync<TPopover>(payload!, done));

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigatingEventArgs>? Navigating
        {
            add => _events.Add(ref _events.Navigating, value);
            remove => _events.Remove(ref _events.Navigating, value);
        }

        internal void RaiseNavigating(NavigatingEventArgs e) => _events.Publish(ref _events.Navigating, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigatedEventArgs>? Navigated
        {
            add => _events.Add(ref _events.Navigated, value);
            remove => _events.Remove(ref _events.Navigated, value);
        }

        internal void RaiseNavigated(NavigatedEventArgs e) => _events.Publish(ref _events.Navigated, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigationFailedEventArgs>? NavigationFailed
        {
            add => _events.Add(ref _events.NavigationFailed, value);
            remove => _events.Remove(ref _events.NavigationFailed, value);
        }

        internal void RaiseNavigationFailed(NavigationFailedEventArgs e) => _events.Publish(ref _events.NavigationFailed, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigationPageEventArgs>? CurrentChanged
        {
            add => _events.Add(ref _events.CurrentChanged, value);
            remove => _events.Remove(ref _events.CurrentChanged, value);
        }

        internal void RaiseCurrentChanged(NavigationPageEventArgs e) => _events.Publish(ref _events.CurrentChanged, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigationHostEventArgs>? HistoryChanged
        {
            add => _events.Add(ref _events.HistoryChanged, value);
            remove => _events.Remove(ref _events.HistoryChanged, value);
        }

        internal void RaiseHistoryChanged(NavigationHostEventArgs e) => _events.Publish(ref _events.HistoryChanged, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigationPageEventArgs>? OnFirstPageAttached
        {
            add => _events.Add(ref _events.OnFirstPageAttached, value);
            remove => _events.Remove(ref _events.OnFirstPageAttached, value);
        }

        internal void RaiseOnFirstPageAttached(NavigationPageEventArgs e) => _events.Publish(ref _events.OnFirstPageAttached, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageAttached
        {
            add => _events.Add(ref _events.OnNoPageAttached, value);
            remove => _events.Remove(ref _events.OnNoPageAttached, value);
        }

        internal void RaiseOnNoPageAttached(NavigationHostEventArgs e) => _events.Publish(ref _events.OnNoPageAttached, this, e);

        /// <inheritdoc/>
        public event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageVisible
        {
            add => _events.Add(ref _events.OnNoPageVisible, value);
            remove => _events.Remove(ref _events.OnNoPageVisible, value);
        }

        internal void RaiseOnNoPageVisible(NavigationHostEventArgs e) => _events.Publish(ref _events.OnNoPageVisible, this, e);

        internal virtual void Close()
        {
            _events.Close();
        }
    }

    /// <summary>A fixed navigation host carrying a strongly typed shell reference.</summary>
    public sealed class NavigationHost<TOwner> : NavigationHost, INavigationHost<TOwner> where TOwner : class
    {
        private TOwner? _owner;
        internal NavigationHost(NavigationEntry entry, TOwner owner) : base(entry) => _owner = owner;

        /// <inheritdoc/>
        public TOwner Owner => System.Threading.Volatile.Read(ref _owner)
            ?? throw new ObjectDisposedException(nameof(NavigationHost));

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigatingEventArgs>? Navigating
        {
            add => _events.Add(ref _events.Navigating, value);
            remove => _events.Remove(ref _events.Navigating, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigatedEventArgs>? Navigated
        {
            add => _events.Add(ref _events.Navigated, value);
            remove => _events.Remove(ref _events.Navigated, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigationFailedEventArgs>? NavigationFailed
        {
            add => _events.Add(ref _events.NavigationFailed, value);
            remove => _events.Remove(ref _events.NavigationFailed, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigationPageEventArgs>? CurrentChanged
        {
            add => _events.Add(ref _events.CurrentChanged, value);
            remove => _events.Remove(ref _events.CurrentChanged, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigationHostEventArgs>? HistoryChanged
        {
            add => _events.Add(ref _events.HistoryChanged, value);
            remove => _events.Remove(ref _events.HistoryChanged, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigationPageEventArgs>? OnFirstPageAttached
        {
            add => _events.Add(ref _events.OnFirstPageAttached, value);
            remove => _events.Remove(ref _events.OnFirstPageAttached, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigationHostEventArgs>? OnNoPageAttached
        {
            add => _events.Add(ref _events.OnNoPageAttached, value);
            remove => _events.Remove(ref _events.OnNoPageAttached, value);
        }

        /// <inheritdoc/>
        public new event NavigationEventHandler<TOwner, NavigationHostEventArgs>? OnNoPageVisible
        {
            add => _events.Add(ref _events.OnNoPageVisible, value);
            remove => _events.Remove(ref _events.OnNoPageVisible, value);
        }

        internal override void Close()
        {
            base.Close();
            System.Threading.Interlocked.Exchange(ref _owner, null);
        }
    }
}
