# NekoLib

NekoLib is a family of C# libraries for Windows kiosks, point-of-sale systems and dispensing terminals. A WinForms or WPF application can navigate between pages, return to an idle screen when an operator walks away, and use Watchdog to recover an unattended terminal. Data, Devices and Pipes also work independently.

Client libraries support **.NET Framework 4.8.1** and **.NET 9**, with Windows-specific targets for desktop integrations. The optional HTTP and MCP server adapters use **ASP.NET Core on .NET 10**. Choose `NekoLib.Navigation.WinForms` or `NekoLib.Navigation.Wpf` for your UI. Both adapters bring in Navigation and Core. Keep all NekoLib packages on the same family version.

| Version | Start here |
| --- | --- |
| **3.1.0** | [MCP and HTTP](#mcp-and-http-in-31) · [Package map](#module-map) · [Upgrade from 3.0](CHANGELOG.md#310) |
| **3.0.0** | [WinForms quickstart](#quickstart-open-a-catalog-page-in-winforms) · [Migration from 2.0](docs/modules/Navigation/migrations/host-binding.md) · [Data and MCP](#data-and-mcp-in-30) · [Changelog](CHANGELOG.md#300) |
| **2.0.0** | [API reference](https://sakamoto0110.github.io/NekoLib/2.0.0/) · [Release notes and limits](docs/release-notes-2.0.0.md#known-issues-and-qualification-limits) |

Already using 1.x? The [2.0 migration guide](https://github.com/Sakamoto0110/NekoLib/blob/master/docs/modules/Data/migrations/querybuilder-structured-api.md) maps each removed QueryBuilder call to its replacement.

## MCP and HTTP in 3.1

Use the same tool handlers in a child process and an authenticated web endpoint.
Pass a shared executor to both transports when they need to coordinate access
to the same service. Each endpoint decides which tools a client may see and call.

| Goal | Add to your application |
| --- | --- |
| Call tools over STDIO or Streamable HTTP | [NekoLib.Mcp](docs/modules/Mcp/REFERENCE.md) |
| Discover tools at compile time | [NekoLib.Mcp.Generators](docs/modules/Mcp/GENERATOR.md) with `PrivateAssets="all"` |
| Serve tools with per-request authentication | [NekoLib.Mcp.AspNetCore](docs/modules/Mcp/HTTP.md) on .NET 10 |
| Stream uploads, downloads or server-sent events | [NekoLib.Http](docs/modules/Http/REFERENCE.md#streaming-and-lifetime) |
| Share typed routes between clients and servers | [NekoLib.Http.Contracts](docs/modules/Http/HOSTING.md) |
| Host ordinary HTTP routes and event streams | [NekoLib.Http.AspNetCore](docs/modules/Http/HOSTING.md) on .NET 10 |

## Navigation in 3.0

A checkout window and a customer display can now navigate independently in the same process. Each window or panel has its own current page, history, session, timers, overlays and page cache. Closing the display leaves the checkout running.

Run the following on the form's UI thread once both WinForms panels have handles. The panels display the pages. The form owns both hosts. Keep the returned references for as long as the panels are in use.

```csharp
var checkout = PageNavBootstrap.Use<WinFormsPlatformAdapter>(checkoutPanel)
    .ConfigurePages(p => p.Register<CartPage>())
    .Start(this, out var checkoutId);

var display = PageNavBootstrap.Use<WinFormsPlatformAdapter>(displayPanel)
    .ConfigurePages(p => p.Register<ReceiptPage>())
    .Start(this);

await checkout.SwitchPage<CartPage>();
await display.SwitchPage<ReceiptPage>();
```

| What you want to do | Which API to use |
| --- | --- |
| Keep a button on the page's own host | Use the page's `NavigationHost` in its click handler. A fixed host keeps its destination across awaits. |
| Find the checkout without changing the selection | Call `NavigationService.TargetHost.TryGetHost(checkoutId, out var host)`. |
| Make checkout the default for later static calls | Read `NavigationService.TargetHost[checkoutId]`. This also returns the fixed checkout host. The last successful start initially selected the display. |
| Track the visible page | Read `checkout.Current` for the checkout or `NavigationService.CurrentPage` for the selected host. |
| Close just the display | Await `display.Shutdown()` before destroying its panel. If the form closes both panels, await both hosts while the UI loop is running. |

**Upgrading from 2.0 requires a rebuild.** `Start()` now returns a `NavigationHost`. Replace `NavigationService.Current` with `NavigationService.CurrentPage` and update event handlers to accept `(sender, e)`. If the host discovers multiple custom global loading masks, choose one with `UseGlobalLoadingMask<TMask>()` before startup. [Event and shutdown migration](docs/modules/Navigation/migrations/host-binding.md)

The optional WinForms and WPF Design packages provide `NavigationPanel` and `LoadingMask` controls. The C# generator supplies page discovery for a single assembly through `ConfigurePages(AppPages.Register)`. Native panels, reflection and explicit page registration remain available. [Optional Navigation packages](docs/modules/Navigation/REFERENCE.md#optional-authoring-packages)

## Data and MCP in 3.0

- **Data.** Execute ordered writes through `IBatchGateway`, or reuse fixed write and read shapes with a compiled template. Portable execution remains the default. Opt into native batching where the target and provider support it. [Data reference](docs/modules/Data/REFERENCE.md#transactional-batches-and-templates)
- **MCP.** Share typed tool contracts between a local client and server over standard streams. Register tools directly or by attributes, apply cooperative timeouts and opt into correlated timing events. The application owns the child process and its streams. [MCP quickstart](docs/modules/Mcp/README.md)

## DungeonMarketplace

[DungeonMarketplace](https://github.com/Sakamoto0110/DungeonMarketplace) is a separately versioned Windows x64 WPF kiosk that consumes the published NekoLib NuGet packages. A customer can choose supplies from 16 Spring channels or collect a specific item from one of 25 Locker doors. The application uses NekoLib for page navigation, serial communication, database access, telemetry and Watchdog supervision. It records stock and wallet transactions locally in Access and synchronizes them to SQL Server. [Native WPF screenshot from the 2.0.0 consumer](docs/assets/dungeonmarketplace-supervision-2.0.jpg)

DungeonMarketplace v0.1.0 ships the NekoLib 2.0.0 consumer and both walkthroughs. To run it on Windows x64, extract the ZIP, run `Initialize.cmd` once to provision a fresh installation, then open `Start.cmd`. [Download v0.1.0](https://github.com/Sakamoto0110/DungeonMarketplace/releases/tag/v0.1.0) · [Prerequisites and first-run instructions](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/README.md)

| What to inspect | Record in DungeonMarketplace v0.1.0 |
| --- | --- |
| How the kiosk used NekoLib 1.4 | [1.4 adoption walkthrough](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/docs/nekolib-v1.4-walkthrough/README.md) |
| How the same kiosk migrated to NekoLib 2.0 | [2.0 migration walkthrough](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/docs/Nekolib-2.0-walkthrough/README.md) |
| Independent execution of the 1.4 fresh-install demo with WPF, ACE, SQL Server and emulated boards | [1.4 independent verdict](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/docs/nekolib-v1.4-walkthrough/03-outputs/fresh-demo-final-02/independent-review.md) |
| Resolved packages, runtime checks and five cases that failed on both baselines | [2.0 qualification report](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/docs/Nekolib-2.0-walkthrough/FINAL-REPORT.md) |
| Independent read-only assessment of the recorded 2.0 results | [2.0 independent review](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/docs/Nekolib-2.0-walkthrough/independent-review.md) |

| What to try | Requirements for this consumer |
| --- | --- |
| Open the kiosk and browse | Windows x64, .NET 9 Desktop Runtime x64 and ACE 16 x64. Provision the demo under the local Windows account with a SQL Server development instance on port 1433. Browsing a provisioned catalog works with the controllers disconnected. |
| Import catalog items | Internet access to the D&D 5e SRD API and a demo Superuser account. |
| Connect the updated 2.0 kiosk without a serial driver | In Supervision, choose TCP or named pipes for each board, save and reopen. The kiosk identified both emulated boards over each transport. The emulator's TestClient can also exercise the protocols independently. |
| Test a withdrawal through virtual serial ports in consumer build 19 | The **NekoPcbEmulator 1.2.1** release simulates both boards. **com0com** supplies the two virtual null-modem pairs. Spring uses COM6 in the kiosk and COM5 in the emulator. Locker uses COM3 in the kiosk and COM4 in the emulator. [Emulator release](https://github.com/Sakamoto0110/NekoPcbEmulator/releases/tag/v1.2.1) · [com0com](https://sourceforge.net/projects/com0com/) |

The release includes a launcher for each emulator mode. Run `Start-Emulator-Tcp.cmd`, `Start-Emulator-Pipe.cmd` or `Start-Emulator.cmd` (serial), then open `Start.cmd` with the corresponding transport saved in Supervision. To make a purchase on a fresh installation, allocate a product to a position and replenish its stock. [Controller configuration and test scope](https://github.com/Sakamoto0110/DungeonMarketplace/blob/v0.1.0/docs/Nekolib-2.0-walkthrough/controller-configuration.md)

## Quickstart: open a catalog page in WinForms

On Windows with the .NET 9 SDK, create a WinForms app and install the adapter from a feed containing the selected family version. The example uses the native controls from the WinForms template.

```powershell
dotnet new winforms -n TerminalQuickstart -f net9.0
cd TerminalQuickstart
dotnet add package NekoLib.Navigation.WinForms --version 3.1.0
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
            var navigation = PageNavBootstrap.Use<WinFormsPlatformAdapter>(host)
                .SetIdle<WelcomePage>()
                .ConfigurePages(pages => pages.Page<CatalogPage>().Named("Catalog"))
                .Start(this);

            bool closing = false;
            FormClosing += CloseNavigation;
            await navigation.GoIdleAsync();

            async void CloseNavigation(object? sender, FormClosingEventArgs e)
            {
                e.Cancel = true;
                if (closing) return;
                closing = true;
                Enabled = false;
                try
                {
                    await navigation.Shutdown();
                    FormClosing -= CloseNavigation;
                    BeginInvoke(new Action(Close));
                }
                catch (Exception error)
                {
                    Enabled = true;
                    closing = false;
                    MessageBox.Show(this, error.Message, "Navigation shutdown failed");
                }
            }
        };
    }
}

public sealed class WelcomePage : PageView
{
    public WelcomePage()
    {
        var open = new Button { Text = "Open catalog", AutoSize = true };
        open.Click += async (_, _) => await NavigationHost!.SwitchPage<CatalogPage>();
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

The [DungeonMarketplace walkthroughs](#dungeonmarketplace) trace one consumer from 1.4 to 2.0, including its implementation, package migration and independent review.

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
| [`NekoLib.Http`](docs/modules/Http/REFERENCE.md) | Typed catalogs, bounded requests, streaming uploads, downloads and server-sent events through a caller-owned `HttpClient`. |
| [`NekoLib.Data`](docs/modules/Data/REFERENCE.md) | Provider-neutral SQL gateway with a fluent `QueryBuilder`, typed and dynamic reads, streaming on .NET 9, transactional batches and reusable templates. |
| [`NekoLib.Mcp`](docs/modules/Mcp/REFERENCE.md) | Typed tools, a shared executor, standard streams and a Streamable HTTP client. |
| [Navigation authoring](docs/modules/Navigation/REFERENCE.md#optional-authoring-packages) | Optional WinForms and WPF controls and a C# page-discovery analyzer. |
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
| Targets | `net481` and `net9.0` for clients, `net9.0-windows` for modern desktop integrations, `net10.0` for ASP.NET Core hosts, `netstandard2.0` for analyzers |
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

The 3.1.0 family contains 24 packages and 21 symbol archives.
It includes 21 managed libraries, two analyzers and the Watchdog Host deployment package.
Install only the modules you use and keep them on the same family version.

| Task | Package |
| --- | --- |
| Navigate in a Windows desktop application | [WinForms](https://www.nuget.org/packages/NekoLib.Navigation.WinForms) or [WPF](https://www.nuget.org/packages/NekoLib.Navigation.Wpf) |
| Add a panel or loading mask in the designer | [WinForms.Design](https://www.nuget.org/packages/NekoLib.Navigation.WinForms.Design) or [Wpf.Design](https://www.nuget.org/packages/NekoLib.Navigation.Wpf.Design) |
| Generate the C# page catalog at build time | [Navigation.Generators](https://www.nuget.org/packages/NekoLib.Navigation.Generators) with `PrivateAssets="all"` |
| Run SQL commands and transactional batches | [Data](https://www.nuget.org/packages/NekoLib.Data) |
| Expose or call typed tools over standard streams | [Mcp](https://www.nuget.org/packages/NekoLib.Mcp) |

The Design libraries provide runtime controls. The Navigation and MCP generators run during compilation.
Neither generator nor the Watchdog Host deployment package has a separate symbol archive.

Repository package tests use `tests/NekoLib.PackageConsumers/` to exercise restore and deployment independently of the source projects. [Build and verification](docs/development.md#build-and-verification) · [Package and runtime checks](tests/README.md)

### Automatic Watchdog startup

For a C# WinForms or WPF executable, reference `NekoLib.Watchdog` directly and
enable automatic startup in the application project. Define `NekoLibFamilyVersion` once, either in the
project as shown below or centrally in `Directory.Build.props`.

```xml
<PropertyGroup>
  <NekoLibFamilyVersion>3.1.0</NekoLibFamilyVersion>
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

Build this checkout with the .NET 10 SDK. The two new ASP.NET Core hosts run on .NET 10.
Client projects keep their existing target frameworks.

- [Generate an MCP catalog per assembly](docs/modules/Mcp/GENERATOR.md) and
  [share one executor across STDIO and authenticated HTTP](docs/modules/Mcp/HTTP.md).
- [Stream an HTTP response or upload](docs/modules/Http/REFERENCE.md#streaming-and-lifetime)
  and [share typed routes with an optional server](docs/modules/Http/HOSTING.md).
- [Test the six MCP and HTTP packages together](runtime_tests/Mcp/TransportComposition/README.md).

| Module | Path | Targets | References |
|---|---|---|---|
| `NekoLib.Core` | `src/Core/NekoLib.Core/` | net481, net9.0 | — |
| `NekoLib.Logging` | `src/Logging/NekoLib.Logging/` | net481, net9.0 | Core |
| `NekoLib.Telemetry` | `src/Telemetry/NekoLib.Telemetry/` | net481, net9.0 | Core |
| `NekoLib.Inspection` | `src/Inspection/NekoLib.Inspection/` | net481, net9.0 | Core |
| `NekoLib.Diagnostics` | `src/Diagnostics/NekoLib.Diagnostics/` | net481, net9.0 | Core |
| `NekoLib.Diagnostics.Windows` | `src/Diagnostics/NekoLib.Diagnostics.Windows/` | net481, net9.0-windows | Diagnostics |
| `NekoLib.Http` | `src/Http/NekoLib.Http/` | net481, net9.0 | — |
| `NekoLib.Http.Contracts` | `src/Http/NekoLib.Http.Contracts/` | net481, net9.0 | Http |
| `NekoLib.Http.AspNetCore` | `src/Http/NekoLib.Http.AspNetCore/` | net10.0 | Http.Contracts |
| `NekoLib.Navigation` | `src/Navigation/NekoLib.Navigation/` | net481, net9.0 | Core |
| `NekoLib.Navigation.WinForms` | `src/Navigation/NekoLib.Navigation.WinForms/` | net481, net9.0-windows | Navigation |
| `NekoLib.Navigation.Wpf` | `src/Navigation/NekoLib.Navigation.Wpf/` | net481, net9.0-windows | Navigation |
| `NekoLib.Navigation.WinForms.Design` | `src/Navigation/NekoLib.Navigation.WinForms.Design/` | net481, net9.0-windows | Navigation.WinForms |
| `NekoLib.Navigation.Wpf.Design` | `src/Navigation/NekoLib.Navigation.Wpf.Design/` | net481, net9.0-windows | Navigation.Wpf |
| `NekoLib.Navigation.Generators` | `src/Navigation/NekoLib.Navigation.Generators/` | netstandard2.0 | — |
| `NekoLib.Data` | `src/Data/NekoLib.Data/` | net481, net9.0 | — |
| `NekoLib.Mcp` | `src/Mcp/NekoLib.Mcp/` | net481, net9.0 | — |
| `NekoLib.Mcp.AspNetCore` | `src/Mcp/NekoLib.Mcp.AspNetCore/` | net10.0 | Mcp |
| `NekoLib.Mcp.Generators` | `src/Mcp/NekoLib.Mcp.Generators/` | netstandard2.0 | — |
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
Diagnostics depend only on Core. The base HTTP and MCP clients, Data, Mvvm,
Devices and Pipes have no NekoLib project dependency. MCP uses `ModelContextProtocol.Core`.
Watchdog depends on Core and Pipes.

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
