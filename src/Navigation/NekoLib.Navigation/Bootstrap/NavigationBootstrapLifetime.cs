using NekoLib.Navigation.Contracts.Platform;
using NekoLib.Navigation.Contracts.Runtime;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Metadata;
using NekoLib.Navigation.Runtime.Core;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Navigation.Bootstrap
{
    /// <summary>
    /// Owns native bootstrap resources that are not part of the page runtime:
    /// the idle timer, the interaction observer and their event subscriptions.
    /// A single entry owns these handles through teardown or startup rollback.
    /// </summary>
    internal sealed class NavigationBootstrapLifetime : IDisposable
    {
        private readonly IInteractionObserverService? _observer;
        private readonly ITimerAdapter _timer;
        private readonly IEventDispatcherAdapter? _dispatcher;
        private readonly Func<Task>? _navigateIdle;
        private readonly Func<long> _getTimestamp;
        private readonly object _idleSync = new object();

        private Action? _interactionHandler;
        private Action? _tickHandler;
        private SessionTimeoutLifetime? _sessionTimeout;
        private NavigationDiagnostics? _diagnostics;
        private TimeSpan _idleInterval;
        private long _configuredTimestamp;
        private long _idleWindowTimestamp;
        private int _idleConfigured;
        private int _idleTickInProgress;
        private int _idleStopped;
        private int _disposed;
        private long _interactionGeneration;

        public NavigationBootstrapLifetime(
            IInteractionObserverService? observer,
            ITimerAdapter timer,
            Func<Task>? navigateIdle = null,
            IEventDispatcherAdapter? dispatcher = null,
            Func<long>? getTimestamp = null)
        {
            _observer = observer;
            _timer = timer ?? throw new ArgumentNullException(nameof(timer));
            _dispatcher = dispatcher;
            _navigateIdle = navigateIdle;
            _getTimestamp = getTimestamp ?? Stopwatch.GetTimestamp;
        }

        private INavigationTimeoutOwner? _owner;

        internal void Bind(INavigationTimeoutOwner owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            var previous = Interlocked.CompareExchange(ref _owner, owner, null);
            if (previous != null && !ReferenceEquals(previous, owner))
                throw new InvalidOperationException("The timer lifetime already belongs to another host.");
        }

        internal void ConfigureSessionTimeout(
            TimeSpan timeout,
            INavigationTimeoutOwner owner,
            Func<long>? getTimestamp = null,
            Func<int, CancellationToken, Task>? delay = null)
        {
            Bind(owner);
            if (_sessionTimeout != null || _idleStopped != 0)
                throw new InvalidOperationException("The session timeout is already configured or stopped.");
            _sessionTimeout = new SessionTimeoutLifetime(owner, timeout, getTimestamp, delay);
        }

        public void ConfigureIdle(TimeSpan interval, INavigationTimeoutOwner owner)
        {
            if (interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval));
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(NavigationBootstrapLifetime));
            if (Volatile.Read(ref _idleStopped) != 0)
                throw new InvalidOperationException(
                    "Idle lifetime has already been stopped.");
            if (Volatile.Read(ref _idleConfigured) != 0 ||
                _interactionHandler != null ||
                _tickHandler != null)
                throw new InvalidOperationException("Idle timeout is already configured.");

            Bind(owner);
            _diagnostics = owner.Diagnostics;
            _idleInterval = interval;
            _configuredTimestamp = _getTimestamp();
            _idleWindowTimestamp = _configuredTimestamp;

            if (_observer == null)
            {
                Volatile.Write(ref _idleConfigured, 1);
                EmitIdle(
                    NavigationTraceKind.IdleConfigured,
                    outcome: NavigationTraceOutcome.Failed,
                    success: false,
                    decision: "InteractionObserverUnavailable");
                return;
            }

            _timer.IntervalMilliseconds = TimeoutTiming.GetTimerIntervalMilliseconds(_idleInterval);

            _interactionHandler = () => RecordInteraction(owner);

            _tickHandler = async () =>
            {
                long interactionGeneration;
                TimeSpan elapsed;
                int sessionGeneration;

                // Evaluated before taking the idle lock: this reaches into the
                // owning runtime, and the idle lock must
                // not be held across that.
                if (!CanHandleIdle(owner)) return;
                var settled = IsIdleStateSettled(owner);

                lock (_idleSync)
                {
                    if (!CanHandleIdle(owner) ||
                        _idleTickInProgress != 0)
                    {
                        return;
                    }

                    elapsed = ElapsedSince(_idleWindowTimestamp);
                    if (elapsed < _idleInterval)
                    {
                        // A native tick may already have been queued when input
                        // renewed the window. Keep the new deadline intact.
                        RestartTimer(_idleInterval - elapsed);
                        return;
                    }

                    // The runtime is already idle and already signed out, so there
                    // is nothing to transition to. Stay armed and stay quiet rather
                    // than re-running the whole transition every interval, which
                    // would dispose and recreate a transient idle page — and emit a
                    // trace — for as long as the terminal is unattended.
                    if (settled)
                    {
                        _idleWindowTimestamp = _getTimestamp();
                        RestartTimer(_idleInterval);
                        return;
                    }

                    _idleTickInProgress = 1;
                    interactionGeneration = _interactionGeneration;
                    sessionGeneration = owner.Session.Generation;
                    _timer.Stop();
                }

                bool transitionStarted = false;

                bool TryBeginTransition()
                {
                    lock (_idleSync)
                    {
                        // Recheck after acquiring the runtime navigation gate.
                        if (!CanContinueTick(owner, interactionGeneration) ||
                            !owner.Session.TrySignOut(sessionGeneration))
                            return false;

                        // A synchronous sign-out callback can itself report
                        // activity. Teardown or a replacement sign-in can still
                        // prevent the old session from changing the page.
                        transitionStarted = CanHandleIdle(owner) && !owner.Session.IsAuthenticated;
                        return transitionStarted;
                    }
                }

                try
                {
                    EmitIdle(
                        NavigationTraceKind.IdleElapsed,
                        elapsedMilliseconds: (long)elapsed.TotalMilliseconds);

                    if (_navigateIdle == null)
                        await owner.ExpireIdleAsync(TryBeginTransition);
                    else if (TryBeginTransition())
                        await _navigateIdle();

                    if (_navigateIdle == null && transitionStarted &&
                        !owner.IsIdlePageCurrent())
                    {
                        EmitIdle(
                            NavigationTraceKind.IdleNavigationFailed,
                            outcome: NavigationTraceOutcome.Failed,
                            success: false,
                            decision: "IdlePageNotReached",
                            elapsedMilliseconds: (long)elapsed.TotalMilliseconds);
                    }
                }
                catch (Exception ex)
                {
                    if (Volatile.Read(ref _disposed) == 0 &&
                        Volatile.Read(ref _idleStopped) == 0)
                    {
                        EmitIdle(
                            NavigationTraceKind.IdleNavigationFailed,
                            outcome: NavigationTraceOutcome.Failed,
                            success: false,
                            decision: "IdleNavigationFailed",
                            errorType: ex.GetType().FullName ?? ex.GetType().Name,
                            elapsedMilliseconds: (long)elapsed.TotalMilliseconds);
                    }
                    System.Diagnostics.Debug.WriteLine(
                        "[PageNavBootstrap] Idle timeout navigation failed: " + ex);
                }
                finally
                {
                    FinishIdleTick(owner, interactionGeneration);
                }
            };

            _observer.InteractionDetected += _interactionHandler;
            _timer.Tick += _tickHandler;

            // Start immediately so an unattended boot also lands on the idle page.
            _timer.Start();
            Volatile.Write(ref _idleConfigured, 1);
            EmitIdle(
                NavigationTraceKind.IdleConfigured,
                outcome: NavigationTraceOutcome.Succeeded,
                success: true,
                decision: "Configured");
        }

        internal void NotifyUserInteraction()
        {
            var owner = _owner;
            if (owner == null) return;
            if (_observer == null || Volatile.Read(ref _idleConfigured) == 0 ||
                !CanHandleIdle(owner))
                return;

            if (_dispatcher != null) _dispatcher.Invoke(() => RecordInteraction(owner));
            else RecordInteraction(owner);
        }

        private void RecordInteraction(INavigationTimeoutOwner owner)
        {
            lock (_idleSync)
            {
                if (!CanHandleIdle(owner))
                    return;

                _interactionGeneration++;
                _idleWindowTimestamp = _getTimestamp();
                RestartTimer(_idleInterval);
            }

            EmitIdle(
                NavigationTraceKind.IdleInteraction,
                outcome: NavigationTraceOutcome.Succeeded,
                success: true,
                decision: "TimerReset");
        }

        private void RestartTimer(TimeSpan interval)
        {
            _timer.Stop();
            _timer.IntervalMilliseconds = TimeoutTiming.GetTimerIntervalMilliseconds(interval);
            _timer.Start();
        }

        /// <summary>
        /// Stops inactivity and session deadlines before runtime teardown while
        /// keeping the shared interaction observer alive for the runtime.
        /// </summary>
        internal void StopIdle()
        {
            if (Volatile.Read(ref _idleStopped) != 0) return;
            if (_dispatcher != null) _dispatcher.Invoke(StopIdleCore);
            else StopIdleCore();
        }

        // Posting avoids blocking a foreign dispatcher while the owner finishes a callback.
        // Rollback during synchronous Start still uses StopIdle on the constructing thread.
        internal Task StopIdleAsync()
        {
            if (_dispatcher == null || Volatile.Read(ref _idleStopped) != 0)
            {
                StopIdleCore();
                return Task.CompletedTask;
            }

            var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _dispatcher.BeginInvoke(() =>
            {
                try { StopIdleCore(); stopped.TrySetResult(true); }
                catch (Exception error) { stopped.TrySetException(error); }
            });
            return stopped.Task;
        }

        private void StopIdleCore()
        {
            Action? interactionHandler;
            Action? tickHandler;

            lock (_idleSync)
            {
                if (_idleStopped != 0)
                    return;

                _idleStopped = 1;
                interactionHandler = _interactionHandler;
                tickHandler = _tickHandler;
                _interactionHandler = null;
                _tickHandler = null;
            }

            var cleanup = new NavigationCleanup();
            if (_sessionTimeout != null)
                cleanup.Attempt(_sessionTimeout.Dispose);
            _sessionTimeout = null;

            if (_observer != null && interactionHandler != null)
                cleanup.Attempt(() => _observer.InteractionDetected -= interactionHandler);

            if (tickHandler != null)
                cleanup.Attempt(() => _timer.Tick -= tickHandler);

            cleanup.Attempt(_timer.Stop);

            if (Volatile.Read(ref _idleConfigured) != 0)
            {
                EmitIdle(
                    NavigationTraceKind.IdleDisposed,
                    outcome: cleanup.Succeeded ? NavigationTraceOutcome.Succeeded : NavigationTraceOutcome.Failed,
                    success: cleanup.Succeeded,
                    decision: cleanup.Succeeded ? "Disposed" : "Failed",
                    elapsedMilliseconds: (long)ElapsedSince(_configuredTimestamp).TotalMilliseconds);
            }
            cleanup.ThrowIfFailed();
        }

        private bool CanHandleIdle(INavigationTimeoutOwner owner)
        {
            return Volatile.Read(ref _disposed) == 0 &&
                   Volatile.Read(ref _idleStopped) == 0 &&
                   owner.IsActive;
        }

        private bool CanContinueTick(
            INavigationTimeoutOwner owner,
            long interactionGeneration)
        {
            return CanHandleIdle(owner) &&
                   _interactionGeneration == interactionGeneration;
        }

        private void FinishIdleTick(
            INavigationTimeoutOwner owner,
            long interactionGeneration)
        {
            try
            {
                lock (_idleSync)
                {
                    _idleTickInProgress = 0;
                    if (!CanHandleIdle(owner))
                        return;

                    if (_interactionGeneration == interactionGeneration)
                    {
                        // Keep watching after both successful and failed transitions.
                        _idleWindowTimestamp = _getTimestamp();
                        _timer.IntervalMilliseconds = TimeoutTiming.GetTimerIntervalMilliseconds(_idleInterval);
                        _timer.Start();
                    }
                    else if (ElapsedSince(_idleWindowTimestamp) >= _idleInterval)
                    {
                        // The renewed window expired while this tick was in flight.
                        RestartTimer(TimeSpan.FromMilliseconds(1));
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[PageNavBootstrap] Idle timer rearm failed: " + ex);
            }
        }

        /// <summary>
        /// True when a tick has nothing to do: the runtime already shows the idle
        /// page and the session is already signed out.
        /// <para>
        /// Only meaningful when this lifetime owns the real idle navigation. A
        /// caller-supplied navigation is opaque — its effect cannot be verified —
        /// so it is never skipped.
        /// </para>
        /// </summary>
        private bool IsIdleStateSettled(INavigationTimeoutOwner owner)
        {
            return _navigateIdle == null &&
                   !owner.Session.IsAuthenticated &&
                   owner.IsIdlePageCurrent();
        }

        public void Dispose()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_dispatcher != null) _dispatcher.Invoke(DisposeCore);
            else DisposeCore();
        }

        private void DisposeCore()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            var cleanup = new NavigationCleanup();
            cleanup.Attempt(StopIdleCore);
            cleanup.Attempt(_timer.Dispose);
            if (_observer is IDisposable disposableObserver)
                cleanup.Attempt(disposableObserver.Dispose);
            cleanup.ThrowIfFailed();
        }

        private void EmitIdle(
            NavigationTraceKind kind,
            NavigationTraceOutcome outcome = NavigationTraceOutcome.None,
            bool? success = null,
            string? decision = null,
            string? errorType = null,
            long elapsedMilliseconds = 0)
        {
            var diagnostics = _diagnostics;
            if (diagnostics == null ||
                !diagnostics.TraceEventsEnabled ||
                (kind != NavigationTraceKind.IdleDisposed &&
                 Volatile.Read(ref _idleStopped) != 0))
                return;

            diagnostics.EmitTrace(new NavigationTraceEvent(
                kind,
                diagnostics.RuntimeId,
                outcome: outcome,
                trigger: NavigationTraceTrigger.Idle,
                decision: decision,
                errorType: errorType,
                success: success,
                idleIntervalMilliseconds: (long)Math.Ceiling(_idleInterval.TotalMilliseconds),
                timestampUtc: DateTime.UtcNow,
                elapsedMilliseconds: elapsedMilliseconds));
        }

        private TimeSpan ElapsedSince(long startedTimestamp)
            => TimeoutTiming.GetElapsedTime(startedTimestamp, _getTimestamp());
    }
}
