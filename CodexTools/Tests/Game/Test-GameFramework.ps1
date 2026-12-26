param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$AssemblyPath = ''
)
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (!$AssemblyPath) { $AssemblyPath = Join-Path $toolsRoot 'Build\GameManaged\BannerlordAnimationRender.dll' }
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
    $references = @($assembly.MainModule.AssemblyReferences.Name)
    foreach ($name in @('0Harmony', 'Bannerlord.ButterLib', 'Bannerlord.UIExtenderEx', 'MCMv5', 'Microsoft.Extensions.Logging.Abstractions')) {
        Require ($references -notcontains $name) "Unexpected client dependency: $name"
    }
    $entry = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorMissionEntry'
    $attach = $entry.Methods | Where-Object Name -eq 'AttachToExistingMission'
    Require (@(Calls $attach '*MissionScreen::RegisterView(*)').Count -eq 1) 'Passive view is registered before mission screen initialization'
    Require (@(Calls $attach '*::AddMissionView(*)').Count -eq 0) 'Passive view must not be initialized twice'
    $layer = $entry.Methods | Where-Object Name -eq 'OnLayerAdded'
    Require (@(Calls $layer '*GauntletLayer::GetMovieIdentifier(*)').Count -eq 1) 'Native Esc movie lookup missing'
    Require (@(Calls $layer '*GauntletMovieIdentifier::get_DataSource(*)').Count -eq 1) 'Menu must use the public movie DataSource'
    $keys = $entry.Methods | Where-Object Name -eq 'IsOpenKeyPressed'
    Require (@(Calls $keys '*IInputContext::IsKeyPressed(*)').Count -eq 1) 'Hotkey must honor mission input restrictions'
    $view = Type-Named $assembly 'BannerlordAnimationRender.GameDirectorMissionView'
    $tick = $view.Methods | Where-Object Name -eq 'OnMissionScreenTick'
    Require (@(Calls $tick '*GameDirectorMissionEntry::IsOpenKeyPressed(*)').Count -eq 1) 'Mission hotkey is unused'
    Require (@(Calls ($view.Methods | Where-Object Name -eq 'OnMissionScreenFinalize') '*GameDirectorMissionEntry::Unbind(*)').Count -eq 1) 'Missing menu teardown'
    Require (@(Calls ($view.Methods | Where-Object Name -eq 'OnMissionScreenInitialize') '*GameDirectorMissionEntry::Bind(*)').Count -eq 1) 'Missing menu lifecycle binding'
    $module = Type-Named $assembly 'BannerlordAnimationRender.SubModule'
    Require (@(Calls ($module.Methods | Where-Object Name -eq 'OnMissionBehaviorInitialize') '*GameDirectorMissionEntry::AttachToExistingMission(*)').Count -eq 1) 'Missing passive entry installation'
    Require (@(Calls ($module.Methods | Where-Object Name -eq 'Log') '*GameDirectorDefaultValues::get_DiagnosticLogging(*)').Count -eq 1) 'Diagnostics ignore the local setting'
} finally { $assembly.Dispose() }

$native = Read-Assembly (Join-Path $GameRoot 'Modules\Native\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.GauntletUI.dll')
$client = Read-Assembly (Join-Path $GameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll')
try {
    $escape = Type-Named $native 'TaleWorlds.MountAndBlade.GauntletUI.Mission.MissionGauntletEscapeMenuBase'
    $toggle = $escape.Methods | Where-Object Name -eq 'OnEscapeMenuToggled'
    $load = @(Calls $toggle '*GauntletLayer::LoadMovie(*)')
    $add = @(Calls $toggle '*::AddLayer(*)')
    Require ($load.Count -eq 1 -and $add.Count -eq 1 -and $load[0].Offset -lt $add[0].Offset) 'Menu must be loaded before native layer notification'
    Require (@($toggle.Body.Instructions | Where-Object { $_.Operand -eq 'MissionEscapeMenu' }).Count -eq 1) 'Mission Esc layer name changed'
    $single = Type-Named $native 'TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSingleplayerEscapeMenu'
    Require (@(($single.Methods | Where-Object Name -eq '.ctor').Body.Instructions | Where-Object { $_.Operand -eq 'EscapeMenu' }).Count -eq 1) 'Native Esc movie name changed'
    $finish = (Type-Named $client 'TaleWorlds.MountAndBlade.MissionState').Methods | Where-Object Name -eq 'FinishMissionLoading'
    $registered = @(Calls $finish '*::OnMissionAfterStarting(*)')
    $started = @(Calls $finish '*Mission::AfterStart(*)')
    $loaded = @(Calls $finish '*::OnMissionLoadingFinished(*)')
    Require ($registered.Count -eq 1 -and $started.Count -eq 1 -and $loaded.Count -eq 1 -and $registered[0].Offset -lt $started[0].Offset -and $started[0].Offset -lt $loaded[0].Offset) 'Recheck mission view registration order'
} finally { $native.Dispose(); $client.Dispose() }

$folder = Join-Path $toolsRoot 'Build\EntryLifecycle'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + (& $dotnet --version).Trim() + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $folder 'MenuHarness.exe'
$compile = @($compiler,'/nologo','/noconfig','/nostdlib+','/target:exe','/platform:x64','/langversion:7.3','/warnaserror+',('/out:'+$exe))
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
& $dotnet @compile (Join-Path $toolsRoot 'Source\Managed\GameDirectorMissionEntry.cs') (Join-Path $toolsRoot 'Source\Managed\GameDirectorSettingsPolicy.cs') (Join-Path $PSScriptRoot 'MissionEntryHarness.cs')
if ($LASTEXITCODE) { throw 'Native entry lifecycle fixture compilation failed.' }
& $exe
if ($LASTEXITCODE) { throw 'Native entry lifecycle regression.' }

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
Write-Output 'Native entry metadata, public movie registration order, isolated input lifecycle and settings checks passed. No game was launched.'
