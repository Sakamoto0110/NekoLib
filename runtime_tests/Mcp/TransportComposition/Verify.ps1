#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+(-[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*)?$')]
    [string]$Version = "3.1.0-local.$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))",
    [string]$Feed
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$existingFeed = ![string]::IsNullOrWhiteSpace($Feed)
$run = Join-Path $root "artifacts/transport-composition/$Version"
if ($existingFeed) {
    $feed = (Resolve-Path -LiteralPath $Feed).Path
    $run += "-$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))"
} else {
    if ($Version -notmatch '-') { throw 'Use -Feed to verify an existing stable package set.' }
    $feed = Join-Path $run 'feed'
}
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
if (Test-Path -LiteralPath $run) { throw "Choose an unused local prerelease version. Already present: $run" }
$revision = git -C $root rev-parse HEAD
if ($LASTEXITCODE) { throw 'Missing local source revision.' }
$dirty = @(git -C $root status --porcelain --untracked-files=all)
if ($LASTEXITCODE -or $dirty.Count) { throw 'Use a clean worktree to identify the exact package sources.' }
$null = New-Item -ItemType Directory -Path $run
if (!$existingFeed) { $null = New-Item -ItemType Directory -Path $feed }
$ids = @('NekoLib.Http', 'NekoLib.Http.Contracts', 'NekoLib.Http.AspNetCore',
    'NekoLib.Mcp', 'NekoLib.Mcp.AspNetCore', 'NekoLib.Mcp.Generators')
$hashes = @{}
$common = @('-c', 'Release', '-v:q', '--nologo', '-p:NuGetAudit=false')

function Invoke-CompositionBuild([string]$Label, [string[]]$Arguments) {
    $log = Join-Path $run "$Label.log"
    & dotnet @Arguments @common *> $log
    if ($LASTEXITCODE) { throw "Failed $Label. See $log." }
}

function Test-Consumer([string]$Name, [string]$Framework, [string[]]$Expected) {
    $lab = Join-Path $root "runtime_tests/Mcp/$Name"
    $label = "$Name-$Framework"
    Invoke-CompositionBuild "$label-build" @('build', "$lab/$Name.csproj", "-p:CandidateVersion=$Version",
        "-p:RestoreSources=$feed", "-p:RestoreFallbackFolders=$cache", "-p:RestorePackagesPath=$run/consumer-packages")
    $assets = Get-Content -LiteralPath "$lab/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    $libraries = $assets.libraries
    if ($libraries.Values.type -contains 'project') { throw "$label must consume packages exclusively." }
    $actual = @($libraries.Keys | Where-Object { $_ -like 'NekoLib.*' })
    if ($actual.Count -ne $Expected.Count) { throw "$label has unexpected dependencies: $actual" }
    foreach ($id in $Expected) {
        $entry = $libraries["$id/$Version"]
        if ($entry.type -ne 'package' -or $entry.sha512 -cne $hashes[$id]) { throw "Unexpected $id in $label." }
    }

    $out = Join-Path $lab "bin/Release/$Framework"
    $files = Get-ChildItem -LiteralPath $out -File -Recurse
    if ($files.Name -match '^(Microsoft\.CodeAnalysis|NekoLib\.Mcp\.Generators)') {
        throw "Compiler dependencies in $label."
    }
    if ($Name -eq 'TransportComposition') {
        $generated = @(Get-ChildItem -LiteralPath "$lab/obj/Release/$Framework" -Filter 'AppTools.g.cs' -File -Recurse)
        if ($generated.Count -ne 1 -or @(Select-String -LiteralPath $generated[0].FullName -SimpleMatch 'tools.Include<').Count -ne 2) {
            throw "Expected two generated tool registrations in $label."
        }
        Copy-Item -LiteralPath $generated[0].FullName -Destination "$run/$label.g.cs"
    }
    $process = Start-Process -FilePath "$out/$Name.exe" -WorkingDirectory $out -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput "$run/$label.out.log" -RedirectStandardError "$run/$label.err.log"
    try {
        if (!$process.WaitForExit(45000)) {
            $process.Kill($true)
            throw "$label exceeded the fixture deadline."
        }
        $process.WaitForExit()
        $stdout = Get-Content -LiteralPath "$run/$label.out.log" -Raw
        $stderr = Get-Content -LiteralPath "$run/$label.err.log" -Raw
        if ($process.ExitCode -ne 0 -or $stderr -or $stdout -notmatch '(?m)^PASS ') {
            throw "Failed $label. See $run."
        }
        Write-Host "$label $stdout"
    }
    finally { $process.Dispose() }
}

foreach ($id in $ids) {
    if (!$existingFeed) {
        $family = $id.Split('.')[1]
        $project = Join-Path $root "src/$family/$id/$id.csproj"
        Invoke-CompositionBuild "$id-pack" @('pack', $project, "-p:NekoLibPackageVersion=$Version",
            "-p:RestoreSources=$cache", "-p:RepositoryCommit=$revision", '-o', $feed)
    }
    $package = Join-Path $feed "$id.$Version.nupkg"
    $hashes[$id] = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($package)))
    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $reader = [IO.StreamReader]::new($zip.GetEntry("$id.nuspec").Open())
        try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata }
        finally { $reader.Dispose() }
        if ($metadata.id -cne $id -or $metadata.repository.commit -cne $revision -or $metadata.version -cne $Version) {
            throw "Wrong provenance for $id."
        }
        $managed = @($zip.Entries.FullName | Where-Object { $_ -match '^lib/.+\.dll$' })
        if ($id -eq 'NekoLib.Mcp.Generators') {
            if ($managed.Count -or !$zip.GetEntry("analyzers/dotnet/cs/$id.dll")) { throw "Invalid analyzer layout." }
        } else {
            $frameworks = if ($id -like '*.AspNetCore') { @('net10.0') } else { @('net481', 'net9.0') }
            if ($managed.Count -ne @($frameworks).Count) { throw "Unexpected runtime assets for $id." }
            foreach ($tfm in $frameworks) {
                if (!$zip.GetEntry("lib/$tfm/$id.dll") -or !$zip.GetEntry("lib/$tfm/$id.xml")) {
                    throw "Missing managed assembly or XML for $id $tfm."
                }
            }
        }
    }
    finally { $zip.Dispose() }
}
@{ version = $Version; revision = $revision; sha512 = $hashes } |
    ConvertTo-Json | Set-Content -LiteralPath "$run/manifest.json"
Test-Consumer 'HttpPackageSmoke' 'net10.0' @('NekoLib.Mcp', 'NekoLib.Mcp.AspNetCore')
Test-Consumer 'TransportComposition' 'net10.0' $ids
if ((git -C $root rev-parse HEAD) -cne $revision -or @(git -C $root status --porcelain --untracked-files=all).Count) {
    throw 'The source tree changed during qualification.'
}
Write-Host "PASS six local packages from $revision, evidence in $run."
