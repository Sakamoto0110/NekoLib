[CmdletBinding()]
param(
    [string]$CecilPath = (Join-Path $HOME '.nuget/packages/mono.cecil/0.11.6/lib/netstandard2.0/Mono.Cecil.dll')
)

$ErrorActionPreference = 'Stop'
Add-Type -Path $CecilPath
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$facade = 'NekoLib.Navigation.NavigationService'
$resolver = 'NekoLib.Navigation.NavigationTarget'
$bad = @()
foreach ($configuration in 'Debug', 'Release') {
    foreach ($package in 'NekoLib.Navigation', 'NekoLib.Navigation.WinForms', 'NekoLib.Navigation.Wpf') {
        $modern = if ($package -eq 'NekoLib.Navigation') { 'net9.0' } else { 'net9.0-windows' }
        foreach ($target in 'net481', $modern) {
            $path = Join-Path $root "src/Navigation/$package/bin/$configuration/$target/$package.dll"
            $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
            $methods = 0
            $references = 0
            try {
                # GetTypes includes nested types, async state machines and generated closures.
                foreach ($type in $assembly.MainModule.GetTypes()) {
                    if ($type.FullName -eq $facade) { continue }
                    $insideResolver = $type.FullName -eq $resolver -or $type.FullName.StartsWith("$resolver/")
                    foreach ($method in $type.Methods) {
                        if (!$method.HasBody) { continue }
                        $methods++
                        foreach ($instruction in $method.Body.Instructions) {
                            $member = $instruction.Operand
                            if ($member -isnot [Mono.Cecil.MemberReference]) { continue }
                            $owner = $member.DeclaringType.FullName
                            # The target owns all selection state and must never call the static facade.
                            if ($owner -ne $facade -and ($insideResolver -or
                                ($owner -ne $resolver -and $owner -notlike "$resolver/*"))) { continue }
                            $references++
                            $source = $type.FullName + '::' + $method.Name
                            $allowed = if ($owner -eq $facade -or $owner -eq $resolver) {
                                $source -eq 'NekoLib.Navigation.Bootstrap.PageNavBootstrap::StartCore' -and
                                    (($owner -eq $facade -and $member.Name -eq 'get_TargetHost') -or
                                     ($owner -eq $resolver -and $member.Name -eq 'Reserve'))
                            } elseif ($owner -eq "$resolver/Reservation") {
                                ($source -eq 'NekoLib.Navigation.Runtime.Core.NavigationEntry::Activate' -and
                                    $member.Name -eq 'Publish') -or
                                (($source -eq 'NekoLib.Navigation.Bootstrap.PageNavBootstrap/Mount::Rollback' -or
                                  $source -like 'NekoLib.Navigation.Runtime.Core.NavigationEntry/<StopAsync>*::MoveNext' -or
                                  $source -like 'NekoLib.Navigation.Runtime.Core.NavigationEntry/*::<StopAsync>*') -and
                                    $member.Name -in 'Release', 'Retain')
                            } else { $false }
                            $site = "$configuration $target $source $($instruction.OpCode.Name) ${owner}::$($member.Name)"
                            if (!$allowed) { $bad += $site }
                            Write-Output $site
                        }
                    }
                }
                Write-Output "$configuration $package $target methods=$methods resolverReferences=$references"
                if ($package -eq 'NekoLib.Navigation' -and $references -eq 0) { throw 'Missing construction references.' }
            }
            finally { $assembly.Dispose() }
        }
    }
}
if ($bad.Count) { throw ("Unexpected resolver access" + [Environment]::NewLine + ($bad -join [Environment]::NewLine)) }
Write-Output 'PASS No internal operational calls to the resolver.'
