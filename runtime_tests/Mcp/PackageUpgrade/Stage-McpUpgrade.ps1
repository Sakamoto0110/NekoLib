#Requires -Version 7.2
<#
.SYNOPSIS
Creates a separate deployment for a stock NekoLib.Mcp 3.0.0 net481 executable.
.EXAMPLE
./Stage-McpUpgrade.ps1 -Application 'C:\Apps\Inventory\Inventory.exe'
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Application)

$ErrorActionPreference = 'Stop'
$exe = Get-Item -LiteralPath $Application
$source = $exe.Directory
if ($exe.Extension -ne '.exe' -or !$source.Parent -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Specify a .NET Framework 4.8.1 executable in its own deployment directory.'
}
$files = @(Get-ChildItem -LiteralPath $source.FullName -Force)
if (@($files | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -or
    @($files | Where-Object Extension -eq '.exe').Count -ne 1) {
    throw 'Use a dedicated deployment with one executable and no links.'
}
foreach ($folder in $files | Where-Object PSIsContainer) {
    if (Get-ChildItem -LiteralPath $folder.FullName -Force -Recurse -Attributes ReparsePoint) {
        throw 'Linked files and directories are not supported.'
    }
}

$kit = Get-Content -LiteralPath "$PSScriptRoot/upgrade.json" -Raw | ConvertFrom-Json -AsHashtable
$destination = Join-Path $source.Parent.FullName "$($source.Name)-mcp-updated"
if (Test-Path -LiteralPath $destination) { throw "Destination already exists: $destination" }

# The kit applies only to the known dependency graph. Never downgrade a custom installation.
foreach ($id in $kit.files.Keys) {
    if ($id -notmatch '^[A-Za-z0-9]+(\.[A-Za-z0-9]+)*$') { throw 'Invalid assembly name' }
    $entry = $kit.files[$id]
    if ((Get-FileHash -LiteralPath "$($source.FullName)/$id.dll").Hash -ne $entry.original -or
        (Get-FileHash -LiteralPath "$PSScriptRoot/payload/$id.dll").Hash -ne $entry.updated) {
        throw "Unexpected $id assembly. Use NuGet to update this application."
    }
}

# Only modify the existing, standard CLR policy for assemblies whose version changed.
$config = [xml]::new()
$config.PreserveWhitespace = $true
$config.XmlResolver = $null
$reader = [Xml.XmlReader]::Create("$($exe.FullName).config", [Xml.XmlReaderSettings]@{ DtdProcessing = 'Prohibit' })
try { $config.Load($reader) } finally { $reader.Dispose() }
$ns = [Xml.XmlNamespaceManager]::new($config.NameTable)
$ns.AddNamespace('asm', 'urn:schemas-microsoft-com:asm.v1')
foreach ($id in $kit.redirects) {
    if (!$kit.files.Contains($id)) { throw 'Missing assembly in upgrade kit' }
    $prior = [Reflection.AssemblyName]::GetAssemblyName("$($source.FullName)/$id.dll")
    $next = [Reflection.AssemblyName]::GetAssemblyName("$PSScriptRoot/payload/$id.dll")
    $token = [Convert]::ToHexString($next.GetPublicKeyToken())
    $nodes = $config.SelectNodes("/configuration/runtime/asm:assemblyBinding/asm:dependentAssembly[asm:assemblyIdentity/@name='$id']", $ns)
    if ($nodes.Count -ne 1 -or $nodes[0].assemblyIdentity.publicKeyToken -ne $token -or
        $nodes[0].assemblyIdentity.culture -ne 'neutral' -or $nodes[0].ParentNode.HasAttribute('appliesTo') -or
        $nodes[0].SelectNodes('asm:bindingRedirect', $ns).Count -ne 1 -or
        $nodes[0].bindingRedirect.oldVersion -ne "0.0.0.0-$($prior.Version)" -or
        $nodes[0].bindingRedirect.newVersion -ne $prior.Version.ToString()) {
        throw "Custom or missing binding policy for $id. Use the application build instead."
    }
    $nodes[0].bindingRedirect.oldVersion = "0.0.0.0-$($next.Version)"
    $nodes[0].bindingRedirect.newVersion = $next.Version.ToString()
}

# Create a fresh sibling only after the inputs pass every check. Never run the application here.
$null = New-Item -ItemType Directory -Path $destination
foreach ($item in $files) { Copy-Item -LiteralPath $item.FullName -Destination $destination -Recurse -Force }
foreach ($id in $kit.files.Keys) {
    Copy-Item -LiteralPath "$PSScriptRoot/payload/$id.dll" -Destination $destination -Force
    if ((Get-FileHash -LiteralPath "$destination/$id.dll").Hash -ne $kit.files[$id].updated) {
        throw "Incomplete deployment of $id"
    }
}
$config.Save("$destination/$($exe.Name).config")
if ((Get-FileHash -LiteralPath "$destination/$($exe.Name)").Hash -ne (Get-FileHash -LiteralPath $exe.FullName).Hash) {
    throw 'Executable hash changed'
}
Write-Output $destination
