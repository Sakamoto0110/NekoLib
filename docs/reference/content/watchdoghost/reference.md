# Watchdog sidecar deployment reference

**Kind:** guide

**Lifecycle:** current

**Subject:** deployment topics for the optional Watchdog sidecar

Use these guides when deploying the optional `NekoLib.Watchdog.Host` package alongside your executable.

## Install the sidecar

Enable sidecar supervision and add the matching direct package reference to each executable. [Project configuration](index.md#reference-the-package-from-each-executable)

## Select the payload

Find the runtime, architecture and deployment directory for .NET Framework 4.8.1 or .NET 9 on Windows. [Build and publish layout](index.md#what-build-and-publish-deploy)

## Upgrade the application

Keep both packages in sync and clean the deployed sidecar from a custom publish directory. [Version compatibility and cleanup](index.md#keep-versions-aligned)
