param(
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\GameManaged\BannerlordAnimationRender.dll'),
    [string]$ReportDirectory = (Join-Path $PSScriptRoot '..\..\Reports\EditorGizmo-v0.8.11')
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$value,[string]$label){if(-not $value){throw "FAIL: $label"};$checks.Add($label)}
$image=[Mono.Cecil.AssemblyDefinition]::ReadAssembly([IO.Path]::GetFullPath($ManagedAssembly))
try {
    $runtime=$image.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorRuntime'
    function Method([string]$name){$found=@($runtime.Methods | Where-Object Name -eq $name);if($found.Count -ne 1){throw "Expected one method: $name"};$found[0]}
    function Calls([string]$name,[string]$pattern){[bool](@((Method $name).Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]} | ForEach-Object {$_.Operand.FullName}) -match $pattern)}
    foreach($name in @('BeginGizmoDrag','PreviewGizmoDrag','CommitGizmoDrag','CancelGizmoDrag','ReadGizmoTarget')){Check (Calls $name 'GameDirectorRuntime::AssertThread') "$name requires the Mission thread"}
    Check (Calls 'PreviewGizmoDrag' 'GameDirectorGizmoTransaction::AcceptPreview') 'preview updates provisional transaction only'
    Check (-not (Calls 'PreviewGizmoDrag' 'GameDirectorEditHistory::Push|GameDirectorGizmoTransaction::Commit')) 'preview never commits history'
    Check (Calls 'CommitGizmoDrag' 'GameDirectorGizmoTransaction::Commit') 'mouse release commits one authored edit'
    Check (Calls 'CancelGizmoDrag' 'GameDirectorRuntime::ApplyTransformSnapshot') 'cancel restores captured actor pose'
    Check (Calls 'ApplyTransformSnapshot' 'ValidateAuthoredPosition') 'authored transforms use XYZ validation'
    Check (-not (Calls 'ApplyTransformSnapshot' 'ValidateSpawnPosition')) 'authored transforms do not invoke ground-snapping spawn validation'
    Check (Calls 'ApplyTransformSnapshot' 'Agent::TeleportToPosition') 'authored XYZ reaches native SetPosition wrapper'
    Check (Calls 'ApplyTransformSnapshot' 'Agent::SetMovementDirection') 'yaw updates body movement direction as well as view direction'
    Check (Calls 'SetActorPositionHold' 'Agent::SetExcludedFromGravity') 'owned height holding uses the public gravity-exclusion API'
    foreach($name in @('SuspendDirector','DisposeSession','RemoveActor','StartRoute','CancelSceneTool','PrepareGizmoForCommand')){Check (Calls $name 'GameDirectorRuntime::CancelGizmoDrag') "$name cancels provisional drags"}
    foreach($name in @('SuspendDirector','DisposeSession')){Check (Calls $name 'ReleaseAllActorPositionHolds') "$name releases gravity holds"}
    foreach($name in @('RemoveActor','StartRoute')){Check (Calls $name 'ReleaseActorPositionHold') "$name releases the relevant actor hold"}
    Check (Calls 'Execute' 'ReleaseAllActorPositionHolds') 'successful battle start releases authored gravity holds'
    $dispatch=@((Method 'Execute').Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'GameDirectorRuntime::ExecuteStudio'})
    $release=@((Method 'Execute').Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'GameDirectorRuntime::ReleaseAllActorPositionHolds'})
    Check ($dispatch.Count -gt 0 -and $release.Count -gt 0 -and $dispatch[0].Offset -lt $release[0].Offset) 'battle-start release is after successful studio dispatch'
    Check (Calls 'Execute' 'PrepareGizmoForCommand') 'queued save load selection playback and removal enter the drag-conflict gate'
    Check (Calls 'LoadPlan' 'GroundForLoadedActor') 'elevated saved actors stage safely on valid ground'
    Check (Calls 'LoadPlan' 'ApplyTransformSnapshot') 'saved XYZ and hold are restored after staging'
    Check (-not (Calls 'TryGroundClick' 'TryTransformToolClick|TransformActor')) 'empty ground clicks no longer teleport gizmo actors'
    [IO.Directory]::CreateDirectory($ReportDirectory)|Out-Null
    [ordered]@{mode='compiled_il_contracts_only';checks_passed=$checks.Count;checks=$checks;assembly_sha256=(Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash;game_runtime_verified=$false} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $ReportDirectory 'gizmo-runtime-il.json') -Encoding utf8
    Write-Output ('Gizmo runtime IL checks passed: '+$checks.Count)
} finally {$image.Dispose()}
