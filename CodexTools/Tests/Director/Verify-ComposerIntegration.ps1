param(
 [string]$ManagedAssembly=(Join-Path $PSScriptRoot '..\..\Build\Managed\BannerlordAnimationRender.dll'),
 [string]$ReportDirectory=(Join-Path $PSScriptRoot '..\..\Reports\ComposerIntegrationValidation')
)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
[IO.Directory]::CreateDirectory($ReportDirectory)|Out-Null
$checks=[Collections.Generic.List[string]]::new()
function Check([bool]$value,[string]$name) { if(-not $value){throw ('FAIL: '+$name)}; $checks.Add($name) }
function Types($types){foreach($type in $types){$type; Types $type.NestedTypes}}
function Refs($method){if($method.HasBody){@($method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]}|ForEach-Object {$_.Operand})}}
function Reach($entry,[bool]$executorDispatch=$false){
 $pending=[Collections.Generic.Stack[object]]::new(); $seen=[Collections.Generic.HashSet[string]]::new(); $pending.Push($entry)
 while($pending.Count-gt 0){$method=$pending.Pop();if(-not $seen.Add($method.FullName)){continue}
  foreach($ref in @(Refs $method)){
   $ref
   $name=$ref.FullName;if($ref-is [Mono.Cecil.GenericInstanceMethod]){$name=$ref.ElementMethod.FullName}
   if($methods.ContainsKey($name)){$pending.Push($methods[$name])}
   if($executorDispatch-and $ref.DeclaringType.FullName-eq 'BannerlordAnimationRender.IDirectorExecutor'){
    $override=$director.Methods|Where-Object {$_.Name-eq ('BannerlordAnimationRender.IDirectorExecutor.'+$ref.Name)}
    if($null-ne $override){$pending.Push($override)}
   }
  }
 }
}
function Method($type,[string]$name){$value=@($type.Methods|Where-Object Name -eq $name); if($value.Count-ne 1){throw "Method must be unique: $($type.FullName)::$name"};$value[0]}
function HasCall($method,[string]$pattern){[bool](@(Refs $method).FullName-match $pattern)}
function HandlerRefs($method,[string]$handlerType){
 foreach($handler in $method.Body.ExceptionHandlers|Where-Object HandlerType -eq $handlerType){
  foreach($ins in $method.Body.Instructions){if($ins.Offset-ge $handler.HandlerStart.Offset-and ($null-eq $handler.HandlerEnd-or $ins.Offset-lt $handler.HandlerEnd.Offset)-and $ins.Operand-is [Mono.Cecil.MethodReference]){$ins.Operand}}
 }
}
$assemblyPath=[IO.Path]::GetFullPath($ManagedAssembly)
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($assemblyPath)
try {
 $types=@(Types $assembly.MainModule.Types);$methods=@{};foreach($method in $types.Methods){$methods[$method.FullName]=$method}
 $director=$types|Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorScript'
 $composer=$types|Where-Object FullName -eq 'BannerlordAnimationRender.EditorCharacterComposer'
 $preview=$types|Where-Object FullName -eq 'BannerlordAnimationRender.EditorCharacterPreview'
 $runtime=$types|Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorRuntime'
 $service=$types|Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorService'
 $module=$types|Where-Object FullName -eq 'BannerlordAnimationRender.SubModule'
 Check ($null-ne $director-and $null-ne $composer-and $null-ne $preview-and $null-ne $runtime-and $null-ne $service) 'Production director, composer, preview, runtime and service exist'
 $tick=Method $director 'OnEditorTick';$ui=Method $module 'OnPanelDataRequested';$handle=Method $service 'Handle'
 Check ($tick.IsVirtual-and -not $tick.IsNewSlot-and $director.BaseType.FullName-eq 'TaleWorlds.Engine.ScriptComponentBehavior') 'Actual editor tick override remains official script callback'
 Check (HasCall $tick 'EditorDirectorRuntime::Pump\(') 'Actual editor tick reaches runtime Pump'
 Check ((HasCall $tick 'Thread::get_CurrentThread')-and (HasCall $tick 'Thread::get_ManagedThreadId')) 'Editor callback checks managed thread identity before dispatch'
 Check ((HasCall $tick 'Scene::IsEditorScene')-and @($tick.Body.Instructions|Where-Object {$_.Operand-is [Mono.Cecil.FieldReference]-and $_.Operand.FullName-match 'MBEditor::_editorScene'}).Count-gt 0) 'Editor callback verifies current native editor scene'
 $uiRefs=@(Reach $ui)+@(Reach $handle)
 Check (@($uiRefs|Where-Object {$_.DeclaringType.FullName-match '^TaleWorlds\.'-or $_.DeclaringType.FullName-eq 'BannerlordAnimationRender.IDirectorExecutor'}).Count-eq 0) 'Actual panel data callback and JSON service cannot reach game APIs or executor'
 $tickRefs=@(Reach $tick $true)
 Check ([bool]($tickRefs.FullName-match 'EditorCharacterComposer::Advance\(')) 'Editor tick dispatch reaches composer bootstrap/catalog advance'
 Check ([bool]($tickRefs.FullName-match 'EditorCharacterComposer::Create\(')) 'Editor tick dispatch reaches equipped character creation'
 Check ([bool]($tickRefs.FullName-match 'EditorCharacterPreview::AdvanceAnimationCatalog\(')) 'Actual editor tick reaches per-character animation mapping advance'
 Check ([bool]($tickRefs.FullName-match 'Path::GetFrameForDistance\(')) 'Editor tick dispatch reaches original Path frame sampling'
 $read=Method $runtime 'ReadResources';$readRefs=@(Reach $read)
 Check (@($readRefs|Where-Object {$_.DeclaringType.FullName-match '^TaleWorlds\.'}).Count-eq 0) 'Resource page reads reach pure copied catalog data only'
 $catalog=Method $composer 'get_Catalog'
 Check (@(Refs $catalog).Count-eq 0) 'Composer Catalog getter returns copied-data catalog without calls'
 $create=Method $composer 'Create';$createRefs=@(Refs $create)
 Check (@($createRefs|Where-Object FullName -Match 'Equipment::Clone').Count-eq 1-and @($createRefs|Where-Object FullName -Match 'Equipment::IsItemFitsToSlot').Count-eq 1) 'Character creation clones template equipment and checks slot fit'
 Check (HasCall $create 'TaleWorlds.MountAndBlade.View.AgentVisuals::Create') 'Character creation uses official AgentVisuals construction'
 Check (HasCall (Method $preview 'GetSkeleton') 'MBAgentVisuals::GetSkeleton') 'Character skeleton comes from visual handle'
 Check (HasCall (Method $director 'SkeletonOf') 'EditorCharacterPreview::GetSkeleton') 'Director animation getter routes character to visual skeleton'
 $advance=Method $composer 'Advance'
 Check (@(Refs $advance|Where-Object FullName -Match 'GameManagerBase::DoLoadingForGameManager').Count-eq 1) 'Composer has one official loading callsite per tick, no synchronous loading loop'
 Check ((HasCall $advance 'EditorCharacterComposer::EnsureThread')-and (HasCall $create 'EditorCharacterComposer::EnsureThread')) 'Composer advance and creation enforce original callback thread'
 $all=@($director.Methods+$composer.Methods+$preview.Methods|ForEach-Object {Refs $_})
 Check (@($all|Where-Object {$_.DeclaringType.FullName-match '^TaleWorlds.MountAndBlade.(Mission|Agent)$'}).Count-eq 0) 'Composer/director use no Mission or simulated Agent APIs'
 Check (@($all|Where-Object FullName -Match 'TaleWorlds.Core.Game::(CreateGame|Destroy)').Count-eq 0) 'Composer never manually creates or destroys a global Game'
 $release=Method $preview 'ReleaseVisuals'
 Check ([bool]((HandlerRefs $release 'Finally').FullName-match 'NativeObject::ManualInvalidate')) 'Visual reset guarantees invalidation in finally'
 $clear=Method $director 'ClearOwned'
 Check ((HasCall $clear 'EditorDirectorScript::IsLive')-and [bool]((HandlerRefs $clear 'Finally').FullName-match 'GameEntity::Remove')) 'Owned cleanup validates liveness and removes entity in finally'
 $createCharacter=Method $director 'CreateCharacter'
 Check ([bool]((HandlerRefs $createCharacter 'Finally').FullName-match 'GameEntity::Remove')) 'Character adoption failure still removes entity after reset failure'
 $refresh=Method $director 'RefreshLiveEntities'
 Check ((HasCall $refresh 'EditorCharacterPreview::ForgetVisuals')-and -not (HasCall $refresh 'EditorCharacterPreview::ReleaseVisuals')) 'Stale scene entity cleanup only forgets wrappers, never touches dead native visuals'
 $start=Method $director 'StartRoute';$update=Method $director 'UpdateRoute'
 Check ((HasCall $start 'EditorDirectorScript::GetOwned')-and (HasCall $start 'Mat3::GetScaleVector')) 'Route startup validates own live target and retains actor scale'
 Check ((HasCall $update 'Path::GetVersion')-and (HasCall $update 'Path::GetFrameForDistance')-and (HasCall $update 'Mat3::ApplyScaleLocal')) 'Route samples original Path and revalidates version while preserving scale'
 $catchInstructions=@();foreach($h in $update.Body.ExceptionHandlers|Where-Object HandlerType -eq 'Catch'){$catchInstructions+=@($update.Body.Instructions|Where-Object {$_.Offset-ge $h.HandlerStart.Offset-and ($null-eq $h.HandlerEnd-or $_.Offset-lt $h.HandlerEnd.Offset)})}
 Check ($catchInstructions.Count-gt 0-and @($catchInstructions|Where-Object {$_.OpCode.Name-in @('throw','rethrow')}).Count-eq 0) 'Per-object route failure is contained instead of faulting the whole controller'
 $allows=Method $preview 'AllowsAnimation';$compatibleGetter=Method $preview 'get_AnimationCatalog'
 Check (@(Reach $allows|Where-Object {$_.DeclaringType.FullName-match '^TaleWorlds\.'}).Count-eq 0-and @(Refs $compatibleGetter).Count-eq 0) 'Compatibility predicate and actor animation catalog read copied data only'
 $previewConstructor=Method $preview '.ctor';$constructorRefs=@(Reach $previewConstructor)
 Check (@($constructorRefs|Where-Object {$_.DeclaringType.FullName-match '^TaleWorlds\.'}).Count-eq 0) 'Preview construction prepares copied candidates without native animation lookup'
 Check ((HasCall $allows 'EditorResourceCatalog::get_State')-and @($allows.Body.Instructions|Where-Object {$_.OpCode.Name-eq 'ldstr'-and $_.Operand-eq 'ready'}).Count-eq 1) 'Compatibility predicate rejects incomplete and failed animation catalogs'
 $batch=Method $preview 'AdvanceAnimationCatalog';$map=Method $preview 'MapAnimationCandidate'
 Check ((HasCall $batch 'Thread::get_ManagedThreadId')-and (HasCall $batch 'Stopwatch::StartNew')-and (HasCall $batch 'Stopwatch::get_Elapsed')-and @($batch.Body.Instructions|Where-Object {$_.OpCode.Name-eq 'ldc.i4.s'-and [int]$_.Operand-eq 64}).Count-eq 1-and @($batch.Body.Instructions|Where-Object {$_.OpCode.Name-eq 'ldc.r8'-and [double]$_.Operand-eq 4}).Count-eq 1) 'Actor mapping advance uses editor thread, 64-candidate cap and approximate 4 ms timer'
 Check (@(Refs $batch|Where-Object FullName -Match 'MBAnimation::GetNumActionCodes').Count-eq 1-and @(Refs $batch|Where-Object FullName -Match 'MBAnimation::GetNumAnimations').Count-eq 1-and @($batch.Body.Instructions|Where-Object {$_.OpCode.Name-eq 'ldfld'-and $_.Operand.Name-in @('_codeCount','_animationCount')}).Count-ge 4) 'Actor mapping advance rechecks resource counts against cached bounds'
 $batchCatch=@();foreach($h in $batch.Body.ExceptionHandlers|Where-Object HandlerType -eq 'Catch'){$batchCatch+=@($batch.Body.Instructions|Where-Object {$_.Offset-ge $h.HandlerStart.Offset-and ($null-eq $h.HandlerEnd-or $_.Offset-lt $h.HandlerEnd.Offset)})}
 Check ($batchCatch.Count-gt 0-and @($batchCatch|Where-Object {$_.OpCode.Name-in @('throw','rethrow')}).Count-eq 0-and @($batchCatch|Where-Object {$_.Operand-is [Mono.Cecil.MethodReference]-and $_.Operand.FullName-match 'FailAnimationCatalog'}).Count-eq 1) 'Animation mapping failure is contained within the individual character'
 $xml=Method $preview 'ReadNativeActionNames';$xmlRefs=@(Reach $xml)
 Check (@($xmlRefs|Where-Object {$_.DeclaringType.FullName-match '^TaleWorlds\.'}).Count-eq 0) 'Once-only stock action XML parse is pure candidate data, without native registration probes'
 $mapCallers=@($types.Methods|Where-Object HasBody|ForEach-Object {$method=$_;foreach($ref in @(Refs $method)){if($ref.FullName-eq $map.FullName){$method}}})
 Check ($mapCallers.Count-eq 1-and $mapCallers[0].FullName-eq $batch.FullName) 'Native candidate mapping can be called only from the budgeted editor advance'
 $play=Method $director 'PlayAnimationOn'
 $guard=@($play.Body.Instructions|Where-Object {$_.Operand-is [Mono.Cecil.MethodReference]-and $_.Operand.FullName-match 'EditorCharacterPreview::AllowsAnimation'})
 $set=@($play.Body.Instructions|Where-Object {$_.Operand-is [Mono.Cecil.MethodReference]-and $_.Operand.FullName-match 'SetAnimationAtChannel'})
 Check ($guard.Count-eq 1-and $set.Count-eq 1-and $guard[0].Offset-lt $set[0].Offset) 'Actor compatibility predicate occurs before native animation assignment'
 $routeGuards=@($start.Body.Instructions|Where-Object {$_.Operand-is [Mono.Cecil.MethodReference]-and $_.Operand.FullName-match 'EditorCharacterPreview::AllowsAnimation'})
 $routeDispatch=@($start.Body.Instructions|Where-Object {$_.Operand-is [Mono.Cecil.MethodReference]-and $_.Operand.FullName-match 'EditorDirectorScript::UpdateRoute'})
 Check ($routeGuards.Count-eq 1-and $routeDispatch.Count-eq 1-and $routeGuards[0].Offset-lt $routeDispatch[0].Offset) 'Route startup validates actor animation before first frame/action dispatch'
 Check (HasCall (Method $director 'BannerlordAnimationRender.IDirectorExecutor.Capture') 'EditorCharacterPreview::get_AnimationCatalog') 'Actor-specific compatible catalog is published from editor capture'
 $published=$types|Where-Object FullName -eq 'BannerlordAnimationRender.DirectorPublishedState'
 $targetCatalogField=$published.Fields|Where-Object Name -eq 'TargetAnimationCatalogs'
 Check ($null-ne $targetCatalogField-and $targetCatalogField.FieldType.FullName-eq 'System.Collections.Generic.Dictionary`2<System.String,BannerlordAnimationRender.EditorResourceCatalog>') 'Published target catalogs hold only string-keyed copied-data catalogs'
 $result=[ordered]@{mode='read_only_cecil_il_no_game_or_ui_execution';managed_image=$assemblyPath;managed_sha256=(Get-FileHash -LiteralPath $assemblyPath -Algorithm SHA256).Hash.ToLowerInvariant();checks_passed=$checks.Count;checks=$checks.ToArray();actual_editor_behavior_verified=$false;windows_read=$false;process_memory_read=$false}
 [IO.File]::WriteAllText((Join-Path $ReportDirectory 'composer-integration-result.json'),($result|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($true))
 Write-Output ('ComposerIntegration: '+$checks.Count+' static IL checks passed; no game/Native/UI executed.')
} finally {$assembly.Dispose()}
