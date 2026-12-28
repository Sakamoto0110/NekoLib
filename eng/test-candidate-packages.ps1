#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$PackageVersion,
    [switch]$MixedDiscovery,
    [ValidateSet('WinForms','Wpf','Mcp','Data')][string[]]$Case = @('WinForms','Wpf','Mcp','Data'),
    [string]$FeedPath
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tests/package-family.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (!$FeedPath) { $FeedPath = Join-Path $root 'artifacts/local-feed' }
$feed = (Resolve-Path -LiteralPath $FeedPath).Path
$results = Join-Path $root "artifacts/qualification/$PackageVersion"
New-Item -ItemType Directory -Path $results -Force | Out-Null
$hasTransportPackages = Test-NekoLibTransportPackageVersion $PackageVersion -IncludeDefaultLocal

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
    if ($item -eq 'Mcp') {
        'McpDiscovery'
        if ($hasTransportPackages) { 'McpHttp'; 'TransportComposition' }
    }
}

foreach ($item in $selectedCases) {
    $ui = $item -in 'WinForms','Wpf'
    if ($MixedDiscovery -and !$ui) { continue }
    $label = if ($MixedDiscovery) { "$item-mixed" } else { $item }
    $folder = switch ($item) {
        'Mcp' { 'runtime_tests/Mcp/PackageSmoke' }
        'McpDiscovery' { 'runtime_tests/Mcp/DiscoveryPackageSmoke' }
        'McpHttp' { 'runtime_tests/Mcp/HttpPackageSmoke' }
        'TransportComposition' { 'runtime_tests/Mcp/TransportComposition' }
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
        { $_ -in 'Mcp','McpDiscovery','McpHttp' } { 'NekoLib.Mcp' }
        'TransportComposition' {
            'NekoLib.Mcp'; 'NekoLib.Mcp.Generators'; 'NekoLib.Http'
            (Get-NekoLibTransportPackageTargets).Keys
        }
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
    $frameworks = switch ($item) {
        'McpHttp' { 'net481'; 'net9.0'; 'net10.0' }
        'TransportComposition' { 'net10.0' }
        { $ui } { 'net481'; 'net9.0-windows' }
        default { 'net481'; 'net9.0' }
    }
    foreach ($tfm in $frameworks) {
        $output = Join-Path $project.DirectoryName "bin/Release/$tfm"
        $exe = Join-Path $output "$($project.BaseName).exe"
        if ($item -in 'McpHttp','TransportComposition') {
            $targetPackages = @($assets.targets[$tfm].Keys | Where-Object { $_ -like 'NekoLib.*' })
            $expectedTargets = @($expected | ForEach-Object { "$_/$PackageVersion" })
            if ($item -eq 'McpHttp' -and $tfm -eq 'net10.0') {
                $expectedTargets += "NekoLib.Mcp.AspNetCore/$PackageVersion"
            }
            if ($targetPackages.Count -ne $expectedTargets.Count -or
                (Compare-Object $expectedTargets $targetPackages)) {
                throw "Unexpected NekoLib package graph in $item $tfm`: $targetPackages"
            }
            $files = @(Get-ChildItem -LiteralPath $output -Recurse -File)
            $compiler = 'Microsoft\.CodeAnalysis|NekoLib\.Mcp\.Generators'
            $dependencies = $files | Where-Object Name -like '*.deps.json'
            if ($files.Name -match $compiler -or ($dependencies | Select-String -Pattern $compiler -Quiet)) {
                throw "Compiler tooling leaked into $item $tfm."
            }
            if ($item -eq 'McpHttp' -and $tfm -ne 'net10.0') {
                if ($files.Name -match '^NekoLib\..*\.AspNetCore\.dll$') {
                    throw "ASP.NET Core host assemblies leaked into $item $tfm."
                }
                # The .NET 10 fixture launches both desktop clients on its loopback endpoint.
                continue
            }
            if ($item -eq 'TransportComposition') {
                $generated = @(Get-ChildItem (Join-Path $project.DirectoryName "obj/Release/$tfm") -Filter AppTools.g.cs -Recurse -File)
                if ($generated.Count -ne 1 -or @(Select-String -LiteralPath $generated[0].FullName -SimpleMatch 'tools.Include<').Count -ne 2) {
                    throw "Expected two generated tool registrations in $item $tfm."
                }
                Copy-Item -LiteralPath $generated[0].FullName -Destination (Join-Path $results "$label-$tfm.g.cs")
            }
        }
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
        if ($item -eq 'McpHttp' -and !$log.Contains('PASS net10.0 HTTP client and server')) {
            throw "Missing MCP HTTP client and server evidence in $tfm."
        }
        if ($item -eq 'TransportComposition' -and (!$log.Contains('PASS shared HTTP contract and SSE') -or
            !$log.Contains('PASS ordinary HTTP and MCP share a host') -or
            !$log.Contains('PASS cross-transport exclusion'))) {
            throw "Missing transport composition evidence in $tfm."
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
