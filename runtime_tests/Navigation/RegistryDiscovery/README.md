# Navigation page discovery pilot

**Kind:** guide

**Lifecycle:** current

**Subject:** Optional C# catalog generation and parity with runtime registration

The candidate's incremental generator emits a list of page registrations for the current
assembly. The application explicitly decides where to apply that list. The
existing [metadata builder](../../../src/Navigation/NekoLib.Navigation/Bootstrap/PageMetadataBuilder.cs)
applies defaults, then attributes, then manual configuration. The application
still owns factories and the platform adapter still owns native views.

## Try the package

Use Windows with a .NET SDK that supports .NET 9, the desktop runtimes and
the .NET Framework 4.8.1 targeting pack. From the worktree root, use the
exact version already available in the integrated candidate feed and cached
third-party dependencies.

```powershell
$version = '3.0.0-local.1'
$feed = Join-Path $PWD 'artifacts/local-feed'
pwsh -NoProfile -File runtime_tests/Navigation/RegistryDiscovery/Verify.ps1 -Feed $feed -Version $version
dotnet run --project runtime_tests/Navigation/RegistryDiscovery/Checks -c Release
```

The consumers restore from the candidate feed and the existing NuGet cache.
Both keep their adapter reference and add the analyzer directly. See the
[WinForms project](Consumers/WinForms/RegistryForms.csproj) and
[WPF project](Consumers/Wpf/RegistryWpf.csproj).

```xml
<PackageReference Include="NekoLib.Navigation.Generators"
                  Version="[$(CandidateVersion)]" PrivateAssets="all" />
```

The analyzer targets `netstandard2.0` and uses Roslyn 4.12. Its only package
DLL goes to `analyzers/dotnet/cs`. Removing the reference also requires
removing uses of the generated symbols. The runtime retains manual and
reflection registration independently.

## Compose registration

```csharp
using NekoLib.Navigation.Generated;

var host = PageNavBootstrap.Use<Adapter>(shell.Root)
    .ConfigurePages(AppPages.Register)
    .ConfigurePages(pages => pages.Register<ManualPage>())
    .SetIdle<WelcomePage>()
    .ConfigurePages(pages => pages.Page<OrdersPage>().Named("Cart").StrongSingleton())
    .ConfigureServices((services, _) => services.Get<PageFactory>()
        .Register(typeof(OrdersPage), () => new OrdersPage(token)))
    .Start(shell, out var id);
try
{
    await host.SwitchPage<OrdersPage>();
    var page = host.Current;
}
finally
{
    await host.Shutdown();
}
```

The [complete example](Consumers/Program.cs) supplies the adapter alias, root,
dependencies and shutdown. Run it on the window dispatcher and keep the window
alive until shutdown completes. The panel is the presentation surface and
`host.Owner` is the window. Each window retains its own binding.

Inspect descriptors separately with `PageRegistry.Create(AppPages.Register)`
or a lambda that applies the same manual overrides. The running host exposes
the current page and events. The smoke tests check the injected dependency,
the adapter mask's disposal, page reuse, idle navigation and binding removal.

`AppPages` is internal. A library can expose a public
method that forwards its own catalog to the caller's `PageMetadataBuilder`.
For a dynamically loaded assembly, call `RegisterPagesFromAssembly` or supply
the types manually. Generated code still relies on runtime metadata processing.

- [PageCatalogGenerator](../../../src/Navigation/NekoLib.Navigation.Generators/PageCatalogGenerator.cs)
  recognizes concrete source types that implement `IPageView` directly or through
  a base class. It orders fully qualified names and collapses partial declarations.
  Referenced binaries and types produced by other generators are outside this scan.
- `[ExcludeFromNavigationCatalog]` omits a type from the generated list only.
  An assembly scan can still register it. `NEKONAV001` identifies inaccessible,
  file-local, generic and ref-like candidates that the generated method cannot
  name or pass to `Register<T>`. Register a usable closed type from an accessible
  context or exclude the candidate.
- Repeating the same type across the catalog, reflection and manual configuration
  produces one descriptor. Different types with the same effective page name
  fail runtime validation, including case-only conflicts. A compiler diagnostic
  cannot determine the final names after manual overrides.
- A mask reaches the builder as another view. The generator never chooses a
  global mask, creates an instance or emits a factory. The current
  [bootstrap](../../../src/Navigation/NekoLib.Navigation/Bootstrap/PageNavBootstrap.cs)
  chooses a global mask after composing all registrations. A single eligible
  custom global works with catalog-only registration. Multiple eligible
  globals require an explicit selection. The adapter default is the fallback
  when selected. The [Prefab consumers](../Prefabs/README.md) exercise
  catalog-only registration and mixed registration against separate hosts.

## Verification

[Verify.ps1](Verify.ps1) checks package layout and runs the published consumers
on `net481` and `net9.0-windows` for both adapters. Each compares three
generated pages with four reflected pages, restores the excluded page manually,
checks metadata and duplicate handling, then switches to a page with a required
constructor argument. Inspect generated `*.g.cs` under
`artifacts/qualification/<version>/registry-discovery`. The
published applications must contain neither the analyzer nor Roslyn DLLs.

[Checks](Checks/Program.cs) compiles a small source fixture in memory. It checks
partial and nested types, diagnostics, exclusions, reuse on a method-body edit,
addition of a global mask and removal without stale output.

### Optional timings

Add `-MeasureTimings` to the same verification command for a short local sample.

```powershell
pwsh -NoProfile -File runtime_tests/Navigation/RegistryDiscovery/Verify.ps1 -Feed $feed -Version $version -MeasureTimings
```

The console reports the elapsed milliseconds for each adapter project's rebuild
including restore and a second build with no edits and no restore. Each consumer
times one `Start` call after the metadata checks. After shutdown it times two
batches of 100 warm registry creations per method, reversing the order for the
second pair. The catalog path adds `ManualPage` explicitly so both paths create
the same four descriptors. Each batch time covers all 100 creations.

The per-target `out.log` files under the verification directory retain the
startup and registry measurements. Timing values are local observations.
The verifier checks that all samples were recorded and applies no speed threshold.
