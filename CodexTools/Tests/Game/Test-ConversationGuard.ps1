param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ReportDirectory,
    [string]$ManagedAssembly
)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ConversationGuardTests'
if (!$ReportDirectory) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ConversationCrashReview' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$source = Join-Path $toolsRoot 'Source\Managed\GameDirectorAmbientActivity.cs'
$fixture = Join-Path $PSScriptRoot 'ConversationGuardHarness.cs'
$exe = Join-Path $build 'StandaloneActivityHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/platform:x64', '/langversion:7.3', '/warnaserror+')
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$output = @(& $dotnet @compile '/target:exe' ('/out:' + $exe) $source $fixture 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Standalone activity fixture compilation failed: ' + ($output -join [Environment]::NewLine)) }
$pure = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Standalone activity fixture failed: ' + ($pure -join [Environment]::NewLine)) }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'conversation-guard-test-output.txt'), ($pure -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))

# Confirm why a standalone mission must not enter the native pairing logic.
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$sandboxPath = Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'
$sandbox = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($sandboxPath)
try {
    $type = $sandbox.MainModule.Types | Where-Object FullName -eq 'SandBox.Conversation.ConversationMission'
    $getter = @($type.Methods | Where-Object Name -eq 'get_OneToOneConversationAgent')
    if (!$type.IsPublic -or !$type.IsAbstract -or !$type.IsSealed -or $getter.Count -ne 1 -or !$getter[0].IsPublic -or !$getter[0].IsStatic -or !$getter[0].IsSpecialName -or $getter[0].Parameters.Count -ne 0 -or $getter[0].ReturnType.FullName -ne 'TaleWorlds.MountAndBlade.Agent') { throw 'Installed conversation getter contract is unsupported.' }
    $calls = @($getter[0].Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
    foreach ($required in @('TaleWorlds.CampaignSystem.Campaign::get_Current()', 'TaleWorlds.CampaignSystem.Campaign::get_ConversationManager()', 'TaleWorlds.CampaignSystem.Conversation.ConversationManager::get_OneToOneConversationAgent()')) {
        if (@($calls | Where-Object { $_.EndsWith($required) }).Count -ne 1) { throw ('Vanilla getter assumption changed: ' + $required) }
    }
    $point = $sandbox.MainModule.Types | Where-Object FullName -eq 'SandBox.Objects.AnimationPoints.AnimationPoint'
    foreach ($methodName in @('GetPairEntityUsers', 'PairTick')) {
        $method = $point.Methods | Where-Object Name -eq $methodName
        if (!@($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like '*ConversationMission::get_OneToOneConversationAgent()' }).Count) { throw ('Expected crash caller changed: ' + $methodName) }
    }
} finally { $sandbox.Dispose() }

$stub = Join-Path $build 'ScenarioApiStub.cs'
[IO.File]::WriteAllText($stub, 'namespace BannerlordAnimationRender { public sealed class GameDirectorScenarioLogic : TaleWorlds.MountAndBlade.MissionLogic { public bool IsStandalone { get { return false; } } } public static class GameDirectorScenarioPolicy { public static bool Finite(float x) { return !float.IsInfinity(x) && !float.IsNaN(x); } } }')
$api = Join-Path $build 'StandaloneActivityApi.dll'
$component = Join-Path $toolsRoot 'Source\Managed\GameDirectorActivityComponent.cs'
$compile += '/reference:' + (Join-Path $framework 'Facades\netstandard.dll')
$compile += '/reference:' + $sandboxPath
foreach ($name in @('TaleWorlds.Core.dll','TaleWorlds.MountAndBlade.dll','TaleWorlds.Engine.dll','TaleWorlds.DotNet.dll','TaleWorlds.Library.dll','TaleWorlds.CampaignSystem.dll','TaleWorlds.ObjectSystem.dll')) {
    $compile += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $name))
}
$output = @(& $dotnet @compile '/target:library' ('/out:' + $api) $source $component $stub 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Standalone activity native API compilation failed: ' + ($output -join [Environment]::NewLine)) }
foreach ($dll in @($api, $ManagedAssembly)) {
    if (!$dll) { continue }
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
    try {
        $type = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorAmbientActivity'
        if (!$type -or !$type.IsSealed) { throw 'Missing standalone activity implementation' }
        $methods = @($type.Methods | Where-Object HasBody)
        $calls = @($methods | ForEach-Object { $_.Body.Instructions } | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
        foreach ($scope in @('GameNetwork::get_IsMultiplayer()', 'Mission::get_Current()', 'Mission::GetMissionBehavior<BannerlordAnimationRender.GameDirectorScenarioLogic>()', 'GameDirectorScenarioLogic::get_IsStandalone()', 'Agent::GetComponent<BannerlordAnimationRender.GameDirectorActivityComponent>()','GameEntity::PrefabExists(', 'AgentNavigator::SetPrefabVisibility(', 'Agent::SetActionChannel(', 'MBActionSet::CheckActionAnimationClipExists(', 'Agent::SetScriptedPositionAndDirection(')) {
            if (!($calls -like ('*' + $scope + '*'))) { throw ('Missing standalone activity call: ' + $scope) }
        }
        if ($calls -match 'Campaign::|ConversationMission::|AgentNavigator::Tick|::(UseGameObject|OnUse|SimulateTick|AddAgent|IsStandingPointAvailableForAgent|CreateAIBehaviorObject|set_MainAgent)\(') {
            throw 'Standalone activity attempted to enter campaign-dependent interaction logic'
        }
    } finally { $assembly.Dispose() }
}
$result = [ordered]@{
    checks_passed = @($pure | Where-Object { $_ -match '^PASS: ' }).Count
    original_conversation_dependency_verified = $true
    official_api_compile = $true
    production_verified = [bool]$ManagedAssembly
    sandbox_sha256 = (Get-FileHash -LiteralPath $sandboxPath -Algorithm SHA256).Hash
    source_sha256 = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    game_assemblies_executed = $false
    actual_gameplay_verified = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'conversation-guard-result.json'), ($result | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
Write-Output ('Standalone activities: ' + $result.checks_passed + ' checks, installed conversation call-chain inspection and official API compilation passed. No game execution.')
