param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ReportDirectory
)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ScenarioNpcTests'
if (!$ReportDirectory) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ScenarioValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$source = Join-Path $toolsRoot 'Source\Managed\GameDirectorNpcControl.cs'
$fixture = Join-Path $PSScriptRoot 'ScenarioNpcHookHarness.cs'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/platform:x64', '/langversion:7.3', '/warnaserror+')
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$exe = Join-Path $build 'NpcControlHarness.exe'
$output = @(& $dotnet @compile '/target:exe' ('/out:' + $exe) $source $fixture 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('NPC control fixture compilation failed: ' + ($output -join [Environment]::NewLine)) }
$pure = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('NPC control fixture failed: ' + ($pure -join [Environment]::NewLine)) }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-npc-test-output.txt'), ($pure -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))

# Compile the real group against the installed official API. Only the file logger
# is substituted. Inspection below reads metadata without executing game code.
$stub = Join-Path $build 'LoggerStub.cs'
[IO.File]::WriteAllText($stub, 'namespace BannerlordAnimationRender { public static class SubModule { public static void Log(string message) { } } }')
$api = Join-Path $build 'NpcControlApi.dll'
$sandboxPath = Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'
$compile += '/reference:' + (Join-Path $framework 'Facades\netstandard.dll')
$compile += '/reference:' + $sandboxPath
foreach ($name in @('TaleWorlds.Core.dll','TaleWorlds.MountAndBlade.dll','TaleWorlds.Engine.dll','TaleWorlds.DotNet.dll','TaleWorlds.Library.dll','TaleWorlds.CampaignSystem.dll','TaleWorlds.ObjectSystem.dll')) {
    $compile += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $name))
}
$output = @(& $dotnet @compile '/target:library' ('/out:' + $api) $source $stub 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('NPC control native API compilation failed: ' + ($output -join [Environment]::NewLine)) }

Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$condition, [string]$message) {
    if (!$condition) { throw ('NPC control IL contract failed: ' + $message) }
    $checks.Add($message)
}
function Calls($method) {
    @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
}
$native = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($sandboxPath)
$managed = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($api)
try {
    $nav = $native.MainModule.Types | Where-Object FullName -eq 'SandBox.AgentNavigator'
    $add = $nav.Methods | Where-Object Name -eq 'AddBehaviorGroup'
    Check ($add.IsPublic -and $add.GenericParameters.Count -eq 1 -and (Calls $add) -match 'Activator::CreateInstance') 'AgentNavigator constructs public groups through its generic factory'
    $refresh = $nav.Methods | Where-Object Name -eq 'RefreshBehaviorGroups'
    Check ($refresh.IsPublic -and (Calls $refresh) -match 'AgentBehaviorGroup::GetScore' -and (Calls $refresh) -match 'AgentNavigator::ActivateGroup') 'original scoring selects the active group'
    $clear = $nav.Methods | Where-Object Name -eq 'ClearTarget'
    Check ($clear.IsPublic -and (Calls $clear) -match 'AgentNavigator::SetTarget') 'target clearing uses the native release path'
    foreach ($name in @('DailyBehaviorGroup','InterruptingBehaviorGroup','AlarmedBehaviorGroup')) {
        $type = $native.MainModule.Types | Where-Object FullName -eq ('SandBox.Missions.AgentBehaviors.' + $name)
        $tick = $type.Methods | Where-Object Name -eq 'Tick'
        Check ([bool]((Calls $tick) -match 'AgentBehaviorGroup::get_IsActive')) ($name + ' checks whether it is active before running behaviors')
    }
    $group = $managed.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorNpcControl'
    $ctor = $group.Methods | Where-Object Name -eq '.ctor'
    Check ($group.IsSealed -and $group.BaseType.FullName -eq 'SandBox.Missions.AgentBehaviors.AgentBehaviorGroup' -and $ctor.IsPublic -and $ctor.Parameters.Count -eq 2 -and $ctor.Parameters[0].ParameterType.FullName -eq 'SandBox.AgentNavigator' -and $ctor.Parameters[1].ParameterType.FullName -eq 'TaleWorlds.MountAndBlade.Mission') 'group exposes the exact native constructor'
    $acquire = $group.Methods | Where-Object Name -eq 'Acquire'
    $release = $group.Methods | Where-Object Name -eq 'Release'
    foreach ($expected in @('GameDirectorNpcControl::CanDirect','Agent::GetComponent<SandBox.CampaignAgentComponent>','AgentNavigator::AddBehaviorGroup<BannerlordAnimationRender.GameDirectorNpcControl>','AgentNavigator::RefreshBehaviorGroups','AgentNavigator::ClearTarget','GameDirectorNpcControl::Release')) {
        Check ([bool]((Calls $acquire) -match $expected)) ('acquisition contains ' + $expected)
    }
    Check ([bool]((Calls $release) -match 'AgentNavigator::RemoveBehaviorGroup<BannerlordAnimationRender.GameDirectorNpcControl>')) 'release removes only the director group'
    $all = @($group.Methods | ForEach-Object { Calls $_ })
    Check (!($all -match 'System.Reflection|::(set_MainAgent|set_Controller|RemoveComponent|AddComponent|FadeOut|Die|EndMission|Patch|Unpatch)\(')) 'group never replaces NPC components, controllers or methods'
} finally { $native.Dispose(); $managed.Dispose() }
$result = [ordered]@{
    pure_checks = @($pure | Where-Object { $_ -match '^PASS: ' }).Count
    official_api_compile = $true
    metadata_checks = $checks.ToArray()
    source_sha256 = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    sandbox_sha256 = (Get-FileHash -LiteralPath $sandboxPath -Algorithm SHA256).Hash
    game_assemblies_executed = $false
    actual_gameplay_verified = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-npc-result.json'), ($result | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
Write-Output ('NPC arbitration: ' + $result.pure_checks + ' behavior checks, ' + $checks.Count + ' IL checks and official API compilation passed. No game execution.')
