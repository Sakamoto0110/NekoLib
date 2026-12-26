using System;
using System.Diagnostics;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Metadata;

namespace NekoLib.Navigation
{
    /// <summary>Receives an event synchronously on the originating host's dispatcher.</summary>
    public delegate void NavigationEventHandler<TEventArgs>(INavigationHost sender, TEventArgs e)
        where TEventArgs : NavigationHostEventArgs;

    /// <summary>Receives a fixed host and its typed owner on the originating dispatcher.</summary>
    public delegate void NavigationEventHandler<in TOwner, TEventArgs>(INavigationHost<TOwner> sender, TEventArgs e)
        where TOwner : class where TEventArgs : NavigationHostEventArgs;

    /// <summary>Immutable origin of a host notification, captured before invoking subscribers.</summary>
    public class NavigationHostEventArgs : EventArgs
    {
        /// <summary>Unique identity of the original mount, including after a selection change.</summary>
        public Guid BindingId { get; }
        /// <summary>UTC time at emission.</summary>
        public DateTime TimestampUtc { get; }
        /// <summary>Increasing event number within this binding.</summary>
        public long Sequence { get; }

        internal NavigationHostEventArgs(Guid bindingId, long sequence)
        {
            BindingId = bindingId;
            Sequence = sequence;
            TimestampUtc = DateTime.UtcNow;
        }
    }

    /// <summary>A page attachment or a change of current page.</summary>
    public sealed class NavigationPageEventArgs : NavigationHostEventArgs
    {
        /// <summary>The affected page, or null when the current page is cleared.</summary>
        public IPageView? Page { get; }

        internal NavigationPageEventArgs(Guid id, long sequence, IPageView? page)
            : base(id, sequence) => Page = page;
    }

    /// <summary>Describes a navigation attempt before its guards run.</summary>
    public sealed class NavigatingEventArgs : NavigationHostEventArgs
    {
        /// <summary>The previous page, if any.</summary>
        public IPageView? From { get; }
        /// <summary>The requested page type for this attempt.</summary>
        public Type Target { get; }
        /// <summary>Arguments after descriptor defaults have been applied.</summary>
        public NavigationArgs Arguments { get; }

        internal NavigatingEventArgs(Guid id, long sequence, IPageView? from, Type target, NavigationArgs args)
            : base(id, sequence) => (From, Target, Arguments) = (from, target, args);
    }

    /// <summary>A completed navigation, including the page that was actually shown.</summary>
    public sealed class NavigatedEventArgs : NavigationHostEventArgs
    {
        /// <summary>The previous page, if any.</summary>
        public IPageView? From { get; }
        /// <summary>The newly displayed page.</summary>
        public IPageView To { get; }
        /// <summary>The effective arguments of the successful attempt.</summary>
        public NavigationArgs Arguments { get; }

        internal NavigatedEventArgs(Guid id, long sequence, IPageView? from, IPageView to, NavigationArgs args)
            : base(id, sequence) => (From, To, Arguments) = (from, to, args);
    }

    /// <summary>A navigation failure at the originating host.</summary>
    public sealed class NavigationFailedEventArgs : NavigationHostEventArgs
    {
        /// <summary>The outgoing page, if any.</summary>
        public IPageView? From { get; }
        /// <summary>The page type of the failed attempt.</summary>
        public Type Target { get; }
        /// <summary>The exception raised by this attempt.</summary>
        public Exception Error { get; }

        internal NavigationFailedEventArgs(Guid id, long sequence, IPageView? from, Type target, Exception error)
            : base(id, sequence) => (From, Target, Error) = (from, target, error);
    }

    // A closed source cannot acquire new subscribers through an old host reference.
    internal sealed class NavigationHostEvents
    {
        private readonly object _sync = new object();
        private bool _closed;

        internal NavigationEventHandler<NavigatingEventArgs>? Navigating;
        internal NavigationEventHandler<NavigatedEventArgs>? Navigated;
        internal NavigationEventHandler<NavigationFailedEventArgs>? NavigationFailed;
        internal NavigationEventHandler<NavigationPageEventArgs>? CurrentChanged;
        internal NavigationEventHandler<NavigationHostEventArgs>? HistoryChanged;
        internal NavigationEventHandler<NavigationPageEventArgs>? OnFirstPageAttached;
        internal NavigationEventHandler<NavigationHostEventArgs>? OnNoPageAttached;
        internal NavigationEventHandler<NavigationHostEventArgs>? OnNoPageVisible;

        // Selection can race with teardown. Only install forwarding on an open stream.
        // The action only wires library delegates and never invokes the consumer.
        internal void SubscribeIfOpen(Action subscribe)
        {
            lock (_sync)
            {
                if (!_closed) subscribe();
            }
        }

        internal void Add<T>(ref NavigationEventHandler<T>? handlers, NavigationEventHandler<T>? handler)
            where T : NavigationHostEventArgs
        {
            lock (_sync)
            {
                if (_closed) throw new ObjectDisposedException(nameof(NavigationHost));
                handlers += handler;
            }
        }

        internal void Remove<T>(ref NavigationEventHandler<T>? handlers, NavigationEventHandler<T>? handler)
            where T : NavigationHostEventArgs
        {
            lock (_sync) handlers -= handler;
        }

        // Combining delegates converted by variance can throw even when their signatures
        // are compatible. Normalize each typed subscriber into the same untyped stream.
        private sealed class Forwarder<TOwner, T> where TOwner : class where T : NavigationHostEventArgs
        {
            internal readonly NavigationEventHandler<TOwner, T> Handler;
            internal Forwarder(NavigationEventHandler<TOwner, T> handler) => Handler = handler;
            internal void Invoke(INavigationHost sender, T args) => Handler((INavigationHost<TOwner>)sender, args);
        }

        internal void Add<TOwner, T>(ref NavigationEventHandler<T>? handlers, NavigationEventHandler<TOwner, T>? value)
            where TOwner : class where T : NavigationHostEventArgs
        {
            if (value == null) return;
            lock (_sync)
            {
                if (_closed) throw new ObjectDisposedException(nameof(NavigationHost));
                foreach (NavigationEventHandler<TOwner, T> handler in value.GetInvocationList())
                    handlers += new Forwarder<TOwner, T>(handler).Invoke;
            }
        }

        internal void Remove<TOwner, T>(ref NavigationEventHandler<T>? handlers, NavigationEventHandler<TOwner, T>? value)
            where TOwner : class where T : NavigationHostEventArgs
        {
            if (value == null) return;
            lock (_sync)
            {
                if (handlers == null) return;
                var current = handlers.GetInvocationList();
                var requested = value.GetInvocationList();
                // Match the last contiguous invocation list, including duplicate subscriptions.
                for (int i = current.Length - requested.Length; i >= 0; i--)
                {
                    int j = 0;
                    while (j < requested.Length && current[i + j].Target is Forwarder<TOwner, T> adapter &&
                           adapter.Handler.Equals(requested[j])) j++;
                    if (j != requested.Length) continue;

                    for (int k = 0; k < j; k++)
                        handlers -= (NavigationEventHandler<T>)current[i + k];
                    return;
                }
            }
        }

        internal void Close()
        {
            lock (_sync)
            {
                _closed = true;
                Navigating = null;
                Navigated = null;
                NavigationFailed = null;
                CurrentChanged = null;
                HistoryChanged = null;
                OnFirstPageAttached = null;
                OnNoPageAttached = null;
                OnNoPageVisible = null;
            }
        }

        internal void Publish<T>(ref NavigationEventHandler<T>? handlers, INavigationHost sender, T args)
            where T : NavigationHostEventArgs
        {
            NavigationEventHandler<T>? snapshot;
            lock (_sync) snapshot = handlers;
            Invoke(snapshot, sender, args);
        }

        internal static void Invoke<T>(NavigationEventHandler<T>? snapshot, INavigationHost sender, T args)
            where T : NavigationHostEventArgs
        {
            if (snapshot == null) return;
            foreach (NavigationEventHandler<T> subscriber in snapshot.GetInvocationList())
            {
                try { subscriber(sender, args); }
                catch (Exception ex) { Debug.WriteLine("[Navigation] Event subscriber failed. " + ex); }
            }
        }
    }
}
