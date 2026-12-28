[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageVersion,
    [Parameter(Mandatory)][string]$SourceCommit,
    [Parameter(Mandatory)][string]$CandidateFeed,
    [Parameter(Mandatory)][string]$EvidenceRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
. (Join-Path $PSScriptRoot 'tests/package-family.ps1')
$root = [IO.Path]::GetFullPath($EvidenceRoot)
if (Test-Path -LiteralPath $root) { throw 'Published-package verification requires a new evidence directory.' }
$feed = Join-Path $root 'feed'
$candidate = (Resolve-Path -LiteralPath $CandidateFeed).Path
$packages = @(Get-ChildItem -LiteralPath $candidate -Filter "NekoLib.*.$PackageVersion.nupkg" -File | Sort-Object Name)
$ids = @(
    'NekoLib.Core', 'NekoLib.Data', 'NekoLib.Inspection', 'NekoLib.Devices',
    'NekoLib.Diagnostics', 'NekoLib.Diagnostics.Windows', 'NekoLib.Http',
    'NekoLib.Logging', 'NekoLib.Mvvm', 'NekoLib.Navigation', 'NekoLib.Navigation.WinForms',
    'NekoLib.Navigation.Wpf', 'NekoLib.Pipes', 'NekoLib.Telemetry', 'NekoLib.Watchdog',
    'NekoLib.Watchdog.Host'
)
if ($PackageVersion -notmatch '^[12]\.') {
    $ids += @('NekoLib.Mcp', 'NekoLib.Navigation.WinForms.Design',
        'NekoLib.Navigation.Wpf.Design', 'NekoLib.Navigation.Generators')
}
$hasTransportPackages = Test-NekoLibTransportPackageVersion $PackageVersion
if ($hasTransportPackages) {
    $ids += @((Get-NekoLibTransportPackageTargets).Keys) + @('NekoLib.Mcp.Generators')
}
$expected = @($ids | ForEach-Object { "$_.$PackageVersion.nupkg" })
if ($packages.Count -ne $expected.Count -or
    (Compare-Object $expected @($packages.Name) -CaseSensitive)) {
    throw "Expected the exact set of $($expected.Count) qualified main packages for $PackageVersion."
}

function Read-PackageMetadata([IO.Compression.ZipArchive]$Archive, [string]$Id) {
    $nuspec = @($Archive.Entries | Where-Object { $_.FullName -like '*.nuspec' })
    if ($nuspec.Count -ne 1) { throw "Invalid nuspec count: $Id" }
    $reader = [IO.StreamReader]::new($nuspec[0].Open())
    try { [xml]$document = $reader.ReadToEnd() } finally { $reader.Dispose() }
    return $document.package.metadata
}

function Assert-PackageProvenance($Metadata, [string]$Id, [string]$Kind) {
    if ($Metadata.id -ne $Id -or $Metadata.version -ne $PackageVersion -or
        $Metadata.repository.commit -ne $SourceCommit) {
        throw "$Kind provenance mismatch: $Id"
    }
}

if ($hasTransportPackages) {
    $symbolIds = @($ids | Where-Object {
        $_ -notin 'NekoLib.Watchdog.Host', 'NekoLib.Navigation.Generators', 'NekoLib.Mcp.Generators'
    })
    $symbolNames = @($symbolIds | ForEach-Object { "$_.$PackageVersion.snupkg" })
    $symbols = @(Get-ChildItem -LiteralPath $candidate -Filter "NekoLib.*.$PackageVersion.snupkg" -File)
    if ($symbols.Count -ne $symbolNames.Count -or (Compare-Object $symbolNames @($symbols.Name) -CaseSensitive)) {
        throw "Expected the exact set of $($symbolNames.Count) qualified symbol packages for $PackageVersion."
    }
    $transportTargets = Get-NekoLibTransportPackageTargets
    foreach ($symbol in $symbols) {
        $id = $symbol.Name.Substring(0, $symbol.Name.Length - ".$PackageVersion.snupkg".Length)
        $archive = [IO.Compression.ZipFile]::OpenRead($symbol.FullName)
        try {
            Assert-PackageProvenance (Read-PackageMetadata $archive $id) $id 'Candidate symbols'
            $pdbs = @($archive.Entries.FullName -match '\.pdb$')
            if (!$pdbs.Count -or $pdbs -cnotmatch "/$([regex]::Escape($id))\.pdb$") {
                throw "Missing candidate PDB payload: $id"
            }
            if ($transportTargets.Contains($id)) {
                $expectedPdbs = @($transportTargets[$id] | ForEach-Object { "lib/$_/$id.pdb" })
                if (Compare-Object $expectedPdbs $pdbs -CaseSensitive) {
                    throw "Unexpected candidate PDB targets: $id"
                }
            }
        }
        finally { $archive.Dispose() }
    }
    Write-Host "Verified $($symbols.Count) qualified candidate symbol packages."
}

New-Item -ItemType Directory -Path $feed -Force | Out-Null
$results = [Collections.Generic.List[object]]::new()
$availabilityDeadline = [DateTime]::UtcNow.AddMinutes(10)

function Get-EntryHashes([string]$PackagePath) {
    $archive = [IO.Compression.ZipFile]::OpenRead($PackagePath)
    $entries = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -eq '.signature.p7s') { continue }
            if ($entries.ContainsKey($entry.FullName)) { throw "Duplicate ZIP entry: $($entry.FullName)" }
            $stream = $entry.Open()
            $algorithm = [Security.Cryptography.SHA256]::Create()
            try { $entries.Add($entry.FullName, [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '')) }
            finally { $algorithm.Dispose(); $stream.Dispose() }
        }
        return ,$entries
    }
    finally { $archive.Dispose() }
}

foreach ($package in $packages) {
    $id = $package.Name.Substring(0, $package.Name.Length - ".$PackageVersion.nupkg".Length)
    $lower = $id.ToLowerInvariant()
    $url = "https://api.nuget.org/v3-flatcontainer/$lower/$PackageVersion/$lower.$PackageVersion.nupkg"
    $destination = Join-Path $feed $package.Name
    while ($true) {
        try { Invoke-WebRequest -Uri $url -OutFile $destination -TimeoutSec 30; break }
        catch {
            if ([DateTime]::UtcNow -ge $availabilityDeadline) { throw }
            Write-Host "Waiting for NuGet availability: $id"
            Start-Sleep -Seconds 5
        }
    }
    $localEntries = Get-EntryHashes $package.FullName
    $remoteEntries = Get-EntryHashes $destination
    if ($localEntries.Count -ne $remoteEntries.Count) { throw "Payload entry count mismatch: $id" }
    foreach ($entry in $localEntries.Keys) {
        if (-not $remoteEntries.ContainsKey($entry) -or $remoteEntries[$entry] -ne $localEntries[$entry]) { throw "Published payload differs: $id $entry" }
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($destination)
    try {
        if (-not $archive.GetEntry('.signature.p7s')) { throw "NuGet repository signature is missing: $id" }
        Assert-PackageProvenance (Read-PackageMetadata $archive $id) $id 'Published package'
    }
    finally { $archive.Dispose() }
    & dotnet nuget verify $destination --all *> (Join-Path $root "$id.signature.txt")
    if ($LASTEXITCODE -ne 0) { throw "NuGet signature verification failed: $id" }
    $results.Add([pscustomobject]@{
        id = $id; version = $PackageVersion; sourceCommit = $SourceCommit; download = $url
        candidateSha256 = (Get-FileHash $package.FullName -Algorithm SHA256).Hash
        publishedSha256 = (Get-FileHash $destination -Algorithm SHA256).Hash
        payloadEntriesCompared = $localEntries.Count; payloadMatched = $true; signatureVerified = $true
    })
    $results | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $root 'verification.json')
    Write-Host "PASS published payload, provenance and signature: $id $PackageVersion"
}
Write-Host "Verified $($results.Count) published main packages. Feed: $feed"
$global:LASTEXITCODE = 0
