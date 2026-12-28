#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaselineFeed,
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../../..").Path
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
$BaselineFeed = (Resolve-Path -LiteralPath $BaselineFeed).Path
$Feed = (Resolve-Path -LiteralPath $Feed).Path
$run = Join-Path $root "artifacts/mcp-upgrade/$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))"
$null = New-Item -ItemType Directory -Path $run
Write-Host "Evidence in $run"
$packageRoot = Join-Path $run 'packages'

function Invoke-UpgradeConsumer([string]$Folder, [string]$Name, [string]$Mode) {
    $log = Join-Path $run "$Name-$Mode"
    $child = Start-Process -FilePath "$Folder/$Name.exe" -WindowStyle Hidden -WorkingDirectory $Folder -PassThru `
        -RedirectStandardOutput "$log.out.log" -RedirectStandardError "$log.err.log"
    try {
        if (!$child.WaitForExit(30000)) { $child.Kill($true); throw "Timeout $log" }
        $child.WaitForExit()
        if ($child.ExitCode -or !(Select-String -LiteralPath "$log.out.log" -Pattern '^PASS ' -Quiet) -or
            (Get-Item -LiteralPath "$log.err.log").Length) { throw "Consumer failed. See $log.*.log" }
    } finally { $child.Dispose() }
    Write-Host "PASS $Name $Mode"
}

function Publish-Consumer([string]$Name, [string]$Source, [string]$Release, [string]$Folder) {
    $project = "$run/$Name/$Name.csproj"
    $log = "$run/$Name-$Release.log"
    # Intentionally reuse the project, obj, bin and publish directory. Only the package version changes.
    & dotnet publish $project -c Release -f net481 --nologo -v:minimal -o $Folder `
        "-p:CandidateVersion=$Release" "-p:RestorePackagesPath=$packageRoot" "-p:RestoreSources=$Source" `
        "-p:RestoreFallbackFolders=$cache" -p:NuGetAudit=false *> $log
    if ($LASTEXITCODE) { throw "Publish failed. See $log" }
    $package = "$Source/NekoLib.Mcp.$Release.nupkg"
    if ($Release -eq '3.0.0' -and (Get-FileHash $package).Hash -ne
        'EB172B28354C16737EE8D85CE0193A16FBECCCD6CFBD33686D8171DF5736E3F6') { throw 'Unexpected 3.0.0 baseline' }
    $restored = "$packageRoot/nekolib.mcp/$Release"
    if ((Get-FileHash $package).Hash -ne (Get-FileHash "$restored/nekolib.mcp.$Release.nupkg").Hash -or
        (Get-FileHash "$Folder/NekoLib.Mcp.dll").Hash -ne (Get-FileHash "$restored/lib/net481/NekoLib.Mcp.dll").Hash) {
        throw "Wrong MCP payload for $Release"
    }
    Assert-Redirects $Folder $Name
}

function Assert-Redirects([string]$Folder, [string]$Name) {
    $config = [xml](Get-Content -LiteralPath "$Folder/$Name.exe.config" -Raw)
    if ($config.configuration.appSettings.add.value -ne 'preserve-me') { throw 'Application setting lost' }
    foreach ($id in 'Microsoft.Bcl.AsyncInterfaces', 'System.Text.Json', 'System.Text.Encodings.Web') {
        $identity = [Reflection.AssemblyName]::GetAssemblyName("$Folder/$id.dll")
        $policy = @($config.configuration.runtime.assemblyBinding.dependentAssembly |
            Where-Object { $_.assemblyIdentity.name -eq $id })
        if ($policy.Count -ne 1 -or $policy.bindingRedirect.newVersion -ne $identity.Version.ToString() -or
            $policy.bindingRedirect.oldVersion -ne "0.0.0.0-$($identity.Version)") {
            throw "Unexpected binding redirect for $id in $Folder"
        }
    }
}

foreach ($name in 'PackageSmoke', 'DiscoveryPackageSmoke') {
    $project = "$run/$name"
    $publish = "$project/published"
    $null = New-Item -ItemType Directory -Path $project
    foreach ($file in "$name.csproj", 'Program.cs') {
        $lines = git -C $root show "v3.0.0:runtime_tests/Mcp/$name/$file"
        if ($LASTEXITCODE) { throw "Fetch the v3.0.0 tag to access the original $name fixture." }
        # Test the SDK defaults. Neither the application nor the package should need a custom target.
        [IO.File]::WriteAllLines("$project/$file", [string[]]($lines -notmatch '<AutoGenerateBindingRedirects>'))
    }
    $appConfig = "$project/App.config"
    '<configuration><appSettings><add key="custom" value="preserve-me"/></appSettings></configuration>' |
        Set-Content -LiteralPath $appConfig
    $sourceHash = (Get-FileHash $appConfig).Hash
    Publish-Consumer $name $BaselineFeed '3.0.0' $publish
    Invoke-UpgradeConsumer $publish $name 'baseline'
    Copy-Item -LiteralPath $publish -Destination "$project/original" -Recurse
    Publish-Consumer $name $Feed $Version $publish
    if ((Get-FileHash $appConfig).Hash -ne $sourceHash) { throw 'Source config changed' }
    Invoke-UpgradeConsumer $publish $name 'incremental'
}

# Build a local kit from the observed net481 delta. Refuse drift in the expected migration.
$kit = Join-Path $run 'net481-upgrade'
$null = New-Item -ItemType Directory -Path "$kit/payload"
$original = "$run/PackageSmoke/original"
$published = "$run/PackageSmoke/published"
$changes = @{}
foreach ($assembly in Get-ChildItem -LiteralPath $published -File -Filter '*.dll') {
    $previous = (Get-FileHash -LiteralPath "$original/$($assembly.Name)").Hash
    $updated = (Get-FileHash -LiteralPath $assembly.FullName).Hash
    if ($previous -eq $updated) { continue }
    $changes[$assembly.BaseName] = @{ original = $previous; updated = $updated }
    Copy-Item -LiteralPath $assembly.FullName -Destination "$kit/payload"
}
$redirects = @('Microsoft.Bcl.AsyncInterfaces', 'System.Text.Json', 'System.Text.Encodings.Web')
if (Compare-Object ($redirects + 'NekoLib.Mcp' + 'System.IO.Pipelines') @($changes.Keys)) {
    throw 'Review unexpected dependency changes before creating the net481 upgrade kit.'
}
@{ version = $Version; files = $changes; redirects = $redirects } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$kit/upgrade.json"
Copy-Item -LiteralPath "$PSScriptRoot/Stage-McpUpgrade.ps1" -Destination $kit

foreach ($name in 'PackageSmoke', 'DiscoveryPackageSmoke') {
    $folder = "$run/$name/original"
    $binary = "$folder/$name.exe"
    $before = (Get-FileHash -LiteralPath "$binary.config").Hash
    $staged = & "$kit/Stage-McpUpgrade.ps1" -Application $binary
    if ((Get-FileHash -LiteralPath $binary).Hash -ne (Get-FileHash -LiteralPath "$staged/$name.exe").Hash -or
        (Get-FileHash -LiteralPath "$binary.config").Hash -ne $before) { throw 'Original application changed' }
    foreach ($id in $changes.Keys) {
        if ((Get-FileHash -LiteralPath "$folder/$id.dll").Hash -ne $changes[$id].original) { throw 'Source DLL changed' }
    }
    Assert-Redirects $staged $name
    Invoke-UpgradeConsumer $staged $name 'without-recompilation'
    try {
        & "$kit/Stage-McpUpgrade.ps1" -Application $binary
        throw 'Existing destination accepted'
    } catch { if ($_.Exception.Message -notlike 'Destination already exists:*') { throw } }
}

# Unsupported inputs must leave no output, even when only one file is wrong.
function Assert-Refused([string]$Reason) {
    try {
        & "$kit/Stage-McpUpgrade.ps1" -Application "$run/invalid/PackageSmoke.exe"
        throw "Accepted $Reason"
    } catch { if ($_.Exception.Message -notlike $Reason) { throw } }
    if (Test-Path -LiteralPath "$run/invalid-mcp-updated") { throw 'Unexpected partial upgrade' }
    Write-Host "PASS refused $Reason"
}
Copy-Item -LiteralPath $original -Destination "$run/invalid" -Recurse
$policyPath = "$run/invalid/PackageSmoke.exe.config"
$policy = Get-Content -LiteralPath $policyPath -Raw
$policy.Replace('oldVersion="0.0.0.0-', 'oldVersion="1.0.0.0-') | Set-Content -LiteralPath $policyPath
Assert-Refused 'Custom or missing binding policy*'
$policy | Set-Content -LiteralPath $policyPath
Copy-Item -LiteralPath "$published/System.Text.Json.dll" -Destination "$run/invalid" -Force
Assert-Refused 'Unexpected System.Text.Json assembly*'
Write-Host "PASS incremental NuGet updates, original executables, custom settings and destination protection."
Write-Host "Local upgrade kit in $kit"
