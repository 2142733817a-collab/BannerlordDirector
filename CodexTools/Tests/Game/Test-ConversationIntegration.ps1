param(
    [Parameter(Mandatory=$true)][string]$ManagedAssembly,
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord'
)
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$reports = Join-Path $taskTools 'Reports\ConversationCrashReview'
[IO.Directory]::CreateDirectory($reports) | Out-Null
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$condition, [string]$message) {
    if (!$condition) { throw ('Conversation integration: ' + $message) }
    $checks.Add($message)
}
function Find-Type($assembly, [string]$name) {
    $found = @($assembly.MainModule.Types | Where-Object FullName -eq $name)
    if ($found.Count -ne 1) { throw ('Missing/ambiguous type: ' + $name) }; return $found[0]
}
function Find-Method($type, [string]$name) {
    $found = @($type.Methods | Where-Object Name -eq $name)
    if ($found.Count -ne 1 -or !$found[0].HasBody) { throw ('Missing/ambiguous method: ' + $name) }; return $found[0]
}
function Calls($method, [string]$type, [string]$name) {
    @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq $type -and $_.Operand.Name -eq $name })
}

function First-Offset($method, [string]$type, [string]$name) {
    $calls = @(Calls $method $type $name)
    if (!$calls.Count) { throw ('Missing call from ' + $method.Name + ' to ' + $type + '::' + $name) }
    return $calls[0].Offset
}
function Check-Sequence($method, [string[]]$sequence) {
    $position = -1
    foreach ($step in $sequence) {
        $parts = $step -split '::'
        $next = @(Calls $method $parts[0] $parts[1] | Where-Object Offset -gt $position)
        if (!$next.Count) { throw ('Missing or out of order in ' + $method.Name + ' after IL ' + $position + ' - ' + $step) }
        $position = $next[0].Offset
    }
    $checks.Add($method.Name + ' executes in order: ' + ($sequence -join ' then '))
}
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
$native = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'))
$sandbox = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'))
try {
    $scenario = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorScenarioLogic'
    $activity = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorAmbientActivity'
    $component = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorActivityComponent'
    $runtime = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorRuntime'
    $npc = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorNpcControl'
    $agent = 'TaleWorlds.MountAndBlade.Agent'
    $navigator = 'SandBox.AgentNavigator'
    $point = Find-Type $sandbox 'SandBox.Objects.AnimationPoints.AnimationPoint'
    $tick = Find-Method $point 'Tick'
    Check (@(Calls $tick $point.FullName 'PairTick').Count -gt 0) 'installed active AnimationPoint tick reaches pairing logic'
    $pair = Find-Method $point 'PairTick'
    Check (@(Calls $pair $point.FullName 'GetPairEntityUsers').Count -eq 1) 'installed pairing asks for users even when no partner is present'
    $users = Find-Method $point 'GetPairEntityUsers'
    Check (@(Calls $users 'SandBox.Conversation.ConversationMission' 'get_OneToOneConversationAgent').Count -gt 0) 'installed pair query requires the conversation agent'
    $getter = Find-Method (Find-Type $sandbox 'SandBox.Conversation.ConversationMission') 'get_OneToOneConversationAgent'
    Check-Sequence $getter @('TaleWorlds.CampaignSystem.Campaign::get_Current','TaleWorlds.CampaignSystem.Campaign::get_ConversationManager')
    $machineTick = Find-Method (Find-Type $native 'TaleWorlds.MountAndBlade.UsableMachineAIBase') 'OnTick'
    Check (@(Calls $machineTick $agent 'UseGameObject').Count -gt 0) 'native machine AI can enter the unsafe interaction path'
    $nativeController = Find-Method (Find-Type $native $agent) 'set_Controller'
    Check (@(Calls $nativeController $agent 'SetMaximumSpeedLimit').Count -gt 0) 'native controller changes can reset maximum speed'
    $indexCache = Find-Type $native 'TaleWorlds.MountAndBlade.ActionIndexCache'
    $sentinel = @((Find-Method $indexCache '.cctor').Body.Instructions | Where-Object { $_.OpCode.Name -eq 'stsfld' -and $_.Operand.Name -eq 'act_none' })
    Check ($sentinel.Count -eq 1 -and $sentinel[0].Previous.Previous.OpCode.Name -eq 'ldc.i4.m1') 'installed act_none has index minus one and must bypass normal clip validation'

    # Standalone extras can read authored fields, never register as native
    # point users. The borrowed NPC path uses behavior groups separately.
    $ambientCalls = @(@($scenario,$activity,$component) | ForEach-Object { $_.Methods } | Where-Object HasBody | ForEach-Object { $_.Body.Instructions } | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
    Check (!($ambientCalls -match 'ConversationMission::|Campaign::|CampaignMission::|AgentNavigator::Tick|UsableMachineAIBase::Tick|::(OnUse|UseGameObject|SimulateTick|AddAgent|CreateAIBehaviorObject|IsStandingPointAvailableForAgent|set_MainAgent|SetScriptComponentToTick)\(')) 'standalone logic never takes the campaign interaction, navigator or patch path'
    Check (!($assembly.MainModule.AssemblyReferences.Name -match 'Harmony|UIExtenderEx|ButterLib|MCM')) 'no third-party runtime dependency is required for scene integration'
    $prepare = Find-Method $scenario 'PrepareAmbientNpcs'
    Check (@(Calls $prepare $activity.FullName 'Supports').Count -gt 0) 'scene discovery filters unsupported mission objects'
    $civilian = Find-Method $scenario 'TickCivilian'
    Check (@(Calls $civilian $activity.FullName 'TryStart').Count -ge 1) 'ambient tick uses the standalone point adapter'
    Check (@(Calls $civilian $activity.FullName 'Tick').Count -eq 1) 'ambient activity advances exactly once per civilian tick'
    $start = Find-Method $activity 'TryStart'
    Check-Sequence $start @('TaleWorlds.MountAndBlade.GameNetwork::get_IsMultiplayer','TaleWorlds.MountAndBlade.Mission::get_Current',($scenario.FullName + '::get_IsStandalone'),($agent + '::GetComponent'),($activity.FullName + '::Supports'),($activity.FullName + '::SupportedPoint'),'TaleWorlds.MountAndBlade.UsableMissionObject::IsDisabledForAgent','TaleWorlds.MountAndBlade.UsableMissionObject::GetUserFrameForAgent','TaleWorlds.Engine.WorldPosition::GetNavMesh',($agent + '::SetScriptedPositionAndDirection'))
    $stop = Find-Method $activity 'Release'
    Check (@(Calls $stop $navigator 'SetPrefabVisibility').Count -eq 2) 'both hands release visual attachments'
    Check (@(Calls $stop $agent 'DisableScriptedMovement').Count -eq 1) 'activity stop relinquishes movement'
    Check (@(Calls (Find-Method $scenario 'ReleaseActivity') $activity.FullName 'Release').Count -eq 1) 'scenario release reaches the active point'
    foreach ($name in @('SetAgentDirected','OnAgentRemoved','ClearAmbient')) {
        Check (@(Calls (Find-Method $scenario $name) $scenario.FullName 'ReleaseActivity').Count -gt 0) ($name + ' frees any active point')
    }

    $director = Find-Method $scenario 'SetAgentDirected'
    Check-Sequence $director @(($npc.FullName + '::CanDirect'),($npc.FullName + '::Acquire'))
    $acquireOffset = First-Offset $director $npc.FullName 'Acquire'
    $standaloneBranches = @($director.Body.Instructions | Where-Object {
        $_.OpCode.Name -in @('brtrue','brtrue.s') -and $_.Previous.Operand.Name -eq '_standalone' -and
        $_.Offset -lt $acquireOffset -and $_.Operand.Offset -gt $acquireOffset
    })
    Check ($standaloneBranches.Count -eq 1) 'standalone branch bypasses campaign behavior-group creation'
    Check-Sequence (Find-Method $npc 'Acquire') @(($navigator + '::AddBehaviorGroup'),($navigator + '::RefreshBehaviorGroups'),'SandBox.Missions.AgentBehaviors.AgentBehaviorGroup::get_IsActive',($navigator + '::ClearTarget'))
    Check-Sequence (Find-Method $npc 'Release') @(($navigator + '::RemoveBehaviorGroup'),($navigator + '::RefreshBehaviorGroups'))
    Check (@(Calls (Find-Method $scenario 'ReleaseAgent') $npc.FullName 'Release').Count -eq 1) 'per-agent cleanup releases the exact behavior group'
    Check (@(Calls (Find-Method $scenario 'OnAgentRemoved') $scenario.FullName 'ReleaseAgent').Count -eq 1) 'inactive agent cleanup releases its group'
    Check (@(Calls (Find-Method $scenario 'OnEndMission') $npc.FullName 'Release').Count -eq 1) 'mission teardown releases remaining groups'
    Check-Sequence (Find-Method $runtime 'CaptureBorrowedControl') @(($agent + '::get_Controller'),($agent + '::GetMaximumSpeedLimit'))
    Check-Sequence (Find-Method $runtime 'RestoreBorrowedControl') @(($npc.FullName + '::CanDirect'),($agent + '::set_Controller'),($agent + '::SetMaximumSpeedLimit'))
    $play = Find-Method $runtime 'PlayAction'
    Check-Sequence $play @(($runtime.FullName + '::RequireAction'),($runtime.FullName + '::CaptureBorrowedControl'),($scenario.FullName + '::SetAgentDirected'),($agent + '::set_Controller'),($agent + '::SetActionChannel'),($runtime.FullName + '::RestoreBorrowedControl'),($scenario.FullName + '::SetAgentDirected'))
    $route = Find-Method $runtime 'StartRoute'
    Check-Sequence $route @(($runtime.FullName + '::PrepareRoute'),($runtime.FullName + '::CaptureBorrowedControl'),($scenario.FullName + '::SetAgentDirected'),($runtime.FullName + '::ResumeControl'),($agent + '::set_Controller'),($agent + '::SetMaximumSpeedLimit'),($runtime.FullName + '::StopRoute'))
    foreach ($method in @($play,$route)) {
        Check (@($method.Body.ExceptionHandlers | Where-Object { $_.HandlerType.ToString() -eq 'Catch' }).Count -ge 1) ($method.Name + ' handles native failure after acquisition')
    }
    $stopAction = Find-Method $runtime 'StopAction'
    Check (@($stopAction.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldsflda' -and $_.Operand.Name -eq 'act_none' }).Count -eq 1 -and !(Calls $stopAction 'TaleWorlds.MountAndBlade.ActionIndexCache' 'get_Index')) 'action stop forwards the native stop sentinel directly'
    foreach ($name in @('StopAction','StopRoute')) {
        $method = Find-Method $runtime $name
        Check-Sequence $method @(($runtime.FullName + '::RestoreBorrowedControl'),($scenario.FullName + '::SetAgentDirected'))
        Check (@($method.Body.ExceptionHandlers | Where-Object { $_.HandlerType.ToString() -eq 'Finally' }).Count -ge 1) ($name + ' releases the group even on errors')
    }
    Check (@(Calls (Find-Method $runtime 'StopRoute') $runtime.FullName 'StopAction').Count -eq 1) 'a route releases the action started by its last step'
} finally { $assembly.Dispose(); $native.Dispose(); $sandbox.Dispose() }
$result = [ordered]@{
    passed = $true
    checks_passed = $checks.Count
    checks = $checks.ToArray()
    assembly_sha256 = (Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash
    game_assemblies_executed = $false
    actual_gameplay_verified = $false
}
[IO.File]::WriteAllText((Join-Path $reports 'conversation-integration-result.json'), ($result | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
Write-Output ('Standalone activity and NPC integration: ' + $checks.Count + ' production/vanilla IL checks passed. No game execution.')
