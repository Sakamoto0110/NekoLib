# Navigation host migration for the 3.0 candidate

**Document ID:** NAV-MIGRATION-HOST-BINDING

**Schema version:** 1

**Kind:** guide

**Lifecycle:** current

**Subject:** Moving single-window and multi-window consumers to fixed hosts and selected routing

**Reference date:** 2026-12-26

**Surface:** migration

**Boundary:** navigation

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

This guide covers migration from the published 2.0.0 packages to the
local 3.0 candidate. The [v2.0.0 API manifests](https://github.com/Sakamoto0110/NekoLib/tree/v2.0.0/eng/public-api)
record the published contract. The [Navigation manifest](../MANIFEST.md) lists
the repository's approved local 3.0 baselines. See the
[execution record](../HOST_BINDING_PLAN.md) for validation evidence.

## Keep the result of Start

Keep one fixed reference for each native navigation surface. Create it on the
owning UI thread. In WinForms, use a realized panel. In WPF, use a panel such as
a Grid. A window with several panels may own several independent hosts.

```csharp
var host = PageNavBootstrap
    .Use<WinFormsPlatformAdapter>(mainPanel)
    .ConfigurePages(p => p.Register<DashboardPage>())
    .Start(out var bindingId);

host.Navigated += OnNavigated;
await host.SwitchPage<DashboardPage>();

static void OnNavigated(INavigationHost sender, NavigatedEventArgs e)
{
    Debug.WriteLine($"{sender.BindingId} #{e.Sequence} {e.To.Name}");
}
```

Keep `Start()` when the caller only needs a host. Both overloads return the
same kind of fixed reference. The overload with `out` invokes `Start()` once
and copies `host.BindingId` after it succeeds. The typed overload follows the
same rule with `Start(owner)`. Neither overload looks up the current selection
to obtain the ID. A failed start leaves an existing output variable unchanged.

The handler is application code and is optional. Use `Start(this)` or
`Start(this, out var id)` inside a window to get `NavigationHost<TWindow>`.
The compiler infers the owner from this
argument. The panel passed to `Use` supplies the rendering surface. A handler
shared between different owner types can use an application-defined interface.

```csharp
var first = PageNavBootstrap.Use<WpfPlatformAdapter>(firstGrid)
    .ConfigurePages(p => p.Register<DashboardPage>()).Start(firstWindow, out var firstId);
var second = PageNavBootstrap.Use<WpfPlatformAdapter>(secondGrid)
    .ConfigurePages(p => p.Register<DashboardPage>()).Start(secondWindow, out var secondId);

first.Navigated += UpdateShell;
second.Navigated += UpdateShell;

static void UpdateShell(INavigationHost<INavigationShell> sender, NavigatedEventArgs e)
{
    sender.Owner.SetPageTitle(e.To.Name);
}
```

Both window types implement the application's `INavigationShell`. The owner is
available on the originating dispatcher during synchronous delivery. A handler
that needs the owner should keep the typed reference. Converting to the common
`INavigationHost` or retrieving a host by ID exposes the untyped contract.
After the host closes its event stream, reading `Owner` throws
`ObjectDisposedException`. A consumer retaining the actual window still owns
that reference.

## Choose where a request goes

The static facade and its shared `NavigationTarget` use one selection.
In a single-window application, use `NavigationService.TargetHost` directly
without retrieving an ID. In the two-window example, assume no concurrent
selection changes during these calls.

```csharp
var target = NavigationService.TargetHost;
var captured = NavigationService.CurrentHost;  // second
await target.SwitchPage<DashboardPage>();      // second
var selected = target[firstId];                // selects and returns first
await target.SwitchPage<DashboardPage>();      // first
var page = NavigationService.CurrentPage;      // first.Current
await target[secondId].SwitchPage<DashboardPage>();
// captured still refers to second and selected still refers to first.
```

| Expression | Destination |
|---|---|
| `first.SwitchPage<T>()` | Always the first binding, even after opening or selecting another window |
| `NavigationService.TargetHost` | Returns the same live target before, during and after mounts. A stored target follows later selections |
| `target[id]` | Selects that active binding and returns its fixed reference. An unknown or stopping ID throws `KeyNotFoundException` without changing selection |
| `target.TryGetHost(id, out var host)` | Looks up an active binding without selecting it |
| `NavigationService.CurrentHost` or `target.CurrentHost` | Reads the fixed host selected at this instant. It may be stopping or null |
| `NavigationService.CurrentPage` or `target.CurrentPage` | Reads that selection's current page, or null if there is no selected host or page |
| `NavigationService.SwitchPage<T>()` or `target.SwitchPage<T>()` | Captures the selection for this call. A closed admission rejects the request |
| `NavigationService.Shutdown()` or `target.Shutdown()` | Shuts down the binding selected when called. With no selection, the task is already complete |

The adapter constructor now runs inside `Start`, after surface reservation.
Construction errors therefore reach `Start` even when `Use` succeeded.
Successful startup selects the new host. Selection affects the next unqualified
call. The indexer and a later static call are separate operations. Use the
returned reference for a specific destination across threads or awaits.
Two separate property reads may straddle a selection change. To read a page
from a specific host, capture `var host = NavigationService.CurrentHost` once
and read `host?.Current`. A captured reference keeps its identity. Its state
can still change.
After the selected binding is removed, the most recently activated surviving
host becomes selected. With no hosts left the selection and facade event
subscriptions are cleared. Keep the fixed host for repeated shutdown calls,
especially when another window is still open.

Each binding owns its context, runtime, session generation, history, page
caches, timers, overlays, admission gate and outstanding operations. A redirect,
continuation or timer callback stays with the admitting binding. The
[canonical lifecycle](../REFERENCE.md#canonical-lifecycle-order-do-not-change)
still dispatches to the owner before taking its gate.

## Page code

WinForms and WPF `PageView` now provide a read-only `NavigationHost` property.
It is null during construction and design time. The runtime assigns it before
the first load and lifecycle callbacks. Use it in an input handler to address
the page's own host. A custom `IPageView` can implement `INavigationHostAware`
and store the supplied fixed host. Existing pages can ignore the optional
contract. A factory must supply distinct page objects to different hosts.
Sharing a registry of descriptors does not share a page cache.

## Choose a loading mask per host

The bootstrap makes one choice after collecting all page registrations.
Only distinct, concrete `IGlobalLoadingMask` types qualify as custom
candidates. With no explicit choice, one custom type wins automatically and
zero uses the adapter default when available. If two or more custom types
qualify without an explicit choice, `Start()` throws
`InvalidOperationException` before mounting the host and lists the competing
types. Use `UseGlobalLoadingMask<TMask>()` to resolve the conflict.

For example, two panels can share a registry that contains both `ShopMask`
and `DisplayMask`. Each panel keeps its own choice and mask instances.

```csharp
var shop = PageNavBootstrap.Use<WinFormsPlatformAdapter>(shopPanel)
    .UseRegistry(registry)
    .UseGlobalLoadingMask<ShopMask>()
    .Start(this);

var display = PageNavBootstrap.Use<WinFormsPlatformAdapter>(displayPanel)
    .UseRegistry(registry)
    .UseGlobalLoadingMask<DisplayMask>()
    .Start(this);
```

Register each custom mask in the registry first. The last
`UseGlobalLoadingMask<TMask>()` call on a bootstrap supplies the choice for its
next `Start()`. If startup rejects an invalid choice, set a valid mask on the
same bootstrap and retry. An unregistered custom choice fails at startup.
You may also explicitly choose the active adapter's default. Adding a missing
default leaves the original registry unchanged. Each mounted host keeps its
own choice.

With `UseRegistry`, configure the pages and idle role when building the
registry. Combining it with `RegisterPagesFromAssembly`, `ConfigurePages`
or `SetIdle` on the same bootstrap fails. For the builder path, a configured
reflection scan takes precedence for repeated types. A catalog can fill in
missing types. Manual rules override individual attributes once per type.

## Move event subscriptions

Replace positional callbacks with synchronous `(sender, e)` handlers. Every
event carries the originating `BindingId`, `TimestampUtc` and per-binding
`Sequence`. Use sequence to compare events from one binding. Timestamps cannot
establish a global order across dispatchers.

| Event | Event-specific data |
|---|---|
| `Navigating` | `e.From`, `e.Target`, `e.Arguments` |
| `Navigated` | `e.From`, `e.To`, `e.Arguments` |
| `NavigationFailed` | `e.From`, `e.Target`, `e.Error` |
| `CurrentChanged`, `OnFirstPageAttached` | `e.Page`. A cleared current page is null |
| `HistoryChanged`, `OnNoPageAttached`, `OnNoPageVisible` | Origin metadata. Read state through `sender` |

A subscription on a fixed host stays there. The eight facade events and
the corresponding events on `TargetHost` share the same subscription list.
Subscribe through either surface and remove the same delegate through either.
These subscriptions follow the selected binding through its instance events.
Selecting the same host
again adds no duplicate subscription. A stale forwarder cannot deliver to a
replacement selection. A batch already captured for delivery may finish with
its original sender. Subscribe to each fixed host to observe several at once.

The separate diagnostics hub returned by `host.Events` stays with that host.
`NavigationService.Events` returns the hub selected at property access. An
existing hub reference does not switch destinations. Inspection providers
use keys such as `Navigation::{bindingId:N}.current`. A shared recorder can
therefore remove one host's providers while the others continue publishing.

## Close the owning window

Cancel the first close request, prevent duplicate closes, await the fixed
host's shutdown and post a second close on the same UI loop after success.
Keep the dispatcher alive until completion. See the
[WinForms sample](../../../../runtime_tests/Navigation/WinFormsSmoke/NekoLib.Navigation.RuntimeTests.WinFormsSmoke/Program.cs)
and [WPF sample](../../../../runtime_tests/Navigation/WpfSmoke/NekoLib.Navigation.RuntimeTests.WpfSmoke/Program.cs).

Inside a callback participating in navigation, call `sender.RequestShutdown()`
and return. The external owner observes `host.WhenStopped`. Waiting for one's
own admitted operation to drain creates a circular dependency. Synchronous
events cannot track work started by an `async void` callback.

Shutdown closes admission, stops timers and drains accepted operations.
Foreground loads finish before disposal. Modal leases end at registration so
teardown can resolve pending surfaces. A background wrapper discards late
results and closes its mask. Page-owned work can continue independently.
A consumer-side wait deadline only bounds that wait. An outstanding
`WhenStopped` means teardown is still unconfirmed.

Cleanup attempts the remaining safe steps after an error. A single failure
keeps its type. Multiple failures are reported in cleanup order through
`AggregateException`. Startup can also report both construction and rollback
errors. Failed or incomplete cleanup keeps the native surface reserved.
Do not destroy a live dispatcher to force progress or retry the mount on that
surface. Successful cleanup permits a new mount with a fresh ID.

## Compatibility disposition

| Change | Consumer action |
|---|---|
| Return type of `PageNavBootstrap.Start()` | Binary break. Recompile even when ignoring the return value. Replace `NavigationContext` variables with fixed host references. Use bootstrap configuration for services and page registration |
| `NavigationService.Current` becomes `NavigationService.CurrentPage` | Source and binary break. Recompile and update reads. Use `host.Current` for a fixed binding |
| Static `NavigationService` exposes `TargetHost` and `CurrentHost` | Existing unqualified command syntax remains available. Review code assuming only one process-wide destination |
| Eight static delegate signatures change | Source and binary break. Recompile and update event subscriptions, including removals. Choose fixed or selected delivery explicitly |
| Typed ownership, page property and optional interface | Additive. Check derived members named `NavigationHost` and rebuild both desktop adapters with the matching core |
| Multiple custom global masks | Choose one with `UseGlobalLoadingMask<TMask>()` on each affected bootstrap before calling `Start()` |
| Inspection keys and multiple cleanup errors | Update provider lookups and exception handling. Reset may also surface several cleanup failures |

The compiled comparison spans core on `net481` and `net9.0` and both adapters
on `net481` and `net9.0-windows`. The
[3.0 API decision](../../../public-api-release-policy.md#30-local-api-decision)
records approval of the local references. Publishing requires a separate
release decision.
