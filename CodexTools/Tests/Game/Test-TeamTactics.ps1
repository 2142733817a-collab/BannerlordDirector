param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\TeamTacticsTests'
$report = Join-Path $taskTools 'Reports\Director-v0.9.4'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($report) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $build 'TeamTacticsHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += '/reference:' + (Join-Path $framework 'Facades\netstandard.dll')
$gameCore = Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.Core.dll'
$gameLibrary = Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.Library.dll'
$compile += '/reference:' + $gameCore
$compile += '/reference:' + $gameLibrary
$compile += Join-Path $taskTools 'Source\Managed\GameDirectorTeamTactics.cs'
$compile += Join-Path $PSScriptRoot 'TeamTacticsHarness.cs'
$output = @(& $dotnet @compile 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
Copy-Item -LiteralPath $gameCore,$gameLibrary -Destination $build -Force
$output = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
[IO.File]::WriteAllText((Join-Path $report 'team-tactics-tests.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$output
