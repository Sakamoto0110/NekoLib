# NekoLib.Navigation

**Document ID:** NAV-INTRODUCTION

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** concise consumer introduction to the NekoLib.Navigation family

**Surface:** introduction

**Boundary:** navigation

**Authority role:** non-normative

**Mutation:** authored

**Indexing:** include

NekoLib.Navigation runs pages in unattended, touch-first WinForms and WPF
applications. The core package owns registration, navigation order, history,
guards, session and idle behavior, overlays, and optional diagnostics. The
WinForms and WPF packages supply native hosts, view bases, interaction adapters,
and positioning helpers.

## Navigation in 3.0.0

Keep the `NavigationHost` returned by `Start()` to address its window or panel.
Each host owns its current page, history, page cache, session, timers and
overlays. Await that host's `Shutdown()` while its UI loop is still running.
Use the static facade when commands should follow the selected host.
[Host and event migration from 2.0](migrations/host-binding.md)

The optional Design packages supply `NavigationPanel` and `LoadingMask` for
WinForms and WPF. A separate C# analyzer generates a page-discovery catalog
that the application can pass to `ConfigurePages`.
[Optional authoring packages](REFERENCE.md#optional-authoring-packages)

## Published 2.0

Reference `NekoLib.Navigation.WinForms` or `NekoLib.Navigation.Wpf`, then compose
a native host through `PageNavBootstrap.Use<TPlatform>(host)` and navigate
through the process-wide `NavigationService` facade. Await
`NavigationService.Shutdown()` before mounting a fresh context.

In 2.0, use `UseIdleTimeout(TimeSpan)` to end a session after inactivity and
`UseSessionTimeout(TimeSpan)` to set a maximum lifetime from sign-in even while
the operator is active. Calling `GoIdleAsync()` directly closes open prompts
and preserves authentication. [Idle and session behavior](REFERENCE.md#idle-system)

The [technical reference](REFERENCE.md) describes the page lifecycle and the
platform extension points. Use the
[module manifest](MANIFEST.md) for packages, targets, API baselines, evidence,
audits, and migration routes.
