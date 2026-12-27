#Requires -Version 7.0
# Keep stale default outputs in a private copy, away from the coordinated feed.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$work = Join-Path $repo "artifacts/generator-pack/$([guid]::NewGuid().ToString('N'))"
$id = 'NekoLib.Navigation.Generators'
$relative = "src/Navigation/$id"
$source = Join-Path $work $relative
$project = Join-Path $source "$id.csproj"
New-Item -ItemType Directory -Path $source -Force | Out-Null
foreach ($file in 'Directory.Build.props', 'Directory.Build.targets', 'LICENSE.txt', 'README.md') {
    Copy-Item -LiteralPath (Join-Path $repo $file) -Destination $work
}
Get-ChildItem -LiteralPath (Join-Path $repo $relative) -File |
    Where-Object Extension -in '.cs', '.csproj', '.txt' |
    Copy-Item -Destination $source

function Test-GeneratorPackage([int]$Case, [switch]$Custom, [switch]$NoBuild) {
    # Changing the version makes the stale binary distinguishable even with deterministic builds.
    $version = "3.0.$Case-packtest.1"
    $output = Join-Path $work "packages/$Case"
    $options = @($project, '-c', 'Release', '--nologo', '-v:q', '-p:NuGetAudit=false', "-p:NekoLibPackageVersion=$version")
    $bin = Join-Path $source 'bin/Release'
    if ($Custom) {
        $artifacts = Join-Path $work 'custom'
        $options += @('--artifacts-path', $artifacts)
        $bin = Join-Path $artifacts 'bin'
    }
    if ($NoBuild) {
        dotnet build @options
        if ($LASTEXITCODE) { throw "Build failed for case $Case." }
        $options += @('--no-build', '--no-restore')
    }
    dotnet pack @options -o $output
    if ($LASTEXITCODE) { throw "Pack failed for case $Case." }

    $targets = @(Get-ChildItem -LiteralPath $bin -File -Recurse -Filter "$id.dll")
    if ($targets.Count -ne 1) { throw "Expected one generator under $bin." }
    $expected = (Get-FileHash -LiteralPath $targets[0].FullName).Hash
    if ($Custom -and (Test-Path -LiteralPath "$source/bin/Release")) {
        $stale = Get-FileHash -LiteralPath "$source/bin/Release/netstandard2.0/$id.dll"
        if ($expected -eq $stale.Hash) { throw 'The default DLL must differ from the custom output.' }
    }
    $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $output "$id.$version.nupkg"))
    try {
        $dlls = @($archive.Entries | Where-Object FullName -like '*.dll')
        if ($dlls.Count -ne 1 -or $dlls[0].FullName -cne "analyzers/dotnet/cs/$id.dll") {
            throw "Unexpected analyzer layout for case $Case."
        }
        $stream = $dlls[0].Open()
        try { $actual = (Get-FileHash -InputStream $stream).Hash }
        finally { $stream.Dispose() }
        if ($actual -ne $expected) { throw "Packed DLL differs from $($targets[0].FullName)." }
        Write-Host "PASS $Case custom=$Custom noBuild=$NoBuild SHA256=$actual"
    }
    finally { $archive.Dispose() }
}

Test-GeneratorPackage 1 -Custom
Test-GeneratorPackage 2
Test-GeneratorPackage 3 -Custom
Test-GeneratorPackage 4 -Custom -NoBuild
Test-GeneratorPackage 5 -NoBuild
