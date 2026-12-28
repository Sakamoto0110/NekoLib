# Updating MCP on .NET Framework 4.8.1

**Kind:** guide

**Lifecycle:** current

**Subject:** Verify incremental NuGet deployment and rehearse a binary upgrade with 3.0.0 test executables

## Applications built from source

For the 3.1.0 candidate, update the `NekoLib.Mcp` package reference in the
client and server to the exact version in the candidate feed. Publish both
projects and deploy the contents of each application's publish directory,
including the generated `.exe.config`. Standard SDK-style desktop executables on net481
use [automatic binding redirects](https://learn.microsoft.com/en-us/dotnet/framework/configure-apps/how-to-enable-and-disable-automatic-binding-redirection).
No edits to the source App.config are required for this configuration. A host that
disables automatic redirects controls its own binding policy.

## Existing binaries

The staging kit is a local test pilot. Run it against a disposable copy
containing one `net481` test executable, the standard 3.0.0 MCP dependencies
and the generated binding redirects. Use synthetic data and keep the kit
outside the test deployment directory. From the extracted kit in PowerShell
7.2+, run the command separately for the client and server fixtures.

```powershell
./Stage-McpUpgrade.ps1 -Application 'C:\TestDeployments\Inventory\Inventory.exe'
```

The command produces a sibling folder named `Inventory-mcp-updated`.
It copies the fixture's complete deployment, including its data and settings,
and leaves the staged program stopped. The original fixture remains available
for comparison. The script requires a new destination directory.

The script checks the five original and replacement DLL hashes against the
kit manifest and updates three redirects using the actual assembly versions.
It preserves unrelated application settings. It refuses custom binding ranges,
linked files, multiple executables or a different version of a changed dependency.
The pilot covers the tested local package pair. Keep all files in the
kit together for the test. Application deployment uses the NuGet build and
publish procedure above.

## Reproduce the upgrade check

Use the [six-package composition test](../TransportComposition/README.md), the v3.0.0
Git tag, a local directory containing the original NekoLib.Mcp.3.0.0.nupkg
and the populated NuGet dependency cache. Set `$baselineFeed` to that directory
and use `$feed` and `$version` from the composition test. Run the following
command from the repository root.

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
