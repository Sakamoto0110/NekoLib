# NekoLib.Navigation for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Navigation target in the HTML reference

NekoLib.Navigation is the deterministic page-lifecycle runtime for unattended, touch-first, single-window WinForms and WPF applications. The `NekoLib.Navigation` package owns registration, navigation order, history, guards, session and idle behavior, overlays and optional diagnostics. `NekoLib.Navigation.WinForms` and `NekoLib.Navigation.Wpf` supply native hosts, view bases, interaction adapters and positioning helpers.

Applications normally reference the WinForms or WPF package, compose a native host through `PageNavBootstrap.Use<TPlatform>(host)`, and navigate through the process-wide `NavigationService` facade. Always await `NavigationService.Shutdown()` before mounting a fresh context.

## Host navigation in a WinForms panel

```csharp
PageNavBootstrap
    .Use<WinFormsPlatformAdapter>(mainPanel)
    .RegisterPagesFromAssembly(typeof(IdlePage).Assembly)
    .SetIdle<IdlePage>()
    .UseIdleTimeout(TimeSpan.FromMinutes(5))
    .UseSessionTimeout(TimeSpan.FromMinutes(30))
    .Start();
```

For WPF, use a `Panel` host such as a `Grid` with `WpfPlatformAdapter`. After `Start()`, navigate through the facade:

```csharp
var result = await NavigationService.SwitchPage<DashboardPage>();
await NavigationService.GoBackAsync();
await NavigationService.GoIdleAsync();
```

## Idle and session timeouts in 2.0

[UseIdleTimeout(TimeSpan)](xref:NekoLib.Navigation.Bootstrap.PageNavBootstrap.UseIdleTimeout(System.TimeSpan)) sets the inactivity interval. The integer overload still accepts milliseconds, so five minutes matches the 1.x call `UseIdleTimeout(300_000)`. [UseSessionTimeout(TimeSpan)](xref:NekoLib.Navigation.Bootstrap.PageNavBootstrap.UseSessionTimeout(System.TimeSpan)) sets a separate maximum lifetime from each successful sign-in. It is disabled by default and requires a positive duration and an Idle page accessible after sign-out. With the settings above, operator input renews the five-minute interval and the session still expires thirty minutes after sign-in.

For controls outside the observed host, such as a separate sidebar, call [NavigationService.NotifyUserInteraction()](xref:NekoLib.Navigation.NavigationService.NotifyUserInteraction) from the user-input handler before requesting navigation.

| Action | Session and overlays |
|---|---|
| An inactivity or session deadline expires | The runtime signs out, cancels prompts and dismisses open popovers with `false` before presenting Idle. |
| The application calls `Session.SignOut()` | The current page stays visible. Sign-out cancels prompts and clears saved drafts. An open popover can remain visible. |
| The application calls `NavigationService.GoIdleAsync()` | Navigation to Idle preserves the session and cancels open prompts. A text prompt returns `null`. An open popover can remain visible. |

A **prompt view** can implement [IPromptDraftState](xref:NekoLib.Navigation.Contracts.Pages.IPromptDraftState) to retain unsubmitted input during direct navigation to Idle in a signed-in session. The built-in prompt service restores the draft once when the same prompt type reopens on its original page. Sign-out discards it.

## Read next

- [Navigation technical reference](../../../modules/Navigation/REFERENCE.md)
- [Idle and session behavior](../../../modules/Navigation/REFERENCE.md#idle-system)
- [Changes in 2.0](../../../release-notes-2.0.0.md#other-consumer-visible-changes)
