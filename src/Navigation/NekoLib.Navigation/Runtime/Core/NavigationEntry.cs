using System;
using System.Threading;
using System.Threading.Tasks;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.Contracts.Pages;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Session;

namespace NekoLib.Navigation.Runtime.Core
{
    // Each operation holds this entry until release. Neither dispatch nor completion resolves a host.
    internal sealed class NavigationEntry : INavigationTimeoutOwner, IAsyncDisposable
    {
        private enum State { Constructing, Active, Stopping, Draining, Disposing, Disposed, Faulted }

        private readonly object _lifecycleSync = new object();
        private readonly TaskCompletionSource<bool> _stopped = NewSignal();
        private TaskCompletionSource<bool>? _drained;
        private int _operations;
        private volatile State _state;
        private NavigationTarget.Reservation? _reservation;
        private NavigationRuntime? _runtime;
        private IDisposable? _observationLifetime;
        private IDisposable? _bootstrapLifetime;

        internal Guid BindingId { get; }
        internal NavigationHost Host { get; }
        internal Task WhenStopped => _stopped.Task;
        internal NavigationContext Context => Volatile.Read(ref _runtime)?.Context
            ?? throw new ObjectDisposedException(nameof(NavigationHost));
        internal IPageView? Current => Volatile.Read(ref _runtime)?.Current;
        public NavigationSession Session => Context.Session;
        public NavigationDiagnostics Diagnostics => Context.Diagnostics;
        public bool IsActive => _state == State.Active;

        private static TaskCompletionSource<bool> NewSignal() =>
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        internal NavigationEntry(
            NavigationTarget.Reservation reservation,
            NavigationRuntime runtime,
            Func<NavigationEntry, NavigationHost> createHost,
            IDisposable? bootstrapLifetime)
        {
            if (bootstrapLifetime is NavigationBootstrapLifetime lifetime)
                lifetime.Bind(this);
            _reservation = reservation;
            _runtime = runtime;
            BindingId = runtime.Context.BindingId;
            _bootstrapLifetime = bootstrapLifetime;
            Host = createHost(this);
            runtime.ClaimEntry(Host);
            Wire(runtime);
        }

        internal NavigationHost Activate(IDisposable? observationLifetime)
        {
            _observationLifetime = observationLifetime;
            _reservation!.Publish(Host);
            return Host;
        }

        // Called under the resolver's publication lock, after successful wiring.
        internal void EnableAdmission() => _state = State.Active;

        // Before activation the runtime has no pages or native subscriptions. Do not post an
        // asynchronous runtime teardown to the UI thread from inside synchronous Start.
        internal void AbortConstruction()
        {
            _state = State.Faulted;
            Unwire(_runtime!);
            Host.Close();
            _runtime = null;
        }

        public bool IsIdlePageCurrent()
        {
            var runtime = Volatile.Read(ref _runtime);
            if (runtime == null || !IsActive) return false;
            var idle = IdlePageRules.Resolve(runtime.Context.Registry.AllDescriptors());
            return idle != null && idle.PageType.IsInstanceOfType(runtime.Current);
        }

        public Task ExpireIdleAsync(Func<bool> tryBegin)
        {
            var lease = TryAcquire();
            if (lease == null) return Task.CompletedTask;
            return RunAsync(lease, runtime => runtime.ExpireIdleAsync(tryBegin));
        }

        internal void NotifyUserInteraction()
        {
            using var lease = TryAcquire();
            if (lease != null && _bootstrapLifetime is NavigationBootstrapLifetime lifetime)
                lifetime.NotifyUserInteraction();
        }

        private RuntimeLease? TryAcquire()
        {
            lock (_lifecycleSync)
            {
                if (!IsActive) return null;
                _operations++;
                return new RuntimeLease(this, _runtime!);
            }
        }

        private RuntimeLease Acquire() => TryAcquire() ??
            throw new InvalidOperationException("The navigation host is shutting down or has stopped.");

        internal Task Invoke(Func<NavigationRuntime, Task> operation) =>
            RunAsync(Acquire(), operation);

        internal Task<T> Invoke<T>(Func<NavigationRuntime, Task<T>> operation) =>
            RunAsync(Acquire(), operation);

        private static async Task RunAsync(RuntimeLease lease, Func<NavigationRuntime, Task> operation)
        {
            using (lease) await operation(lease.Runtime).ConfigureAwait(false);
        }

        private static async Task<T> RunAsync<T>(RuntimeLease lease, Func<NavigationRuntime, Task<T>> operation)
        {
            using (lease) return await operation(lease.Runtime).ConfigureAwait(false);
        }

        // Modal leases end on UI registration. Waiting for the result here would block the
        // teardown which closes pending dialogs, prompts and popovers.
        internal void Admit(Action<NavigationRuntime, Action> operation)
        {
            var lease = Acquire();
            try { operation(lease.Runtime, lease.Dispose); }
            catch { lease.Dispose(); throw; }
        }

        internal Task<T> Admit<T>(Func<NavigationRuntime, Action, Task<T>> operation)
        {
            var lease = Acquire();
            try { return operation(lease.Runtime, lease.Dispose); }
            catch { lease.Dispose(); throw; }
        }

        private sealed class RuntimeLease : IDisposable
        {
            private NavigationEntry? _owner;
            internal NavigationRuntime Runtime { get; }

            internal RuntimeLease(NavigationEntry owner, NavigationRuntime runtime)
            {
                _owner = owner;
                Runtime = runtime;
            }

            public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
        }

        private void Release()
        {
            TaskCompletionSource<bool>? signal = null;
            lock (_lifecycleSync)
            {
                if (_operations <= 0) throw new InvalidOperationException("Unbalanced navigation lease.");
                if (--_operations == 0) signal = _drained;
            }
            signal?.TrySetResult(true);
        }

        internal void RequestShutdown()
        {
            Task drain;
            lock (_lifecycleSync)
            {
                if (!IsActive) return;
                _state = State.Stopping;
                drain = _operations == 0 ? Task.CompletedTask : (_drained = NewSignal()).Task;
            }
            _ = StopAsync(drain);
        }

        public ValueTask DisposeAsync()
        {
            RequestShutdown();
            return new ValueTask(WhenStopped);
        }

        private async Task StopAsync(Task drain)
        {
            var cleanup = new NavigationCleanup();
            var runtime = _runtime!;
            var reservation = _reservation!;
            if (_bootstrapLifetime is NavigationBootstrapLifetime lifetime)
            {
                try { await lifetime.StopIdleAsync().ConfigureAwait(false); }
                catch (Exception ex) { cleanup.Record(ex); }
            }

            _state = State.Draining;
            await drain.ConfigureAwait(false);
            _state = State.Disposing;
            try { await runtime.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { cleanup.Record(ex); }

            // Keep the operational stream and diagnostics alive through runtime disposal.
            cleanup.Attempt(() => Unwire(runtime));
            cleanup.Attempt(Host.Close);
            if (_observationLifetime != null) cleanup.Attempt(_observationLifetime.Dispose);
            if (_bootstrapLifetime != null) cleanup.Attempt(_bootstrapLifetime.Dispose);

            if (cleanup.Succeeded) cleanup.Attempt(reservation.Release);
            if (cleanup.Succeeded)
            {
                _reservation = null;
                _runtime = null;
                _observationLifetime = null;
                _bootstrapLifetime = null;
                _state = State.Disposed;
                _stopped.TrySetResult(true);
            }
            else
            {
                _state = State.Faulted;
                cleanup.Attempt(() => reservation.Retain(this));
                _stopped.TrySetException(cleanup.Failure!);
            }
        }

        private void Wire(NavigationRuntime runtime)
        {
            runtime.Navigating += ForwardNavigating;
            runtime.Navigated += ForwardNavigated;
            runtime.NavigationFailed += ForwardNavigationFailed;
            runtime.CurrentChanged += ForwardCurrentChanged;
            runtime.HistoryChanged += ForwardHistoryChanged;
            runtime.OnFirstPageAttached += ForwardOnFirstPageAttached;
            runtime.OnNoPageAttached += ForwardOnNoPageAttached;
            runtime.OnNoPageVisible += ForwardOnNoPageVisible;
        }

        private void Unwire(NavigationRuntime runtime)
        {
            runtime.Navigating -= ForwardNavigating;
            runtime.Navigated -= ForwardNavigated;
            runtime.NavigationFailed -= ForwardNavigationFailed;
            runtime.CurrentChanged -= ForwardCurrentChanged;
            runtime.HistoryChanged -= ForwardHistoryChanged;
            runtime.OnFirstPageAttached -= ForwardOnFirstPageAttached;
            runtime.OnNoPageAttached -= ForwardOnNoPageAttached;
            runtime.OnNoPageVisible -= ForwardOnNoPageVisible;
        }

        private void ForwardNavigating(NavigatingEventArgs args) => Host.RaiseNavigating(args);
        private void ForwardNavigated(NavigatedEventArgs args) => Host.RaiseNavigated(args);
        private void ForwardNavigationFailed(NavigationFailedEventArgs args) => Host.RaiseNavigationFailed(args);
        private void ForwardCurrentChanged(NavigationPageEventArgs args) => Host.RaiseCurrentChanged(args);
        private void ForwardHistoryChanged(NavigationHostEventArgs args) => Host.RaiseHistoryChanged(args);
        private void ForwardOnFirstPageAttached(NavigationPageEventArgs args) => Host.RaiseOnFirstPageAttached(args);
        private void ForwardOnNoPageAttached(NavigationHostEventArgs args) => Host.RaiseOnNoPageAttached(args);
        private void ForwardOnNoPageVisible(NavigationHostEventArgs args) => Host.RaiseOnNoPageVisible(args);
    }
}
