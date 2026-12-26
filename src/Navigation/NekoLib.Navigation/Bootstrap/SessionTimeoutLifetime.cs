using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace NekoLib.Navigation.Bootstrap
{
    /// <summary>Schedules the absolute deadline of the current authenticated session.</summary>
    internal sealed class SessionTimeoutLifetime : IDisposable
    {
        private readonly INavigationTimeoutOwner _owner;
        private readonly TimeSpan _timeout;
        private readonly Func<long> _getTimestamp;
        private readonly Func<int, CancellationToken, Task> _delay;
        private readonly object _sync = new object();
        private CancellationTokenSource? _pending;
        private int? _scheduledGeneration;
        private bool _disposed;

        internal SessionTimeoutLifetime(
            INavigationTimeoutOwner owner,
            TimeSpan timeout,
            Func<long>? getTimestamp = null,
            Func<int, CancellationToken, Task>? delay = null)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _timeout = timeout;
            _getTimestamp = getTimestamp ?? Stopwatch.GetTimestamp;
            _delay = delay ?? Task.Delay;
            _owner.Session.Changed += OnSessionChanged;
            OnSessionChanged();
        }

        private void OnSessionChanged()
        {
            CancellationTokenSource pending;
            (int Generation, long SignedInTimestamp) session;

            lock (_sync)
            {
                if (_disposed)
                    return;

                var latest = _owner.Session.GetAuthenticatedLifetime();
                if (latest?.Generation == _scheduledGeneration)
                    return;

                _scheduledGeneration = latest?.Generation;
                _pending?.Cancel();
                _pending = null;
                if (!latest.HasValue)
                    return;

                session = latest.Value;
                pending = new CancellationTokenSource();
                _pending = pending;
            }

            _ = ExpireAsync(session.Generation, session.SignedInTimestamp, pending);
        }

        private async Task ExpireAsync(int generation, long signedInTimestamp, CancellationTokenSource pending)
        {
            var cancellationToken = pending.Token;
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var remaining = _timeout - TimeoutTiming.GetElapsedTime(signedInTimestamp, _getTimestamp());
                    if (remaining <= TimeSpan.Zero)
                        break;

                    // Preserve the caller's UI context when sign-in happens on the
                    // owner thread, including before a native host handle exists.
                    await _delay(TimeoutTiming.GetTimerIntervalMilliseconds(remaining), cancellationToken);
                }

                if (_owner.IsActive)
                    await _owner.ExpireIdleAsync(() => TryExpire(generation, pending)).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (ex.CancellationToken == cancellationToken) { }
            catch (Exception ex)
            {
                if (_owner.IsActive)
                    Debug.WriteLine("[PageNavBootstrap] Session timeout navigation failed: " + ex);
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_pending, pending))
                        _pending = null;
                    pending.Dispose();
                }
            }
        }

        private bool TryExpire(int generation, CancellationTokenSource pending)
        {
            lock (_sync)
            {
                if (_disposed || !ReferenceEquals(_pending, pending) || !_owner.IsActive)
                    return false;

                // Admission is serialized with navigation. The atomic generation
                // check also protects sign-ins from worker threads.
                return _owner.Session.TrySignOut(generation) &&
                    !_disposed && !_owner.Session.IsAuthenticated && _owner.IsActive;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                    return;

                _disposed = true;
                _owner.Session.Changed -= OnSessionChanged;
                _pending?.Cancel();
                _pending = null;
            }
        }
    }
}
