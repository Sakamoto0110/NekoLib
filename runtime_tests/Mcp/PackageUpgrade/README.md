# Updating MCP on .NET Framework 4.8.1

**Kind:** guide

**Lifecycle:** current

**Subject:** Verify incremental NuGet deployment and stage existing 3.0.0 executables for the local MCP pilot

## Applications built from source

Update the `NekoLib.Mcp` PackageReference in the client and server. Publish both
projects as usual and deploy the contents of each publish directory, including
the generated `.exe.config`. Standard SDK-style desktop executables on net481
use [automatic binding redirects](https://learn.microsoft.com/en-us/dotnet/framework/configure-apps/how-to-enable-and-disable-automatic-binding-redirection).
No edits to the source App.config are required for this configuration. A host that
disables automatic redirects controls its own binding policy.

## Existing binaries

Use this local kit only with a trusted, dedicated deployment directory containing
one net481 executable, the standard 3.0.0 MCP dependencies and the generated
binding redirects. Stop the application before copying mutable data. Keep the
kit outside the application folder. From the extracted kit in PowerShell 7.2+
run the following command for each separate client or server installation.

```powershell
./Stage-McpUpgrade.ps1 -Application 'C:\Apps\Inventory\Inventory.exe'
```

The command produces a sibling folder named `Inventory-mcp-updated`. It copies
the complete deployment, including application data and configuration. Keep
both directories private. The original application remains available for rollback.
The script leaves the staged program stopped. Launch the executable from the new
folder to use the update. A destination that already exists is never replaced.

The script checks the five original and replacement DLL hashes against the
kit manifest and updates three redirects using the actual assembly versions.
It preserves unrelated application settings. It refuses custom binding ranges,
linked files, multiple executables or a different version of a changed dependency.
For these layouts, use the host's NuGet build and publish procedure. Only the
tested local package pair is covered. Keep all files in the kit together.

## Reproduce the upgrade check

Use the [six-package pilot](../TransportComposition/README.md), the v3.0.0
Git tag, a local directory containing the original NekoLib.Mcp.3.0.0.nupkg
and the populated NuGet dependency cache. From the repository root, with
`$feed` and `$version` from the pilot, run the following command.

```powershell
./runtime_tests/Mcp/PackageUpgrade/Verify.ps1 -BaselineFeed $baselineFeed -Feed $feed -Version $version
```

The check publishes both 3.0.0 consumers with SDK defaults. It changes only the
package version, reuses bin, obj and the publish destination, checks the original
App.config and runs typed STDIO exchanges. It also builds a local upgrade kit from
the observed DLL changes and runs the same exchanges with the original executable
hashes. It tests refusal of an existing destination, a custom redirect range and a
partial dependency update. Logs, local builds and the kit stay under
`artifacts/mcp-upgrade/<run>/`.
