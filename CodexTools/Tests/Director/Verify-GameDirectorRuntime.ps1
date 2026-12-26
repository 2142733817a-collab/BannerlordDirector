param(
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\GameManaged\BannerlordAnimationRender.dll'),
    [string]$ReportDirectory = (Join-Path $PSScriptRoot '..\..\Reports\GameDirectorRuntimeValidation')
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$value, [string]$name) { if (-not $value) { throw ('FAIL: ' + $name) }; $checks.Add($name) }
function AllTypes($types) { foreach ($type in $types) { $type; AllTypes $type.NestedTypes } }
function References($method) { if ($method.HasBody) { @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand }) } }
function Method([string]$name) { $found = @($runtime.Methods | Where-Object Name -eq $name); if ($found.Count -ne 1) { throw ('Expected one runtime method: ' + $name) }; $found[0] }
function TypeMethod($type, [string]$name) { $found = @($type.Methods | Where-Object Name -eq $name); if ($found.Count -ne 1) { throw ('Expected one method: ' + $type.FullName + '::' + $name) }; $found[0] }
function FieldOperands($method, [string]$pattern) { [bool](@($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] } | ForEach-Object { $_.Operand.FullName }) -match $pattern) }
function Calls($method, [string]$pattern) { [bool](@(References $method).FullName -match $pattern) }
function Reach($entry) {
    $todo = [Collections.Generic.Stack[object]]::new(); $seen = [Collections.Generic.HashSet[string]]::new(); $todo.Push($entry)
    while ($todo.Count -gt 0) { $method = $todo.Pop(); if (-not $seen.Add($method.FullName)) { continue }; foreach ($reference in @(References $method)) { $reference; $key = $reference.FullName; if ($reference -is [Mono.Cecil.GenericInstanceMethod]) { $key = $reference.ElementMethod.FullName }; if ($methods.ContainsKey($key)) { $todo.Push($methods[$key]) } } }
}
function OffsetCalling($method, [string]$pattern) { @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match $pattern } | ForEach-Object Offset) }
$path = [IO.Path]::GetFullPath($ManagedAssembly)
$image = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
try {
    $types = @(AllTypes $image.MainModule.Types); $methods = @{}; foreach ($method in $types.Methods) { $methods[$method.FullName] = $method }
    $runtime = $types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorRuntime'
    Check ($null -ne $runtime) 'game runtime present in actual compiled image'
    foreach ($name in @('Enqueue', 'ReadState', 'ReadResources')) {
        $reached = @(Reach (Method $name)).FullName
        Check (-not [bool]($reached -match 'TaleWorlds\.(Engine|MountAndBlade|CampaignSystem|ObjectSystem|ModuleManager)\.')) ($name + ' is pure queue/snapshot data with no engine access')
    }
    $runtimeCalls = @($runtime.Methods | ForEach-Object { References $_ }).FullName
    Check (-not [bool]($runtimeCalls -match 'MBEditor|EditorGameManager|IMBEditor|Qt|NativeLibrary|Marshal::')) 'runtime uses no editor host, Qt, or private native addresses'
    Check (-not [bool]($runtimeCalls -match 'Mission::EndMission|set_MainAgent|set_PlayerTroop|SimpleAgentOrigin|KillCharacterAction|KillAgentCheat|Agent::Die|Agent::OnDelete')) 'director never ends mission, replaces player, or uses casualty origin/death'
    Check (Calls (Method 'Tick') 'GameDirectorRuntime::Execute') 'official runtime tick drains commands'
    Check (Calls (Method 'Tick') 'GameDirectorRuntime::AdvanceActionMaps') 'official runtime tick advances bounded action map'
    Check (Calls (Method 'Enqueue') 'GameDirectorCommand::Copy') 'queue deep copies command before admission'
    foreach ($name in @('Tick', 'ApplyCamera', 'TryGroundClick', 'TryReadGroundPosition', 'SuspendDirector', 'DisposeSession')) { Check (Calls (Method $name) 'GameDirectorRuntime::AssertThread') ($name + ' requires captured mission thread') }
    $logic = $types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorMissionLogic'
    $logicTick = $logic.Methods | Where-Object Name -eq 'OnMissionTick'
    Check (Calls $logicTick 'GameDirectorRuntime::TryGet') 'ordinary mission tick queries existing session without allocating one'
    Check (Calls $logicTick 'GameDirectorRuntime::Tick') 'mission behavior callback reaches runtime tick'
    Check (-not (Calls $logicTick 'GameDirectorRuntime::For')) 'ordinary mission without director does not create resource session'
    $view = $types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorMissionView'
    Check (-not [bool](@($view.Methods | ForEach-Object { References $_ }).FullName -match 'GameDirectorRuntime::Tick')) 'mission view never advances simulation a second time'
    Check (Calls ($view.Methods | Where-Object Name -eq 'OnMissionScreenTick') 'GameDirectorRuntime::ApplyCamera') 'official view callback reaches camera execution'
    $vm = $types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorUiVM'
    Check (-not [bool](@($vm.Methods | ForEach-Object { References $_ }).FullName -match 'TaleWorlds\.(Engine|MountAndBlade|CampaignSystem)\.')) 'UI view model has no engine/native calls'
    $spawn = Method 'SpawnActor'
    Check (Calls $spawn 'Equipment::Clone') 'spawn uses cloned equipment rather than modifying character equipment'
    Check (Calls $spawn 'BasicBattleAgentOrigin::.ctor') 'spawn uses non-casualty standalone origin'
    Check (Calls $spawn 'Mission::SpawnAgent') 'spawn uses official mission agent builder'
    Check (Calls $spawn 'Agent::SetMortalityState') 'stunt actor receives invulnerability'
    Check ((OffsetCalling $spawn 'ValidateSpawnPosition')[0] -lt (OffsetCalling $spawn 'Mission::SpawnAgent')[0]) 'scene bounds/ground validation precedes native spawn'
    Check (Calls (Method 'ValidateSpawnPosition') 'Scene::GetSceneLimits') 'spawn position validated against loaded scene bounds'
    Check (Calls (Method 'ValidateSpawnPosition') 'WorldPosition::GetGroundVec3') 'spawn position validated against loaded ground'
    Check (Calls (Method 'RemoveActor') 'Agent::FadeOut') 'remove uses non-kill official fade out'
    Check (Calls (Method 'RemoveActor') 'GameDirectorRuntime::StopAction') 'releasing a borrowed scene agent also stops its directed action'
    Check (FieldOperands (Method 'RemoveActor') 'GameDirectorRuntime/Actor::Owned') 'remove checks actor ownership before fade out'
    $fadeOffset = (OffsetCalling (Method 'RemoveActor') 'Agent::FadeOut')[0]
    $ownedOffsets = @((Method 'RemoveActor').Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.FullName -match 'GameDirectorRuntime/Actor::Owned' } | ForEach-Object Offset)
    Check ($ownedOffsets.Count -gt 0 -and $ownedOffsets[0] -lt $fadeOffset) 'original scene agent ownership guard precedes fade out'
    Check (-not (Calls (Method 'AdoptActor') 'Mission::SpawnAgent|Agent::FadeOut|Equipment::set_Item|set_MainAgent|set_Equipment')) 'adopting existing NPC reads actor resources without creating or modifying equipment'
    Check (-not (Calls (Method 'SuspendDirector') 'RemoveActor|DisposeSession|Mission::EndMission')) 'closing panel retains mission actors and plans'
    Check (Calls (Method 'SuspendDirector') 'RemoveOwnTimeRequest') 'closing panel removes only owned time request'
    Check (Calls (Method 'SuspendDirector') 'RestoreCamera') 'closing panel restores prior custom camera'
    Check (Calls (Method 'SuspendDirector') 'GameDirectorScenarioLogic::RestoreExistingEnvironment') 'closing panel restores original campaign scene time'
    Check (Calls (Method 'SuspendDirector') 'GameDirectorRuntime::StopRoute') 'closing panel releases directed original NPC routes'
    Check (Calls (Method 'SuspendDirector') 'GameDirectorRuntime::StopAction') 'closing panel releases directed original NPC actions'
    Check ((Method 'DisposeSession').Body.ExceptionHandlers.Count -ge 3) 'mission end cleanup protects camera/time release with finally'
    Check (Calls (Method 'RemoveOwnTimeRequest') 'Mission::GetRequestedTimeSpeed') 'time removal checks request existence before RemoveAt path'
    Check (Calls (Method 'RequireAction') 'CheckActionAnimationClipExists') 'playback revalidates current agent action compatibility'
    Check (Calls (Method 'PlayAction') 'Mission::get_MainAgent') 'directed actions reject changing the existing player agent'
    Check (Calls (Method 'PlayAction') 'GameDirectorScenarioLogic::SetAgentDirected') 'directed actions claim autonomous ambience ownership'
    Check (Calls (Method 'StopAction') 'GameDirectorScenarioLogic::SetAgentDirected') 'action stop releases autonomous ambience ownership'
    Check (FieldOperands (Method 'StopAction') 'GameDirectorRuntime/Actor::OriginalController') 'action stop restores the borrowed NPC controller'
    Check ((OffsetCalling (Method 'PlayAction') 'RequireAction')[0] -lt (OffsetCalling (Method 'PlayAction') 'Agent::SetActionChannel')[0]) 'compatibility check precedes native action playback'
    Check (Calls (Method 'AdvanceActionMaps') 'Stopwatch::StartNew') 'compatibility mapping has a per-tick time budget'
    Check (Calls (Method 'AdvanceActionMaps') 'GetNumActionCodes') 'mapping validates currently loaded action code bounds'
    Check (Calls (Method 'PrepareRoute') 'WorldPosition::GetNavMesh') 'AI routes validate navigation endpoints before execution'
    Check (Calls (Method 'StartRoute') 'Mission::get_MainAgent') 'starting original actor routes checks main-agent identity'
    Check (Calls (Method 'StartRoute') 'GameDirectorScenarioLogic::SetAgentDirected') 'route execution claims autonomous ambience ownership'
    Check (Calls (Method 'StopRoute') 'GameDirectorScenarioLogic::SetAgentDirected') 'route stop releases autonomous ambience ownership'
    Check (FieldOperands (Method 'StopRoute') 'GameDirectorRuntime/Actor::OriginalController') 'route stop restores original NPC controller instead of forcing None'
    Check (Calls (Method 'AdvanceActor') 'Agent::SetScriptedPosition') 'navigation mode uses official scripted walking'
    Check (Calls (Method 'AdvanceActor') 'Agent::TeleportToPosition') 'exact mode uses distinct explicit position trajectory'
    Check (Calls (Method 'TryScreenRay') 'ScreenPointToViewportPoint') 'ground input uses official screen-to-viewport transform'
    Check (Calls (Method 'RestoreCamera') 'Camera::ReleaseCamera') 'only owned director camera is released'
    Check ((Method 'RestoreCamera').Body.ExceptionHandlers.Count -ge 1) 'camera ownership reset occurs in finally'
    Check (Calls (Method 'LoadPlan') 'ValidateSpawnPosition') 'all saved positions prevalidated before staging restored actors'
    Check ((OffsetCalling (Method 'LoadPlan') 'ValidateSpawnPosition')[0] -lt (OffsetCalling (Method 'LoadPlan') 'SpawnActor')[0]) 'invalid saved positions cannot reach actor creation'
    Check (Calls (Method 'PlanPath') 'Path::GetFullPath') 'plan paths canonicalized inside owned directory'
    foreach ($entry in @('PlaySound', 'PlayFilmSound')) {
        Check (Calls (Method $entry) 'GameDirectorRuntime::StartNativeSound') ($entry + ' uses the shared game event validator')
    }
    $nativeSound = Method 'StartNativeSound'
    Check (FieldOperands $nativeSound 'GameDirectorRuntime::_soundNames') 'audio metadata must come from the active modules'
    Check (Calls $nativeSound 'SoundEvent::GetEventIdFromString') 'audio metadata checked against loaded sound registry'
    Check (Calls $nativeSound 'SoundEvent::GetTotalEventCount') 'audio event id is range checked'
    Check ((OffsetCalling $nativeSound 'SoundEvent::GetEventIdFromString')[0] -lt (OffsetCalling $nativeSound 'SoundEvent::CreateEvent')[0]) 'native audio validation precedes event creation'
    Check (Calls (Method 'RenderStudio') 'GameDirectorRuntime::AdvanceFilm') 'film advances from the active studio presentation tick'
    Check (Calls (Method 'RecordFilm') 'GameDirectorScenarioLogic::get_FilmReady') 'film capture requires completed staging'
    Check (Calls (Method 'RecordFilm') 'GameDirectorCameraBank::StartFilm') 'one film session covers all cuts'
    Check (Calls (Method 'TryApplyRecordingCamera') 'GameDirectorRuntime::ApplyFilmCamera') 'live capture samples the film camera'
    Check (Calls (Method 'AdvanceFilm') 'GameDirectorCameraBank::get_FilmCapturing') 'warmup does not advance the story clock'
    Check (Calls (Method 'AdvanceFilm') 'GameDirectorScenarioLogic::BeginFilmBattle') 'film starts the staged teams'
    Check (Calls (Method 'FinishFilm') 'GameDirectorRuntime::StopFilmSound') 'film cleanup stops owned ambience'
    Check (Calls (Method 'FinishFilm') 'GameDirectorScenarioLogic::StopBattle') 'film cleanup stops directed teams'
    Check (-not [bool]($runtimeCalls -match 'SoundEvent::SetParameter|SoundEvent::Release')) 'audio exposes no fake volume parameter or release of invalidated ID'
    Check (Calls (Method 'TryBattlePlacement') 'GameDirectorScenarioLogic::SetDeploymentPlan') 'one ground click stores deployment draft without requiring the opposite side'
    Check (-not (Calls (Method 'TryBattlePlacement') 'GameDirectorScenarioLogic::ConfigureBattle')) 'ground placement does not silently destroy and respawn existing battle troops'
    Check (Calls (Method 'ExecuteStudio') 'GameDirectorScenarioLogic::ConfigureBattle') 'explicit studio command creates complete battle configuration'
    Check (Calls (Method 'RenderStudio') 'GameDirectorRuntime::AssertThread') 'multi-camera rendering requires captured mission thread'
    Check (Calls (Method 'DisposeSession') 'GameDirectorCameraBank::Dispose') 'mission-end cleanup disposes owned recording cameras'
    $scenario = $types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioLogic'
    Check ($null -ne $scenario) 'scenario mission logic present in compiled package'
    $scenarioCalls = @($scenario.Methods | ForEach-Object { References $_ }).FullName
    Check (-not [bool]($scenarioCalls -match 'Campaign::get_Current|CampaignMission::get_Current|SimpleAgentOrigin|set_MainAgent|set_PlayerTroop|KillAgentCheat|Agent::Die|Mission::EndMission')) 'scenario agents do not access campaign owner, replace main player or kill campaign actors'
    Check (Calls (TypeMethod $scenario 'ConfigureBattle') 'GameDirectorScenarioLogic::BuildBattleRequests') 'battle configuration preflights character roster and every layout point'
    Check ((OffsetCalling (TypeMethod $scenario 'ConfigureBattle') 'BuildBattleRequests')[0] -lt (OffsetCalling (TypeMethod $scenario 'ConfigureBattle') 'ClearBattle')[0]) 'invalid battle roster or ground cannot clear the previous setup'
    Check (Calls (TypeMethod $scenario 'BuildBattleRequests') 'GameDirectorScenarioLogic::ValidGround') 'every battle soldier spawn location is checked'
    Check (Calls (TypeMethod $scenario 'ValidGround') 'Scene::GetSceneLimits') 'free deployment respects actual scene extent'
    Check (Calls (TypeMethod $scenario 'ValidGround') 'WorldPosition::GetNavMesh') 'free deployment requires valid navigation ground'
    Check (-not [bool]($scenarioCalls -match 'DeploymentPlan|DeploymentBoundaries|SetFormationPositioningFromDeploymentPlan')) 'free deployment does not constrain positions through vanilla deployment rectangles'
    Check (-not (Calls (TypeMethod $scenario 'SetDeploymentPlan') 'Mission::SpawnAgent|ConfigureBattle|ClearBattle')) 'deployment draft leaves already placed troops intact'
    Check (Calls (TypeMethod $scenario 'Spawn') 'Equipment::Clone') 'battle and civilian actors clone their equipment templates'
    Check (Calls (TypeMethod $scenario 'Spawn') 'BasicBattleAgentOrigin::.ctor') 'battle and civilian actors use non-campaign casualty origins'
    Check (Calls (TypeMethod $scenario 'EnsureBattleTeams') 'TeamAIGeneral::.ctor') 'open battles use native formation and tactic AI'
    Check (Calls (TypeMethod $scenario 'EnsureBattleTeams') 'TeamAISiegeAttacker::.ctor') 'declared siege scenes use native siege attacker AI'
    Check (Calls (TypeMethod $scenario 'EnsureBattleTeams') 'TeamAISiegeDefender::.ctor') 'declared siege scenes use native siege defender AI'
    Check (Calls (TypeMethod $scenario 'ApplyStrategy') 'TacticCharge::.ctor') 'offensive strategy uses native tactic'
    Check (Calls (TypeMethod $scenario 'ApplyEnvironment') 'GameDirectorScenarioPolicy::CheckLiveChanges') 'environment changes reject unsafe geometry or campaign season mutations'
    Check (Calls (TypeMethod $scenario 'ApplyEnvironment') 'GameDirectorEnvironment::Apply') 'environment change reaches the checked atmosphere adapter'
    $environmentNative = $types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorEnvironment/NativeScene'
    Check (Calls (TypeMethod $environmentNative 'set_TimeOfDay') 'Scene::set_TimeOfDay') 'environment time setting reaches actual scene API'
    Check (Calls (TypeMethod $environmentNative 'SetWinter') 'Scene::SetWinterTimeFactor') 'standalone winter appearance reaches actual scene API'
    Check (Calls (TypeMethod $environmentNative 'SetAtmosphere') 'Scene::SetAtmosphereWithName') 'environment refresh switches native sky and lighting rather than only clock value'
    $result = [ordered]@{ mode = 'compiled_client_metadata_il_only'; assembly = $path; assembly_sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant(); checks_passed = $checks.Count; checks = $checks.ToArray(); game_assemblies_loaded = $false; native_called = $false; actual_gameplay_verified = $false; windows_read = $false; process_memory_read = $false }
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'runtime-il-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
    Write-Output ('GameDirectorRuntime IL: ' + $checks.Count + ' checks passed; compiled metadata only, no gameplay proof.')
}
finally { $image.Dispose() }
