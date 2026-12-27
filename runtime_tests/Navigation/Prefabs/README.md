# Navigation host and loading mask pilot

**Kind:** guide

**Lifecycle:** current

**Subject:** Package-only authoring and host isolation samples for the WinForms and WPF adapters

The designer control is `NavigationPanel`. The running binding returned by
`Start` is a `NavigationHost`. The candidate package family includes both
optional control libraries. These samples reference the packages and stay
outside the release solution. Adapters that already provide a native root can
bind it directly.

## Run the packaged samples

Use Windows with a .NET SDK that supports .NET 9, the desktop runtimes, the
.NET Framework 4.8.1 targeting pack, and a graphical session. The automated
smokes open and close their own hidden windows. Run from the worktree root
with the exact version already available in the candidate feed and cached
third-party dependencies.

```powershell
$version = '3.0.0'
$feed = Join-Path $PWD 'artifacts/local-feed'
pwsh -NoProfile -File runtime_tests/Navigation/Prefabs/Verify.ps1 -Feed $feed -Version $version
```

[Verify.ps1](Verify.ps1) builds the package consumers, publishes each
target locally, inspects the output and runs the startup checks on
`net481` and `net9.0-windows`. Logs and generated catalog files go under
`artifacts/qualification/<version>/prefabs`. The
[candidate gate](../../../eng/test-candidate-packages.ps1) also runs these
two platform smokes against the integrated local feed.

## Add controls in the native designer

Reference one optional package at the same candidate version as the adapter.
Both packages ship the control DLL for the running application. The WPF
[Toolbox manifest](../../../src/Navigation/NekoLib.Navigation.Wpf.Design/VisualStudioToolsManifest.xml)
belongs under `tools/` in the package. The publish check rejects that file,
designer tooling and analyzers in the application output.

| Platform | Package | Empty root | Mask customization |
| --- | --- | --- | --- |
| WinForms | `NekoLib.Navigation.WinForms.Design` | `NavigationPanel` extends `Panel`. Set `Dock = Fill` and edit `PreviewText` in Properties. | Derive a user control from `LoadingMask`. Edit `Message` or clear it and add child controls. |
| WPF | `NekoLib.Navigation.Wpf.Design` | `NavigationPanel` extends `Grid`. Use `d:PreviewText` for design data. | Derive a XAML control from `LoadingMask`. Supply content, a template or a progress indicator. |

Use Visual Studio with the .NET desktop development workload. In a disposable
copy, set `CandidateVersion` in [PrefabForms](Consumers/WinForms/PrefabForms.csproj)
or [PrefabWpf](Consumers/Wpf/PrefabWpf.csproj) to the exact version in the
integrated feed. Set `RestoreSources` to the feed path if the copy is outside
the original repository layout. Restore and build before opening the
designer. Open Toolbox and expand
`NekoLib.Navigation.WinForms.Design` for WinForms or `NekoLib Navigation`
for WPF. Both groups offer `NavigationPanel` and `LoadingMask`. Select an item
and press Enter to insert it. The project's derived `StoreMask` appears under
project controls. WPF also supports direct XAML entry as in
[Shell.xaml](Consumers/Wpf/Shell.xaml), which declares the design namespace.

```xml
<nav:NavigationPanel x:Name="NavigationRoot"
    xmlns:nav="clr-namespace:NekoLib.Navigation.Wpf.Design;assembly=NekoLib.Navigation.Wpf.Design"
    d:PreviewText="Orders workspace"
    AutomationProperties.Name="Orders workspace" />
```

Keep the panel empty before startup. A nested mask is useful for inspecting
the layout in a disposable designer test. Remove that instance before running
navigation so the adapter can attach and remove the actual mask. Place
persistent chrome outside the panel.

## Verify designer persistence

1. In the WinForms designer, open `Shell.cs` and change the panel's
   `PreviewText` in Properties to `Orders sample`. Save, close and reopen
   the designer. Check the centered label and the `navigationPanel.PreviewText`
   design metadata in the generated `Shell.resx`. Open `StoreMask.cs` in the
   designer, set `Message` to `Fetching orders...`, and repeat the save and
   reopen. Confirm the visible message and the assignment in
   `StoreMask.Designer.cs`.
2. In the split WPF designer, change `d:PreviewText` in
   [Shell.xaml](Consumers/Wpf/Shell.xaml) and the `TextBlock` text in
   [StoreMask.xaml](Consumers/Wpf/StoreMask.xaml) to the same two values.
   Save, close and reopen each designer. Confirm both texts and the mask's
   60% preview progress. Keep the runtime bar indeterminate with
   `IsIndeterminate="True"`.
3. Inspect `AccessibleName` in WinForms and `AutomationProperties.Name` in
   WPF after reopening. The samples name the panel `Orders workspace` and
   the mask `Loading orders`. Preview text edits should preserve those
   names. Use meaningful localized names in the application and check
   contrast, scaling, focus order and screen-reader announcements on the
   intended devices.
4. Remove temporary Toolbox insertions, then rebuild and rerun the packaged
   smokes on the edited copy. Check page and mask attachment, disposal,
   independent shutdown and remount. The designer round trip supplies
   interactive evidence alongside the runtime checks.

## Bind the window

Run on the window dispatcher. Pass the panel to the adapter and the window to
`Start`. This abbreviated sample uses the same consumer factory setup as
`Configure` in the linked program.

```csharp
StoreMask? firstMask = null;
var host = Configure(shell, mask => firstMask = mask).Start(shell, out var id);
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

Keep the window and dispatcher alive through shutdown. Propagate teardown
errors to the owner. A callback that is itself being drained can call
`sender.RequestShutdown()` and return. The owner then awaits `host.WhenStopped`
outside the operation. The designer never creates a binding. A mask receives
its `NavigationHost` after construction, before the opening callback.

## Combine with the generated catalog

The base mask implements `ILoadingMask`. Only `StoreMask` opts into
`IGlobalLoadingMask`. Without `UseGeneratedCatalog`, the sample scans its
own assembly. Verification enables the optional analyzer from the same
candidate feed with `UseGeneratedCatalog=true`.

The two-host [smoke](Consumers/Program.cs) runs four ways on each target.

| Mode | Registration |
| --- | --- |
| Reflection | Build without the analyzer and scan the sample assembly on both hosts. |
| Catalog | Use `ConfigurePages(AppPages.Register)` on the first host. Also scan the assembly on the second. |
| Mixed | Pass `--mixed` to reverse the roles of the two hosts. |
| External registry | Pass `--external-registry` to supply each host with `UseRegistry(PageRegistry.Create(AppPages.Register))`. |

The smoke inspects the effective registry on each mounted host and again
after remounting. The scan can add a page excluded from generation. Each
shared type has a single descriptor. The manual rename runs once after
attributes are applied and preserves the load mode and tags. The external
registry keeps the name from the attribute. The bootstrap chooses the
global mask after collecting registrations. The smoke also checks event
origin, page attachment, mask disposal, shutdown isolation and binding IDs.
