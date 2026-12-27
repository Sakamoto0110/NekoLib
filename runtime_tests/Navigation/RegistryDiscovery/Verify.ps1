[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [switch]$MeasureTimings
)
$ErrorActionPreference = 'Stop'
$feedRoot = (Resolve-Path -LiteralPath $Feed).Path
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$results = Join-Path $repoRoot "artifacts/qualification/$Version/registry-discovery"
New-Item -ItemType Directory -Path $results -Force | Out-Null

function Invoke-CheckedDotNet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $Arguments failed with $LASTEXITCODE" }
}

$analyzer = [IO.Compression.ZipFile]::OpenRead((Join-Path $feedRoot "NekoLib.Navigation.Generators.$Version.nupkg"))
try {
    $dlls = @($analyzer.Entries | Where-Object FullName -like '*.dll')
    if ($dlls.Count -ne 1 -or $dlls[0].FullName -ne 'analyzers/dotnet/cs/NekoLib.Navigation.Generators.dll') {
        throw 'Unexpected generator package layout.'
    }
}
finally { $analyzer.Dispose() }

$consumerOptions = @{}
if ($MeasureTimings) { $consumerOptions.ArgumentList = '--measure-timings' }

foreach ($stack in 'WinForms','Wpf') {
    $project = (Get-ChildItem "$PSScriptRoot/Consumers/$stack/*.csproj").FullName
    $parameters = @($project, '-c', $Configuration, "-p:CandidateVersion=$Version",
        "-p:RestoreSources=$feedRoot", '--nologo', '-v:q')
    if ($MeasureTimings) {
        $rebuild = Measure-Command { Invoke-CheckedDotNet (@('build') + $parameters + '-t:Rebuild') | Out-Host }
        $noChange = Measure-Command { Invoke-CheckedDotNet (@('build') + $parameters + '--no-restore') | Out-Host }
        Write-Host ([string]::Format([Globalization.CultureInfo]::InvariantCulture,
            "TIMING $stack rebuild_ms={0:F3} no_change_ms={1:F3}", $rebuild.TotalMilliseconds, $noChange.TotalMilliseconds))
    }
    else {
        Invoke-CheckedDotNet (@('build') + $parameters)
    }
    foreach ($target in 'net481','net9.0-windows') {
        $out = Join-Path $results "$stack-$target"
        Invoke-CheckedDotNet (@('publish') + $parameters + @('-f',$target,'--no-build','--no-restore','-o',$out))
        $files = @(Get-ChildItem -Path $out -File -Recurse)
        if ($files.Name -match '(^Microsoft.CodeAnalysis|Generators[.]dll|DesignTools|VisualStudioToolsManifest|[.]DesignTools[.])') {
            throw "Tooling in $stack $target published output."
        }
        $generated = @(Get-ChildItem "$PSScriptRoot/Consumers/$stack/obj/$Configuration/$target" -Recurse -Filter 'AppPages.g.cs')
        if ($generated.Count -ne 1) { throw 'Missing or duplicate catalog.' }
        Copy-Item -LiteralPath $generated[0].FullName -Destination "$results/$stack-$target.g.cs"
        $exe = Join-Path $out ([IO.Path]::GetFileNameWithoutExtension($project) + '.exe')
        $process = Start-Process -FilePath $exe @consumerOptions -WorkingDirectory $out -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput "$out/out.log" -RedirectStandardError "$out/err.log"
        try {
            if (!$process.WaitForExit(30000)) { $process.Kill(); throw "Smoke timeout for $exe" }
            $process.WaitForExit()
            $log = Get-Content -LiteralPath "$out/out.log" -Raw
            Write-Host $log
            if ($process.ExitCode -ne 0 -or !$log -or !$log.Contains('PASS reflection, generated and mixed parity') -or
                !$log.Contains('PlatformAdapter CLR')) {
                Get-Content -LiteralPath "$out/err.log"
                throw "Smoke failed for $stack $target"
            }
            if ($MeasureTimings -and ($log -notmatch '(?m)^TIMING Start ms=' -or
                [regex]::Matches($log, '(?m)^TIMING catalog registries=').Count -ne 2 -or
                [regex]::Matches($log, '(?m)^TIMING scan registries=').Count -ne 2)) {
                throw "Missing timing observations for $stack $target"
            }
        }
        finally { $process.Dispose() }
    }
}
Write-Host "Verified four package consumers for $Version"
