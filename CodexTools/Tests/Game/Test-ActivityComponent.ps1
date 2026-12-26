param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ManagedAssembly = '',
    [string]$ReportDirectory = ''
)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ActivityComponent'
if (!$ReportDirectory) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ActivityComponent' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$source = Join-Path $toolsRoot 'Source\Managed\GameDirectorActivityComponent.cs'
$fixture = Join-Path $PSScriptRoot 'ActivityComponentHarness.cs'
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $build 'ActivityComponentHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$output = @(& $dotnet @compile $source $fixture 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Activity fixture compilation failed: ' + ($output -join [Environment]::NewLine)) }
$output = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Activity fixture failed: ' + ($output -join [Environment]::NewLine)) }
$pureChecks = @($output | Where-Object { $_ -match '^PASS: ' }).Count
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'activity-component-harness.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))

# Compile the same production helper against the installed native API without
# loading/executing those assemblies. Only the scenario marker is substituted.
$api = Join-Path $build 'ActivityComponentApi.dll'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x64', '/langversion:7.3', '/warnaserror+', '/define:NATIVE_API', ('/out:' + $api))
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll','Facades\netstandard.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
foreach ($name in @('TaleWorlds.Core.dll','TaleWorlds.MountAndBlade.dll','TaleWorlds.Engine.dll','TaleWorlds.DotNet.dll','TaleWorlds.Library.dll','TaleWorlds.CampaignSystem.dll','TaleWorlds.ObjectSystem.dll')) {
    $compile += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $name))
}
$sandboxPath = Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'
$enginePath = Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'
$compile += '/reference:' + $sandboxPath
$apiOutput = @(& $dotnet @compile $source $fixture 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Activity native API compilation failed: ' + ($apiOutput -join [Environment]::NewLine)) }

Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw ('Activity IL contract failed: ' + $Message) }
    $checks.Add($Message)
}
function Calls($Method) {
    @($Method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
}
function HasCall($Method, [string]$Pattern) { return @((Calls $Method) | Where-Object { $_ -like $Pattern }).Count -gt 0 }
function LocalIndex($Instruction) {
    $code = $Instruction.OpCode.Code.ToString()
    if ($code -match '^(?:Ldloc|Stloc)_([0-3])$') { return [int]$Matches[1] }
    if ($code -in @('Ldloc','Ldloc_S','Stloc','Stloc_S')) { return [int]$Instruction.Operand.Index }
    return -1
}
function CheckHelper($Assembly) {
    $helper = $Assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorActivityComponent'
    Check ($null -ne $helper -and $helper.IsSealed -and $helper.BaseType.FullName -eq 'SandBox.CampaignAgentComponent') 'helper derives from native campaign component as sealed scoped adapter'
    $tick = $helper.Methods | Where-Object Name -eq 'OnTick'
    Check ($tick.IsPublic -and $tick.IsVirtual -and !$tick.IsNewSlot -and $tick.ReturnType.FullName -eq 'System.Void' -and $tick.Parameters.Count -eq 1 -and $tick.Parameters[0].ParameterType.FullName -eq 'System.Single') 'OnTick overrides exact native virtual slot'
    Check (@((Calls $tick)).Count -eq 0) 'helper tick never calls base tick, navigator tick or any campaign behavior'
    Check (@($helper.Methods | Where-Object Name -eq 'OnStopUsingGameObject').Count -eq 0) 'native stop-use lifecycle remains inherited'
    $ctor = $helper.Methods | Where-Object Name -eq '.ctor'
    $ctorCalls = @($ctor.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] })
    Check ($ctor.IsPrivate -and $ctorCalls.Count -eq 2 -and $ctorCalls[0].Operand.FullName -like '*CampaignAgentComponent::.ctor(TaleWorlds.MountAndBlade.Agent)' -and $ctorCalls[1].Operand.FullName -like '*CampaignAgentComponent::CreateAgentNavigator()') 'private constructor completes native navigator after base construction'
    $attach = $helper.Methods | Where-Object Name -eq 'Attach'
    foreach ($pattern in @('*GameNetwork::get_IsMultiplayer()', '*Mission::GetMissionBehavior<BannerlordAnimationRender.GameDirectorScenarioLogic>()', '*GameDirectorScenarioLogic::get_IsStandalone()', '*Agent::get_Mission()', '*Agent::GetComponent<SandBox.CampaignAgentComponent>()', '*Agent::AddComponent(TaleWorlds.MountAndBlade.AgentComponent)')) {
        Check (HasCall $attach $pattern) ('attach enforces expected scope/dependency: ' + $pattern)
    }
    $construct = @($attach.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Newobj' -and $_.Operand.DeclaringType.FullName -eq $helper.FullName })
    $publish = @($attach.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'AddComponent' })
    Check ($construct.Count -eq 1 -and $publish.Count -eq 1 -and $construct[0].Offset -lt $publish[0].Offset) 'initialized helper is constructed before AddComponent publication'
    $allCalls = @($helper.Methods | ForEach-Object { Calls $_ })
    Check (@($allCalls | Where-Object { $_ -match 'TaleWorlds\.CampaignSystem\.Campaign::|::AddBehaviorGroup|AgentBehaviorGroup.*::\.ctor' }).Count -eq 0) 'helper never creates campaign or behavior groups'
}

$sandbox = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($sandboxPath)
$engine = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($enginePath)
try {
    $agent = $engine.MainModule.Types | Where-Object FullName -eq 'TaleWorlds.MountAndBlade.Agent'
    $get = $agent.Methods | Where-Object { $_.Name -eq 'GetComponent' -and $_.GenericParameters.Count -eq 1 -and $_.Parameters.Count -eq 0 }
    Check (@($get.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Isinst' -and $_.Operand -is [Mono.Cecil.GenericParameter] }).Count -eq 1) 'native GetComponent uses generic isinst and accepts derived adapter'
    Check (!(HasCall $get '*System.Object::GetType()')) 'native GetComponent does not require exact runtime type identity'
    $component = $sandbox.MainModule.Types | Where-Object FullName -eq 'SandBox.CampaignAgentComponent'
    Check ($component.IsPublic -and !$component.IsSealed -and $component.BaseType.FullName -eq 'TaleWorlds.MountAndBlade.AgentComponent') 'installed campaign component supports subclassing'
    $ctor = $component.Methods | Where-Object { $_.Name -eq '.ctor' -and $_.Parameters.Count -eq 1 }
    Check ($ctor.IsPublic -and (HasCall $ctor '*AgentComponent::.ctor(TaleWorlds.MountAndBlade.Agent)') -and @((Calls $ctor)).Count -eq 1) 'native component constructor only initializes AgentComponent'
    $create = $component.Methods | Where-Object { $_.Name -eq 'CreateAgentNavigator' -and $_.Parameters.Count -eq 0 }
    Check ($create.IsPublic -and (HasCall $create '*AgentNavigator::.ctor(TaleWorlds.MountAndBlade.Agent)') -and (HasCall $create '*CampaignAgentComponent::set_AgentNavigator(SandBox.AgentNavigator)')) 'native factory allocates and stores ready navigator'
    $nativeTick = $component.Methods | Where-Object Name -eq 'OnTick'
    Check ($nativeTick.IsVirtual -and !$nativeTick.IsFinal -and (HasCall $nativeTick '*AgentNavigator::Tick(System.Single,System.Boolean)')) 'native component tick would enter navigator and must be overridden'
    $stop = $component.Methods | Where-Object Name -eq 'OnStopUsingGameObject'
    Check ($stop.IsVirtual -and (HasCall $stop '*Agent::get_IsAIControlled()') -and (HasCall $stop '*AgentNavigator::OnStopUsingGameObject()')) 'native inherited stop-use forwards AI actors to navigator cleanup'
    $navigator = $sandbox.MainModule.Types | Where-Object FullName -eq 'SandBox.AgentNavigator'
    $navCtor = $navigator.Methods | Where-Object { $_.Name -eq '.ctor' -and $_.Parameters.Count -eq 1 -and $_.Parameters[0].ParameterType.FullName -eq 'TaleWorlds.MountAndBlade.Agent' }
    Check ((HasCall $navCtor '*Agent::get_Mission()') -and (HasCall $navCtor '*Mission::GetMissionBehavior<SandBox.Conversation.MissionLogics.MissionConversationLogic>()')) 'navigator constructor reads mission and optional conversation behavior'
    $stored = @($navCtor.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stfld' } | ForEach-Object { $_.Operand.Name })
    foreach ($field in @('_prefabNamesForBones','_behaviorGroups','_prevPrefabs')) { Check ($stored -contains $field) ('native navigator initializes needed storage: ' + $field) }
    Check (HasCall $navCtor '*AgentNavigator::set__bodyComponents(*)') 'native navigator initializes body-component dictionary via auto-property'
    Check (@((Calls $navCtor) | Where-Object { $_ -match 'TaleWorlds\.CampaignSystem\.Campaign::|::AddBehaviorGroup|AgentBehaviorGroup.*::\.ctor\(' -and $_ -notmatch 'System.Collections.Generic.List' }).Count -eq 0) 'native navigator construction does not instantiate campaign or AI groups'
    $navTickInner = $navigator.Methods | Where-Object { $_.Name -eq 'Tick' -and $_.Parameters.Count -eq 2 }
    Check ($navTickInner.Parameters[1].IsOptional -and $navTickInner.Parameters[1].HasConstant -and $navTickInner.Parameters[1].Constant -eq $false) 'native navigator tick optional simulation argument defaults to false'
    Check (HasCall $navTickInner '*ConversationMission::get_ConversationAgents()') 'native navigator tick reads campaign conversation agents'
    $navStop = $navigator.Methods | Where-Object Name -eq 'OnStopUsingGameObject'
    Check ((HasCall $navStop '*AgentNavigator::set_TargetUsableMachine(TaleWorlds.MountAndBlade.UsableMachine)') -and @($navStop.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stfld' -and $_.Operand.Name -eq '_targetBehavior' }).Count -eq 1) 'native navigator stop clears active machine and behavior target'
    $point = $sandbox.MainModule.Types | Where-Object FullName -eq 'SandBox.Objects.AnimationPoints.AnimationPoint'
    $props = $point.Methods | Where-Object Name -eq 'SetAgentItemVisibility'
    foreach ($pattern in @('*Agent::GetComponent<SandBox.CampaignAgentComponent>()','*CampaignAgentComponent::get_AgentNavigator()','*AgentNavigator::SetPrefabVisibility(System.SByte,System.String,System.Boolean)')) { Check (HasCall $props $pattern) ('animation props require native component storage: ' + $pattern) }
} finally { $sandbox.Dispose(); $engine.Dispose() }
$apiAssembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($api)
try { CheckHelper $apiAssembly } finally { $apiAssembly.Dispose() }

$productionVerified = $false
if ($ManagedAssembly) {
    $production = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
    try {
        CheckHelper $production
        $scenario = $production.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioLogic'
        $spawn = $scenario.Methods | Where-Object Name -eq 'Spawn'
        $attach = @($spawn.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq 'BannerlordAnimationRender.GameDirectorActivityComponent' -and $_.Operand.Name -eq 'Attach' })
        $register = @($spawn.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Add' -and $_.Operand.DeclaringType.FullName -like '*GameDirectorScenarioLogic/Civilian*' })
        Check ($attach.Count -eq 1 -and $register.Count -eq 1 -and $attach[0].Offset -lt $register[0].Offset) 'ambient Spawn attaches component before registering civilian'
        $safeHandlers = @($spawn.Body.ExceptionHandlers | Where-Object { $_.HandlerType.ToString() -eq 'Catch' -and $_.TryStart.Offset -le $attach[0].Offset -and $_.TryEnd.Offset -gt $register[0].Offset })
        Check ($safeHandlers.Count -eq 1) 'attach and civilian setup share a failure cleanup catch'
        $handler = $safeHandlers[0]
        $cleanup = @($spawn.Body.Instructions | Where-Object { $_.Offset -ge $handler.HandlerStart.Offset -and ($null -eq $handler.HandlerEnd -or $_.Offset -lt $handler.HandlerEnd.Offset) })
        $fade = @($cleanup | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq 'TaleWorlds.MountAndBlade.Agent' -and $_.Operand.Name -eq 'FadeOut' })
        Check ($fade.Count -eq 1 -and $fade[0].Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1' -and $fade[0].Previous.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1') 'failed ambient initialization removes partial actor with native FadeOut true true'
        $spawnAgent = @($spawn.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq 'TaleWorlds.MountAndBlade.Mission' -and $_.Operand.Name -eq 'SpawnAgent' })
        $spawnedLocal = LocalIndex $spawnAgent[0].Next
        Check ($spawnAgent.Count -eq 1 -and $spawnedLocal -ge 0 -and (LocalIndex $attach[0].Previous.Previous.Previous) -eq $spawnedLocal -and (LocalIndex $fade[0].Previous.Previous.Previous) -eq $spawnedLocal) 'cleanup removes the same freshly spawned actor passed to Attach'
        Check (@($cleanup | Where-Object { $_.OpCode.Code.ToString() -eq 'Rethrow' }).Count -eq 1) 'spawn failure is rethrown instead of being silently accepted'
        Check (@($cleanup | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Add' }).Count -eq 0) 'failed actor is never registered by the cleanup handler'
        $productionVerified = $true
    } finally { $production.Dispose() }
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'activity-component-il-checks.txt'), ($checks -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$hashes = [ordered]@{}
foreach ($path in @($source,$fixture,$PSCommandPath,$sandboxPath,$enginePath,$ManagedAssembly)) { if ($path) { $hashes[[IO.Path]::GetFileName($path)] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() } }
$result = [ordered]@{ passed=$true; pure_checks=$pureChecks; il_checks=$checks.Count; total_checks=$pureChecks+$checks.Count; native_api_compile=$true; production_integration_verified=$productionVerified; source_and_binary_sha256=$hashes; game_assemblies_executed=$false; game_process_started=$false; native_engine_called=$false; real_gameplay_verified=$false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'activity-component-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Activity component: ' + $pureChecks + ' production-helper fixture checks and ' + $checks.Count + ' native/production IL checks passed. No game execution.')
