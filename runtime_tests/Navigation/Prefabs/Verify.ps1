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

foreach ($stack in 'WinForms','Wpf') {
    $project = (Get-ChildItem "$PSScriptRoot/Consumers/$stack/*.csproj").FullName
    $parameters = @($project, '-c', $Configuration, "-p:CandidateVersion=$Version",
        "-p:RestoreSources=$feedRoot", '-p:UseGeneratedCatalog=true', '--nologo', '-v:q')
    Invoke-CheckedDotNet (@('build') + $parameters)
    foreach ($target in 'net481','net9.0-windows') {
        $out = Join-Path $results "$stack-$target"
        Invoke-CheckedDotNet (@('publish') + $parameters + @('-f',$target,'--no-build','--no-restore','-o',$out))
        $files = @(Get-ChildItem -Path $out -File -Recurse)
        if ($files.Name -match '(^Microsoft.CodeAnalysis|Generators[.]dll|DesignTools|VisualStudioToolsManifest|[.]DesignTools[.])') {
            throw "Tooling in $stack $target published output."
        }
        if ($files.Name -notcontains "NekoLib.Navigation.$stack.Design.dll") { throw 'Missing control library.' }
        $catalog = @(Get-ChildItem "$PSScriptRoot/Consumers/$stack/obj/$Configuration/$target" -Recurse -Filter 'AppPages.g.cs')
        if ($catalog.Count -ne 1) { throw 'Missing or duplicate generated source.' }
        $calls = @(Select-String -LiteralPath $catalog[0].FullName -SimpleMatch 'pages.Register<' |
            ForEach-Object { $_.Line.Trim() })
        if ($calls.Count -ne 2 -or $calls[0] -cne 'pages.Register<global::Pilot.OrdersPage>();' -or
            $calls[1] -cne 'pages.Register<global::Pilot.StoreMask>();') { throw 'Unexpected prefab catalog.' }
        Copy-Item -LiteralPath $catalog[0].FullName -Destination "$results/$stack-$target.g.cs"
        $exe = Join-Path $out ([IO.Path]::GetFileNameWithoutExtension($project) + '.exe')
        foreach ($mode in 'catalog','mixed') {
            $flags = @('--smoke')
            if ($mode -eq 'mixed') { $flags += '--mixed' }
            $stdout = "$out/$mode.stdout.log"
            $stderr = "$out/$mode.stderr.log"
            $process = Start-Process -FilePath $exe -ArgumentList $flags -WorkingDirectory $out -WindowStyle Hidden -PassThru `
                -RedirectStandardOutput $stdout -RedirectStandardError $stderr
            try {
                if (!$process.WaitForExit(30000)) { $process.Kill(); throw "Smoke timeout for $exe ($mode)" }
                $process.WaitForExit()
                $log = Get-Content -LiteralPath $stdout -Raw
                Write-Host $log
                if ($process.ExitCode -ne 0 -or !$log -or !$log.Contains('PASS fixed hosts') -or
                    !$log.Contains('PASS Roslyn discovery') -or !$log.Contains('PlatformAdapter CLR') -or
                    ($mode -eq 'mixed' -and !$log.Contains('PASS reflection union'))) {
                    Get-Content -LiteralPath $stderr
                    throw "Smoke failed for $stack $target ($mode)."
                }
            }
            finally { $process.Dispose() }
        }
    }
}
Write-Host "Verified four package consumers for $Version with catalog-only and mixed discovery."
