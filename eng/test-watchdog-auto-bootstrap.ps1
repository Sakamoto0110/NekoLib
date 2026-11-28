[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageVersion,
    [Parameter(Mandatory)][string]$SessionRoot,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$UiScenariosOnly,
    [switch]$Resume
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$root = [IO.Path]::GetFullPath((Join-Path $SessionRoot 'auto-bootstrap'))
$consumers = Join-Path $repo 'tests/NekoLib.PackageConsumers'
$results = [Collections.Generic.List[object]]::new()
New-Item -ItemType Directory -Force -Path $root | Out-Null
if ($Resume -and (Test-Path (Join-Path $root results.json))) {
    $retained = @(Get-Content (Join-Path $root results.json) -Raw | ConvertFrom-Json)
    if (@($retained | Where-Object result -ne 'passed').Count) { throw 'Only passed automatic scenarios may be resumed.' }
    foreach ($item in $retained) {
        if ($item.mode -eq 'ui-modal' -and -not (Test-Path (Join-Path $item.evidence 'ui-modal-tick.hwnd'))) { continue }
        $results.Add($item)
    }
}

function Test-Passed([string]$Exe, [string]$Hosting, [string]$Mode) {
    return @($results | Where-Object { $_.executable -eq $Exe -and $_.hosting -eq $Hosting -and $_.mode -eq $Mode -and $_.result -eq 'passed' }).Count -gt 0
}

function Invoke-Build([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE) { throw "dotnet failed: $($Arguments -join ' ')" }
}
function Invoke-BuildFailure([string[]]$Arguments, [string]$Diagnostic) {
    $text = & dotnet @Arguments 2>&1 | Out-String
    $code = $LASTEXITCODE
    Write-Host $text
    if ($code -eq 0 -or $text -notmatch [regex]::Escape($Diagnostic)) { throw "Expected a build failure naming $Diagnostic." }
}
function Wait-File([string]$Path) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $Path)) {
        if ($watch.Elapsed.TotalSeconds -gt 30) { throw "Timed out waiting for $Path" }
        Start-Sleep -Milliseconds 50
    }
    Start-Sleep -Milliseconds 50
}
function Invoke-Control([string]$Exe, [string]$Command) {
    $value = & $Exe --control $Command 2>&1 | Out-String
    if ($LASTEXITCODE) { throw "Control invocation failed: $value" }
    return $value.Trim()
}
function Wait-ModalHandoff([string]$Exe, [string]$Directory, [int]$InitialPid, $Process, $Clock, [int]$BudgetMs) {
    $windowsPath = Join-Path $Directory 'ui-modal.windows'
    $closedPath = Join-Path $Directory 'ui-action.completed'
    $livePath = Join-Path $Directory 'ui-live-status.json'
    $phase = 'open dialog'
    $last = 'no sample'
    $handles = $null
    $liveObserved = $false
    while ($Clock.ElapsedMilliseconds -lt $BudgetMs) {
        if ($Process.HasExited) { throw "Application exited during modal qualification ($phase, $last). See stderr.txt." }
        if (!$handles -and (Test-Path -LiteralPath $windowsPath)) {
            $handles = @(Get-Content -LiteralPath $windowsPath)
            if ($handles.Count -ne 2 -or $handles[0] -notmatch '^[1-9A-F][0-9A-F]*$' -or
                $handles[1] -notmatch '^[1-9A-F][0-9A-F]*$' -or $handles[0] -eq $handles[1]) { throw 'Invalid main/modal HWND evidence.' }
            $mainHwnd, $modalHwnd = $handles
        }
        $closed = Test-Path -LiteralPath $closedPath
        if ($closed -and !$liveObserved) { throw 'Missing responsive observation while the dialog was open.' }
        if ($handles -and (!$liveObserved -or $closed)) {
            $raw = Invoke-Control $Exe 'status'
            $sample = $raw | ConvertFrom-Json
            $ui = $sample.uiResponsiveness
            $last = "state=$($ui.state) HWND=$($ui.windowHandle) PID=$($ui.pid)"
            Add-Content -LiteralPath (Join-Path $Directory 'ui-modal-samples.log') -Value "$($Clock.ElapsedMilliseconds) ms | $phase | $last"
            if ($Clock.ElapsedMilliseconds -ge $BudgetMs) { break }
            if ($sample.childPid -ne $InitialPid -or $sample.restartCount -ne 0 -or !$ui.enabled) {
                throw "Unexpected supervision during modal qualification ($last, restarts=$($sample.restartCount))."
            }
            if ($ui.pid -eq $InitialPid -and $ui.state -eq 'responsive') {
                if (!$closed -and $ui.windowHandle -in $handles -and !(Test-Path -LiteralPath $closedPath)) {
                    # The probe may retain the owner. The dialog's own timer must also acknowledge this live read.
                    [IO.File]::WriteAllText($livePath, $raw)
                    $liveObserved = $true
                    $phase = "main HWND $mainHwnd after dialog dismissal"
                }
                elseif ($closed -and $ui.windowHandle -eq $mainHwnd) {
                    $tick = Get-Content (Join-Path $Directory 'ui-modal-tick.hwnd') -Raw
                    if ($tick -ne $modalHwnd) { throw 'The expected open dialog did not dispatch its timer.' }
                    [IO.File]::WriteAllText((Join-Path $Directory 'ui-final-status.json'), $raw)
                    return
                }
            }
        }
        Start-Sleep -Milliseconds 50
    }
    throw "Timed out waiting for $phase ($last)."
}
function Get-Owned([string]$Exe, [string]$HostPath) {
    return @(Get-CimInstance Win32_Process -Filter "Name='WatchdogAutoForms.exe' OR Name='WatchdogAutoWpf.exe' OR Name='NekoLib.Watchdog.Host.exe'" | Where-Object {
        $_.ExecutablePath -eq $Exe -or $_.ExecutablePath -eq $HostPath
    })
}
function Invoke-Case([string]$Exe, [string]$Hosting, [string]$Mode) {
    if (Test-Passed $Exe $Hosting $Mode) { Write-Host "SKIP previously passed automatic bootstrap $Hosting $Exe $Mode"; return }
    # Mode/framework/hosting identities are retained in results.json. A compact
    # directory keeps Framework evidence writes below its legacy MAX_PATH limit.
    $directory = Join-Path $root ('runs/' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $hostPath = Join-Path (Split-Path $Exe -Parent) 'NekoLib.Watchdog.Host/NekoLib.Watchdog.Host.exe'
    $process = $null
    try {
        if ($Mode -eq 'invalid') {
            $sentinel = Join-Path $directory 'unowned.json'
            [IO.File]::WriteAllText($sentinel, 'must not be consumed')
            $process = Start-Process -FilePath $Exe -ArgumentList @('--nekolib-watchdog-supervisor', ('"' + $sentinel + '"')) -WorkingDirectory $directory -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $directory stderr.txt) -RedirectStandardOutput (Join-Path $directory stdout.txt)
            if (-not $process.WaitForExit(15000) -or $process.ExitCode -ne 1) { throw 'Invalid supervisor invocation must fail before application entry.' }
            if ([IO.File]::ReadAllText($sentinel) -ne 'must not be consumed') { throw 'Supervisor touched an unowned configuration file.' }
            if ((Get-Content (Join-Path $directory stderr.txt) -Raw) -notmatch 'Headless Watchdog supervisor failed') { throw 'Missing invalid-supervisor diagnostic.' }
        }
        else {
            $arguments = @($Mode, $directory, 'arg with spaces', 'embedded "quote"', 'backslash\', '', '猫')
            # Quote trailing backslashes according to Windows argv parsing.
            $quoted = @($arguments | ForEach-Object {
                $escaped = [regex]::Replace($_, '(\\*)"', '$1$1\"')
                $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
                '"' + $escaped + '"'
            })
            $process = Start-Process -FilePath $Exe -ArgumentList $quoted -WorkingDirectory $directory -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $directory stderr.txt) -RedirectStandardOutput (Join-Path $directory stdout.txt)
            Wait-File (Join-Path $directory initial.ready)
            $initialPid = [int](Get-Content (Join-Path $directory initial.ready) -Raw)
            if ((Get-Content (Join-Path $directory initial.windows) -Raw).Trim() -ne '1') { throw 'Initial native window count differs from one.' }
            $expectedArgs = @($arguments | ForEach-Object { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($_)) })
            $actualArgs = @(Get-Content (Join-Path $directory initial.args))
            if (($expectedArgs -join '|') -cne ($actualArgs -join '|')) { throw 'Initial entry arguments were changed.' }
            if ($Hosting -eq 'SameExecutable' -and $Mode -in @('kill', 'restart', 'restart-soft', 'stop', 'ui-hang', 'ui-hang-long')) {
                $supervisors = @(Get-Owned $Exe $hostPath | Where-Object { $_.ProcessId -ne $initialPid -and $_.CommandLine -like '*--nekolib-watchdog-supervisor*' })
                if ($supervisors.Count -ne 1 -or $supervisors[0].ExecutablePath -ne $Exe) { throw 'Expected exactly one supervisor using the application executable.' }
                $supervisor = [Diagnostics.Process]::GetProcessById($supervisors[0].ProcessId)
                try { if ($supervisor.MainWindowHandle -ne [IntPtr]::Zero) { throw 'Same-executable supervisor opened a main window.' } }
                finally { $supervisor.Dispose() }
                $supervisors[0].ProcessId | Set-Content (Join-Path $directory supervisor.pid)
                $supervisors[0].ExecutablePath | Set-Content (Join-Path $directory supervisor.executable)
            }
            if ($Mode -eq 'kill') { Stop-Process -Id $initialPid -Force }
            if ($Mode -in @('restart', 'restart-soft') -and (Invoke-Control $Exe 'restart') -ne 'True') { throw 'Restart was rejected.' }
            if ($Mode -eq 'stop' -and (Invoke-Control $Exe 'stop') -ne 'True') { throw 'Stop was rejected.' }
            $exitBudgetMs = 15000
            if ($Mode -eq 'ui-modal') {
                $clock = [Diagnostics.Stopwatch]::StartNew()
                Wait-ModalHandoff $Exe $directory $initialPid $process $clock $exitBudgetMs
                $exitBudgetMs = [int][Math]::Max(0L, $exitBudgetMs - $clock.ElapsedMilliseconds)
            }
            elseif ($Mode -like 'ui-*') {
                if ($Mode -eq 'ui-paused') { Wait-File (Join-Path $directory ui-paused.ready) }
                $status = Invoke-Control $Exe 'status'
                $status | Set-Content (Join-Path $directory ui-live-status.json) -Encoding utf8
                $live = $status | ConvertFrom-Json
                if ($Mode -notin @('ui-hang', 'ui-hang-long') -and $live.childPid -ne $initialPid) { throw 'The control pipe did not observe the live initial target during the UI scenario.' }
                if ($Mode -eq 'ui-paused' -and $live.state -ne 'paused') { throw 'Pause did not suppress UI recovery.' }
                if ($Mode -eq 'ui-detection-disabled' -and $live.uiResponsiveness.enabled) { throw 'UI detection opt-out was not transferred.' }
            }
            if ($Mode -in @('crash', 'kill', 'restart', 'restart-soft', 'ui-hang', 'ui-hang-long')) {
                Wait-File (Join-Path $directory replacement.ready)
                $replacementPid = [int](Get-Content (Join-Path $directory replacement.ready) -Raw)
                if ($initialPid -eq $replacementPid) { throw 'Recovery did not replace the process.' }
                if ((Get-Content (Join-Path $directory replacement.windows) -Raw).Trim() -ne '1') { throw 'Replacement native window count differs from one.' }
                if (($expectedArgs -join '|') -cne (@(Get-Content (Join-Path $directory replacement.args)) -join '|')) { throw 'Restart arguments were changed.' }
                Wait-File (Join-Path $directory replacement.done)
            }
            if (-not $process.WaitForExit($exitBudgetMs)) { throw 'Initial application did not complete its scenario.' }
            if ($Mode -eq 'crash' -and $process.ExitCode -ne 71) { throw 'Fatal qualification exit code was not preserved.' }
            if ($Mode -in @('shutdown', 'shutdown-disabled') -and $process.ExitCode -ne 23) { throw 'Global disable-and-exit did not preserve its requested exit code.' }
            if ($Mode -in @('toggle', 'crash') -and (-not (Test-Path (Join-Path $directory reenabled-alive.txt)) -or -not (Test-Path (Join-Path $directory watchdog-reenabled.log)))) { throw 'Global disable/reconfigure/enable did not preserve the application or start a new configured supervisor.' }
            if ($Mode -eq 'disable-after' -and -not (Test-Path (Join-Path $directory disabled-alive.txt))) { throw 'Active cancellation did not leave the application alive.' }
            if ($Mode -eq 'warning' -and -not (Test-Path (Join-Path $directory warnings.txt))) { throw 'Missing fail-open activation warning.' }
            if ($Mode -notin @('defaults', 'disable-before', 'shutdown-disabled', 'warning') -and -not (Test-Path (Join-Path $directory watchdog.log))) { throw 'Optional runtime configuration was not transferred.' }
            if ($Mode -eq 'restart' -and (Get-Content (Join-Path $directory watchdog.log) -Raw) -notmatch 'attached_tree_preserving_supervisor') { throw 'Forced same-executable/sidecar attached restart was not observed.' }
            if ($Mode -like 'ui-*') {
                $final = Get-Content (Join-Path $directory ui-final-status.json) -Raw | ConvertFrom-Json
                $hang = $Mode -in @('ui-hang', 'ui-hang-long')
                if ($final.restartCount -ne $(if ($hang) {1} else {0})) { throw 'Unexpected UI recovery count.' }
                if ($hang -and ($final.restartReason -ne 'ui_hang' -or $final.uiResponsiveness.state -ne 'responsive')) { throw 'Hang recovery did not restore a responsive UI with the correct reason.' }
                if (-not $hang -and $Mode -ne 'ui-detection-disabled' -and $final.uiResponsiveness.state -ne 'responsive') { throw 'A negative UI scenario did not exercise a responsive native window.' }
                if (-not $hang -and -not (Test-Path (Join-Path $directory ui-action.completed))) { throw 'A negative UI scenario did not continue on its original UI thread.' }
                $runtimeLog = Get-Content (Join-Path $directory watchdog.log) -Raw
                if (($runtimeLog -match '\[ui_hang\]') -ne $hang) { throw 'Unexpected/missing UI-hang recovery diagnostic.' }
                if ($hang -and $runtimeLog -notmatch 'attached_tree_preserving_supervisor') { throw 'Hung initial target termination did not preserve its supervisor.' }
            }
        }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        do {
            $owned = @(Get-Owned $Exe $hostPath)
            if ($owned.Count -eq 0) { break }
            Start-Sleep -Milliseconds 100
        } while ($watch.Elapsed.TotalSeconds -lt 15)
        if ($owned.Count) { throw 'Application or supervisor survived normal-return cleanup.' }
        if ((Invoke-Control $Exe 'status') -notlike 'error=*') { throw 'Supervisor endpoint survived cleanup.' }
        $results.Add([pscustomobject]@{ executable=$Exe; hosting=$Hosting; mode=$Mode; result='passed'; evidence=$directory })
        Write-Host "PASS automatic bootstrap $Hosting $Exe $Mode"
    }
    finally {
        # Only processes with this exact qualification output path are owned here.
        $owned = @(Get-Owned $Exe $hostPath)
        foreach ($item in @($owned | Sort-Object @{Expression={ if ($_.Name -eq 'NekoLib.Watchdog.Host.exe' -or $_.CommandLine -like '*--nekolib-watchdog-supervisor*') {0} else {1} }})) {
            Stop-Process -Id $item.ProcessId -Force -ErrorAction SilentlyContinue
        }
        if ($process) { $process.Dispose() }
        $results | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $root results.json) -Encoding utf8
    }
}

foreach ($projectName in @('WatchdogAutoForms', 'WatchdogAutoWpf')) {
    $project = Join-Path $consumers "$projectName/$projectName.csproj"
    foreach ($hosting in @('SameExecutable', 'Sidecar')) {
        $output = Join-Path $root "bin/$projectName/$hosting/"
        $intermediate = Join-Path $root "obj/$projectName/$hosting/"
        $properties = @("-p:NekoLibPackageVersion=$PackageVersion", "-p:NekoLibWatchdogHostingMode=$hosting", "-p:BaseOutputPath=$output", "-p:BaseIntermediateOutputPath=$intermediate")
        Invoke-Build (@('restore', $project, '--configfile', (Join-Path $consumers NuGet.Config), '--force-evaluate', '--no-http-cache') + $properties)
        Invoke-Build (@('build', $project, '-c', $Configuration, '--no-restore') + $properties)
        foreach ($tfm in @('net481', 'net9.0-windows')) {
            $exe = Join-Path $output "$Configuration/$tfm/$projectName.exe"
            $hostDirectory = Join-Path (Split-Path $exe -Parent) 'NekoLib.Watchdog.Host'
            if ($hosting -eq 'SameExecutable' -and (Test-Path $hostDirectory)) { throw 'Same-executable mode deployed a separate Host payload.' }
            if ($hosting -eq 'Sidecar' -and -not (Test-Path $hostDirectory)) { throw 'Explicit sidecar payload is missing.' }
            $modes = if ($hosting -eq 'SameExecutable') { @('defaults', 'normal', 'disable-before', 'disable-after', 'enable-before', 'toggle', 'shutdown', 'shutdown-disabled', 'warning', 'crash', 'kill', 'restart', 'restart-soft', 'stop', 'invalid') } else { @('normal', 'disable-after', 'toggle', 'shutdown', 'shutdown-disabled', 'crash') }
            if ($UiScenariosOnly) { $modes = @() }
            $modes += @('ui-hang', 'ui-hang-long', 'ui-stall', 'ui-grace', 'ui-modal', 'ui-paused', 'ui-detection-disabled')
            foreach ($mode in $modes) { Invoke-Case $exe $hosting $mode }
        }
    }
    if ($UiScenariosOnly) { continue }
    $disabledOutput = Join-Path $root "bin/$projectName/Disabled/"
    $disabledIntermediate = Join-Path $root "obj/$projectName/Disabled/"
    $disabledProperties = @("-p:NekoLibPackageVersion=$PackageVersion", '-p:NekoLibWatchdogAutoBootstrap=false', "-p:BaseOutputPath=$disabledOutput", "-p:BaseIntermediateOutputPath=$disabledIntermediate")
    Invoke-Build (@('restore', $project, '--configfile', (Join-Path $consumers NuGet.Config), '--force-evaluate', '--no-http-cache') + $disabledProperties)
    Invoke-Build (@('build', $project, '-c', $Configuration, '--no-restore') + $disabledProperties)
    foreach ($tfm in @('net481', 'net9.0-windows')) {
        $exe = Join-Path $disabledOutput "$Configuration/$tfm/$projectName.exe"
        if (Test-Passed $exe 'Disabled' 'original-entry') { Write-Host "SKIP previously passed opt-out $exe"; continue }
        $expectedEntry = if ($projectName -eq 'WatchdogAutoForms') { 'WatchdogAutoForms.Program' } else { 'WatchdogAutoWpf.App' }
        if ((Invoke-Control $exe 'entry') -ne $expectedEntry) { throw 'Opt-out changed the original application entry point.' }
        $results.Add([pscustomobject]@{ executable=$exe; hosting='Disabled'; mode='original-entry'; result='passed'; evidence=$disabledOutput })
        $results | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $root results.json) -Encoding utf8
        Write-Host "PASS automatic bootstrap opt-out $exe"
    }
    if ($projectName -eq 'WatchdogAutoForms') {
        $negativeOutput = Join-Path $root "bin/$projectName/Negative/"
        $negativeIntermediate = Join-Path $root "obj/$projectName/Negative/"
        $negativeProperties = @("-p:NekoLibPackageVersion=$PackageVersion", "-p:BaseOutputPath=$negativeOutput", "-p:BaseIntermediateOutputPath=$negativeIntermediate")
        Invoke-Build (@('restore', $project, '--configfile', (Join-Path $consumers NuGet.Config), '--force-evaluate', '--no-http-cache') + $negativeProperties)
        Invoke-BuildFailure (@('build', $project, '-c', $Configuration, '--no-restore', '-p:NekoLibWatchdogHostingMode=Invalid') + $negativeProperties) 'NEKOWDG001'
        $excluded = $negativeProperties + @('-p:NekoLibWatchdogQualificationExcludeAnalyzer=true')
        Invoke-Build (@('restore', $project, '--configfile', (Join-Path $consumers NuGet.Config), '--force-evaluate', '--no-http-cache') + $excluded)
        Invoke-BuildFailure (@('build', $project, '-c', $Configuration, '--no-restore') + $excluded) 'NEKOWDG001'
    }
}
Write-Host "Automatic Watchdog bootstrap passed: $($results.Count) scenarios."
