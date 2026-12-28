# Module Documentation Index

**Document ID:** GLOBAL-MODULE-INDEX

**Schema version:** 1

**Kind:** reference

**Lifecycle:** current

**Subject:** bounded-context routing for the module-first documentation tree

**Surface:** index

**Boundary:** global

**Authority role:** normative

**Mutation:** authored

**Indexing:** include

Start with a module's introduction for installation and typical use. Its technical reference defines the contract. The manifest lists packages, supported targets, API baselines and validation records.

| Module | Getting started | Technical reference | Manifest |
|---|---|---|---|
| Core | [Share logging, telemetry and inspection contracts](Core/README.md) | [Reference](Core/REFERENCE.md) | [Manifest](Core/MANIFEST.md) |
| Data | [Build queries and manage database sessions](Data/README.md) | [Reference](Data/REFERENCE.md) | [Manifest](Data/MANIFEST.md) |
| Devices | [Communicate with devices over serial, TCP or named pipes](Devices/README.md) | [Reference](Devices/REFERENCE.md) | [Manifest](Devices/MANIFEST.md) |
| Diagnostics | [Collect crash evidence and configure Windows exception hooks](Diagnostics/README.md) | [Reference](Diagnostics/REFERENCE.md) | [Manifest](Diagnostics/MANIFEST.md) |
| Http | [Call HTTP endpoints, stream responses and host typed routes](Http/README.md) | [Reference](Http/REFERENCE.md) | [Manifest](Http/MANIFEST.md) |
| Inspection | [Capture in-process operations and provider state](Inspection/README.md) | [Reference](Inspection/REFERENCE.md) | [Manifest](Inspection/MANIFEST.md) |
| Logging | [Write application logs and retain recent entries](Logging/README.md) | [Reference](Logging/REFERENCE.md) | [Manifest](Logging/MANIFEST.md) |
| Mcp | [Host or call typed tools over STDIO or authenticated HTTP](Mcp/README.md) | [Reference](Mcp/REFERENCE.md) | [Manifest](Mcp/MANIFEST.md) |
| Mvvm | [Bind view-model properties and commands](Mvvm/README.md) | [Reference](Mvvm/REFERENCE.md) | [Manifest](Mvvm/MANIFEST.md) |
| Navigation | [Host pages, guards, sessions and overlays in WinForms or WPF](Navigation/README.md) | [Reference](Navigation/REFERENCE.md) | [Manifest](Navigation/MANIFEST.md) |
| Pipes | [Exchange requests and events between local processes](Pipes/README.md) | [Reference](Pipes/REFERENCE.md) | [Manifest](Pipes/MANIFEST.md) |
| Telemetry | [Measure operations and checkpoints](Telemetry/README.md) | [Reference](Telemetry/REFERENCE.md) | [Manifest](Telemetry/MANIFEST.md) |
| Watchdog | [Supervise a desktop application and request a stop](Watchdog/README.md) | [Reference](Watchdog/REFERENCE.md) | [Manifest](Watchdog/MANIFEST.md) |
| WatchdogHost | [Deploy the optional Watchdog sidecar](WatchdogHost/README.md) | [Reference](WatchdogHost/REFERENCE.md) | [Manifest](WatchdogHost/MANIFEST.md) |

The Hosting project is unshipped. See the [global documentation index](../README.md) for family-wide release records and development guidance.

Payments remains a proposal, not an active module. Logging, Telemetry, and
Inspection remain separate capabilities; this index does not create an
Observability module.
