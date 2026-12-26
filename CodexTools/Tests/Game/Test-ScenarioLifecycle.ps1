param(
    [Parameter(Mandatory=$true)][string]$ManagedAssembly,
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ReportPath = ''
)
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if (!$ReportPath) { $ReportPath = Join-Path $taskTools 'Reports\ScenarioValidation\scenario-lifecycle-result.json' }
$cecilPath = Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll'
Add-Type -Path $cecilPath
$checks = [Collections.Generic.List[string]]::new()
function Assert-Lifecycle([bool]$condition, [string]$name) {
    if (!$condition) { throw "Scenario lifecycle regression: $name" }
    $checks.Add($name)
}
function Find-Type($assembly, [string]$name) {
    $found = @($assembly.MainModule.Types | Where-Object FullName -eq $name)
    if ($found.Count -ne 1) { throw "Missing/ambiguous type: $name" }
    return $found[0]
}
function Find-Method($type, [string]$name) {
    $found = @($type.Methods | Where-Object Name -eq $name)
    if ($found.Count -ne 1 -or !$found[0].HasBody) { throw "Missing/ambiguous method body: $($type.FullName)::$name" }
    return $found[0]
}
function Method-Calls($method) {
    @($method.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -in @('Call','Callvirt','Newobj') })
}
function Single-Call($method, [string]$declaringType, [string]$name) {
    $found = @(Method-Calls $method | Where-Object { $_.Operand.DeclaringType.FullName -eq $declaringType -and $_.Operand.Name -eq $name })
    if ($found.Count -ne 1) { throw "Expected one call to ${declaringType}::$name in $($method.FullName); found $($found.Count)" }
    return $found[0]
}

# Deliberately small, fail-closed evaluator for this three-boolean entry guard.
# It evaluates the compiled branches to ret or the FIRST call, never loads or
# invokes any game type and cannot evaluate an arbitrary game method.
function Trace-EntryGuard($method, [hashtable]$state) {
    $stack = [Collections.Generic.Stack[object]]::new()
    $instruction = $method.Body.Instructions[0]
    :traceLoop for ($budget = 0; $budget -lt 32; $budget++) {
        switch ($instruction.OpCode.Code.ToString()) {
            'Nop' { }
            'Ldarg_0' { $stack.Push('this') }
            'Ldfld' {
                if ($stack.Pop() -ne 'this' -or !$state.ContainsKey($instruction.Operand.Name)) { throw 'Unexpected guard field read' }
                $stack.Push($state[$instruction.Operand.Name])
            }
            { $_ -in @('Brfalse','Brfalse_S') } {
                if (![bool]$stack.Pop()) { $instruction = $instruction.Operand; continue traceLoop }
            }
            { $_ -in @('Brtrue','Brtrue_S') } {
                if ([bool]$stack.Pop()) { $instruction = $instruction.Operand; continue traceLoop }
            }
            { $_ -in @('Br','Br_S') } { $instruction = $instruction.Operand; continue traceLoop }
            'Ret' { return 'return_without_calls_or_writes' }
            { $_ -in @('Call','Callvirt') } { return $instruction.Operand.FullName }
            default { throw "Unsupported guard opcode (review required): $instruction" }
        }
        $instruction = $instruction.Next
        if ($null -eq $instruction) { throw 'Guard falls off method' }
    }
    throw 'Guard exceeded bounded analysis budget'
}

$gamePath = Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'
$corePath = Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.Core.dll'
$managed = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
$game = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($gamePath)
$core = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($corePath)
try {
    $logic = Find-Type $managed 'BannerlordAnimationRender.GameDirectorScenarioLogic'
    $initialize = Find-Method $logic 'OnBehaviorInitialize'
    $ensureScene = Find-Method $logic 'EnsureSceneTeams'
    $ensureBattle = Find-Method $logic 'EnsureBattleTeams'
    $configure = Find-Method $logic 'ConfigureBattle'
    $afterStart = Find-Method $logic 'AfterStart'
    Assert-Lifecycle ($initialize.IsVirtual -and !$initialize.IsNewSlot) 'OnBehaviorInitialize overrides the native lifecycle slot'
    $baseInitialize = Single-Call $initialize 'TaleWorlds.MountAndBlade.MissionBehavior' 'OnBehaviorInitialize'
    $earlyTeamCall = Single-Call $initialize $logic.FullName 'EnsureSceneTeams'
    Assert-Lifecycle ($baseInitialize.Offset -lt $earlyTeamCall.Offset) 'Initialize base behavior before establishing scene teams'
    Assert-Lifecycle (@($initialize.Body.Instructions | Where-Object { $_.OpCode.FlowControl.ToString() -in @('Branch','Cond_Branch','Throw') }).Count -eq 0) 'Every normal initialization invokes scene team setup unconditionally'
    Assert-Lifecycle ((Method-Calls $initialize).Count -eq 2) 'Early lifecycle does only base initialization and guarded team setup'

    $guards = @()
    foreach ($standalone in @($false,$true)) { foreach ($ended in @($false,$true)) { foreach ($ready in @($false,$true)) {
        $state = @{_standalone=$standalone; _ended=$ended; _sceneTeamsReady=$ready; _defenderTeam=$null; _attackerTeam=$null}
        $trace = Trace-EntryGuard $ensureScene $state
        $active = $standalone -and !$ended -and !$ready
        if ($active) {
            Assert-Lifecycle ($trace -eq 'TaleWorlds.MountAndBlade.Mission TaleWorlds.MountAndBlade.MissionBehavior::get_Mission()') 'Only live uninitialized standalone scene reaches Mission access'
        } else {
            Assert-Lifecycle ($trace -eq 'return_without_calls_or_writes') "No mission calls or writes for standalone=$standalone ended=$ended ready=$ready"
        }
        $guards += [ordered]@{standalone=$standalone; ended=$ended; scene_teams_ready=$ready; result=$trace}
    } } }

    $sceneCalls = @(Method-Calls $ensureScene)
    $adds = @($sceneCalls | Where-Object { $_.Operand.DeclaringType.FullName -eq 'TaleWorlds.MountAndBlade.Mission/TeamCollection' -and $_.Operand.Name -eq 'Add' })
    Assert-Lifecycle ($adds.Count -eq 2) 'Scene setup creates exactly two native teams'
    $sideType = Find-Type $core 'TaleWorlds.Core.BattleSideEnum'
    $sideValues = @{}
    foreach ($field in $sideType.Fields | Where-Object HasConstant) { $sideValues[$field.Name] = [int]$field.Constant }
    foreach ($pair in @(@('Defender','_defenderTeam',0),@('Attacker','_attackerTeam',1))) {
        $add = $adds[[int]$pair[2]]
        $previous = $add.Previous
        $arguments = [Collections.Generic.List[object]]::new()
        for ($i=0; $i -lt $add.Operand.Parameters.Count; $i++) { $arguments.Insert(0,$previous); $previous=$previous.Previous }
        $sideOpcode = $arguments[0].OpCode.Code.ToString()
        $side = if ($sideOpcode -eq 'Ldc_I4_0') { 0 } elseif ($sideOpcode -eq 'Ldc_I4_1') { 1 } else { throw 'Unexpected native battle-side IL argument' }
        Assert-Lifecycle ($side -eq $sideValues[$pair[0]]) "Creates native $($pair[0]) side with installed enum value"
        Assert-Lifecycle ($add.Next.OpCode.Code.ToString() -eq 'Stfld' -and $add.Next.Operand.Name -eq $pair[1]) "Stores the $($pair[0]) team for later battle reuse"
        $fieldReads = @($ensureScene.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Ldfld' -and $_.Operand.Name -eq $pair[1] -and $_.Offset -lt $add.Offset })
        $nullCheck = $fieldReads[0].Next
        Assert-Lifecycle ($nullCheck.OpCode.Code.ToString() -in @('Brtrue','Brtrue_S') -and $nullCheck.Operand.Offset -eq $add.Next.Next.Offset) "An existing $($pair[0]) team bypasses recreation"
    }
    $enemyCalls = @($sceneCalls | Where-Object { $_.Operand.DeclaringType.FullName -eq 'TaleWorlds.MountAndBlade.Team' -and $_.Operand.Name -eq 'SetIsEnemyOf' })
    Assert-Lifecycle ($enemyCalls.Count -eq 2) 'Scene setup sets both directions of team relations'
    for ($i=0; $i -lt $enemyCalls.Count; $i++) {
        $call = $enemyCalls[$i]
        $receiver = $call.Previous.Previous.Previous.Previous.Operand.Name
        $target = $call.Previous.Previous.Operand.Name
        $expectedReceiver = if ($i -eq 0) { '_attackerTeam' } else { '_defenderTeam' }
        $expectedTarget = if ($i -eq 0) { '_defenderTeam' } else { '_attackerTeam' }
        Assert-Lifecycle ($call.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0' -and $receiver -eq $expectedReceiver -and $target -eq $expectedTarget) "Initial relation $expectedReceiver to $expectedTarget is non-hostile"
    }
    $readyWrites = @($ensureScene.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stfld' -and $_.Operand.Name -eq '_sceneTeamsReady' })
    Assert-Lifecycle ($readyWrites.Count -eq 1 -and $readyWrites[0].Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1' -and $readyWrites[0].Offset -gt $enemyCalls[-1].Offset) 'Mark scene teams ready only after creation and peaceful relations'
    Assert-Lifecycle (@($sceneCalls | Where-Object { $_.Operand.Name -match 'AddTeamAI|set_MissionTeamAIType|SpawnAgent|SetControlledByAI' -or $_.Operand.DeclaringType.Name -like 'TeamAI*' }).Count -eq 0) 'Early scene initialization does not attach combat AI or spawn actors'
    Assert-Lifecycle (@($sceneCalls | Where-Object { $_.Operand.Name -in @('get_IsBattle','get_IsSiege') }).Count -eq 0) 'Team prerequisite covers peaceful, field-battle and siege scenes'
    $reuseCall = Single-Call $ensureBattle $logic.FullName 'EnsureSceneTeams'
    $constructors = @(Method-Calls $ensureBattle | Where-Object { $_.Operand.DeclaringType.Name -in @('TeamAIGeneral','TeamAISiegeAttacker','TeamAISiegeDefender') -and $_.Operand.Name -eq '.ctor' })
    Assert-Lifecycle ($constructors.Count -eq 4 -and @($constructors | Where-Object Offset -lt $reuseCall.Offset).Count -eq 0) 'Both field and siege AI branches run only after shared team setup'
    $tactics = Find-Type $managed 'BannerlordAnimationRender.GameDirectorTeamTactics'
    $aiCalls = @(Method-Calls $ensureBattle | Where-Object { $_.Operand.DeclaringType.FullName -eq $tactics.FullName -and $_.Operand.Name -eq '.ctor' })
    Assert-Lifecycle ($aiCalls.Count -eq 2 -and @($aiCalls | Where-Object Offset -lt $reuseCall.Offset).Count -eq 0) 'Both director sides get their own preconfigured AI'
    $aiName = 'TaleWorlds.MountAndBlade.TeamAIComponent'
    $nativeAI = Find-Type $game $aiName
    $nativeTeam = Find-Type $game 'TaleWorlds.MountAndBlade.Team'
    $nativeAttach = Find-Method $nativeTeam 'AddTeamAI'
    $null = Single-Call $nativeAttach $aiName 'ResetTactic'
    $null = Single-Call (Find-Method $nativeAI 'ResetTactic') $aiName 'MakeDecision'
    $null = Single-Call (Find-Method $nativeAI 'Tick') $aiName 'MakeDecision'
    $null = Single-Call (Find-Method $nativeAI 'MakeDecision') 'TaleWorlds.Core.Extensions' 'MaxBy'
    Assert-Lifecycle ($true) 'Installed game enters MaxBy on both the attachment and the ordinary AI decision path'
    $create = Find-Method $tactics '.ctor'
    $stop = Single-Call $create 'TaleWorlds.MountAndBlade.TacticStop' '.ctor'
    $seed = Single-Call $create $aiName 'AddTacticOption'
    $attach = Single-Call $create $nativeTeam.FullName 'AddTeamAI'
    Assert-Lifecycle ($stop.Offset -lt $seed.Offset -and $seed.Offset -lt $attach.Offset -and $attach.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1') 'Supply a native hold tactic before attachment and keep formations manual'
    $choose = Find-Method $tactics 'Select'
    $addChoice = Single-Call $choose $aiName 'AddTacticOption'
    $removeChoice = Single-Call $choose $aiName 'RemoveTacticOption'
    $reset = Single-Call $choose $aiName 'ResetTactic'
    Assert-Lifecycle ($addChoice.Offset -lt $removeChoice.Offset -and $removeChoice.Offset -lt $reset.Offset -and $reset.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0') 'Add a replacement before removing the previous tactic and invalidate stale selection'
    $tacticCalls = @(foreach ($method in @($logic.Methods) + @($tactics.Methods)) { if ($method.HasBody) { Method-Calls $method } })
    Assert-Lifecycle (@($tacticCalls | Where-Object { $_.Operand.Name -eq 'ClearTacticOptions' }).Count -eq 0) 'No director transition clears a live team tactic list'
    Assert-Lifecycle (@($tacticCalls | Where-Object { $_.Operand.Name -eq 'AddTeamAI' }).Count -eq 1) 'No unseeded AI attachment outside the guarded constructor'
    foreach ($name in @('StopBattle','ClearBattle')) {
        $holds = @(Method-Calls (Find-Method $logic $name) | Where-Object { $_.Operand.DeclaringType.FullName -eq $tactics.FullName -and $_.Operand.Name -eq 'Hold' })
        Assert-Lifecycle ($holds.Count -eq 2) ($name + ' returns both sides to standby for stop and retake')
    }
    $begin = Find-Method $logic 'StartBattle'
    Assert-Lifecycle (@(Method-Calls $begin | Where-Object { $_.Operand.Name -eq 'DirectFilm' }).Count -eq 2) 'Both film orders retain a valid tactic at charge time'
    $spawnCast = Find-Method $logic 'Spawn'
    $troop = Single-Call $spawnCast 'TaleWorlds.MountAndBlade.Mission' 'SpawnTroopWithAgentBuildData'
    Assert-Lifecycle ($troop.Previous.OpCode.Code.ToString() -eq 'Ldnull' -and
        $troop.Previous.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1' -and
        $troop.Previous.Previous.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1') 'Use stock troop spawning with both native readiness flags enabled'
    $agentType = 'TaleWorlds.MountAndBlade.Agent'
    $stockSpawn = Find-Method (Find-Type $game 'TaleWorlds.MountAndBlade.Mission') 'SpawnTroopWithAgentBuildData'
    $null = Single-Call $stockSpawn $agentType 'SetWatchState'
    $null = Single-Call $stockSpawn $agentType 'WieldInitialWeapons'
    Assert-Lifecycle ($true) 'Installed troop spawning supplies the native watch state and equipment initialization'
    $pause = Single-Call $spawnCast $agentType 'SetIsAIPaused'
    Assert-Lifecycle ($pause.Offset -gt $troop.Offset -and $pause.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1' -and
        @(Method-Calls $spawnCast | Where-Object { $_.Operand.Name -eq 'set_Controller' }).Count -eq 0) 'Staging pauses AI without removing the AI component'
    $wake = Single-Call $begin $logic.FullName 'WakeBattleActor'
    $enemyCalls = @(Method-Calls $begin | Where-Object { $_.Operand.Name -eq 'SetIsEnemyOf' -and $_.Offset -lt $wake.Offset })
    Assert-Lifecycle ($enemyCalls.Count -eq 2) 'Both enemy relationships are enabled before AI cache refresh'
    $wakeActor = Find-Method $logic 'WakeBattleActor'
    foreach ($call in @('DisableScriptedMovement','DisableScriptedCombatMovement','SetWatchState','SetIsAIPaused','SetAutomaticTargetSelection','ResetEnemyCaches')) {
        $invoke = Single-Call $wakeActor $agentType $call
        if ($call -eq 'SetIsAIPaused') { Assert-Lifecycle ($invoke.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0') 'Both sides unpause on the battle cue' }
        Assert-Lifecycle ($null -ne $invoke) ('Staged cast wakes with ' + $call)
    }
    $null = Single-Call $wakeActor 'TaleWorlds.MountAndBlade.HumanAIComponent' 'SyncBehaviorParamsIfNecessary'
    $null = Single-Call (Find-Method $logic 'BeginFilmBattle') $logic.FullName 'TrackFilmBattle'
    $null = Single-Call (Find-Method $logic 'DirectFilmActors') $agentType 'SetScriptedPosition'
    $null = Single-Call (Find-Method $logic 'ReleaseGuidedCast') $agentType 'DisableScriptedMovement'
    $null = Single-Call (Find-Method $logic 'OnAgentHit') 'BannerlordAnimationRender.GameDirectorFilmEngagement' 'Hit'
    $runtimeType = Find-Type $managed 'BannerlordAnimationRender.GameDirectorRuntime'
    $null = Single-Call (Find-Method $runtimeType 'AdvanceFilm') $logic.FullName 'AdvanceFilmBattle'
    Assert-Lifecycle ($true) 'Take clock samples cast motion, guidance is reversible, and the hit observer is wired'
    foreach ($name in @('StopBattle','ClearBattle')) {
        $null = Single-Call (Find-Method $logic $name) $logic.FullName 'FinishFilmBattle'
        Assert-Lifecycle ($true) ($name + ' releases playback guidance before the next take')
    }
    $missionDefaults = Find-Method (Find-Type $game 'TaleWorlds.MountAndBlade.MissionState') 'AddDefaultMissionBehaviorsTo'
    $null = Single-Call $missionDefaults 'TaleWorlds.MountAndBlade.CasualtyHandler' '.ctor'
    $chargeWeight = Find-Method (Find-Type $game 'TaleWorlds.MountAndBlade.TacticCharge') 'GetTacticWeight'
    $null = Single-Call $chargeWeight 'TaleWorlds.MountAndBlade.TeamQuerySystem' 'get_TotalPowerRatio'
    $null = Single-Call $chargeWeight 'TaleWorlds.MountAndBlade.CasualtyHandler' 'GetCasualtyPowerLossOfFormation'
    Assert-Lifecycle ($true) 'Native charge queries team power and the casualty handler supplied by default mission behaviors'
    $stockPower = Find-Method (Find-Type $game 'TaleWorlds.MountAndBlade.BattlePowerCalculationLogic') 'CalculateTeamPowers'
    $null = Single-Call $stockPower 'TaleWorlds.MountAndBlade.IMissionAgentSpawnLogic' 'GetAllTroopsForSide'
    Assert-Lifecycle ($true) 'Stock power expects a mission troop provider which the independent director does not use'
    $power = Find-Type $managed 'BannerlordAnimationRender.GameDirectorBattlePower'
    $total = Find-Method $power 'GetTotalTeamPower'
    $null = Single-Call $total 'TaleWorlds.MountAndBlade.Formation' 'GetFormationPower'
    $null = Single-Call $total 'TaleWorlds.MountAndBlade.CasualtyHandler' 'GetCasualtyPowerLossOfFormation'
    Assert-Lifecycle (@(Method-Calls $total | Where-Object { $_.Operand.FullName -match 'IMissionAgentSpawnLogic|GetAllTroopsForSide' }).Count -eq 0) 'Director power reads live formations and accounts for native casualty subtraction without campaign spawn logic'
    $adapter = Find-Type $managed 'BannerlordAnimationRender.GameDirectorScenarioAdapter'
    $factory = @($adapter.NestedTypes | Where-Object { $_.Name -like '<CreateBehaviors>*' })[0]
    $behaviors = Find-Method $factory 'MoveNext'
    $null = Single-Call $behaviors $power.FullName '.ctor'
    Assert-Lifecycle (@(Method-Calls $behaviors | Where-Object { $_.Operand.DeclaringType.Name -eq 'BattlePowerCalculationLogic' }).Count -eq 0) 'Only the standalone battle factory registers director battle power'
    Assert-Lifecycle (@(Method-Calls $ensureBattle | Where-Object { $_.Operand.DeclaringType.Name -eq 'TeamCollection' -and $_.Operand.Name -eq 'Add' }).Count -eq 0) 'Battle initialization reuses teams instead of duplicating them'
    $null = Single-Call $configure $logic.FullName 'EnsureBattleTeams'
    Assert-Lifecycle ($true) 'ConfigureBattle still requests delayed combat AI initialization'
    Assert-Lifecycle (@(Method-Calls $afterStart | Where-Object { $_.Operand.Name -in @('EnsureBattleTeams','AddTeamAI') }).Count -eq 0) 'AfterStart does not automatically initialize combat AI'

    Assert-Lifecycle (@(Method-Calls $afterStart | Where-Object { $_.Operand.Name -in @('StageFilm','ConfigureBattle') }).Count -eq 0) 'Film waits for scene-object startup before staging'
    $tick = Find-Method $logic 'OnMissionTick'
    $stage = Single-Call $tick $logic.FullName 'StageFilm'
    $spawn = Single-Call $tick $logic.FullName 'Spawn'
    Assert-Lifecycle ($stage.Offset -lt $spawn.Offset) 'Queued film setup runs before per-tick troop creation'
    $mission = Find-Type $game 'TaleWorlds.MountAndBlade.Mission'
    $nativeStart = Find-Method $mission 'AfterStart'
    $phaseCalls = @(
        (Single-Call $nativeStart 'TaleWorlds.MountAndBlade.MissionBehavior' 'OnBehaviorInitialize'),
        (Single-Call $nativeStart 'TaleWorlds.MountAndBlade.MissionBehavior' 'EarlyStart'),
        (Single-Call $nativeStart 'TaleWorlds.MountAndBlade.IMissionDeploymentPlan' 'Initialize'),
        (Single-Call $nativeStart 'TaleWorlds.MountAndBlade.MissionBehavior' 'AfterStart'),
        (Single-Call $nativeStart 'TaleWorlds.MountAndBlade.MissionObject' 'AfterMissionStart')
    )
    for ($i=1; $i -lt $phaseCalls.Count; $i++) {
        Assert-Lifecycle ($phaseCalls[$i-1].Offset -lt $phaseCalls[$i].Offset) "Installed native lifecycle order: $($phaseCalls[$i-1].Operand.Name) before $($phaseCalls[$i].Operand.DeclaringType.Name).$($phaseCalls[$i].Operand.Name)"
    }
    $deployment = Find-Type $game 'TaleWorlds.MountAndBlade.DeploymentPoint'
    $pointStart = Find-Method $deployment 'AfterMissionStart'
    $weapons = Find-Method $deployment 'GetWeaponsUnder'
    $null = Single-Call $pointStart $deployment.FullName 'GetWeaponsUnder'
    Assert-Lifecycle ($true) 'Native scene-object startup calls the crashing GetWeaponsUnder method'
    $first = $weapons.Body.Instructions
    Assert-Lifecycle ($first[0].Operand.Name -eq 'get_Current' -and $first[1].Operand.Name -eq 'get_Teams' -and $first[2].OpCode.Code.ToString() -eq 'Ldc_I4_0' -and $first[3].Operand.Name -eq 'get_Item') 'Native GetWeaponsUnder directly indexes Mission.Current.Teams[0] without an empty check'
    Assert-Lifecycle ($first[4].Operand.Name -eq 'get_TeamAI' -and $first[5].OpCode.Code.ToString() -eq 'Isinst' -and $first[5].Operand.Name -eq 'TeamAISiegeComponent' -and $first[8].OpCode.Code.ToString() -in @('Brfalse','Brfalse_S')) 'Native lookup already branches safely when first team has no siege AI'
    $report = [ordered]@{
        result='passed'; version=$managed.Name.Version.ToString(); checks_passed=$checks.Count; checks=$checks.ToArray()
        evidence='compiled_mod_and_installed_game_metadata_IL_with_bounded_boolean_guard_evaluation'
        guard_cases=$guards
        native_lifecycle=@($phaseCalls | ForEach-Object { [ordered]@{method=$_.Operand.FullName; il_offset=$_.Offset} })
        managed_sha256=(Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash.ToLowerInvariant()
        game_dll=[ordered]@{path=$gamePath; sha256=(Get-FileHash -LiteralPath $gamePath -Algorithm SHA256).Hash.ToLowerInvariant()}
        core_dll=[ordered]@{path=$corePath; sha256=(Get-FileHash -LiteralPath $corePath -Algorithm SHA256).Hash.ToLowerInvariant()}
        actual_game_load_verified=$false; actual_scene_start_verified=$false; actual_campaign_preservation_verified=$false
        limits='No game/native execution. IL proves the explicit guards, team setup arguments and installed callback order; real town, castle, battle and campaign entry still require gameplay acceptance.'
    }
    $reportDirectory = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ReportPath))
    [IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    Write-Output ('ScenarioLifecycle: ' + $checks.Count + ' compiled metadata/IL checks passed; no game/native execution.')
} finally { $managed.Dispose(); $game.Dispose(); $core.Dispose() }
