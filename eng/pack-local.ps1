[CmdletBinding()]
param(
    [Parameter()]
    [string]$PackageVersion = "1.0.0-local.3",

    [Parameter()]
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [Parameter()]
    [switch]$SkipTests,

    [Parameter()]
    [switch]$SkipPackageSmokeTests,

    [Parameter()]
    [switch]$AllowDirty,

    [Parameter()]
    [switch]$KeepIntermediateArtifacts
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Invoke-DotNet {
    param(
        [Parameter(Mandatory)]
        [string[]]$Arguments
    )

    Write-Host "dotnet $($Arguments -join ' ')"
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet exited with code $LASTEXITCODE."
    }
}

function Get-VerifiedChildPath {
    param(
        [Parameter(Mandatory)]
        [string]$ParentPath,

        [Parameter(Mandatory)]
        [string]$ChildPath
    )

    $parentFullPath = [System.IO.Path]::GetFullPath($ParentPath).TrimEnd(
        [System.IO.Path]::DirectorySeparatorChar,
        [System.IO.Path]::AltDirectorySeparatorChar
    )
    $childFullPath = [System.IO.Path]::GetFullPath((Join-Path $parentFullPath $ChildPath))
    $requiredPrefix = $parentFullPath + [System.IO.Path]::DirectorySeparatorChar

    if (-not $childFullPath.StartsWith($requiredPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to use an artifact path outside $parentFullPath`: $childFullPath"
    }

    return $childFullPath
}

function Assert-ManagedPackageDocumentation {
    param(
        [Parameter(Mandatory)]
        [string]$PackagePath,

        [Parameter(Mandatory)]
        [string]$PackageId
    )

    $archive = [System.IO.Compression.ZipFile]::OpenRead($PackagePath)
    try {
        $entryNames = [System.Collections.Generic.HashSet[string]]::new(
            [StringComparer]::OrdinalIgnoreCase
        )
        foreach ($entry in $archive.Entries) {
            [void]$entryNames.Add($entry.FullName)
        }

        $assemblySuffix = "/$PackageId.dll"
        $assemblyEntries = @(
            $archive.Entries | Where-Object {
                $_.FullName.StartsWith("lib/", [StringComparison]::OrdinalIgnoreCase) -and
                $_.FullName.EndsWith($assemblySuffix, [StringComparison]::OrdinalIgnoreCase)
            }
        )

        if ($assemblyEntries.Count -eq 0) {
            throw "Managed package $PackageId contains no target-framework assembly."
        }

        foreach ($assemblyEntry in $assemblyEntries) {
            $xmlEntryName = $assemblyEntry.FullName.Substring(
                0,
                $assemblyEntry.FullName.Length - ".dll".Length
            ) + ".xml"
            if (-not $entryNames.Contains($xmlEntryName)) {
                throw "Managed package $PackageId is missing XML documentation beside $($assemblyEntry.FullName)."
            }
        }

        Write-Host "Verified XML API documentation for $PackageId in $($assemblyEntries.Count) target(s)."
    }
    finally {
        $archive.Dispose()
    }
}

function Assert-AnalyzerPackage([string]$PackagePath, [string]$PackageId) {
    $archive = [IO.Compression.ZipFile]::OpenRead($PackagePath)
    try {
        $dlls = @($archive.Entries | Where-Object { $_.FullName -like '*.dll' })
        if ($dlls.Count -ne 1 -or $dlls[0].FullName -cne "analyzers/dotnet/cs/$PackageId.dll" -or
            $archive.Entries.FullName -match '^(lib|ref|runtimes)/') {
            throw "$PackageId must ship only its C# analyzer without runtime assets."
        }
        $reader = [IO.StreamReader]::new($archive.GetEntry("$PackageId.nuspec").Open())
        try { [xml]$spec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        if ($spec.package.metadata.developmentDependency -ne 'true' -or
            $spec.SelectSingleNode("//*[local-name()='dependency' or local-name()='frameworkReference']")) {
            throw "$PackageId must remain a development dependency with no runtime dependencies."
        }
    }
    finally { $archive.Dispose() }
}

function Assert-TransportPackage([string]$PackagePath, [string]$ProjectPath, [string]$Version) {
    # These projects use the same direct references on every declared target.
    # Check each packed group independently so a server dependency cannot leak into a client.
    [xml]$project = Get-Content -LiteralPath $ProjectPath -Raw
    $id = $project.SelectSingleNode('/Project/PropertyGroup/PackageId').InnerText
    $isServer = $id -like '*.AspNetCore'
    $targets = if ($isServer) { 'net10.0' } else { 'net481', 'net9.0' }
    $dependencies = @(
        foreach ($item in $project.SelectNodes('/Project/ItemGroup/PackageReference')) {
            "$($item.Include)=$($item.Version)"
        }
        foreach ($item in $project.SelectNodes('/Project/ItemGroup/ProjectReference')) {
            "$([IO.Path]::GetFileNameWithoutExtension($item.Include.Replace('\', '/')))=$Version"
        }
    )

    $archive = [IO.Compression.ZipFile]::OpenRead($PackagePath)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry("$id.nuspec").Open())
        try { [xml]$spec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $dlls = @($archive.Entries.FullName | Where-Object { $_ -like '*.dll' })
        $expectedDlls = @($targets | ForEach-Object { "lib/$_/$id.dll" })
        if (Compare-Object $expectedDlls $dlls -CaseSensitive) {
            throw "Unexpected assembly targets in $id. Expected: $($expectedDlls -join ', ')."
        }

        $groups = @($spec.SelectNodes("//*[local-name()='dependencies']/*[local-name()='group']"))
        if ($groups.Count -ne @($targets).Count) { throw "Unexpected dependency groups in $id." }
        foreach ($target in $targets) {
            $tfm = if ($target -eq 'net481') { '.NETFramework4.8.1' } else { $target }
            $group = @($groups | Where-Object { $_.targetFramework -eq $tfm })
            if ($group.Count -ne 1) { throw "Missing or duplicate dependency group for $id $target." }
            $actual = @($group[0].SelectNodes("*[local-name()='dependency']") |
                ForEach-Object { "$($_.id)=$($_.version)" })
            if (Compare-Object $dependencies $actual -CaseSensitive) {
                throw "Dependency mismatch for $id $target. Expected: $dependencies. Found: $actual."
            }
        }

        $references = @($spec.SelectNodes("//*[local-name()='frameworkReference']"))
        if ($isServer) {
            if ($references.Count -ne 1 -or $references[0].ParentNode.targetFramework -ne 'net10.0' -or
                $references[0].name -cne 'Microsoft.AspNetCore.App') {
                throw "$id must declare Microsoft.AspNetCore.App for net10.0."
            }
        }
        elseif ($references.Count) { throw "Unexpected framework reference in $id." }
    }
    finally { $archive.Dispose() }
}

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$solution = Join-Path $repoRoot "NekoLib.sln"
$hostProject = Join-Path $repoRoot "src\Watchdog\NekoLib.Watchdog.Host\NekoLib.Watchdog.Host.csproj"
$artifactsRoot = Join-Path $repoRoot "artifacts"
$localFeed = Join-Path $artifactsRoot "local-feed"
$sessionId = [Guid]::NewGuid().ToString("N")

$packageIds = @(
    "NekoLib.Core",
    "NekoLib.Data",
    "NekoLib.Inspection",
    "NekoLib.Devices",
    "NekoLib.Diagnostics",
    "NekoLib.Diagnostics.Windows",
    "NekoLib.Http",
    "NekoLib.Http.Contracts",
    "NekoLib.Http.AspNetCore",
    "NekoLib.Logging",
    "NekoLib.Mcp",
    "NekoLib.Mcp.AspNetCore",
    "NekoLib.Mcp.Generators",
    "NekoLib.Mvvm",
    "NekoLib.Navigation",
    "NekoLib.Navigation.WinForms",
    "NekoLib.Navigation.Wpf",
    "NekoLib.Navigation.WinForms.Design",
    "NekoLib.Navigation.Wpf.Design",
    "NekoLib.Navigation.Generators",
    "NekoLib.Pipes",
    "NekoLib.Telemetry",
    "NekoLib.Watchdog",
    "NekoLib.Watchdog.Host"
)
$analyzerIds = @("NekoLib.Navigation.Generators", "NekoLib.Mcp.Generators")
$managedPackageIds = @($packageIds | Where-Object {
    $_ -ne "NekoLib.Watchdog.Host" -and $_ -notin $analyzerIds
})

if ([string]::IsNullOrWhiteSpace($PackageVersion)) {
    throw "PackageVersion cannot be empty."
}

if ($PackageVersion.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0) {
    throw "PackageVersion contains characters that are not valid in an artifact path: $PackageVersion"
}

$packageOutput = Get-VerifiedChildPath `
    -ParentPath (Join-Path $artifactsRoot "packages") `
    -ChildPath "$PackageVersion\$sessionId"
$hostPayloadRoot = Get-VerifiedChildPath `
    -ParentPath (Join-Path $artifactsRoot "staging\watchdog-host") `
    -ChildPath $sessionId

$gitStatus = @(& git -C $repoRoot status --porcelain --untracked-files=all)
if ($LASTEXITCODE -ne 0) {
    throw "Unable to inspect the Git worktree before packing."
}

if (-not $AllowDirty -and $gitStatus.Count -gt 0) {
    throw @"
The Git worktree is not clean. Commit or stash the changes before publishing so
RepositoryCommit and Source Link identify the exact package sources.
Use -AllowDirty only for disposable validation packages.
"@
}

$repositoryCommit = (& git -C $repoRoot rev-parse HEAD | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repositoryCommit)) {
    throw "Unable to resolve the repository commit before packing."
}

$expectedArtifactNames = @(
    foreach ($packageId in $packageIds) {
        "$packageId.$PackageVersion.nupkg"
        if ($packageId -in $managedPackageIds) {
            "$packageId.$PackageVersion.snupkg"
        }
    }
)

New-Item -ItemType Directory -Force -Path $localFeed | Out-Null

$existingFeedArtifacts = @(
    foreach ($artifactName in $expectedArtifactNames) {
        $candidate = Join-Path $localFeed $artifactName
        if (Test-Path -LiteralPath $candidate) {
            $candidate
        }
    }
)

if ($existingFeedArtifacts.Count -gt 0) {
    throw @"
Version $PackageVersion already exists in the local feed:
$($existingFeedArtifacts -join [Environment]::NewLine)
NuGet package versions are immutable. Choose a new PackageVersion.
"@
}

New-Item -ItemType Directory -Force -Path $packageOutput | Out-Null
New-Item -ItemType Directory -Force -Path $hostPayloadRoot | Out-Null

$commonProperties = @(
    "-p:NekoLibPackageVersion=$PackageVersion",
    "-p:Version=$PackageVersion",
    "-p:PackageVersion=$PackageVersion",
    "-p:RepositoryCommit=$repositoryCommit"
)

Invoke-DotNet (@("build", $solution, "-c", $Configuration) + $commonProperties)

if (-not $SkipTests) {
    Invoke-DotNet (@(
        "test",
        $solution,
        "-c",
        $Configuration,
        "-m:1",
        "--no-build",
        "--no-restore"
    ) + $commonProperties)
}

Invoke-DotNet (@(
    "publish",
    $hostProject,
    "-c",
    $Configuration,
    "-f",
    "net481",
    "--no-restore",
    "-o",
    (Join-Path $hostPayloadRoot "net481")
) + $commonProperties)

foreach ($rid in @("win-x86", "win-x64")) {
    Invoke-DotNet (@(
        "publish",
        $hostProject,
        "-c",
        $Configuration,
        "-f",
        "net9.0-windows",
        "-r",
        $rid,
        "--self-contained",
        "false",
        "--no-restore",
        "-o",
        (Join-Path $hostPayloadRoot "net9.0-windows\$rid")
    ) + $commonProperties)
}

Invoke-DotNet (@(
    "pack",
    $solution,
    "-c",
    $Configuration,
    "--no-build",
    "--no-restore",
    "-p:NekoLibWatchdogHostPayloadRoot=$hostPayloadRoot",
    "-p:PackageOutputPath=$packageOutput"
) + $commonProperties)

$actualArtifactNames = @(
    Get-ChildItem -LiteralPath $packageOutput -File |
        Where-Object { $_.Extension -eq ".nupkg" -or $_.Extension -eq ".snupkg" } |
        Select-Object -ExpandProperty Name
)
$differences = Compare-Object -ReferenceObject $expectedArtifactNames -DifferenceObject $actualArtifactNames -CaseSensitive
if ($differences) {
    throw "Missing or unexpected package artifacts: $($differences.InputObject -join ', ')"
}

foreach ($packageId in $managedPackageIds) {
    Assert-ManagedPackageDocumentation `
        -PackagePath (Join-Path $packageOutput "$packageId.$PackageVersion.nupkg") `
        -PackageId $packageId
}

foreach ($id in $analyzerIds) {
    Assert-AnalyzerPackage -PackagePath (Join-Path $packageOutput "$id.$PackageVersion.nupkg") -PackageId $id
}
foreach ($id in $managedPackageIds | Where-Object { $_ -match '^NekoLib\.(Http|Mcp)(\.|$)' }) {
    $family = $id.Split('.')[1]
    Assert-TransportPackage -PackagePath (Join-Path $packageOutput "$id.$PackageVersion.nupkg") `
        -ProjectPath (Join-Path $repoRoot "src/$family/$id/$id.csproj") -Version $PackageVersion
}

if (-not $SkipPackageSmokeTests) {
    $smokeArguments = @{
        PackageVersion = $PackageVersion
        FeedPath = $packageOutput
        Configuration = $Configuration
    }
    if ($KeepIntermediateArtifacts) {
        $smokeArguments.KeepArtifacts = $true
    }

    & (Join-Path $PSScriptRoot "test-local-packages.ps1") @smokeArguments

    if ($LASTEXITCODE -ne 0) {
        throw "Package smoke tests exited with code $LASTEXITCODE."
    }
}

$finalRepositoryCommit = (& git -C $repoRoot rev-parse HEAD | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $finalRepositoryCommit -ne $repositoryCommit) {
    throw "The repository commit changed while packages were being produced. Run the pack again."
}

if (-not $AllowDirty) {
    $finalGitStatus = @(& git -C $repoRoot status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0 -or $finalGitStatus.Count -gt 0) {
        throw "The Git worktree changed while packages were being produced. Run the pack again."
    }
}

$publishPlan = @(
    foreach ($artifactName in $expectedArtifactNames) {
        [pscustomobject]@{
            Source = Join-Path $packageOutput $artifactName
            Destination = Join-Path $localFeed $artifactName
        }
    }
)

foreach ($publishItem in $publishPlan) {
    $destination = $publishItem.Destination
    if (Test-Path -LiteralPath $destination) {
        throw "Refusing to overwrite an existing local-feed artifact: $destination"
    }
}

$publishedDestinations = [System.Collections.Generic.List[string]]::new()
try {
    foreach ($publishItem in $publishPlan) {
        [System.IO.File]::Copy($publishItem.Source, $publishItem.Destination, $false)
        $publishedDestinations.Add($publishItem.Destination)
    }
}
catch {
    foreach ($publishedDestination in $publishedDestinations) {
        if (Test-Path -LiteralPath $publishedDestination) {
            Remove-Item -LiteralPath $publishedDestination -Force
        }
    }

    throw
}

if (-not $KeepIntermediateArtifacts) {
    foreach ($generatedDirectory in @($packageOutput, $hostPayloadRoot)) {
        if (Test-Path -LiteralPath $generatedDirectory) {
            Remove-Item -LiteralPath $generatedDirectory -Recurse -Force
        }
    }
}

Write-Host ""
Write-Host "Published $($packageIds.Count) packages to:"
Write-Host "  $localFeed"
Write-Host "Package version:"
Write-Host "  $PackageVersion"
