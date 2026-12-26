param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord', [string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ScenarioTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ScenarioValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$sources = @((Join-Path $toolsRoot 'Source\Managed\GameDirectorScenarioOptions.cs'), (Join-Path $toolsRoot 'Source\Managed\GameDirectorScenarioCatalog.cs'), (Join-Path $toolsRoot 'Source\Managed\GameDirectorFilmPreset.cs'), (Join-Path $PSScriptRoot 'ScenarioContractsHarness.cs'))
$exe = Join-Path $build 'ScenarioContractsHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $sources
$output = @(& $dotnet @compile 2>&1); $code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-build-output.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($code -ne 0) { throw 'Scenario pure fixture compilation failed.' }
$settlements = Join-Path $GameRoot 'Modules\SandBox\ModuleData\settlements.xml'
if (!(Test-Path -LiteralPath $settlements)) { throw 'Installed settlement metadata not found.' }
$output = @(& $exe $settlements 2>&1); $code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-test-output.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($code -ne 0) { throw 'Scenario pure contract checks failed.' }
# Compile the production adapter against installed game API metadata, without
# loading or executing a game DLL or calling the native engine.
$stub = Join-Path $build 'ScenarioApiStub.cs'
[IO.File]::WriteAllText($stub, 'namespace BannerlordAnimationRender { public static class SubModule { public static void Log(string message) { } } }', [Text.UTF8Encoding]::new($true))
$apiDll = Join-Path $build 'ScenarioApiChecks.dll'
$apiCompile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $apiDll))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll', 'Facades\netstandard.dll')) { $apiCompile += '/reference:' + (Join-Path $framework $name) }
foreach ($name in @('TaleWorlds.Core.dll', 'TaleWorlds.MountAndBlade.dll', 'TaleWorlds.Engine.dll', 'TaleWorlds.DotNet.dll', 'TaleWorlds.Library.dll', 'TaleWorlds.ObjectSystem.dll', 'TaleWorlds.Localization.dll', 'TaleWorlds.ModuleManager.dll', 'TaleWorlds.CampaignSystem.dll')) { $apiCompile += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $name)) }
$adapter = Join-Path $toolsRoot 'Source\Managed\GameDirectorScenarioAdapter.cs'
$apiCompile += '/reference:' + (Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll')
$adapterHelpers = @('GameDirectorScenarioFilm.cs','GameDirectorBattlePlayback.cs','GameDirectorFilmEngagement.cs','GameDirectorFilmCamera.cs','GameDirectorTeamTactics.cs','GameDirectorEnvironment.cs','GameDirectorEnvironmentPolicy.cs','GameDirectorNativeSceneLife.cs','GameDirectorArenaLife.cs','GameDirectorActivityComponent.cs','GameDirectorNpcControl.cs','GameDirectorAmbientActivity.cs') | ForEach-Object { Join-Path $toolsRoot ('Source\Managed\' + $_) }
$apiCompile += @($sources[0], $sources[1], $sources[2], $adapter, $stub) + $adapterHelpers
$apiOutput = @(& $dotnet @apiCompile 2>&1); $code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-api-build-output.txt'), ($apiOutput -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($code -ne 0) { throw 'Production scenario adapter does not compile against installed game APIs.' }
$hashes = [ordered]@{}
foreach ($source in $sources + @($adapter, $PSCommandPath) + $adapterHelpers) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{ checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count; production_adapter_api_compile = $true; source_sha256 = $hashes; fixture_sha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant(); settlements_sha256 = (Get-FileHash -LiteralPath $settlements -Algorithm SHA256).Hash.ToLowerInvariant(); game_assemblies_executed = $false; native_called = $false; actual_gameplay_verified = $false; windows_read = $false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Scenario: ' + $result.checks_passed + ' pure checks passed; production adapter compiled against real game API metadata. No game or Native execution.')
