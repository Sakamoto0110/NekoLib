# Deploy the Watchdog sidecar

**Kind:** guide

**Lifecycle:** current

**Subject:** deployment guide that DocFX renders for the optional NekoLib.Watchdog.Host sidecar package in the HTML reference

`NekoLib.Watchdog.Host` is the optional deployment package for Sidecar supervision. Automatic startup defaults to SameExecutable, which runs the application's own executable as a second, headless process and needs no Host package. That setup belongs to [NekoLib.Watchdog](../../../modules/Watchdog/REFERENCE.md#automatic-application-startup).

The package exports no API. Its contract is the payload layout, the consumer MSBuild properties, the deployment directory, the launch protocol, the exit codes and the fatal-evidence path.

## Reference the package from each executable

Add a direct reference to every executable that should carry a sidecar. Use the same version as `NekoLib.Watchdog`.

```xml
<PropertyGroup>
  <NekoLibWatchdogAutoBootstrap>true</NekoLibWatchdogAutoBootstrap>
  <NekoLibWatchdogHostingMode>Sidecar</NekoLibWatchdogHostingMode>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="NekoLib.Watchdog" Version="$(NekoLibFamilyVersion)" />
  <PackageReference Include="NekoLib.Watchdog.Host" Version="$(NekoLibFamilyVersion)" />
</ItemGroup>
```

The package has no `buildTransitive` asset. A wrapper library that references it gives its downstream executables nothing, so each executable declares its own reference and chooses its architecture. The compatible manual route calls `WatchdogBootstrap.EnsureStarted(args)` near the start of `Main` with automatic entry routing disabled.

## What build and publish deploy

Build and publish copy the selected payload into a package-owned child directory:

```text
<application output>/NekoLib.Watchdog.Host/
```

| Consumer target | Package payload | Runtime requirement | Architecture |
|---|---|---|---|
| `net481` | `tools/net481/` | .NET Framework 4.8.1 | managed AnyCPU IL |
| `net9.0-windows7.0` x86 | `tools/net9.0-windows7.0/win-x86/` | x86 .NET 9 Windows runtime | x86 apphost |
| `net9.0-windows7.0` x64 | `tools/net9.0-windows7.0/win-x64/` | x64 .NET 9 Windows runtime | x64 apphost |

Set `NekoLibWatchdogHostDeploy` to `false` to stop deployment. For a modern consumer, `NekoLibWatchdogHostRid` selects `win-x86` or `win-x64`. Without it, selection follows a `RuntimeIdentifier` ending in `-x86` or `-x64`, then an x86 platform setting, and otherwise defaults to `win-x64`. ARM64 is rejected. A `net481` consumer always takes the single AnyCPU payload.

## Keep versions aligned

The Host and `NekoLib.Watchdog` speak an internal protocol. Upgrade both together and rebuild, or bootstrap fails with an explicit protocol-mismatch error.

**Known limit in 2.0.0.** `Clean` removes the Host from the build output, but a copy previously published to a custom `PublishDir` stays there. Package from a fresh publish directory so an old helper is not carried into a later deployment. See the [known issue](../../../release-notes-2.0.0.md#clean-leaves-a-published-watchdoghost-in-a-custom-directory).

## Read next

- [Watchdog.Host technical reference](../../../modules/WatchdogHost/REFERENCE.md)
- [Manual sidecar startup](../../../modules/Watchdog/REFERENCE.md#manual-sidecar-startup)
