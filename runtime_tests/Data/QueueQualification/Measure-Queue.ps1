[CmdletBinding()]
param(
    [ValidatePattern('^[a-f0-9]{40}$')]
    [string]$BaselineCommit = 'a4472d2889a1f03d2771e63e5203b16da8907e10',
    [ValidatePattern('^[a-f0-9]{40}$')]
    [string]$CandidateCommit,
    [ValidateSet('net9.0', 'net481')]
    [string[]]$Target = @('net9.0', 'net481'),
    [ValidateSet('SqliteMemory', 'SqliteFile', 'SqlServerTempDb')]
    [string[]]$Storage = @('SqliteMemory', 'SqliteFile'),
    [ValidateRange(1, 1000000)]
    [int]$Rows = 12000,
    [ValidateRange(1, 1000000)]
    [int]$BatchSize = 64,
    [ValidateRange(1, 20)]
    [int]$Repeats = 3
)

$ErrorActionPreference = 'Stop'
if ($BatchSize -gt $Rows) {
    throw 'Batch size must not exceed row count.'
}

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$run = Join-Path $repo ('.local/queue-qualification/' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$scenarios = [ordered]@{ baseline = $BaselineCommit }
$labFiles = @('QueueQualification.csproj', 'Program.cs', 'QueryObservation.cs', 'QueueWorkload.cs', 'packages.lock.json')
if ($CandidateCommit) {
    $scenarios.candidate = $CandidateCommit
}

Push-Location -LiteralPath $repo
try {
    $sdk = & dotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'Could not identify the .NET SDK.' }
    $harnessHashes = [ordered]@{}
    foreach ($name in $labFiles + 'Measure-Queue.ps1') {
        $harnessHashes[$name] = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name)).Hash
    }
    [ordered]@{
        sdk = $sdk
        os = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
        machineArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
        harnessHead = (& git rev-parse HEAD)
        harnessSha256 = $harnessHashes
        sourceCommits = $scenarios
        targets = $Target
        storage = $Storage
        rows = $Rows
        batchSize = $BatchSize
        repeats = $Repeats
    } | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $run 'run.json')

    foreach ($scenario in $scenarios.Keys) {
        $commit = $scenarios[$scenario]
        $resolved = & git rev-parse --verify "$commit^{commit}"
        if ($LASTEXITCODE -ne 0 -or $resolved -ne $commit) {
            throw "Exact source commit was not found: $commit"
        }

        $snapshot = Join-Path $run $scenario
        New-Item -ItemType Directory -Path $snapshot | Out-Null
        $archive = Join-Path $snapshot 'source.tar'
        & git archive --format=tar "--output=$archive" $commit -- src/Data Directory.Build.props Directory.Build.targets README.md LICENSE.txt
        if ($LASTEXITCODE -ne 0) { throw "Could not archive $commit" }
        & tar.exe -xf $archive -C $snapshot
        if ($LASTEXITCODE -ne 0) { throw "Could not extract $commit" }
        Remove-Item -LiteralPath $archive

        $lab = Join-Path $snapshot 'lab'
        New-Item -ItemType Directory -Path $lab -Force | Out-Null
        foreach ($name in $labFiles) {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $lab
        }

        $project = Join-Path $lab 'QueueQualification.csproj'
        $enableBatch = ($scenario -eq 'candidate').ToString().ToLowerInvariant()
        & dotnet build $project -c Release -p:RestoreLockedMode=true -p:QualificationDataProject=../src/Data/NekoLib.Data/NekoLib.Data.csproj "-p:QualificationBatch=$enableBatch"
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $scenario at $commit" }

        foreach ($framework in $Target) {
            $executable = Join-Path $lab "bin/Release/$framework/QueueQualification.exe"
            foreach ($medium in $Storage) {
                $outcome = Join-Path $run "$scenario-$framework-$medium.csv"
                Write-Host "Measuring $scenario $framework $medium at $commit"
                & $executable $medium $Rows $BatchSize $Repeats $commit $run |
                    Set-Content -Encoding utf8 -LiteralPath $outcome
                if ($LASTEXITCODE -ne 0) { throw "Measurement failed: $outcome" }
            }
        }
    }
}
finally {
    Pop-Location
    Write-Host "Local evidence: $run"
}
