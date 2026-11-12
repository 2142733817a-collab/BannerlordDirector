$ErrorActionPreference = 'Stop'
$animationToolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$animationPolicyPath = Join-Path $animationToolsRoot 'Source\Managed\MenuRetryPolicy.cs'
$animationHarnessPath = Join-Path $PSScriptRoot 'MenuRetryHarness.cs'
Add-Type -TypeDefinition ([IO.File]::ReadAllText($animationPolicyPath) + [Environment]::NewLine + [IO.File]::ReadAllText($animationHarnessPath))
$animationPassed = [BannerlordAnimationRender.Tests.MenuRetryHarness]::Run()
Write-Output ('Menu retry policy: ' + $animationPassed + ' passed; no engine/UI execution.')
