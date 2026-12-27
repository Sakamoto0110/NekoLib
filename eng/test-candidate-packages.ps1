#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$PackageVersion,
    [switch]$MixedDiscovery,
    [ValidateSet('WinForms','Wpf','Mcp','Data')][string[]]$Case = @('WinForms','Wpf','Mcp','Data')
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$feed = (Resolve-Path (Join-Path $root 'artifacts/local-feed')).Path
$results = Join-Path $root "artifacts/qualification/$PackageVersion"
New-Item -ItemType Directory -Path $results -Force | Out-Null

function Invoke-BoundedProcess([string]$File, [string[]]$Arguments, [string]$Label, [int]$Seconds) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $File
    $start.WorkingDirectory = $root
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $out = $process.StandardOutput.ReadToEndAsync()
        $err = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit($Seconds * 1000)) {
            $process.Kill($true)
            throw "$Label exceeded $Seconds seconds."
        }
        $log = $out.GetAwaiter().GetResult() + $err.GetAwaiter().GetResult()
        Set-Content -LiteralPath (Join-Path $results "$Label.log") -Value $log
        if ($process.ExitCode -ne 0) { throw "$Label failed. $log" }
        return $log
    }
    finally { $process.Dispose() }
}

$selectedCases = foreach ($item in $Case) {
    $item
    if ($item -eq 'Mcp') { 'McpDiscovery' }
}

foreach ($item in $selectedCases) {
    $ui = $item -in 'WinForms','Wpf'
    if ($MixedDiscovery -and !$ui) { continue }
    $label = if ($MixedDiscovery) { "$item-mixed" } else { $item }
    $folder = switch ($item) {
        'Mcp' { 'runtime_tests/Mcp/PackageSmoke' }
        'McpDiscovery' { 'runtime_tests/Mcp/DiscoveryPackageSmoke' }
        'Data' { 'runtime_tests/Data/BatchPilot' }
        default { "runtime_tests/Navigation/Prefabs/Consumers/$item" }
    }
    $project = Get-ChildItem -LiteralPath (Join-Path $root $folder) -Filter '*.csproj' -File
    $parameters = @('build',$project.FullName,'-c','Release','--nologo','-v:q',
        "-p:RestoreSources=$feed","-p:CandidateVersion=$PackageVersion",'-p:NuGetAudit=false')
    if ($ui) {
        $parameters += '-p:UseGeneratedCatalog=true'
    }
    # The feed supplies the entire NekoLib graph. External dependencies must be cached.
    $null = Invoke-BoundedProcess 'dotnet' $parameters "$label-build" 90
    $assets = Get-Content (Join-Path $project.DirectoryName 'obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $packages = @($assets.libraries.Keys | Where-Object { $_ -like 'NekoLib.*' })
    if (!$packages.Count -or @($assets.libraries.Values | Where-Object { $_.type -eq 'project' }).Count) {
        throw "Expected package-only dependencies in $item."
    }
    $expected = switch ($item) {
        'Data' { 'NekoLib.Data' }
        { $_ -in 'Mcp','McpDiscovery' } { 'NekoLib.Mcp' }
        default { "NekoLib.Navigation.$item.Design"; 'NekoLib.Navigation.Generators' }
    }
    foreach ($id in $expected) {
        if ($packages -notcontains "$id/$PackageVersion") { throw "Missing package $id in $item." }
    }
    foreach ($package in $packages) {
        $id,$version = $package.Split('/')
        if ($version -ne $PackageVersion) { throw "Unexpected package $package." }
        $nupkg = Join-Path $feed "$id.$version.nupkg"
        $hash = [Convert]::ToBase64String([Convert]::FromHexString((Get-FileHash $nupkg -Algorithm SHA512).Hash))
        if ($assets.libraries[$package].sha512 -cne $hash) { throw "Mismatched restore for $package." }
    }
    Write-Output "$item verified $($packages -join ', ')"
    $modern = if ($ui) { 'net9.0-windows' } else { 'net9.0' }
    foreach ($tfm in 'net481',$modern) {
        $output = Join-Path $project.DirectoryName "bin/Release/$tfm"
        $exe = Join-Path $output "$($project.BaseName).exe"
        if ($ui) {
            $generated = @(Get-ChildItem (Join-Path $project.DirectoryName "obj/Release/$tfm") -Filter AppPages.g.cs -Recurse)
            if ($generated.Count -ne 1) { throw "Missing or duplicate generated catalog in $item $tfm." }
            $calls = @(Select-String -LiteralPath $generated[0].FullName -Pattern 'pages.Register<' -SimpleMatch |
                ForEach-Object { $_.Line.Trim() })
            if ($calls.Count -ne 2 -or $calls[0] -cne 'pages.Register<global::Pilot.OrdersPage>();' -or
                $calls[1] -cne 'pages.Register<global::Pilot.StoreMask>();') {
                throw "Unexpected generated catalog in $item $tfm."
            }
            Copy-Item -LiteralPath $generated[0].FullName -Destination (Join-Path $results "$label-$tfm.g.cs")
            $files = @(Get-ChildItem -LiteralPath $output -Recurse -File)
            if ($files.Name -match '(^Microsoft.CodeAnalysis|Generators[.]dll|DesignTools|VisualStudioToolsManifest)') {
                throw "Compiler or design tooling leaked into $item $tfm."
            }
            if ($files.Name -notcontains "NekoLib.Navigation.$item.Design.dll") {
                throw "Missing control library in $item $tfm."
            }
            $discoveryModes = if ($MixedDiscovery) { 'mixed' } else { 'catalog'; 'mixed' }
            foreach ($mode in $discoveryModes) {
                $flags = @('--smoke')
                if ($mode -eq 'mixed') { $flags += '--mixed' }
                $runLabel = if ($mode -eq 'mixed') { "$item-mixed" } else { $item }
                $log = Invoke-BoundedProcess $exe $flags "$runLabel-$tfm" 30
                if (!$log.Contains('PASS Roslyn discovery') -or !$log.Contains('PASS effective host registry') -or
                    !$log.Contains('PASS fixed hosts') -or
                    !$log.Contains('PlatformAdapter CLR') -or
                    ($mode -eq 'mixed' -and !$log.Contains('PASS reflection union'))) {
                    throw "Missing metadata, discovery or host isolation assertions in $runLabel $tfm."
                }
                Write-Output "$runLabel $tfm $($log.Trim())"
            }
            continue
        }

        $flags = @()
        if ($item -eq 'Data') { $flags = @('prefernative') }
        $log = Invoke-BoundedProcess $exe $flags "$label-$tfm" 30
        if ($log -notmatch '(?m)^PASS ') { throw "No passing assertion in $item $tfm." }
        if ($item -eq 'McpDiscovery' -and (!$log.Contains('PASS reflection discovery and stdio calls') -or
            !$log.Contains('PASS pre-transport validation'))) {
            throw "Missing MCP reflection discovery or validation evidence in $tfm."
        }
        if ($item -eq 'Data') {
            $path = if ($tfm -eq 'net481') { 'individual commands' } else { 'native DbBatch' }
            if (!$log.Contains("transport=$path") -or !$log.Contains('verified temporary table removal')) {
                throw "Unexpected SQL dispatch or cleanup in $tfm."
            }
        }
        Write-Output "$item $tfm $($log.Trim())"
    }
}
