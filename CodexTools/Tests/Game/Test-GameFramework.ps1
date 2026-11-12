param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$AssemblyPath = '',
    [string]$FrameworkRoot = ''
)
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (!$AssemblyPath) { $AssemblyPath = Join-Path $toolsRoot 'Build\GameManaged\BannerlordAnimationRender.dll' }
if (!$FrameworkRoot) { $FrameworkRoot = Join-Path $GameRoot 'Modules' }
$cecilPath = (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
Add-Type -Path $cecilPath
function Read-Assembly([string]$Path) { [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Path) }
function Require([bool]$Condition, [string]$Message) { if (!$Condition) { throw $Message } }
function Type-Named($Assembly, [string]$Name) {
    $type = $Assembly.MainModule.Types | Where-Object { $_.FullName -eq $Name } | Select-Object -First 1
    if (!$type) { throw "Missing type: $Name" }
    $type
}
function Calls($Method, [string]$Name) {
    @($Method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like $Name })
}
$assembly = Read-Assembly $AssemblyPath
try {
    $references = @($assembly.MainModule.AssemblyReferences | ForEach-Object { $_.Name })
    foreach ($name in @('0Harmony', 'Bannerlord.ButterLib', 'Bannerlord.UIExtenderEx', 'MCMv5', 'Microsoft.Extensions.Logging.Abstractions')) {
        Require ($references -contains $name) "Built director does not actually reference $name"
    }
    $framework = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorFramework'
    $install = $framework.Methods | Where-Object Name -eq 'Install'
    Require (@(Calls $install '*HarmonyLib.Harmony::Patch(*)').Count -eq 1) 'Expected exactly one explicitly scoped Harmony patch'
    Require (@(Calls $install '*BannerlordAnimationRender.GameDirectorScenarioNpcHook::Install(*)').Count -eq 1) 'The precise borrowed-NPC hook is not installed'
    Require (@(Calls $install '*::PatchAll(*)').Count -eq 0) 'Unbounded PatchAll is not permitted'
    Require (@($install.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'GetEscapeMenuItems' }).Count -eq 1) 'Esc patch target changed'
    $cleanup = $framework.Methods | Where-Object Name -eq 'Uninstall'
    Require (@(Calls $cleanup '*HarmonyLib.Harmony::UnpatchAll(System.String)').Count -eq 1) 'Cleanup must use the scoped installed Harmony API'
    Require (@($cleanup.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'BannerlordAnimationRender.Director' }).Count -eq 1) 'Harmony cleanup must pass our owner ID explicitly'
    Require (@(Calls $cleanup '*Bannerlord.UIExtenderEx.UIExtender::Deregister(*)').Count -eq 1) 'Missing UI extender lifecycle cleanup'
    $hotkeyRead = $framework.Methods | Where-Object Name -eq 'IsOpenKeyPressed'
    Require (@(Calls $hotkeyRead '*Bannerlord.ButterLib.Extensions.IInputContextExtensions::IsHotKeyPressed*').Count -eq 1) 'Configured ButterLib hotkey is not consumed'
    $missionView = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorMissionView'
    $missionTick = $missionView.Methods | Where-Object Name -eq 'OnMissionScreenTick'
    Require (@(Calls $missionTick '*BannerlordAnimationRender.GameDirectorFramework::IsOpenKeyPressed(*)').Count -eq 1) 'Mission input does not use the configured framework hotkey'
    Require (@(Calls $missionTick '*BannerlordAnimationRender.GameDirectorDefaults::Read(*)').Count -ge 1) 'Mission camera does not consume global defaults'
    $serviceInit = $framework.Methods | Where-Object Name -eq 'InitializeServices'
    Require (@(Calls $serviceInit '*Bannerlord.ButterLib.HotKeys.HotKeyManager::CreateWithOwnCategory(*)').Count -eq 1) 'Own configurable hotkey category is missing'
    Require (@(Calls $serviceInit '*Microsoft.Extensions.Logging.ILoggerFactory::CreateLogger(*)').Count -eq 1) 'ButterLib logging provider is not used'
    Require (@(Calls $serviceInit '*BannerlordAnimationRender.GameDirectorScenarioNpcHook::Install(*)').Count -eq 1) 'SandBox late-load NPC hook retry is missing'
    $npcHook = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorScenarioNpcHook'
    $npcInstall = $npcHook.Methods | Where-Object Name -eq 'Install'
    Require (@(Calls $npcInstall '*HarmonyLib.Harmony::Patch(*)').Count -eq 1) 'Expected one precise NPC method patch'
    foreach ($literal in @('SandBox','SandBox.AgentNavigator','OwnerAgent','Tick')) {
        Require (@($npcInstall.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq $literal }).Count -eq 1) "NPC exact API contract changed: $literal"
    }
    Require (@(Calls $npcInstall '*::PatchAll(*)').Count -eq 0) 'NPC hook must not patch an entire assembly'
    $npcPrefix = $npcHook.Methods | Where-Object Name -eq 'BeforeNavigatorTick'
    Require (@(Calls $npcPrefix '*BannerlordAnimationRender.GameDirectorRuntime::IsAgentDirected(*)').Count -eq 1) 'NPC prefix must only arbitrate an explicitly directed agent'
    $postfix = $framework.Methods | Where-Object Name -eq 'AppendDirectorEntry'
    Require (@(Calls $postfix '*TaleWorlds.MountAndBlade.Mission::EndMission(*)').Count -eq 0) 'Opening director must not end the active Mission'
    Require (@(Calls $postfix '*TaleWorlds.MountAndBlade.MBGameManager::EndGame(*)').Count -eq 0) 'Opening director must not end the current game'
    Require (@($framework.Fields | Where-Object { $_.FieldType.FullName -like '*FieldInfo*' }).Count -eq 0) 'Esc integration must not poll the private DataSource field'
    $subModule = Type-Named $assembly 'BannerlordAnimationRender.SubModule'
    $log = $subModule.Methods | Where-Object Name -eq 'Log'
    Require (@(Calls $log '*BannerlordAnimationRender.GameDirectorFramework::TryLog(*)').Count -eq 1) 'Existing director diagnostics do not use the ButterLib provider'

    $settings = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorSettings'
    Require ($settings.BaseType.FullName.StartsWith('MCM.Abstractions.Base.Global.AttributeGlobalSettings`1<',[StringComparison]::Ordinal)) 'Defaults must use MCM Global scope for standalone scenes'
    $configurable = @($settings.Properties | Where-Object { @($_.CustomAttributes | Where-Object { $_.AttributeType.Namespace -eq 'MCM.Abstractions.Attributes.v2' }).Count -gt 0 })
    Require ($configurable.Count -eq 8) 'Unexpected settings count'
    foreach ($property in $configurable) {
        $attribute = $property.CustomAttributes | Where-Object { $_.AttributeType.Namespace -eq 'MCM.Abstractions.Attributes.v2' } | Select-Object -First 1
        $noRestart = @($attribute.Properties | Where-Object { $_.Name -eq 'RequireRestart' -and $_.Argument.Value -eq $false }).Count -eq 1
        Require $noRestart "Setting unexpectedly needs a restart: $($property.Name)"
    }
    $mixin = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorEscapeMixin'
    Require (@($mixin.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'Bannerlord.UIExtenderEx.Attributes.ViewModelMixinAttribute' }).Count -eq 1) 'Esc ViewModel mixin registration is missing'
    foreach ($name in @('GameDirectorEscAvailable', 'GameDirectorEscHint')) {
        Require (@($mixin.Properties | Where-Object { $_.Name -eq $name -and @($_.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'TaleWorlds.Library.DataSourceProperty' }).Count -eq 1 }).Count -eq 1) "Missing actual prefab binding: $name"
    }
    $patch = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorEscapeHintPatch'
    $attribute = $patch.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'Bannerlord.UIExtenderEx.Attributes.PrefabExtensionAttribute' } | Select-Object -First 1
    Require ($attribute.ConstructorArguments[0].Value -eq 'EscapeMenu') 'UI patch must target only the original Esc movie'
    [xml]$original = Get-Content -LiteralPath (Join-Path $GameRoot 'Modules\Native\GUI\Prefabs\EscapeMenu.xml') -Raw
    Require ($original.SelectNodes([string]$attribute.ConstructorArguments[1].Value).Count -eq 1) 'Esc hint XPath does not match exactly one current native container'
    $contentMethod = $patch.Methods | Where-Object Name -eq 'GetContent'
    $xmlText = @($contentMethod.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -like '<TextWidget*' })
    Require ($xmlText.Count -eq 1) 'Expected a single inserted bound widget'
    [xml]$hint = [string]$xmlText[0].Operand
    Require ($hint.TextWidget.Text -eq '@GameDirectorEscHint') 'Esc hint text is not data-bound'
    Require ($hint.TextWidget.IsVisible -eq '@GameDirectorEscAvailable') 'Esc hint must be conditional on this mission entry'
}
finally { $assembly.Dispose() }

# Exact live API shapes, read with Cecil only: no game assembly or bootstrap code is executed.
$native = Read-Assembly (Join-Path $GameRoot 'Modules\Native\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.GauntletUI.dll')
$butter = Read-Assembly (Join-Path $FrameworkRoot 'Bannerlord.ButterLib\bin\Win64_Shipping_Client\Bannerlord.ButterLib.dll')
$uie = Read-Assembly (Join-Path $FrameworkRoot 'Bannerlord.UIExtenderEx\bin\Win64_Shipping_Client\Bannerlord.UIExtenderEx.dll')
$mcm = Read-Assembly (Join-Path $FrameworkRoot 'Bannerlord.MBOptionScreen\bin\Win64_Shipping_Client\MCMv5.dll')
try {
    $escape = Type-Named $native 'TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu'
    $target = @($escape.Methods | Where-Object { $_.Name -eq 'GetEscapeMenuItems' -and $_.Parameters.Count -eq 0 -and !$_.IsStatic })
    Require ($target.Count -eq 1 -and $target[0].ReturnType.FullName -eq 'System.Collections.Generic.List`1<TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu.EscapeMenuItemVM>') 'Native managed Esc contract mismatch'
    $hotkey = Type-Named $butter 'Bannerlord.ButterLib.HotKeys.HotKeyManager'
    Require (@($hotkey.Methods | Where-Object { $_.Name -eq 'CreateWithOwnCategory' -and $_.IsPublic -and $_.Parameters.Count -eq 2 }).Count -eq 1) 'Missing ButterLib hotkey API'
    $uiType = Type-Named $uie 'Bannerlord.UIExtenderEx.UIExtender'
    Require (@($uiType.Methods | Where-Object { $_.Name -eq 'Register' -and $_.IsPublic -and $_.Parameters.Count -eq 1 -and $_.Parameters[0].ParameterType.FullName -eq 'System.Collections.Generic.IEnumerable`1<System.Type>' }).Count -eq 1) 'UIExtender exact-type registration API mismatch'
    Require ((Type-Named $mcm 'MCM.Abstractions.Base.Global.AttributeGlobalSettings`1').IsPublic) 'MCM global setting API is not public'
}
finally { $native.Dispose(); $butter.Dispose(); $uie.Dispose(); $mcm.Dispose() }

# Exercise hostile and saved-input normalization without loading any engine/framework code.
$policySource = Get-Content -LiteralPath (Join-Path $toolsRoot 'Source\Managed\GameDirectorSettingsPolicy.cs') -Raw
if (!('BannerlordAnimationRender.GameDirectorSettingsPolicy' -as [type])) { Add-Type -TypeDefinition $policySource }
$defaults = [BannerlordAnimationRender.GameDirectorSettingsPolicy]::Normalize($null)
Require ($defaults.FreeCameraSpeed -eq 4 -and $defaults.DefaultFieldOfView -eq 60 -and $defaults.DefaultRouteStepSeconds -eq 3) 'Missing-settings fallback changed'
$bad = New-Object BannerlordAnimationRender.GameDirectorDefaultValues
$bad.FreeCameraSpeed = [float]::NaN
$bad.FastCameraMultiplier = [float]::PositiveInfinity
$bad.DefaultFieldOfView = 200
$bad.DefaultRouteStepSeconds = -2
$bad.DefaultWalkSpeed = 100
$bad.FollowDistance = -100
$normalized = [BannerlordAnimationRender.GameDirectorSettingsPolicy]::Normalize($bad)
Require ($normalized.FreeCameraSpeed -eq 4 -and $normalized.FastCameraMultiplier -eq 3) 'Nonfinite settings must use safe defaults'
Require ($normalized.DefaultFieldOfView -eq 100 -and $normalized.DefaultRouteStepSeconds -eq [float]0.1 -and $normalized.DefaultWalkSpeed -eq 8 -and $normalized.FollowDistance -eq [float]0.5) 'Settings bounds were not enforced'
Require ($bad.DefaultWalkSpeed -eq 100 -and !$normalized.Equals($bad)) 'Normalization must snapshot rather than mutate the saved settings'
Write-Output 'Game framework checks passed: four real API integrations; exactly scoped Esc/NPC hooks; native prefab bindings; global settings bounds. No game runtime was launched.'
