# NekoLib

NekoLib is a family of C# libraries for Windows kiosks, point-of-sale systems and dispensing terminals. A WinForms or WPF shell can keep its pages in one window, return to an idle screen when an operator walks away, and use Watchdog to recover an unattended application. Each feature has its own NuGet package. Applications can also use Data, Devices or Pipes independently.

Runtime libraries support **.NET Framework 4.8.1** and **.NET 9**, with Windows-specific targets for desktop integrations. Start with the adapter for your UI: `NekoLib.Navigation.WinForms` or `NekoLib.Navigation.Wpf`. Either brings in Navigation and Core. Keep all NekoLib references in an application on the same family version. [Published releases](https://github.com/Sakamoto0110/NekoLib/releases)

Already using 1.x? The [2.0 migration guide](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/Data/migrations/querybuilder-structured-api.md) maps each removed QueryBuilder call to its replacement.

## Quickstart: open a catalog page in WinForms

On Windows with the .NET 9 SDK, create an app using the published 1.4.0 package. The example uses the native controls from the WinForms template.

```powershell
dotnet new winforms -n TerminalQuickstart -f net9.0
cd TerminalQuickstart
dotnet add package NekoLib.Navigation.WinForms --version 1.4.0
```

Replace `Form1.cs` with the following code. Keep the generated `Program.cs` and `Form1.Designer.cs`.

```csharp
using NekoLib.Navigation;
using NekoLib.Navigation.Bootstrap;
using NekoLib.Navigation.WinForms.Adapters;
using NekoLib.Navigation.WinForms.Hosting;

namespace TerminalQuickstart;

public partial class Form1 : Form
{
    public Form1()
    {
        InitializeComponent();
        Text = "Terminal";
        var host = new Panel { Dock = DockStyle.Fill };
        Controls.Add(host);

        Shown += async (_, _) =>
        {
            PageNavBootstrap.Use<WinFormsPlatformAdapter>(host)
                .SetIdle<WelcomePage>()
                .ConfigurePages(pages => pages.Page<CatalogPage>().Named("Catalog"))
                .Start();
            await NavigationService.GoIdleAsync();
        };

        FormClosing += CloseNavigation;
    }

    private async void CloseNavigation(object? sender, FormClosingEventArgs e)
    {
        e.Cancel = true;
        Enabled = false;
        await NavigationService.Shutdown();
        FormClosing -= CloseNavigation;
        BeginInvoke(new Action(Close));
    }
}

public sealed class WelcomePage : PageView
{
    public WelcomePage()
    {
        var open = new Button { Text = "Open catalog", AutoSize = true };
        open.Click += async (_, _) => await NavigationService.SwitchPage<CatalogPage>();
        Controls.Add(open);
    }
}

public sealed class CatalogPage : PageView
{
    public CatalogPage() =>
        Controls.Add(new Label { Text = "Catalog ready", AutoSize = true });
}
```

Run `dotnet run`. The **Terminal** window opens on the welcome page. Click **Open catalog** and **Catalog ready** appears in the same window. The application selects its initial page with `GoIdleAsync()` and awaits shutdown before the form closes. For WPF, the equivalent host is a panel such as a `Grid`. [WinForms and WPF bootstrap examples](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/Navigation/REFERENCE.md)

## Upgrading to 2.0

**Start the source migration on 1.x.** NekoLib.Data 2.0 removes four `QueryBuilder` overloads deprecated since 1.1.0. Their replacements are available on both sides of the upgrade.

| If the application uses | Change the call to |
|---|---|
| `InsertInto(table, values)` with a dictionary | `InsertInto(table)`, then `Value(column, value)` for each entry |
| `Update(table, values)` with a dictionary | `Update(table)`, then `Set(column, value)` for each entry. Preserve the update predicate. |
| `Where(condition, values)` with a SQL template | A structured `Where` comparison, or `WhereTrusted` for a trusted SQL template |
| `Join(table, onExpression, type)` with string arguments | `JoinOn` for column comparisons, or `JoinTrusted` for a trusted ON expression |

After migrating the calls, upgrade the package references together and rebuild every application or library that used a removed member. Existing compiled callers also need that rebuild. [QueryBuilder migration guide](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/Data/migrations/querybuilder-structured-api.md)

**Navigation timeouts are a separate choice.** The 1.x call `UseIdleTimeout(300_000)` still expresses five minutes of inactivity. In 2.0, `UseIdleTimeout(TimeSpan.FromMinutes(5))` expresses the same interval. Adding `UseSessionTimeout(TimeSpan.FromMinutes(30))` sets a maximum lifetime from sign-in, even during continuous use. See the versioned notes for release status, session behavior and qualification limits. [2.0.0 release notes](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/release-notes-2.0.0.md)

**Tutorials (work in progress).** The walkthrough will follow the same demo app from 1.x to 2.0. For upgrade steps you can use today, see the [2.0.0 migration checklist](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/release-notes-2.0.0.md).

## Optional modules

The [module documentation index](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/README.md) links each package family to its getting-started page, technical reference and validation records.

Pick what you need. Navigation requires `NekoLib.Core`; the other modules are
optional unless one of their documented dependents brings them transitively.

| Module | What it gives you |
|---|---|
| [`NekoLib.Core`](docs/modules/Core/REFERENCE.md) | Small contracts for independent Logging, Telemetry, and Inspection capabilities, plus their null implementations. Zero dependencies. |
| [`NekoLib.Logging`](docs/modules/Logging/REFERENCE.md) | Synchronous ordered severity logging, bounded recent entries, debugger output, and bounded rolling-file persistence. |
| [`NekoLib.Telemetry`](docs/modules/Telemetry/REFERENCE.md) | Bounded in-process operation timings with correlation IDs, checkpoints, outcomes, dimensions, and read-only snapshots. |
| [`NekoLib.Diagnostics`](docs/modules/Diagnostics/REFERENCE.md) | Incident orchestration: records a fatal event, requests a bounded log flush, captures supplied recent evidence, and writes a partial crash bundle. Dump writing remains pluggable. |
| [`NekoLib.Diagnostics.Windows`](docs/modules/Diagnostics/REFERENCE.md#nekolibdiagnosticswindows) | Windows minidumps via dbghelp, WER suppression, the WinForms `ThreadException` hook, and a scoped WPF dispatcher exception hook. |
| [`NekoLib.Http`](docs/modules/Http/REFERENCE.md) | Typed, instance-scoped endpoint catalogs and bounded request execution through a consumer-owned `HttpClient`. |
| [`NekoLib.Data`](docs/modules/Data/REFERENCE.md) | Provider-neutral SQL gateway with a fluent `QueryBuilder`, typed and dynamic reads, target-specific streaming, and transactions. |
| [`NekoLib.Mvvm`](docs/modules/Mvvm/REFERENCE.md) | `ViewModelBase` and `RelayCommand`/`RelayCommand<T>`. Deliberately tiny; works with WinForms and WPF binding alike. |
| [`NekoLib.Pipes`](docs/modules/Pipes/REFERENCE.md) | Named-pipe IPC: request/response RPC plus bounded pub/sub events over framed JSON. |
| [`NekoLib.Watchdog`](docs/modules/Watchdog/REFERENCE.md) | Process supervision — opt-in same-executable auto bootstrap, optional manual sidecar attach, restart on crash, crash bundling and an RPC control channel. |
| [`NekoLib.Watchdog.Host`](docs/modules/WatchdogHost/REFERENCE.md) | Direct-reference deployment package for the versioned local Watchdog sidecar; no compile-time API. |
| [`NekoLib.Devices`](docs/modules/Devices/REFERENCE.md) | Hardware protocol abstraction over serial ports, TCP streams, named pipes, and test doubles. |
| [`NekoLib.Inspection`](docs/modules/Inspection/REFERENCE.md) | Opt-in passive in-process inspection: a bounded operation buffer, ordered pull-based state providers, budgeted snapshots, and owner diagnostics. Actions remain explicitly experimental and are not authorization. Broad module instrumentation remains frozen. |

### Operating an unattended terminal

- **Restrict a page to an operator role.** Mark the page with `[RequireRole("admin")]`. The application authenticates the operator and supplies their roles to the Navigation session. Navigation evaluates the guard before entering the page. [Guards and session](docs/modules/Navigation/REFERENCE.md#guards-and-session)
- **Keep evidence from a crash.** Configure a crash directory and supply the logger, telemetry or Inspection sources you want in the incident bundle. Windows minidumps are opt-in. WinForms and WPF have separate hooks for exceptions raised on the UI thread. [Diagnostics reference](docs/modules/Diagnostics/REFERENCE.md)
- **Recover a stalled desktop app.** Opt in to Watchdog automatic startup to supervise the application using a second instance of its executable. A separate sidecar is available for deployments that use the Host package. [Watchdog setup](#automatic-watchdog-startup)

## Compatibility

| | |
|---|---|
| Targets | `net481` and `net9.0` (`net9.0-windows` for the UI and Win32 modules) |
| Language | C# `latest`; **no `record`** in types shared across targets — net481 lacks `IsExternalInit` |
| Nullable | Configured per project; preserve the setting declared by the affected `*.csproj` |
| Tooling | Build locally with Visual Studio or the .NET CLI. Windows CI builds and tests the solution on pushes and pull requests. NuGet publication requires a separate manual dispatch. |
| Platform | `net481` and every `-windows` target build on Windows only |

Public API stability, coordinated SemVer, deprecation, compatibility baselines,
and migration follow the current
[`public API and release policy`](docs/public-api-release-policy.md).
Consumer-visible changes are recorded in [`CHANGELOG.md`](CHANGELOG.md).

```powershell
dotnet build NekoLib.sln
dotnet test NekoLib.sln
.\eng\verify-public-api.ps1
```

## NuGet packages

Package production is opt-in: the 15 library projects and the Watchdog Host
deployment package are packaged together; tests, runtime scenarios,
`BundlerTool`, and the constants-only
`src/Hosting/NekoLib` project are not.

NekoLib releases one coordinated family of 16 main packages and 15 symbol
packages. Use the [published GitHub releases](https://github.com/Sakamoto0110/NekoLib/releases)
for the current stable version and its distribution status. Release records
preserve source provenance, immutable package hashes, validation results and
evidence boundaries; publication uses a manually dispatched trusted-publishing
workflow. Align every NekoLib reference to the same family version.

For local 2.0 qualification, build the coordinated package family with `eng/pack-local.ps1` and install the exact candidate version from the resulting local feed. Package consumers under `tests/NekoLib.PackageConsumers/` exercise restore and deployment independently of the source projects. [Build and verification](docs/development.md#build-and-verification) · [Package and runtime checks](tests/README.md)

### Automatic Watchdog startup

For a C# WinForms or WPF executable, reference `NekoLib.Watchdog` directly and
enable automatic startup in the application project. Set the MSBuild property
`NekoLibFamilyVersion` in your project or `Directory.Build.props` to the exact
family version you consume (for example, `1.4.0` for that release). For local
2.0 qualification use the exact 2.0 candidate version from your feed.

```xml
<PropertyGroup>
  <NekoLibWatchdogAutoBootstrap>true</NekoLibWatchdogAutoBootstrap>
  <NekoLibWatchdogHostingMode>SameExecutable</NekoLibWatchdogHostingMode>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="NekoLib.Watchdog" Version="$(NekoLibFamilyVersion)" />
</ItemGroup>
```

Rebuild and launch the application's `.exe`. `SameExecutable` is the default
hosting mode. Its supervisor is a second, headless process of the application
executable. The generated entry point handles supervisor invocations before
application startup and routes ordinary launches to the existing entry point.
Supervision activates at the first supported native-loop callback. Installing
the package alone leaves automatic startup disabled.

This mode requires only the managed Watchdog package and its build/analyzer
assets.
The [Watchdog integration reference](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/Watchdog/REFERENCE.md#automatic-application-startup)
owns compiler requirements, optional configuration, UI-hang recovery defaults,
and the global Enable/Disable/Shutdown controls.

### Optional Watchdog sidecar

Applications choosing `NekoLibWatchdogHostingMode=Sidecar` directly reference
`NekoLib.Watchdog.Host` at the same family version. Its build/publish targets
deploy the selected payload to `<application output>/NekoLib.Watchdog.Host/`.
See the [Host deployment reference](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/WatchdogHost/REFERENCE.md#installation-and-ownership)
for architecture selection, runtime requirements and the coordinated protocol.

The [manual sidecar route](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/Watchdog/REFERENCE.md#manual-sidecar-startup)
calls `WatchdogBootstrap.EnsureStarted(args)` near the beginning of `Main`,
with automatic entry routing disabled. Automatic startup uses the generated
entry point in either hosting mode.

## Module map

| Module | Path | Targets | References |
|---|---|---|---|
| `NekoLib.Core` | `src/Core/NekoLib.Core/` | net481, net9.0 | — |
| `NekoLib.Logging` | `src/Logging/NekoLib.Logging/` | net481, net9.0 | Core |
| `NekoLib.Telemetry` | `src/Telemetry/NekoLib.Telemetry/` | net481, net9.0 | Core |
| `NekoLib.Inspection` | `src/Inspection/NekoLib.Inspection/` | net481, net9.0 | Core |
| `NekoLib.Diagnostics` | `src/Diagnostics/NekoLib.Diagnostics/` | net481, net9.0 | Core |
| `NekoLib.Diagnostics.Windows` | `src/Diagnostics/NekoLib.Diagnostics.Windows/` | net481, net9.0-windows | Diagnostics |
| `NekoLib.Http` | `src/Http/NekoLib.Http/` | net481, net9.0 | — |
| `NekoLib.Navigation` | `src/Navigation/NekoLib.Navigation/` | net481, net9.0 | Core |
| `NekoLib.Navigation.WinForms` | `src/Navigation/NekoLib.Navigation.WinForms/` | net481, net9.0-windows | Navigation |
| `NekoLib.Navigation.Wpf` | `src/Navigation/NekoLib.Navigation.Wpf/` | net481, net9.0-windows | Navigation |
| `NekoLib.Data` | `src/Data/NekoLib.Data/` | net481, net9.0 | — |
| `NekoLib.Mvvm` | `src/Mvvm/NekoLib.Mvvm/` | net481, net9.0 | — |
| `NekoLib.Devices` | `src/Devices/NekoLib.Devices/` | net481, net9.0 | — |
| `NekoLib.Pipes` | `src/Pipes/NekoLib.Pipes/` | net481, net9.0 | — |
| `NekoLib.Watchdog` | `src/Watchdog/NekoLib.Watchdog/` | net481, net9.0-windows | Core, Pipes, Watchdog.Generators |
| `NekoLib.Watchdog.Generators` | `src/Watchdog/NekoLib.Watchdog.Generators/` | netstandard2.0 | — |
| `NekoLib.Watchdog.Host` | `src/Watchdog/NekoLib.Watchdog.Host/` | net481, net9.0-windows | Watchdog |
| `NekoLib` | `src/Hosting/NekoLib/` | net481, net9.0 | — |

Inside Navigation, dependencies flow one way:
`Adapters` → `Runtime` → `Contracts`. Across packages, dependencies follow the
`References` column above: platform adapters depend on Navigation,
Diagnostics.Windows depends on Diagnostics; Logging, Telemetry, Inspection, and
Diagnostics depend only on Core; HTTP, Data, Mvvm, Devices, and Pipes have no
NekoLib project dependency; Watchdog depends on Core and Pipes. The graph has no
cycles.

`src/Tools/BundlerTool/` is a standalone dev utility and is not part of
`NekoLib.sln`. Build it reproducibly through
[`eng/build-bundler.ps1`](eng/build-bundler.ps1); generated output belongs under
`artifacts/`.

## Where things are

| | |
|---|---|
| Core technical reference | [`docs/modules/Core/REFERENCE.md`](docs/modules/Core/REFERENCE.md) |
| HTML API reference by module, framework and subject | [Browse the 2.0.0 API reference](https://sakamoto0110.github.io/NekoLib/2.0.0/) · [Build it locally](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/reference/README.md) |
| Navigation technical reference | [`docs/modules/Navigation/REFERENCE.md`](docs/modules/Navigation/REFERENCE.md) |
| Inspection technical reference | [`docs/modules/Inspection/REFERENCE.md`](docs/modules/Inspection/REFERENCE.md) |
| Pipes technical reference | [`docs/modules/Pipes/REFERENCE.md`](docs/modules/Pipes/REFERENCE.md) |
| Watchdog technical reference | [`docs/modules/Watchdog/REFERENCE.md`](docs/modules/Watchdog/REFERENCE.md) |
| Product direction, intentions, and the Inspection instrumentation freeze | [`ROADMAP.md`](ROADMAP.md) |
| Formally promoted work and execution gates | [`TODO.md`](TODO.md) |
| Unpromoted ideas | [`docs/proposals/`](docs/proposals/README.md) |
| Documentation authority and lifecycle | [`docs/README.md`](docs/README.md) |
| Automated verification taxonomy | [`tests/README.md`](tests/README.md) |
| Shared manual runtime scenarios | [`runtime_tests/README.md`](runtime_tests/README.md) |
| Repository documentation, tools, artifacts, and local data | [`docs/repository-layout.md`](docs/repository-layout.md) |
| Development, compatibility, validation, review, and Git workflow | [`docs/development.md`](docs/development.md) |
| Historical audits and the active-review index | [`docs/audit/README.md`](docs/audit/README.md) |
| Completed roadmap history | [`docs/history/README.md`](docs/history/README.md) |

Automated suites and package probes are classified in
[`tests/README.md`](tests/README.md). Manual runtime scenarios are separate and
are versioned under [`runtime_tests/`](runtime_tests/README.md); build and launch
them explicitly, never through `dotnet test`.

## License

See [`LICENSE.txt`](LICENSE.txt).
