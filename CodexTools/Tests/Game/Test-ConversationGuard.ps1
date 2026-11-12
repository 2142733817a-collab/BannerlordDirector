param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord', [string]$ReportDirectory, [string]$ManagedAssembly)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ConversationGuardTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ConversationCrashReview' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$hook = Join-Path $toolsRoot 'Source\Managed\GameDirectorConversationGuard.cs'
$fixture = Join-Path $PSScriptRoot 'ConversationGuardHarness.cs'
$pureOutput = @()
foreach ($case in @('present', 'absent', 'changed')) {
    $directory = Join-Path $build $case
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $name = if ($case -eq 'absent') { 'UnrelatedAssembly.exe' } else { 'SandBox.exe' }
    $exe = Join-Path $directory $name
    $arguments = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
    foreach ($reference in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $arguments += '/reference:' + (Join-Path $framework $reference) }
    if ($case -eq 'changed') { $arguments += '/define:WRONG_CONTRACT' }
    $arguments += @($hook, $fixture)
    $output = @(& $dotnet @arguments 2>&1)
    if ($LASTEXITCODE -ne 0) { throw ('Conversation fixture compilation failed: ' + ($output -join [Environment]::NewLine)) }
    $output = @(& $exe 2>&1)
    if ($LASTEXITCODE -ne 0) { throw ('Conversation fixture failed: ' + ($output -join [Environment]::NewLine)) }
    $pureOutput += $output
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'conversation-guard-test-output.txt'), ($pureOutput -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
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
[IO.File]::WriteAllText($stub, 'namespace BannerlordAnimationRender { public static class SubModule { public static void Log(string message) { } } public sealed class GameDirectorScenarioLogic : TaleWorlds.MountAndBlade.MissionLogic { public bool IsStandalone { get { return false; } } } }', [Text.UTF8Encoding]::new($true))
$apiDll = Join-Path $build 'ConversationGuardApiChecks.dll'
$arguments = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $apiDll))
foreach ($reference in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'Facades\netstandard.dll')) { $arguments += '/reference:' + (Join-Path $framework $reference) }
foreach ($reference in @('TaleWorlds.Core.dll', 'TaleWorlds.MountAndBlade.dll', 'TaleWorlds.Engine.dll', 'TaleWorlds.DotNet.dll', 'TaleWorlds.Library.dll', 'TaleWorlds.CampaignSystem.dll')) { $arguments += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $reference)) }
$arguments += '/reference:' + (Join-Path $GameRoot 'Modules\Bannerlord.Harmony\bin\Win64_Shipping_Client\0Harmony.dll')
$arguments += @($hook, $stub)
$output = @(& $dotnet @arguments 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('Actual game API compilation failed: ' + ($output -join [Environment]::NewLine)) }
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($apiDll)
try {
    $type = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorConversationGuard'
    $prefix = $type.Methods | Where-Object Name -eq 'BeforeConversationAgent'
    $calls = @($prefix.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
    foreach ($scope in @('GameNetwork::get_IsMultiplayer()', 'Campaign::get_Current()', 'Mission::get_Current()', 'Mission::GetMissionBehavior<BannerlordAnimationRender.GameDirectorScenarioLogic>()', 'GameDirectorScenarioLogic::get_IsStandalone()')) {
        if (!@($calls | Where-Object { $_.EndsWith($scope) }).Count) { throw ('Missing isolation guard: ' + $scope) }
    }
    if (@($calls | Where-Object { $_ -match '::(set_|Set|Clear|Tick|PairTick|EndMission|PatchAll)' }).Count) { throw 'Conversation prefix must not mutate the campaign, mission or animation point.' }
    $install = $type.Methods | Where-Object Name -eq 'Install'
    if (@($install.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'System.Reflection.Assembly::(Load|LoadFrom|LoadFile)\(' }).Count) { throw 'Guard must not load game assemblies.' }
} finally { $assembly.Dispose() }
$integrationVerified = $false
if ($ManagedAssembly) {
    $production = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
    try {
        $frameworkType = $production.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorFramework'
        foreach ($methodName in @('Install', 'InitializeServices')) {
            $method = $frameworkType.Methods | Where-Object Name -eq $methodName
            if (@($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like '*GameDirectorConversationGuard::Install(*)' }).Count -ne 1) { throw ('Conversation guard lifecycle integration missing: ' + $methodName) }
        }
        $submoduleType = $production.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.SubModule'
        $missionInitialize = $submoduleType.Methods | Where-Object Name -eq 'OnMissionBehaviorInitialize'
        if (@($missionInitialize.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like '*GameDirectorFramework::InitializeServices(*)' }).Count -ne 1) { throw 'Mission startup must retry SandBox hooks before scene NPC use.' }
        $integrationVerified = $true
    } finally { $production.Dispose() }
}
$result = [ordered]@{ checks_passed = @($pureOutput | Where-Object { $_ -match '^PASS: ' }).Count; installed_getter_and_crash_chain_verified = $true; game_harmony_api_compile = $true; production_lifecycle_integration_verified = $integrationVerified; standalone_campaign_null_scope_verified = $true; animation_tick_suppressed = $false; hook_sha256 = (Get-FileHash -LiteralPath $hook -Algorithm SHA256).Hash.ToLowerInvariant(); sandbox_sha256 = (Get-FileHash -LiteralPath $sandboxPath -Algorithm SHA256).Hash.ToLowerInvariant(); game_assemblies_executed = $false; actual_harmony_patched = $false; actual_gameplay_verified = $false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'conversation-guard-result.json'), ($result | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
Write-Output ('Standalone conversation guard: ' + $result.checks_passed + ' pure checks passed; installed crash chain and game/Harmony API compilation verified. No game execution.')
