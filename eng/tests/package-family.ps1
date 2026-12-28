function Test-NekoLibTransportPackageVersion([string]$PackageVersion, [switch]$IncludeDefaultLocal) {
    $releaseVersion = [version]($PackageVersion -split '-', 2)[0]
    return $releaseVersion -ge [version]'3.1.0' -or
        ($IncludeDefaultLocal -and $PackageVersion -eq '1.0.0-local.3')
}

function Get-NekoLibTransportPackageTargets {
    return [ordered]@{
        'NekoLib.Http.Contracts' = @('net481', 'net9.0')
        'NekoLib.Http.AspNetCore' = @('net10.0')
        'NekoLib.Mcp.AspNetCore' = @('net10.0')
    }
}
