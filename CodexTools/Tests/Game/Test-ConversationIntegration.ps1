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

# A bounded evaluator of this one tiny prefix. It simulates only its five
# read-only context getters and result-reference assignment. Unknown IL fails;
# no game assemblies are loaded, no Harmony patch or native call is executed.
function Trace-Prefix($method, [hashtable]$state) {
    $stack = [Collections.Generic.Stack[object]]::new()
    $locals = @{}
    $resultValue = 'sentinel'
    $instruction = $method.Body.Instructions[0]
    :trace for ($budget = 0; $budget -lt 128; $budget++) {
        $code = $instruction.OpCode.Code.ToString()
        switch ($code) {
            'Nop' { }
            'Ldnull' { $stack.Push(0) }
            'Ldc_I4_0' { $stack.Push(0) }
            'Ldc_I4_1' { $stack.Push(1) }
            'Ldarg_0' { $stack.Push('result_ref') }
            { $_ -match '^Ldloc_[0-3]$' } { $stack.Push($locals[[int]$code.Substring(6)]) }
            { $_ -match '^Stloc_[0-3]$' } { $locals[[int]$code.Substring(6)] = $stack.Pop() }
            { $_ -in @('Ldloc','Ldloc_S') } { $stack.Push($locals[$instruction.Operand.Index]) }
            { $_ -in @('Stloc','Stloc_S') } { $locals[$instruction.Operand.Index] = $stack.Pop() }
            'Ceq' { $right = $stack.Pop(); $left = $stack.Pop(); $stack.Push([int]($left -eq $right)) }
            'Cgt_Un' {
                $right = $stack.Pop(); $left = $stack.Pop()
                if ($right -ne 0) { throw 'Only the null-reference comparison is supported.' }
                $stack.Push([int]($left -ne 0))
            }
            { $_ -in @('Brfalse','Brfalse_S') } {
                if (![bool]$stack.Pop()) { $instruction = $instruction.Operand; continue trace }
            }
            { $_ -in @('Brtrue','Brtrue_S') } {
                if ([bool]$stack.Pop()) { $instruction = $instruction.Operand; continue trace }
            }
            { $_ -in @('Br','Br_S') } { $instruction = $instruction.Operand; continue trace }
            { $_ -in @('Call','Callvirt') } {
                $call = $instruction.Operand
                $identity = $call.DeclaringType.FullName + '::' + $call.Name
                switch ($identity) {
                    'TaleWorlds.MountAndBlade.GameNetwork::get_IsMultiplayer' { $stack.Push([int]$state.multiplayer) }
                    'TaleWorlds.CampaignSystem.Campaign::get_Current' { $stack.Push([int]$state.campaign) }
                    'TaleWorlds.MountAndBlade.Mission::get_Current' { $stack.Push([int]$state.mission) }
                    'TaleWorlds.MountAndBlade.Mission::GetMissionBehavior' {
                        if ($stack.Pop() -ne 1 -or $call.GenericArguments.Count -ne 1 -or $call.GenericArguments[0].FullName -ne 'BannerlordAnimationRender.GameDirectorScenarioLogic') { throw 'Unexpected mission/scenario query.' }
                        $stack.Push([int]$state.scenario)
                    }
                    'BannerlordAnimationRender.GameDirectorScenarioLogic::get_IsStandalone' {
                        if ($stack.Pop() -ne 1) { throw 'Standalone state read from null scenario.' }
                        $stack.Push([int]$state.standalone)
                    }
                    default { throw ('Unexpected prefix call: ' + $identity) }
                }
            }
            'Stind_Ref' {
                if ($stack.Pop() -ne 0 -or $stack.Pop() -ne 'result_ref') { throw 'Unexpected result mutation.' }
                $resultValue = 'null'
            }
            'Ret' { return @{ runOriginal = [bool]$stack.Pop(); result = $resultValue } }
            default { throw ('Unsupported prefix opcode; review required: ' + $code) }
        }
        $instruction = $instruction.Next
        if ($null -eq $instruction) { throw 'Prefix fell off its body.' }
    }
    throw 'Prefix analysis exceeded the bounded instruction budget.'
}

$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
$nativePath = Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'
$native = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($nativePath)
try {
    $framework = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorFramework'
    $module = Find-Type $assembly 'BannerlordAnimationRender.SubModule'
    $guard = Find-Type $assembly 'BannerlordAnimationRender.GameDirectorConversationGuard'
    $prefix = Find-Method $guard 'BeforeConversationAgent'
    foreach ($name in @('Install','InitializeServices')) {
        $method = Find-Method $framework $name
        Check ((Calls $method 'BannerlordAnimationRender.GameDirectorConversationGuard' 'Install').Count -eq 1) ('Framework.' + $name + ' wires the conversation guard')
    }
    foreach ($name in @('OnBeforeInitialModuleScreenSetAsRoot','OnMissionBehaviorInitialize')) {
        $method = Find-Method $module $name
        Check ((Calls $method 'BannerlordAnimationRender.GameDirectorFramework' 'InitializeServices').Count -eq 1) ($name + ' retries guard setup')
    }
    Check ((Calls (Find-Method $module 'OnSubModuleLoad') 'BannerlordAnimationRender.GameDirectorFramework' 'Install').Count -eq 1) 'Module load installs the managed framework'
    $uninstall = Find-Method $framework 'Uninstall'
    $reset = @($uninstall.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stsfld' -and $_.Operand.Name -eq '_conversationInstalled' })
    Check ($reset.Count -eq 1 -and $reset[0].Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0') 'Uninstall clears the guard retry state'
    $afterStart = Find-Method (Find-Type $native 'TaleWorlds.MountAndBlade.Mission') 'AfterStart'
    $moduleCallback = Calls $afterStart 'TaleWorlds.MountAndBlade.MBSubModuleBase' 'OnMissionBehaviorInitialize'
    $earlyStart = Calls $afterStart 'TaleWorlds.MountAndBlade.MissionBehavior' 'EarlyStart'
    $behaviorStart = Calls $afterStart 'TaleWorlds.MountAndBlade.MissionBehavior' 'AfterStart'
    Check ($moduleCallback.Count -eq 1 -and $earlyStart.Count -eq 1 -and $moduleCallback[0].Offset -lt $earlyStart[0].Offset) 'Guard retry precedes native mission EarlyStart'
    Check ($behaviorStart.Count -eq 1 -and $moduleCallback[0].Offset -lt $behaviorStart[0].Offset) 'Guard retry precedes scenario NPC creation in AfterStart'

    for ($mask = 0; $mask -lt 32; $mask++) {
        $state = @{ multiplayer=!!($mask-band 1); campaign=!!($mask-band 2); mission=!!($mask-band 4); scenario=!!($mask-band 8); standalone=!!($mask-band 16) }
        $ownedNoCampaign = !$state.multiplayer -and !$state.campaign -and $state.mission -and $state.scenario -and $state.standalone
        $traceResult = Trace-Prefix $prefix $state
        Check ($traceResult.runOriginal -eq !$ownedNoCampaign -and $traceResult.result -eq $(if ($ownedNoCampaign) {'null'} else {'sentinel'})) ('Compiled prefix context matrix ' + $mask)
    }
    # The getter is bypassed based on Campaign identity, never on a null manager.
    # A campaign with a missing manager deliberately retains the original getter.
    $campaignTrace = Trace-Prefix $prefix @{ multiplayer=$false; campaign=$true; mission=$true; scenario=$true; standalone=$true }
    Check ($campaignTrace.runOriginal -and $campaignTrace.result -eq 'sentinel') 'Existing campaign with any manager state retains the native getter'
    Check (@($prefix.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -match 'ConversationManager|set_|Set|Clear|Tick|PairTick|EndMission|SpawnAgent' }).Count -eq 0) 'Prefix neither queries a missing conversation manager nor mutates gameplay'
} finally { $assembly.Dispose(); $native.Dispose() }
$result = [ordered]@{ checks_passed=$checks.Count; checks=$checks; managed_sha256=(Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash.ToLowerInvariant(); native_mission_sha256=(Get-FileHash -LiteralPath $nativePath -Algorithm SHA256).Hash.ToLowerInvariant(); game_assemblies_executed=$false; actual_harmony_patched=$false; actual_gameplay_verified=$false }
[IO.File]::WriteAllText((Join-Path $reports 'conversation-integration-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Conversation integration: ' + $checks.Count + ' compiled prefix/lifecycle checks passed; no game or actual Harmony execution.')
