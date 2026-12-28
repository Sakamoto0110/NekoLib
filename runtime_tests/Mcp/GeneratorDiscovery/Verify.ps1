#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Feed,
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version
)

$ErrorActionPreference = 'Stop'
if ([bool]$Feed -ne [bool]$Version) { throw 'Specify both Feed and Version or neither.' }
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
$run = [DateTime]::UtcNow.ToString('yyMMddHHmmssfff')
$work = Join-Path $repo "artifacts/mcp-gen/$run"
New-Item -ItemType Directory -Path $work | Out-Null
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
$runtime = 'NekoLib.Mcp'
$generator = 'NekoLib.Mcp.Generators'
$common = @('-c', 'Release', '--nologo', '-v:q', '-p:NuGetAudit=false')

function Invoke-DotNetCommand([string[]]$Arguments) {
    & dotnet @Arguments @common
    if ($LASTEXITCODE) { throw "dotnet $Arguments failed with exit code $LASTEXITCODE." }
}

function Invoke-LocalTest([string]$Project, [string]$Target) {
    $name = Split-Path $Project -Leaf
    $output = Join-Path $Project "bin/Release/$Target"
    $log = Join-Path $work "$name-$Target"
    $options = @{
        FilePath = "$output/$name.exe"
        WorkingDirectory = $output
        WindowStyle = 'Hidden'
        RedirectStandardOutput = "$log.out.log"
        RedirectStandardError = "$log.err.log"
        PassThru = $true
    }
    $process = Start-Process @options
    try {
        if (!$process.WaitForExit(30000)) {
            $process.Kill($true)
            throw "Timeout for $name on $Target."
        }
        $process.WaitForExit()
        $stdout = Get-Content -Raw -LiteralPath "$log.out.log"
        $stderr = Get-Content -Raw -LiteralPath "$log.err.log"
        if ($process.ExitCode -ne 0 -or $stderr -or $stdout -notmatch '(?m)^PASS ') {
            throw "Failure for $name on $Target. $stderr $stdout"
        }
        Write-Host "$name $Target $stdout"
    }
    finally { $process.Dispose() }
}

# Only the compiler driver uses Roslyn at runtime. The two fixture assemblies consume NuGet packages.
Invoke-DotNetCommand @('build', "$PSScriptRoot/Checks/Checks.csproj", "-p:RestoreSources=$cache")
Invoke-LocalTest "$PSScriptRoot/Checks" 'net9.0'

if (!$Feed) {
    $Version = "3.0.1-local.gen.$run"
    $Feed = Join-Path $work 'feed'
    foreach ($id in $runtime, $generator) {
        Invoke-DotNetCommand @('pack', "$repo/src/Mcp/$id/$id.csproj", "-p:RestoreSources=$cache",
            "-p:NekoLibPackageVersion=$Version", '-o', $Feed)
    }
}
$Feed = (Resolve-Path -LiteralPath $Feed).Path
$package = [IO.Compression.ZipFile]::OpenRead("$Feed/$generator.$Version.nupkg")
try {
    $dlls = @($package.Entries | Where-Object FullName -like '*.dll')
    if ($dlls.Count -ne 1 -or $dlls[0].FullName -cne "analyzers/dotnet/cs/$generator.dll") {
        throw 'Unexpected analyzer package layout.'
    }
    $reader = [IO.StreamReader]::new($package.GetEntry("$generator.nuspec").Open())
    try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata }
    finally { $reader.Dispose() }
    if ($metadata.developmentDependency -ne 'true' -or $metadata.SelectSingleNode(".//*[local-name()='dependency']")) {
        throw 'Analyzer must be a development dependency without NuGet dependencies.'
    }
}
finally { $package.Dispose() }

$hashes = @{}
foreach ($id in $runtime, $generator) {
    $bytes = [IO.File]::ReadAllBytes("$Feed/$id.$Version.nupkg")
    $hashes[$id] = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($bytes))
}
$hashes | ConvertTo-Json | Set-Content "$work/packages.sha512.json"

foreach ($project in "$PSScriptRoot/Consumer", "$PSScriptRoot/../PackageSmoke", "$PSScriptRoot/../DiscoveryPackageSmoke") {
    $name = Split-Path $project -Leaf
    Invoke-DotNetCommand @('build', "$project/$name.csproj", "-p:CandidateVersion=$Version",
        "-p:RestoreSources=$Feed", "-p:RestoreFallbackFolders=$cache", "-p:RestorePackagesPath=$work/packages",
        '-p:EmitCompilerGeneratedFiles=true')
    $projects = @($project)
    if ($name -eq 'Consumer') { $projects += "$PSScriptRoot/Library" }
    foreach ($path in $projects) {
        $assets = Get-Content "$path/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        foreach ($framework in $assets.targets.Keys) {
            $json = @($assets.targets[$framework].Keys | Where-Object { $_ -like 'System.Text.Json/*' })
            if ($json.Count -ne 1 -or [version]$json[0].Split('/')[1] -lt [version]'10.0.16') {
                throw "Unexpected System.Text.Json dependency in $path for $framework."
            }
        }
        $expected = @($runtime)
        if ($name -eq 'Consumer') { $expected += $generator }
        foreach ($id in $expected) {
            $entry = $assets.libraries["$id/$Version"]
            if ($entry.type -ne 'package' -or $entry.sha512 -cne $hashes[$id]) {
                throw "Unexpected $id package in $path."
            }
        }
        foreach ($target in 'net481', 'net9.0') {
            $files = Get-ChildItem "$path/bin/Release/$target" -Recurse -File
            $compiler = 'Microsoft\.CodeAnalysis|NekoLib\.Mcp\.Generators'
            $dependencies = $files | Where-Object Name -like '*.deps.json'
            if (($files.Name -match $compiler) -or ($dependencies | Select-String -Pattern $compiler -Quiet)) {
                throw "Compiler assets in $path output for $target."
            }
            if ($name -eq 'Consumer') {
                $source = @(Get-ChildItem "$path/obj/Release/$target" -Recurse -Filter 'AppTools.g.cs')
                if ($source.Count -ne 1) { throw "Expected one generated catalog in $path for $target." }
                Copy-Item -LiteralPath $source[0].FullName -Destination "$work/$(Split-Path $path -Leaf)-$target.g.cs"
            }
        }
    }
    foreach ($target in 'net481', 'net9.0') { Invoke-LocalTest $project $target }
}
Write-Host "PASS analyzer package, restore hashes and compiler isolation for $Version. Evidence in $work."
