param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ManagedAssembly,
    [string]$ReportDirectory
)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if (!$ManagedAssembly) { $ManagedAssembly = Join-Path $toolsRoot 'Build\GameManaged\BannerlordAnimationRender.dll' }
if (!$ReportDirectory) { $ReportDirectory = Join-Path $toolsRoot 'Reports\NativeSceneLife' }
$build = Join-Path $toolsRoot 'Build\NativeSceneLife'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet).Source
$sdk = (& $dotnet --version).Trim()
$args = @((Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')), '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + (Join-Path $build 'Policy.exe')))
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
foreach ($reference in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $args += '/reference:' + (Join-Path $framework $reference) }
$args += @((Join-Path $toolsRoot 'Source\Managed\GameDirectorNativeSceneLife.cs'), (Join-Path $PSScriptRoot 'NativeSceneLifePolicyHarness.cs'))
$compile = @(& $dotnet @args 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($compile -join [Environment]::NewLine) }
$pure = @(& (Join-Path $build 'Policy.exe') 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($pure -join [Environment]::NewLine) }
$checks = New-Object 'System.Collections.Generic.List[string]'
function Check([bool]$Condition, [string]$Name) { if (!$Condition) { throw $Name }; $checks.Add($Name) }
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
function Calls($Method) { @($Method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName }) }
function Strings($Method) { @($Method.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' } | ForEach-Object Operand) }
$managed = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
$sandbox = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'))
$view = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.View.dll'))
$missionAssembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'))
$coreAssembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.Core.dll'))
try {
    $arena = $managed.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorArenaLife'
    Check ($null -ne $arena) 'arena adapter is in production assembly'
    $start = $arena.Methods | Where-Object Name -eq 'AfterStart'
    Check (@(Calls $start | Where-Object { $_ -match 'get_IsStandalone\(' }).Count -eq 1) 'arena startup requires owned standalone mission'
    Check (@(Calls $start | Where-Object { $_ -match '::IsArena\(' }).Count -eq 1) 'arena startup requires arena metadata'
    $audience = $arena.Methods | Where-Object Name -eq 'PrepareAudience'
    Check ((Strings $audience) -contains 'audience') 'uses original spectator markers'
    Check (@(Calls $audience | Where-Object { $_ -match '::SetVisibilityExcludeParents\(' }).Count -eq 1) 'hides original spectator dummy entities'
    $spectator = $arena.Methods | Where-Object Name -eq 'SpawnSpectator'
    foreach ($api in @('SpawnAgent', 'SetActionSet', 'SetActionChannel', 'SetMortalityState')) { Check (@(Calls $spectator | Where-Object { $_ -match ('::' + $api + '\(') }).Count -gt 0) ('animated spectator uses ' + $api) }
    Check (@($spectator.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.FullName -match '::act_arena_spectator$' }).Count -eq 1) 'uses actual vanilla arena spectator action'
    $practice = $arena.Methods | Where-Object Name -eq 'PreparePractice'
    foreach ($marker in @('tournament_practice', 'arena_set', 'sp_arena', 'sp_arena_respawn')) { Check ((Strings $practice) -contains $marker) ('practice reuses native marker ' + $marker) }
    $fighter = $arena.Methods | Where-Object Name -eq 'SpawnFighter'
    foreach ($api in @('SpawnAgent', 'Team', 'Controller', 'SetWatchState', 'WieldInitialWeapons')) { Check (@(Calls $fighter | Where-Object { $_ -match ('::' + $api + '\(') }).Count -gt 0) ('practice creates real combat agent via ' + $api) }
    $stateDecision = $arena.Methods | Where-Object Name -eq 'GetAgentState'
    Check (@($arena.Interfaces | Where-Object { $_.InterfaceType.FullName -eq 'TaleWorlds.MountAndBlade.IAgentStateDecider' }).Count -eq 1) 'practice participates in native knocked-out state selection'
    Check (@($stateDecision.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_fighters' }).Count -eq 1) 'non-lethal practice state is scoped to owned fighters'
    # Check the real engine dispatch, not merely our interface implementation.
    # Mission invokes its first decider; a None result must enter the ordinary
    # probability branch instead of becoming a final invalid agent state.
    $engineState = ($missionAssembly.MainModule.Types | Where-Object FullName -eq 'TaleWorlds.MountAndBlade.Mission').Methods | Where-Object { $_.Name -eq 'GetAgentState' -and $_.Parameters.Count -eq 4 }
    $enum = $coreAssembly.MainModule.Types | Where-Object FullName -eq 'TaleWorlds.Core.AgentState'
    Check (($enum.Fields | Where-Object Name -eq 'None').Constant -eq 0) 'installed AgentState.None is zero'
    $decisionCall = @($engineState.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'IAgentStateDecider::GetAgentState\(' })
    $randomCall = @($engineState.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'MBRandom::get_RandomFloat\(' })
    Check ($decisionCall.Count -eq 1 -and $randomCall.Count -eq 1) 'actual Mission dispatch contains decider and probability fallback'
    $decisionStore = $decisionCall[0].Next
    $fallbackGate = $randomCall[0].Previous
    Check ($decisionStore.OpCode.Name -eq 'stloc.2' -and $fallbackGate.Previous.OpCode.Name -eq 'ldloc.2') 'fallback examines the actual decider return local'
    Check ($fallbackGate.OpCode.Name -in @('brtrue','brtrue.s') -and $fallbackGate.Operand.Offset -gt $randomCall[0].Offset) 'nonzero state skips fallback while None enters it'
    $fallbackCodes = @($engineState.Body.Instructions | Where-Object { $_.Offset -gt $randomCall[0].Offset -and $_.Offset -lt $fallbackGate.Operand.Offset } | ForEach-Object { $_.OpCode.Name })
    Check ($fallbackCodes -contains 'ldc.i4.4' -and $fallbackCodes -contains 'ldc.i4.3' -and ($enum.Fields | Where-Object Name -eq 'Killed').Constant -eq 4 -and ($enum.Fields | Where-Object Name -eq 'Unconscious').Constant -eq 3) 'engine fallback produces Killed or Unconscious'
    $arenaTick = $arena.Methods | Where-Object Name -eq 'OnMissionTick'
    Check (@(Calls $arenaTick | Where-Object { $_ -match '::set_Controller\(' }).Count -eq 0) 'arena tick does not overwrite a borrowed fighter controller'
    $allCalls = @($arena.Methods | Where-Object HasBody | ForEach-Object { Calls $_ })
    Check (@($allCalls | Where-Object { $_ -match 'TaleWorlds.CampaignSystem|::set_MainAgent\(|::ClearCorpses\(|::RemoveSpawnedItemsAndMissiles\(' }).Count -eq 0) 'arena does not create campaign context or clear unrelated agents/items'
    $attach = ($managed.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioAdapter').Methods | Where-Object Name -eq 'AttachExisting'
    Check (@(Calls $attach | Where-Object { $_ -match 'GameDirectorArenaLife|SpawnAgent|set_MainAgent|RemoveMissionBehavior' }).Count -eq 0) 'campaign attachment preserves original arena/settlement lifecycle'
    $scenario = $managed.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioLogic'
    $prepare = $scenario.Methods | Where-Object Name -eq 'PrepareAmbientNpcs'
    Check (@(Calls $prepare | Where-Object { $_ -match '::IsArena\(' }).Count -eq 1) 'town ambient spawning excludes arenas'
    $spawn = $scenario.Methods | Where-Object Name -eq 'Spawn'
    Check (@(Calls $spawn | Where-Object { $_ -match '::GenerateActionSetNameWithSuffix\(' }).Count -eq 1) 'settlement actors select native civilian animation sets'
    $vanillaAudience = $view.MainModule.Types | Where-Object FullName -eq 'SandBox.View.Missions.MissionAudienceHandler'
    $vanillaSpectator = $vanillaAudience.Methods | Where-Object Name -eq 'SpawnAudienceAgents'
    Check (@($vanillaSpectator.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.FullName -match '::act_arena_spectator$' }).Count -gt 0) 'installed vanilla confirms spectator action contract'
    foreach ($typeName in @('SandBox.Missions.MissionLogics.Towns.TownCenterMissionController', 'SandBox.Missions.MissionLogics.VillageMissionController')) {
        $nativeStart = ($sandbox.MainModule.Types | Where-Object FullName -eq $typeName).Methods | Where-Object Name -eq 'AfterStart'
        Check (@(Calls $nativeStart | Where-Object { $_ -match 'Campaign::get_Current\(' }).Count -gt 0) ('full native settlement controller requires Campaign: ' + $typeName)
    }
} finally { $managed.Dispose(); $sandbox.Dispose(); $view.Dispose(); $missionAssembly.Dispose(); $coreAssembly.Dispose() }
# Compare against local vanilla resource data; no native code, engine, game or UI is executed.
$actions = [IO.File]::ReadAllText((Join-Path $GameRoot 'Modules\Native\ModuleData\action_sets.xml'))
foreach ($set in @('as_human_villager','as_human_female_villager','as_human_guard','as_human_villager_merchant','as_human_villager_artisan','as_human_musician','as_human_female_dancer')) { Check ($actions.Contains('id="' + $set + '"')) ('native action resource exists: ' + $set) }
$prefabs = [IO.File]::ReadAllText((Join-Path $GameRoot 'Modules\SandBox\Prefabs\sp_editor_spawnpoints.xml'))
foreach ($tag in @('sp_guard','sp_armorer','sp_weaponsmith','sp_merchant','sp_horse_merchant','musician','npc_dancer')) { Check ($prefabs.Contains('tag name="' + $tag + '"')) ('native activity marker exists: ' + $tag) }
$result = [ordered]@{
    pure_policy_checks = @($pure | Where-Object { $_ -like 'PASS:*' }).Count
    compiled_contract_and_resource_checks = $checks.Count
    managed_sha256 = (Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash
    game_executed = $false; native_called = $false; actual_gameplay_verified = $false
    limitation = 'Main-menu standalone scenes use native marker/resource adapters. Full vanilla settlement life requires a real campaign mission; attaching through ESC preserves it.'
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'native-scene-life-result.json'), ($result | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'native-scene-life-checks.txt'), (($pure + @($checks)) -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
Write-Output ('Native scene life: ' + $result.pure_policy_checks + ' policy checks; ' + $checks.Count + ' compiled contract/resource checks. No game execution.')
