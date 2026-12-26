using System;
using System.Threading.Tasks;
using NekoLib.Navigation.Diagnostics;
using NekoLib.Navigation.Runtime.Session;

namespace NekoLib.Navigation.Bootstrap
{
    // The callback, session and admission gate always belong to the same mount.
    internal interface INavigationTimeoutOwner
    {
        NavigationSession Session { get; }
        NavigationDiagnostics Diagnostics { get; }
        bool IsActive { get; }
        bool IsIdlePageCurrent();
        Task ExpireIdleAsync(Func<bool> tryBegin);
    }
}
