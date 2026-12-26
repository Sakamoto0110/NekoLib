using NekoLib.Navigation.Runtime.Core;
using System;
using System.Threading;

namespace NekoLib.Navigation.Diagnostics
{
    internal sealed class NavigationObservationLifetime : IDisposable
    {
        private IDisposable[]? _handles;

        private NavigationObservationLifetime(IDisposable[] handles)
        {
            _handles = handles;
        }

        public static IDisposable Combine(params IDisposable[] handles)
            => new NavigationObservationLifetime(handles ?? Array.Empty<IDisposable>());

        public void Dispose()
        {
            var handles = Interlocked.Exchange(ref _handles, null);
            if (handles == null)
                return;

            var cleanup = new NavigationCleanup();
            for (int i = handles.Length - 1; i >= 0; i--)
            {
                var handle = handles[i];
                if (handle != null)
                    cleanup.Attempt(handle.Dispose);
            }
            cleanup.ThrowIfFailed();
        }
    }
}
