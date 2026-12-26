# NekoLib.Navigation Changelog

**Document ID:** NAV-CHANGELOG

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** consumer-visible evolution of the NekoLib.Navigation family

**Surface:** changelog

**Boundary:** navigation

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

The [coordinated family changelog](../../../CHANGELOG.md) remains the release
summary. This file records Navigation-specific consumer impact without
duplicating package hashes or release provenance.

## Unreleased

**Packages:** `NekoLib.Navigation`, `NekoLib.Navigation.WinForms`, `NekoLib.Navigation.Wpf`, `NekoLib.Navigation.WinForms.Design`, `NekoLib.Navigation.Wpf.Design`, `NekoLib.Navigation.Generators`

**Compatibility class:** Breaking source and binary changes in the local 3.0 candidate, plus optional authoring packages.

**Consumer impact:** A single process can run independent navigation hosts. Applications choose whether commands and events follow one host or the current selection. The owner can observe shutdown failures before reusing a surface.

**Migration:** [Move from 2.0 to fixed hosts, selected routing and per-host shutdown](migrations/host-binding.md).

### Features · Independent hosts

| Area | What changes for you |
| --- | --- |
| **Multiple windows and panels** | Run a checkout and a customer display in the same process. The cashier can search for a product while the customer sees a receipt. Each host owns its current page, session, history, page cache, timers and overlays. |
| **Fixed destination** | Keep the host returned by `Start()`. Calls such as `host.SwitchPage<T>()`, `host.GoBackAsync()` and `host.ShowDialogAsync<T>()` stay on that surface even when another window opens. |
| **Typed owner** | Pass the panel to `Use<TAdapter>(panel)` and the window to `Start(window)`. The resulting `NavigationHost<TWindow>` lets a shared handler reach the originating window through `sender.Owner`. |
| **Binding identity** | Read `host.BindingId` or get the ID directly with `Start(out var id)` or `Start(window, out var id)`. A failed start leaves an existing output variable unchanged. Mounting the same panel after successful shutdown gives it a fresh ID. |
| **Page actions** | In a WinForms or WPF `PageView`, use `NavigationHost` to route actions to the page's own window. The property is null during construction and design. The runtime sets it before the first load. Custom pages can implement `INavigationHostAware`. |

### Changes · Selecting a destination

| Area | What changes for you |
| --- | --- |
| **Static calls** | A successful start selects the new host. `NavigationService` and a saved `NavigationService.TargetHost` follow the selection. A call already underway, including a redirect, stays on its original host. |
| **Select by ID** | `NavigationService.TargetHost[id]` selects an active host and returns its fixed reference. An unknown or stopping ID raises `KeyNotFoundException` and leaves the previous selection intact. |
| **Look up without selecting** | Use `NavigationService.TargetHost.TryGetHost(id, out var host)` to find an active host without redirecting subsequent static calls. Keep the returned reference across awaits. |
| **Read a consistent destination** | Capture `NavigationService.CurrentHost` once and read `host?.Current` from that reference. Separate reads of the static host and page can straddle a selection change. |
| **Closing the selected host** | After removal, the most recently activated surviving host becomes selected. With no hosts left, the selection becomes null and the shared event subscriptions are cleared. |

### Changes · Events and diagnostics

| Area | What changes for you |
| --- | --- |
| **Event origin** | Handlers run synchronously on the originating host's dispatcher. The sender identifies that host. Event arguments include `BindingId`, `TimestampUtc` and `Sequence`. Compare sequence numbers within one binding. |
| **Subscriptions** | Subscribe to a fixed host to follow one window. Subscriptions through `NavigationService` and `TargetHost` share a list and follow the selected host. To observe several windows at once, subscribe to each fixed host. |
| **Diagnostic streams** | A captured `NavigationService.Events` hub stays with the host selected when you read it. Use `host.Events` to choose the source explicitly. A success log entry is created only when the host has a log subscriber or configured diagnostics sink. |
| **Inspection keys** | Update lookups to include the binding ID, for example `Navigation::{bindingId:N}.current`. Two hosts can use the same recorder and remove their providers independently. |

### Registration · Pages and loading masks

| Area | What changes for you |
| --- | --- |
| **Overlapping discovery** | Reflection scans configured assemblies first. A repeated runtime type produces one descriptor. Explicit registrations add missing types. Defaults apply first, then attributes, then each manual `ConfigurePages` rule for the properties it changes. |
| **Matching names** | Distinct types with the same final name still conflict, including case-only differences. Rename one through `ConfigurePages` before startup. |
| **Global mask per host** | Startup considers all completed registrations, including a mask registered only through `ConfigurePages`. A single custom `IGlobalLoadingMask` wins automatically. With none, the host uses the adapter default when available. |
| **Ambiguous masks** | Multiple distinct custom global masks stop `Start()` unless you call `UseGlobalLoadingMask<TMask>()`. The error names the candidates. A repeated type counts once and the adapter default does not compete as a custom mask. |
| **Explicit mask** | Choose a registered custom global mask or the active adapter's default. Selecting an unregistered custom type stops startup before mounting. The choice applies to the whole host. There is no per-page or per-call override. |
| **Shared registry** | Several hosts can reuse a `PageRegistry` and choose different masks. Adding a missing fallback leaves the supplied registry unchanged. With `UseRegistry`, put all page configuration in the registry and supply separate page instances for each host. |

### Lifecycle · Shutdown and recovery

| Area | What changes for you |
| --- | --- |
| **Surface ownership** | `Start()` reserves the native surface before constructing the adapter. A second start on a busy surface fails before another adapter can create UI resources. Handle adapter construction errors at startup. |
| **Closing a window** | Await the fixed host's `Shutdown()` while its UI loop is alive. It rejects new work, stops timers and drains accepted operations. Repeated calls on that host share completion. A later static shutdown can target a different window. |
| **Shutdown from a callback** | Call `sender.RequestShutdown()` and return. Have the owner await `host.WhenStopped` outside the callback. Waiting inside the operation that shutdown must drain can stall both. |
| **Cleanup errors** | The owner receives a cleanup failure. Several failures produce an `AggregateException` in cleanup order. If startup and rollback both fail, inspect both errors. A failed or unfinished cleanup keeps the surface reserved. |
| **Background work** | The runtime discards late background results and closes the loading mask. Application work started by a page may still be running. A timeout on the owner's wait does not confirm cleanup or make the surface reusable. |

### Upgrading · Navigation 2.0 applications

| Area | What changes for you |
| --- | --- |
| **Recompile consumers** | `PageNavBootstrap.Start()` now returns `NavigationHost`. Replace variables typed as `NavigationContext` and rebuild callers even if they ignored the old return value. Keep the adapter and core versions aligned. |
| **Current page** | Replace `NavigationService.Current` with `NavigationService.CurrentPage` for selected routing. Use `host.Current` when the destination must stay fixed. |
| **Eight event signatures** | Change subscriptions and removals to use `(sender, e)`. For example, read the destination from `e.To` in `Navigated` and the exception from `e.Error` in `NavigationFailed`. |

### Optional authoring packages

| Area | What changes for you |
| --- | --- |
| **WinForms designer** | The optional `NekoLib.Navigation.WinForms.Design` package provides a `NavigationPanel` based on `Panel`. Set `PreviewText` in Properties and edit the loading message on a derived `LoadingMask`. |
| **WPF designer** | The optional `NekoLib.Navigation.Wpf.Design` package provides a `NavigationPanel` based on `Grid`. Set `d:PreviewText` in XAML and customize the content or template of `LoadingMask`. |
| **Designer and runtime** | `NavigationPanel` is the visual surface. `NavigationHost` is the live object returned by `Start()`. Keep the panel empty at startup. Ship the matching control DLL with the application. The Toolbox manifest stays out of runtime output. |
| **Earlier designer previews** | If your preview used a control named `NavigationHost`, change its type to `NavigationPanel` in WinForms designer code or WPF XAML. When renaming a WinForms field, update its preview key in the `.resx` file too. Existing native panels need no conversion. |
| **Reusable loading controls** | `IGlobalLoadingMask` inherits `ILoadingMask`, which extends `IPageOverlay`. A plain `LoadingMask` stays out of automatic selection. Keep `IGlobalLoadingMask` on global masks. Existing overlay callbacks still work, and reflection sees the additional interface. |
| **Loading effects** | A custom mask receives its host before it opens. Override `OnOverlayOpenedAsync` and `OnOverlayClosingAsync` to start and stop effects while attached. The runtime detaches and disposes the mask after use. |
| **C# page catalog** | Reference `NekoLib.Navigation.Generators` with `PrivateAssets="all"` in each participating C# project. Import `NekoLib.Navigation.Generated` and call `ConfigurePages(AppPages.Register)`. The analyzer discovers concrete source implementations of `IPageView` in that assembly. |
| **Catalog composition** | Forward each library's internal catalog through a public registration method. You can still scan assemblies or register pages manually. Runtime attributes, manual overrides and application factories keep their roles. No generator DLL is needed at runtime. |
| **Catalog exclusions** | `[ExcludeFromNavigationCatalog]` affects generated discovery only. Reflection can still find the page. If the analyzer cannot name a type, such as a private nested class or an open generic, register an accessible concrete type yourself or exclude the declaration. |

## 2.0.0

**Packages:** `NekoLib.Navigation`

**Compatibility class:** additive API and diagnostic message changes

**Consumer impact:** Errors for accessing an unmounted context or attempting a second bootstrap now name the lifecycle calls. Mount with `PageNavBootstrap.Start()` and await `NavigationService.Shutdown()` before mounting a new context.

**Migration:** none

- `PageNavBootstrap.UseSessionTimeout(TimeSpan)` enables an absolute session
  deadline. Each successful sign-in starts a new interval. See the
  [configuration example](REFERENCE.md#maximum-authenticated-session-lifetime).
- `PageNavBootstrap.UseIdleTimeout(TimeSpan)` uses the same duration format.
  Existing calls passing milliseconds still work. [Idle system](REFERENCE.md#idle-system)

## 1.1.0

**Packages:** `NekoLib.Navigation`, `NekoLib.Navigation.WinForms`, `NekoLib.Navigation.Wpf`

**Compatibility class:** additive

**Consumer impact:** Package candidates produced through the corrected flow deliver XML member documentation for the accepted public and protected API; compiled signatures and runtime behavior are unchanged.

**Migration:** none

- Documentation-enabled builds produce XML assets for all six target
  assemblies. Immutable candidate `1.1.0-local.9` is the qualifying package
  evidence that each package contains its package-owned XML file and that
  isolated PackageReference consumers receive it.

## 1.0.0

**Packages:** `NekoLib.Navigation`, `NekoLib.Navigation.WinForms`, `NekoLib.Navigation.Wpf`

**Compatibility class:** mixed

**Consumer impact:** The pre-stable candidate surface was corrected before the first stable contract; consumers upgrading from an earlier candidate may require source changes and recompilation.

**Migration:** `docs/modules/Navigation/migrations/f1.md`

- `NavigationService.SwitchPage` accepts `NavigationArgs?` and returns a
  call-scoped `NavigationResult` that distinguishes success, denial, and final
  redirect destination.
- Registration composition, descriptor copying, guard redirects,
  `AllowAnonymous`, session/history ownership, lifecycle and teardown admission,
  and consumer extension boundaries were finalized.
- WinForms and WPF adapter nullability, ownership, event naming, dispatch,
  disposal, and toolkit contracts were aligned with their implemented native
  behavior while preserving intentional platform differences.
