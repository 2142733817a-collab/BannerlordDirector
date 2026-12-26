param([string]$ReportDirectory, [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference='Stop'
$toolsRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build=Join-Path $toolsRoot 'Build\GameDirectorEntryTests'
if([string]::IsNullOrWhiteSpace($ReportDirectory)){$ReportDirectory=Join-Path $toolsRoot 'Reports\GameDirectorEntryValidation'}
[IO.Directory]::CreateDirectory($build)|Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory)|Out-Null
$sources=@('GameDirectorEntry.cs','GameDirectorEntryPolicy.cs','GameDirectorSceneFile.cs','GameDirectorEntryResources.cs','GameDirectorScenarioOptions.cs','GameDirectorFilmPreset.cs')|ForEach-Object {Join-Path $toolsRoot ('Source\Managed\'+$_)}
$dotnet=(Get-Command dotnet -ErrorAction Stop).Source
$sdk=(& $dotnet --version).Trim()
$compiler=Join-Path (Split-Path $dotnet) ('sdk\'+$sdk+'\Roslyn\bincore\csc.dll')
$framework=if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$common=@($compiler,'/nologo','/noconfig','/nostdlib+','/platform:x64','/langversion:7.3','/warnaserror+')
foreach($name in @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll')){$common+='/reference:'+(Join-Path $framework $name)}
$common+='/reference:'+(Join-Path $framework 'Facades\netstandard.dll')
$utf8=[Text.UTF8Encoding]::new($false)
$gameBin=Join-Path $gameRoot 'bin\Win64_Shipping_Client'
$api=@($common)+@('/target:library',('/out:'+(Join-Path $build 'GameDirectorEntry.ClientApi.dll')))
foreach($name in @('TaleWorlds.Localization','TaleWorlds.Library','TaleWorlds.Core','TaleWorlds.Engine','TaleWorlds.ObjectSystem','TaleWorlds.MountAndBlade','TaleWorlds.DotNet','TaleWorlds.ScreenSystem','TaleWorlds.InputSystem','TaleWorlds.MountAndBlade.ViewModelCollection','TaleWorlds.Core.ViewModelCollection','TaleWorlds.SaveSystem')){
 $api+='/reference:'+(Join-Path $gameBin ($name+'.dll'))
}
foreach($relative in @('Modules\Native\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.View.dll','Modules\Native\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.GauntletUI.dll','Modules\CustomBattle\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.CustomBattle.dll')){
 $api+='/reference:'+(Join-Path $gameRoot $relative)
}
$api+=$sources+(Join-Path $PSScriptRoot 'GameDirectorEntryApiStubs.cs')
$apiOutput=@(& $dotnet @api 2>&1);$apiCode=$LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $ReportDirectory 'client-api-build-output.txt'),[string[]]$apiOutput,$utf8)
if($apiCode-ne 0){throw 'Current client API compilation failed; see client-api-build-output.txt.'}

$exe=Join-Path $build 'GameDirectorEntryHarness.exe'
$focused=@($common)+@('/target:exe',('/out:'+$exe))+$sources+(Join-Path $PSScriptRoot 'GameDirectorEntryHarness.cs')
$compileOutput=@(& $dotnet @focused 2>&1);$compileCode=$LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $ReportDirectory 'focused-build-output.txt'),[string[]]$compileOutput,$utf8)
if($compileCode-ne 0){throw 'Synthetic focused compilation failed; see focused-build-output.txt.'}
$output=@(& $exe 2>&1);$code=$LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $ReportDirectory 'focused-test-output.txt'),[string[]]$output,$utf8)
if($code-ne 0){throw 'Game entry focused tests failed; see focused-test-output.txt.'}
$hashes=[ordered]@{}
foreach($source in $sources){$hashes[[IO.Path]::GetFileName($source)]=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()}
$report=[ordered]@{
 mode='real_client_entry_api_compile_plus_synthetic_entry_flow_with_peer_scenario_adapter_stubs_no_game_or_ui'
 current_client_api_compile=$true
 checks_passed=@($output|Where-Object{$_-match '^PASS: '}).Count
 source_sha256=$hashes
 actual_client_menu_scene_exit_verified=$false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'game-director-entry-result.json'),($report|ConvertTo-Json -Depth 4),$utf8)
Write-Output ('GameDirectorEntry: '+$report.checks_passed+' focused checks + current Client API compile PASS; no game/UI.')
