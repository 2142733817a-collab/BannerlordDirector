param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord', [string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ScenarioNpcTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ScenarioValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$hook = Join-Path $toolsRoot 'Source\Managed\GameDirectorScenarioNpcHook.cs'
$fixture = Join-Path $PSScriptRoot 'ScenarioNpcHookHarness.cs'
$pureOutput = @()
foreach ($name in @('SandBox', 'ScenarioNpcAbsentHarness')) {
    $exe = Join-Path $build ($name + '.exe')
    $args = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
    foreach ($reference in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $args += '/reference:' + (Join-Path $framework $reference) }
    $args += @($hook, $fixture)
    $output = @(& $dotnet @args 2>&1); $code = $LASTEXITCODE
    if ($code -ne 0) { throw ('NPC pure fixture compilation failed: ' + ($output -join [Environment]::NewLine)) }
    $output = @(& $exe 2>&1); $code = $LASTEXITCODE
    $pureOutput += $output
    if ($code -ne 0) { throw ('NPC pure fixture failed: ' + ($output -join [Environment]::NewLine)) }
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-npc-test-output.txt'), ($pureOutput -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
# Read SandBox metadata only; no game DLL is loaded or executed.
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$sandboxPath = Join-Path $GameRoot 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'
$sandbox = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($sandboxPath)
try {
    $navigator = $sandbox.MainModule.Types | Where-Object FullName -eq 'SandBox.AgentNavigator'
    $owner = $navigator.Fields | Where-Object Name -eq 'OwnerAgent'
    $tick = @($navigator.Methods | Where-Object { $_.Name -eq 'Tick' -and $_.Parameters.Count -eq 2 -and $_.Parameters[0].ParameterType.FullName -eq 'System.Single' -and $_.Parameters[1].ParameterType.FullName -eq 'System.Boolean' })
    if (!$navigator.IsPublic -or !$owner.IsPublic -or !$owner.IsInitOnly -or $owner.IsStatic -or $owner.FieldType.FullName -ne 'TaleWorlds.MountAndBlade.Agent' -or $tick.Count -ne 1 -or !$tick[0].IsPublic -or $tick[0].IsStatic -or $tick[0].ReturnType.FullName -ne 'System.Void') { throw 'Installed SandBox navigator contract is unsupported.' }
} finally { $sandbox.Dispose() }
# Compile the real hook against actual game/Harmony API metadata only.
$stub = Join-Path $build 'RuntimeApiStub.cs'
[IO.File]::WriteAllText($stub, 'using TaleWorlds.MountAndBlade; namespace BannerlordAnimationRender { public static class SubModule { public static void Log(string message) { } } public sealed class GameDirectorRuntime { public static GameDirectorRuntime TryGet(Mission mission) { return null; } public bool IsAgentDirected(Agent agent) { return false; } } }', [Text.UTF8Encoding]::new($true))
$apiDll = Join-Path $build 'ScenarioNpcApiChecks.dll'
$args = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $apiDll))
foreach ($reference in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'Facades\netstandard.dll')) { $args += '/reference:' + (Join-Path $framework $reference) }
foreach ($reference in @('TaleWorlds.Core.dll', 'TaleWorlds.MountAndBlade.dll', 'TaleWorlds.Engine.dll', 'TaleWorlds.DotNet.dll', 'TaleWorlds.Library.dll')) { $args += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $reference)) }
$args += '/reference:' + (Join-Path $GameRoot 'Modules\Bannerlord.Harmony\bin\Win64_Shipping_Client\0Harmony.dll')
$args += @($hook, $stub)
$apiOutput = @(& $dotnet @args 2>&1); $code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-npc-api-build-output.txt'), ($apiOutput -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($code -ne 0) { throw 'NPC hook does not compile against installed game/Harmony APIs.' }
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($apiDll)
try {
    $type = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioNpcHook'
    $prefix = $type.Methods | Where-Object Name -eq 'BeforeNavigatorTick'
    $calls = @($prefix.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
    if (@($calls | Where-Object { $_ -like '*GameDirectorRuntime::TryGet(*)' }).Count -ne 1 -or @($calls | Where-Object { $_ -like '*GameDirectorRuntime::IsAgentDirected(*)' }).Count -ne 1) { throw 'NPC suppression must be scoped to the exact mission runtime and its directed-agent predicate.' }
    if (@($calls | Where-Object { $_ -match '::(set_Controller|SetScriptedPosition|DisableScriptedMovement|FadeOut|Die|Kill|EndMission|PatchAll)\(' }).Count) { throw 'NPC arbitration must not mutate an agent or mission.' }
    $install = $type.Methods | Where-Object Name -eq 'Install'
    $reflectionStrings = @($install.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' } | ForEach-Object Operand)
    foreach ($exact in @('SandBox', 'SandBox.AgentNavigator', 'OwnerAgent', 'Tick')) { if ($reflectionStrings -notcontains $exact) { throw ('Missing exact NPC contract name: ' + $exact) } }
    if (@($install.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'System.Reflection.Assembly::(Load|LoadFrom|LoadFile)\(' }).Count) { throw 'NPC hook must not load a game assembly itself.' }
} finally { $assembly.Dispose() }
$result = [ordered]@{ checks_passed = @($pureOutput | Where-Object { $_ -match '^PASS: ' }).Count; installed_navigator_metadata_verified = $true; game_harmony_api_compile = $true; mutation_free_scoped_prefix_verified = $true; hook_sha256 = (Get-FileHash -LiteralPath $hook -Algorithm SHA256).Hash.ToLowerInvariant(); sandbox_sha256 = (Get-FileHash -LiteralPath $sandboxPath -Algorithm SHA256).Hash.ToLowerInvariant(); game_assemblies_executed = $false; actual_harmony_patched = $false; native_called = $false; actual_gameplay_verified = $false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'scenario-npc-result.json'), ($result | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
Write-Output ('NPC arbitration: ' + $result.checks_passed + ' pure checks passed; exact installed navigator metadata and game/Harmony compilation passed. No game execution or actual Harmony patch.')
