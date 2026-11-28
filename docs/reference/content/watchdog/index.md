# NekoLib.Watchdog for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Watchdog target in the HTML reference

NekoLib.Watchdog keeps one unattended Windows application running. It attaches to the running instance or launches one, replaces it after a crash, exposes a small control channel over named pipes, forwards operational logs and finalizes crash evidence into retained bundles.

## Enable automatic startup

For a C# WinForms or WPF executable, install `NekoLib.Watchdog` and enable automatic startup in the executable's project file. Set `NekoLibFamilyVersion` once in the project or in a shared `Directory.Build.props` and use that version for all NekoLib references.

```xml
<PropertyGroup>
  <NekoLibFamilyVersion>2.0.0</NekoLibFamilyVersion>
  <NekoLibWatchdogAutoBootstrap>true</NekoLibWatchdogAutoBootstrap>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="NekoLib.Watchdog" Version="$(NekoLibFamilyVersion)" />
</ItemGroup>
```

Rebuild and launch the application's `.exe`. Installing the package alone does not activate supervision. By default a second, headless process of the same executable supervises the application, so no Host package or `Main` call is needed. The optional sidecar needs a direct same-version `NekoLib.Watchdog.Host` reference.

## Control the supervisor

[WatchdogController](xref:NekoLib.Watchdog.WatchdogController) exposes static controls: `Disable()`, `Enable()`, `Shutdown(exitCode)`, `Pause()`, `Resume()`, `Ping()` and `Status()`. These calls are synchronous; change a running policy off the UI thread:

```csharp
using NekoLib.Watchdog;
using System.Threading.Tasks;

public static class WatchdogSettings
{
    public static Task<bool> ApplyAsync(int timeoutMs)
    {
        return Task.Run(() =>
        {
            WatchdogController.Disable();
            WatchdogAutoBootstrap.Configure(options =>
                options.RuntimeOptions.UiHangTimeoutMs = timeoutMs);
            return WatchdogController.Enable();
        });
    }
}
```

**New in 2.0.** `WatchdogController.RequestStopAsync()` returns a [WatchdogStopResult](xref:NekoLib.Watchdog.WatchdogStopResult) receipt for a single stop request. The supervisor has 60 seconds to accept it. That deadline covers acceptance, not process exit: with `Accepted`, cleanup can still be running. With `Expired`, the queued request cannot stop the target later. Applications that need to know when the process has exited must observe the exit separately.

Control is not authorized. Endpoints are `CurrentUserOnly`, which stops other users but not a hostile process running as the same user. Two legacy WinForms `net481` shutdown paths exceeded a 15-second test deadline on an earlier candidate. Both paths passed in the published 2.0.0 recovery matrix. [Qualification details](../../../release-notes-2.0.0.md#legacy-watchdog-shutdown-exceeded-two-test-deadlines).

## Read next

- [Watchdog technical reference](../../../modules/Watchdog/REFERENCE.md)
- [Control contract and receipt outcomes](../../../modules/Watchdog/REFERENCE.md#control-contract)
- [Automatic application startup](../../../modules/Watchdog/REFERENCE.md#automatic-application-startup)
- [WatchdogAutoBootstrap](xref:NekoLib.Watchdog.WatchdogAutoBootstrap) and [WatchdogRuntime](xref:NekoLib.Watchdog.WatchdogRuntime)
