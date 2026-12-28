# Compare the official ASP.NET Core shared framework reference in isolation.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$probe = Join-Path $PSScriptRoot 'obj\AspNetReferenceProbe'
[void](New-Item -ItemType Directory -Path $probe -Force)
$project = Join-Path $probe 'Probe.csproj'
'public class Probe { public Microsoft.AspNetCore.Builder.WebApplication Host; }' |
    Set-Content -LiteralPath (Join-Path $probe 'Probe.cs') -Encoding utf8

foreach ($target in 'net481', 'net10.0') {
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>$target</TargetFramework></PropertyGroup>
  <ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" /></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8

    $lines = & dotnet build $project -c Release --nologo --verbosity quiet -p:NuGetAudit=false --source $probe
    $code = $LASTEXITCODE
    $output = $lines -join [Environment]::NewLine
    if ($target -eq 'net481') {
        if ($code -eq 0 -or $output -notmatch 'NETSDK1073' -or $output -notmatch 'Microsoft.AspNetCore.App') {
            throw "Unexpected .NET Framework reference result. $output"
        }
        Write-Output 'PASS net481 rejected Microsoft.AspNetCore.App with NETSDK1073.'
    } elseif ($code -ne 0) {
        throw "ASP.NET Core reference failed on $target. $output"
    } else {
        Write-Output 'PASS net10.0 compiled WebApplication with Microsoft.AspNetCore.App.'
    }
}
