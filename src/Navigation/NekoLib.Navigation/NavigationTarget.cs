using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Core;
using NekoLib.Navigation.Runtime.History;
using NekoLib.Navigation.Runtime.Session;

namespace NekoLib.Navigation
{
    /// <summary>
    /// A live route to the selected host. Each call captures its destination once.
    /// Indexing by binding ID selects and returns a fixed host. A retained target follows later selections.
    /// </summary>
    public sealed class NavigationTarget
    {
        private sealed class SurfaceIdentity : IEqualityComparer<object>
        {
            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }

        private readonly ConcurrentDictionary<object, Reservation> _surfaces =
            new ConcurrentDictionary<object, Reservation>(new SurfaceIdentity());
        private readonly object _sync = new object();
        private readonly Dictionary<Guid, Reservation> _bindings = new Dictionary<Guid, Reservation>();
        private long _activation;
        private Selection? _selected;
        private readonly NavigationHostEvents _handlers = new NavigationHostEvents();
        internal NavigationTarget() { }

        /// <summary>Return an active host by ID without changing the selection.</summary>
        public bool TryGetHost(Guid bindingId, out NavigationHost? host)
        {
            lock (_sync)
            {
                if (_bindings.TryGetValue(bindingId, out var slot) && slot.Host!.IsActive)
                {
                    host = slot.Host;
                    return true;
                }
                host = null;
                return false;
            }
        }

        /// <summary>Select an active host for subsequent unqualified calls and return its fixed reference.</summary>
        /// <exception cref="KeyNotFoundException">The binding is unavailable or has stopped accepting work.</exception>
        public NavigationHost this[Guid bindingId]
        {
            get
            {
                lock (_sync)
                {
                    if (!_bindings.TryGetValue(bindingId, out var slot) || !slot.Host!.IsActive)
                        throw new KeyNotFoundException("No active navigation host for binding " + bindingId + ".");
                    Select(slot);
                    return slot.Host;
                }
            }
        }

        /// <summary>The most recently started or explicitly selected host, including during its shutdown.</summary>
        public NavigationHost? CurrentHost
        {
            get { lock (_sync) return _selected?.Host; }
        }

        private NavigationHost Selected => CurrentHost ??
            throw new InvalidOperationException("Navigation is not mounted. Call PageNavBootstrap.Start() first.");

        // A reservation precedes all consumer callbacks. Its identity also protects removal after remount.
        internal sealed class Reservation
        {
            private readonly NavigationTarget _registry;
            internal object Surface { get; }
            internal NavigationHost? Host { get; set; }
            internal long Activation { get; set; }
            internal object? PendingCleanup { get; private set; }

            internal Reservation(NavigationTarget registry, object surface)
            {
                _registry = registry;
                Surface = surface;
            }

            internal void Publish(NavigationHost host) => _registry.Publish(this, host);
            internal void Release() => _registry.Remove(this, null);
            internal void Retain(object pending) => _registry.Remove(this, pending);
            internal void Keep(object? pending) => PendingCleanup = pending;
        }

        internal Reservation Reserve(object surface)
        {
            var slot = new Reservation(this, surface);
            if (!_surfaces.TryAdd(surface, slot))
                throw new InvalidOperationException("This surface is already mounted, starting or awaiting confirmed cleanup.");
            return slot;
        }

        private void Publish(Reservation slot, NavigationHost host)
        {
            lock (_sync)
            {
                if (!_surfaces.TryGetValue(slot.Surface, out var owner) || !ReferenceEquals(slot, owner) ||
                    slot.Host != null || slot.PendingCleanup != null)
                    throw new InvalidOperationException("The navigation reservation is no longer available.");

                _bindings.Add(host.BindingId, slot);
                slot.Host = host;
                Select(slot);
                host.Entry.EnableAdmission();
            }
        }

        private void Select(Reservation slot)
        {
            slot.Activation = ++_activation;
            if (ReferenceEquals(_selected?.Host, slot.Host)) return;
            _selected?.Detach();
            _selected = new Selection(this, slot.Host!);
            _selected.Host.SubscribeIfOpen(_selected.Attach);
        }

        private void Remove(Reservation slot, object? pending)
        {
            lock (_sync)
            {
                if (!_surfaces.TryGetValue(slot.Surface, out var owner) || !ReferenceEquals(slot, owner))
                    return;

                var host = slot.Host;
                if (host != null)
                {
                    _bindings.Remove(host.BindingId);
                    if (ReferenceEquals(_selected?.Host, host))
                    {
                        _selected!.Detach();
                        _selected = null;
                        Reservation? next = null;
                        foreach (var candidate in _bindings.Values)
                            if (candidate.Host!.IsActive && (next == null || candidate.Activation > next.Activation))
                                next = candidate;
                        if (next != null) Select(next);
                    }
                    if (_bindings.Count == 0) ClearHandlers();
                }

                slot.Keep(pending);
                if (pending == null)
                {
                    // Conditional key/value removal is available on both net481 and .NET 9.
                    var entries = (ICollection<KeyValuePair<object, Reservation>>)_surfaces;
                    if (!entries.Remove(new KeyValuePair<object, Reservation>(slot.Surface, slot)))
                        throw new InvalidOperationException("Navigation reservation changed during cleanup.");
                }
            }
        }

        /// <summary>The current page of the selected host.</summary>
        public IPageView? CurrentPage => CurrentHost?.Current;
        /// <summary>Stop the host selected at this call. Repeated calls on that host share its completion.</summary>
        public Task Shutdown() => CurrentHost?.Shutdown() ?? Task.CompletedTask;
        /// <summary>Request shutdown without waiting inside a navigation callback.</summary>
        public void RequestShutdown() => CurrentHost?.RequestShutdown();

        /// <summary>The session belonging to this host.</summary>
        public NavigationSession Session =>
            Selected.Session;
        /// <summary>The history maintained by this host.</summary>
        public NavigationHistory History =>
            Selected.History;
        /// <summary>Whether a history entry can be restored.</summary>
        public bool CanGoBack =>
            Selected.CanGoBack;
        /// <summary>The diagnostics hub of the host selected at access time. A retained hub stays with its origin.</summary>
        public NavigationEventHub Events =>
            Selected.Events;
        /// <summary>Navigate to a registered page on this host.</summary>
        public Task<NavigationResult> SwitchPage<T>(NavigationArgs? args = null) where T : IPageView =>
            Selected.SwitchPage<T>(args);
        /// <summary>Navigate to the specified registered type.</summary>
        public Task<NavigationResult> SwitchPage(Type type, NavigationArgs? args = null) =>
            Selected.SwitchPage(type, args);
        /// <summary>Navigate to the configured idle page.</summary>
        public Task GoIdleAsync() =>
            Selected.GoIdleAsync();
        /// <summary>Renew the idle deadline for input outside the observed surface.</summary>
        public void NotifyUserInteraction() =>
            CurrentHost?.NotifyUserInteraction();
        /// <summary>Restore the previous page when available.</summary>
        public Task<bool> GoBackAsync() =>
            Selected.GoBackAsync();
        /// <summary>Clear pages, history, overlays and caches while keeping the binding and session alive.</summary>
        public Task ResetAsync() =>
            Selected.ResetAsync();
        /// <summary>Show a toast on this surface.</summary>
        public void ShowToast<TToast>(object? payload = null, int durationMs = 3000) where TToast : class, IToastView =>
            Selected.ShowToast<TToast>(payload, durationMs);
        /// <summary>Dismiss the visible toast, if any.</summary>
        public void DismissCurrentToast() =>
            Selected.DismissCurrentToast();
        /// <summary>Show a modal dialog without holding the navigation gate.</summary>
        public Task<bool> ShowDialogAsync<TDialog>(object? payload = null) where TDialog : class, IDialogView =>
            Selected.ShowDialogAsync<TDialog>(payload);
        /// <summary>Show a typed prompt and await its result.</summary>
        public Task<TResult?> ShowPromptAsync<TPrompt, TResult>(object? payload = null) where TPrompt : class, IPromptView<TResult> =>
            Selected.ShowPromptAsync<TPrompt, TResult>(payload);
        /// <summary>Show a light-dismiss popover.</summary>
        public Task<bool> ShowPopoverAsync<TPopover>(object? payload = null) where TPopover : class, IPopoverView =>
            Selected.ShowPopoverAsync<TPopover>(payload);

#if DEBUG
        /// <summary>Assert that no navigation host remains mounted.</summary>
        internal void AssertFrameworkIsDown()
        {
            lock (_sync)
                if (_bindings.Count != 0) throw new InvalidOperationException("Navigation is still mounted.");
        }
#endif

        // An optional subscriber of the selected public host. No runtime calls this resolver.
        private sealed class Selection
        {
            private readonly NavigationTarget _target;
            internal NavigationHost Host { get; }

            internal Selection(NavigationTarget target, NavigationHost host)
            {
                _target = target;
                Host = host;
            }

            internal void Attach()
            {
                if (_target._handlers.Navigating != null) Host.Navigating += ForwardNavigating;
                if (_target._handlers.Navigated != null) Host.Navigated += ForwardNavigated;
                if (_target._handlers.NavigationFailed != null) Host.NavigationFailed += ForwardNavigationFailed;
                if (_target._handlers.CurrentChanged != null) Host.CurrentChanged += ForwardCurrentChanged;
                if (_target._handlers.HistoryChanged != null) Host.HistoryChanged += ForwardHistoryChanged;
                if (_target._handlers.OnFirstPageAttached != null) Host.OnFirstPageAttached += ForwardOnFirstPageAttached;
                if (_target._handlers.OnNoPageAttached != null) Host.OnNoPageAttached += ForwardOnNoPageAttached;
                if (_target._handlers.OnNoPageVisible != null) Host.OnNoPageVisible += ForwardOnNoPageVisible;
            }

            internal void Detach()
            {
                Host.Navigating -= ForwardNavigating;
                Host.Navigated -= ForwardNavigated;
                Host.NavigationFailed -= ForwardNavigationFailed;
                Host.CurrentChanged -= ForwardCurrentChanged;
                Host.HistoryChanged -= ForwardHistoryChanged;
                Host.OnFirstPageAttached -= ForwardOnFirstPageAttached;
                Host.OnNoPageAttached -= ForwardOnNoPageAttached;
                Host.OnNoPageVisible -= ForwardOnNoPageVisible;
            }

            // A callback already copied into an old invocation list must not reach a new selection.
            private void Forward<T>(ref NavigationEventHandler<T>? field, INavigationHost sender, T args)
                where T : NavigationHostEventArgs
            {
                NavigationEventHandler<T>? snapshot;
                lock (_target._sync)
                {
                    if (!ReferenceEquals(_target._selected, this)) return;
                    snapshot = field;
                }
                NavigationHostEvents.Invoke(snapshot, sender, args);
            }

            internal void ForwardNavigating(INavigationHost sender, NavigatingEventArgs e) =>
                Forward(ref _target._handlers.Navigating, sender, e);
            internal void ForwardNavigated(INavigationHost sender, NavigatedEventArgs e) =>
                Forward(ref _target._handlers.Navigated, sender, e);
            internal void ForwardNavigationFailed(INavigationHost sender, NavigationFailedEventArgs e) =>
                Forward(ref _target._handlers.NavigationFailed, sender, e);
            internal void ForwardCurrentChanged(INavigationHost sender, NavigationPageEventArgs e) =>
                Forward(ref _target._handlers.CurrentChanged, sender, e);
            internal void ForwardHistoryChanged(INavigationHost sender, NavigationHostEventArgs e) =>
                Forward(ref _target._handlers.HistoryChanged, sender, e);
            internal void ForwardOnFirstPageAttached(INavigationHost sender, NavigationPageEventArgs e) =>
                Forward(ref _target._handlers.OnFirstPageAttached, sender, e);
            internal void ForwardOnNoPageAttached(INavigationHost sender, NavigationHostEventArgs e) =>
                Forward(ref _target._handlers.OnNoPageAttached, sender, e);
            internal void ForwardOnNoPageVisible(INavigationHost sender, NavigationHostEventArgs e) =>
                Forward(ref _target._handlers.OnNoPageVisible, sender, e);
        }

        private void ClearHandlers()
        {
            _handlers.Navigating = null;
            _handlers.Navigated = null;
            _handlers.NavigationFailed = null;
            _handlers.CurrentChanged = null;
            _handlers.HistoryChanged = null;
            _handlers.OnFirstPageAttached = null;
            _handlers.OnNoPageAttached = null;
            _handlers.OnNoPageVisible = null;
        }

        private void Subscribe<T>(ref NavigationEventHandler<T>? handlers,
            NavigationEventHandler<T>? value, Action<Selection> attach) where T : NavigationHostEventArgs
        {
            if (value == null) return;
            lock (_sync)
            {
                if (handlers == null && _selected is Selection current)
                    current.Host.SubscribeIfOpen(() => attach(current));
                handlers += value;
            }
        }

        private void Unsubscribe<T>(ref NavigationEventHandler<T>? handlers,
            NavigationEventHandler<T>? value, Action<Selection> detach) where T : NavigationHostEventArgs
        {
            lock (_sync)
            {
                handlers -= value;
                if (handlers == null && _selected is Selection current)
                    detach(current);
            }
        }

        /// <summary>Raised before evaluating guards for a navigation attempt. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigatingEventArgs>? Navigating
        {
            add => Subscribe(ref _handlers.Navigating, value,
                current => current.Host.Navigating += current.ForwardNavigating);
            remove => Unsubscribe(ref _handlers.Navigating, value,
                current => current.Host.Navigating -= current.ForwardNavigating);
        }

        /// <summary>Raised after the navigation and history update succeed. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigatedEventArgs>? Navigated
        {
            add => Subscribe(ref _handlers.Navigated, value,
                current => current.Host.Navigated += current.ForwardNavigated);
            remove => Unsubscribe(ref _handlers.Navigated, value,
                current => current.Host.Navigated -= current.ForwardNavigated);
        }

        /// <summary>Raised when a navigation attempt fails. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigationFailedEventArgs>? NavigationFailed
        {
            add => Subscribe(ref _handlers.NavigationFailed, value,
                current => current.Host.NavigationFailed += current.ForwardNavigationFailed);
            remove => Unsubscribe(ref _handlers.NavigationFailed, value,
                current => current.Host.NavigationFailed -= current.ForwardNavigationFailed);
        }

        /// <summary>Raised when the current page changes. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigationPageEventArgs>? CurrentChanged
        {
            add => Subscribe(ref _handlers.CurrentChanged, value,
                current => current.Host.CurrentChanged += current.ForwardCurrentChanged);
            remove => Unsubscribe(ref _handlers.CurrentChanged, value,
                current => current.Host.CurrentChanged -= current.ForwardCurrentChanged);
        }

        /// <summary>Raised when the history changes. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigationHostEventArgs>? HistoryChanged
        {
            add => Subscribe(ref _handlers.HistoryChanged, value,
                current => current.Host.HistoryChanged += current.ForwardHistoryChanged);
            remove => Unsubscribe(ref _handlers.HistoryChanged, value,
                current => current.Host.HistoryChanged -= current.ForwardHistoryChanged);
        }

        /// <summary>Raised for the first attached page of this host. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigationPageEventArgs>? OnFirstPageAttached
        {
            add => Subscribe(ref _handlers.OnFirstPageAttached, value,
                current => current.Host.OnFirstPageAttached += current.ForwardOnFirstPageAttached);
            remove => Unsubscribe(ref _handlers.OnFirstPageAttached, value,
                current => current.Host.OnFirstPageAttached -= current.ForwardOnFirstPageAttached);
        }

        /// <summary>Raised when the host has no attached pages. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageAttached
        {
            add => Subscribe(ref _handlers.OnNoPageAttached, value,
                current => current.Host.OnNoPageAttached += current.ForwardOnNoPageAttached);
            remove => Unsubscribe(ref _handlers.OnNoPageAttached, value,
                current => current.Host.OnNoPageAttached -= current.ForwardOnNoPageAttached);
        }

        /// <summary>Raised when the host has no visible pages. Follows the selected host.</summary>
        public event NavigationEventHandler<NavigationHostEventArgs>? OnNoPageVisible
        {
            add => Subscribe(ref _handlers.OnNoPageVisible, value,
                current => current.Host.OnNoPageVisible += current.ForwardOnNoPageVisible);
            remove => Unsubscribe(ref _handlers.OnNoPageVisible, value,
                current => current.Host.OnNoPageVisible -= current.ForwardOnNoPageVisible);
        }
    }
}
