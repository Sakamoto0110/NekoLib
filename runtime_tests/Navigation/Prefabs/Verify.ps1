#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$feedRoot = (Resolve-Path -LiteralPath $Feed).Path
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$results = Join-Path $repoRoot "artifacts/qualification/$Version/prefabs"
New-Item -ItemType Directory -Path $results -Force | Out-Null

function Invoke-CheckedDotNet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $Arguments failed with $LASTEXITCODE" }
}
$archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $feedRoot "NekoLib.Navigation.Wpf.Design.$Version.nupkg"))
try {
    $entry = $archive.GetEntry('tools/VisualStudioToolsManifest.xml')
    if (!$entry) { throw 'WPF Toolbox manifest missing from the package.' }
    $stream = $entry.Open()
    try {
        $manifest = [xml]::new()
        $manifest.Load($stream)
        $items = $manifest.FileList.File.ToolboxItems
        $expected = @('NekoLib.Navigation.Wpf.Design.LoadingMask','NekoLib.Navigation.Wpf.Design.NavigationPanel')
        if ($manifest.FileList.File.Reference -cne 'NekoLib.Navigation.Wpf.Design.dll' -or
            $items.UIFramework -cne 'WPF' -or !$items.VSCategory -or
            (Compare-Object $expected $items.Item.Type -CaseSensitive)) {
            throw 'Unexpected WPF Toolbox control list.'
        }
        Write-Host 'Verified WPF Toolbox manifest and both control names.'
    }
    finally { $stream.Dispose() }
}
finally { $archive.Dispose() }

$discoveryEvidence = @{
    reflection = 'PASS reflection-only discovery'
    catalog = 'PASS Roslyn discovery'
    mixed = @('PASS Roslyn discovery', 'PASS reflection union')
    external = 'PASS external registry with generated catalog'
}

function Invoke-PrefabSmoke([string]$Exe, [string]$Output, [string]$Mode) {
    $flags = @('--smoke')
    if ($Mode -eq 'mixed') { $flags += '--mixed' }
    if ($Mode -eq 'external') { $flags += '--external-registry' }
    $stdout = Join-Path $Output "$Mode.stdout.log"
    $stderr = Join-Path $Output "$Mode.stderr.log"
    $process = Start-Process -FilePath $Exe -ArgumentList $flags -WorkingDirectory $Output -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    try {
        if (!$process.WaitForExit(30000)) { $process.Kill(); throw "Smoke timeout for $Exe ($Mode)." }
        $process.WaitForExit()
        [string]$log = Get-Content -LiteralPath $stdout -Raw
        Write-Host $log
        $expected = @('PASS effective host registry', 'PASS fixed hosts', 'PlatformAdapter CLR') + $discoveryEvidence[$Mode]
        if ($process.ExitCode -ne 0 -or ($expected | Where-Object { !$log.Contains($_) })) {
            Get-Content -LiteralPath $stderr
            throw "Smoke failed for $Exe ($Mode)."
        }
    }
    finally { $process.Dispose() }
}

foreach ($stack in 'WinForms','Wpf') {
    $project = Get-ChildItem -LiteralPath "$PSScriptRoot/Consumers/$stack" -Filter '*.csproj' -File
    foreach ($buildMode in 'reflection','generated') {
        $useCatalog = $buildMode -eq 'generated'
        $catalogEnabled = $useCatalog.ToString().ToLowerInvariant()
        $parameters = @($project.FullName, '-c', $Configuration, "-p:CandidateVersion=$Version",
            "-p:RestoreSources=$feedRoot", "-p:UseGeneratedCatalog=$catalogEnabled", '--nologo', '-v:q')
        Invoke-CheckedDotNet (@('build') + $parameters)
        $assets = Get-Content -LiteralPath "$($project.DirectoryName)/obj/project.assets.json" -Raw |
            ConvertFrom-Json -AsHashtable
        if ($assets.libraries.ContainsKey("NekoLib.Navigation.Generators/$Version") -ne $useCatalog) {
            throw "Unexpected analyzer dependency in $stack ($buildMode)."
        }

        foreach ($target in 'net481','net9.0-windows') {
            $out = Join-Path $results "$stack-$target-$buildMode"
            Invoke-CheckedDotNet (@('publish') + $parameters + @('-f',$target,'--no-build','--no-restore','-o',$out))
            $files = @(Get-ChildItem -LiteralPath $out -File -Recurse)
            if ($files.Name -match '(^Microsoft.CodeAnalysis|Generators[.]dll|DesignTools|VisualStudioToolsManifest|[.]DesignTools[.])') {
                throw "Tooling in $stack $target ($buildMode) published output."
            }
            if ($files.Name -notcontains "NekoLib.Navigation.$stack.Design.dll") { throw 'Missing control library.' }

            if ($useCatalog) {
                $catalog = @(Get-ChildItem -LiteralPath "$($project.DirectoryName)/obj/$Configuration/$target" -Recurse -Filter 'AppPages.g.cs')
                if ($catalog.Count -ne 1) { throw 'Missing or duplicate generated source.' }
                $calls = @(Select-String -LiteralPath $catalog[0].FullName -SimpleMatch 'pages.Register<' |
                    ForEach-Object { $_.Line.Trim() })
                if ($calls.Count -ne 2 -or $calls[0] -cne 'pages.Register<global::Pilot.OrdersPage>();' -or
                    $calls[1] -cne 'pages.Register<global::Pilot.StoreMask>();') { throw 'Unexpected prefab catalog.' }
                Copy-Item -LiteralPath $catalog[0].FullName -Destination "$results/$stack-$target.g.cs"
            }

            $exe = Join-Path $out "$($project.BaseName).exe"
            $modes = if ($useCatalog) { 'catalog','mixed','external' } else { 'reflection' }
            foreach ($mode in $modes) {
                Invoke-PrefabSmoke $exe $out $mode
            }
        }
    }
}
Write-Host "Verified both adapters and targets for $Version with reflection, catalog, mixed and external registry discovery."
