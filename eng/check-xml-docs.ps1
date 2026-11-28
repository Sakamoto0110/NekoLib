[CmdletBinding()]
param(
    [string[]]$PackageId,
    [string[]]$TargetFramework,
    [ValidateSet("Type", "Method", "Property", "Event", "Field", "All")]
    [string[]]$Kind = @("Type", "Method", "Property", "Event"),
    [ValidateSet("Public", "All")]
    [string]$Visibility = "Public",
    [switch]$Json
)

$ErrorActionPreference = "Stop"
$arguments = @("-B", (Join-Path $PSScriptRoot "xml_doc_coverage.py"), "--visibility", $Visibility, "--kind") + $Kind
if ($PackageId) { $arguments += @("--package") + $PackageId }
if ($TargetFramework) { $arguments += @("--framework") + $TargetFramework }
if ($Json) { $arguments += "--json" }
& python @arguments
exit $LASTEXITCODE
