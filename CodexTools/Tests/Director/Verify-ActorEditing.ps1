param(
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\Managed\BannerlordAnimationRender.dll'),
    [string]$ReportDirectory = (Join-Path $PSScriptRoot '..\..\Reports\ActorEditingValidation')
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$value, [string]$name) { if (-not $value) { throw ('FAIL: ' + $name) }; $checks.Add($name) }
function AllTypes($types) { foreach ($type in $types) { $type; AllTypes $type.NestedTypes } }
function References($method) {
    if ($method.HasBody) { @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand }) }
}
function OneMethod($type, [string]$name, [int]$parameterCount = -1) {
    $found = @($type.Methods | Where-Object { $_.Name -eq $name -and ($parameterCount -lt 0 -or $_.Parameters.Count -eq $parameterCount) })
    if ($found.Count -ne 1) { throw ('Expected one production method: ' + $type.FullName + '::' + $name) }
    $found[0]
}
function Calls($method, [string]$pattern) { [bool](@(References $method).FullName -match $pattern) }
function Reach($entry, [bool]$dispatchExecutor = $false) {
    $pending = [Collections.Generic.Stack[object]]::new()
    $seen = [Collections.Generic.HashSet[string]]::new()
    $pending.Push($entry)
    while ($pending.Count -gt 0) {
        $method = $pending.Pop()
        if (-not $seen.Add($method.FullName)) { continue }
        foreach ($reference in @(References $method)) {
            $reference
            $key = $reference.FullName
            if ($reference -is [Mono.Cecil.GenericInstanceMethod]) { $key = $reference.ElementMethod.FullName }
            if ($methods.ContainsKey($key)) { $pending.Push($methods[$key]) }
            if ($dispatchExecutor -and $reference.DeclaringType.FullName -eq 'BannerlordAnimationRender.IDirectorExecutor') {
                foreach ($implementation in @($director.Methods | Where-Object Name -eq ('BannerlordAnimationRender.IDirectorExecutor.' + $reference.Name))) {
                    $pending.Push($implementation)
                }
            }
        }
    }
}
function InstructionsCalling($method, [string]$pattern) {
    @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match $pattern })
}
function HasField($method, [string]$pattern) {
    [bool](@($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.FullName -match $pattern }).Count -gt 0)
}
function PreviousIntegerConstants($instruction, [int]$count) {
    $values = [Collections.Generic.List[int]]::new(); $current = $instruction.Previous
    while ($null -ne $current -and $values.Count -lt $count) {
        if ($current.OpCode.Name -eq 'nop') { $current = $current.Previous; continue }
        if ($current.OpCode.Name -match '^ldc.i4.([0-8])$') { $values.Add([int]$Matches[1]) }
        elseif ($current.OpCode.Name -in @('ldc.i4', 'ldc.i4.s')) { $values.Add([int]$current.Operand) }
        else { break }
        $current = $current.Previous
    }
    $values.ToArray()
}
$path = [IO.Path]::GetFullPath($ManagedAssembly)
$image = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
try {
    $types = @(AllTypes $image.MainModule.Types)
    $methods = @{}; foreach ($method in $types.Methods) { $methods[$method.FullName] = $method }
    $actor = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorCharacterActorScript'
    $composer = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorCharacterComposer'
    $preview = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorCharacterPreview'
    $director = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorScript'
    $bootstrap = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorBootstrap'
    $placement = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorSpawnPlacement'
    $module = $types | Where-Object FullName -eq 'BannerlordAnimationRender.SubModule'
    $runtime = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorRuntime'
    $service = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorService'
    Check (@($actor, $composer, $preview, $director, $bootstrap, $placement, $module, $runtime, $service | Where-Object { $null -eq $_ }).Count -eq 0) 'Compiled actor, composer, director, bootstrap and pure placement types exist'

    $publicFields = @($actor.Fields | Where-Object { $_.IsPublic -and -not $_.IsStatic })
    $expectedNames = @('CharacterTemplate', 'HeadEquipment', 'BodyEquipment', 'LegEquipment', 'GlovesEquipment', 'CapeEquipment', 'Weapon0', 'Weapon1', 'Weapon2', 'Weapon3')
    Check ($publicFields.Count -eq 10 -and @($publicFields | Where-Object { $_.FieldType.FullName -ne 'System.String' -or $_.IsInitOnly -or $_.Name -notin $expectedNames }).Count -eq 0) 'Actual editor marker serializes exactly template and nine public string selections'
    Check (@($actor.Fields | Where-Object { $_.IsPublic -and ($_.FieldType.FullName -match '^TaleWorlds\.|System.UIntPtr|System.IntPtr|\[\]') }).Count -eq 0) 'Marker exposes no native pointer, visual or mutable array as an editable field'
    Check (@($preview.Fields | Where-Object { $_.FieldType.FullName -eq 'TaleWorlds.MountAndBlade.View.AgentVisuals' -and $_.IsPrivate -and -not $_.IsStatic }).Count -eq 1) 'Generated AgentVisuals handle remains private in the preview owner'
    Check ($actor.BaseType.FullName -eq 'TaleWorlds.Engine.ScriptComponentBehavior') 'Marker remains an official scene script component'
    $actorTick = OneMethod $actor 'OnEditorTick'; $actorInit = OneMethod $actor 'OnEditorInit'; $removed = OneMethod $actor 'OnRemoved'
    Check ($actorTick.IsVirtual -and -not $actorTick.IsNewSlot -and (Calls $actorTick 'EditorCharacterActorScript::RegisterPrepared')) 'Copy registration starts in the actual overridden editor tick'
    Check (-not (Calls (OneMethod $actor '.ctor') 'EditorCharacterActorScript::RegisterPrepared') -and -not (Calls $actorInit 'EditorCharacterActorScript::RegisterPrepared')) 'Construction and initialization defer registration until fields can be copied'
    Check ((HasField $actorInit '::_removed') -and (Calls $actorInit 'EditorCharacterActorScript::set_Suppressed')) 'Editor reinitialization restores private removal and suppression state for undo reuse'
    Check ((HasField $removed '::_removed') -and (Calls $removed 'HashSet`1<BannerlordAnimationRender.EditorCharacterActorScript>::Remove')) 'Removing a marker unregisters it from the private registry'
    $equipmentGetter = OneMethod $actor 'EquipmentIds'
    Check (@($equipmentGetter.Body.Instructions | Where-Object OpCode -ne $null | Where-Object { $_.OpCode.Name -eq 'newarr' -and $_.Operand.FullName -eq 'System.String' }).Count -eq 1) 'Equipment getter allocates an independent string-array snapshot'

    $root = OneMethod $composer 'CreateActorRoot'; $create = OneMethod $composer 'Create'
    $rootCalls = @(Reach $root)
    Check (@($rootCalls | Where-Object FullName -match 'GameEntity::Instantiate\(').Count -eq 1 -and @($rootCalls | Where-Object FullName -match 'GameEntity::CreateEmpty\(').Count -eq 0) 'Actor root uses the template-instantiation path, never an empty root'
    Check (@($root.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'character_portrait_pose' }).Count -ge 1) 'Actor root selects the inspected official portrait prefab'
    Check ((Calls $root 'GameEntity::PrefabExists') -and (Calls $root 'SubModule::get_CanUseEditorActors')) 'Root creation checks installed prefab and exact native compatibility gate'
    $instantiate = @(InstructionsCalling $root 'GameEntity::Instantiate\(')
    Check ($instantiate.Count -eq 1 -and $instantiate[0].Previous.OpCode.Name -eq 'ldstr' -and $instantiate[0].Previous.Operand -eq '' -and @((PreviousIntegerConstants $instantiate[0].Previous 2) | Where-Object { $_ -ne 0 }).Count -eq 0 -and @(PreviousIntegerConstants $instantiate[0].Previous 2).Count -eq 2) 'Stock prefab is instantiated without physics or initialization callbacks'
    Check ((Calls $root 'GameEntity::RemoveScriptComponent') -and (Calls $root 'GameEntity::(RemoveChild|RemoveAllChildren)|GameEntity::Remove\(')) 'Root creation removes the stock spawner and portrait child resources'
    $removeChildren = @(InstructionsCalling $root 'GameEntity::RemoveChild\(')
    Check ($removeChildren.Count -eq 1 -and @(PreviousIntegerConstants $removeChildren[0] 4).Count -eq 4 -and @((PreviousIntegerConstants $removeChildren[0] 4) | Where-Object { $_ -ne 0 }).Count -eq 0) 'Portrait children are detached with callbacks and physics disabled'
    Check (-not (Calls $root 'GameEntity::BreakPrefab')) 'Root builder does not explicitly break the actor template'
    Check (@($rootCalls | Where-Object FullName -match 'Marshal::Write|Unsafe::Write|MemoryMarshal::Write').Count -eq 0) 'Root builder performs no managed raw-memory flag writes'
    Check ((Calls $root 'GameEntity::CreateAndAddScriptComponent') -and (Calls $root 'EditorCharacterActorScript::Configure') -and @($root.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'EditorCharacterActorScript' }).Count -eq 1) 'Root binds and configures the actor component automatically'
    $actorBind = @(InstructionsCalling $root 'GameEntity::CreateAndAddScriptComponent')
    $actorCallback = @(PreviousIntegerConstants $actorBind[0] 1)
    Check ($actorBind.Count -eq 1 -and $actorCallback.Count -eq 1 -and $actorCallback[0] -eq 1) 'Actor marker uses true initialization callbacks to register with the scene editor tick holder'
    Check ((Calls $root 'EditorCharacterComposer::EnsureThread') -and (Calls $create 'EditorCharacterComposer::EnsureThread')) 'Root and equipped visual creation enforce the editor callback thread'
    foreach ($builder in @($root, $create)) {
        $threadGuard = @(InstructionsCalling $builder 'EditorCharacterComposer::EnsureThread')
        $firstGameCall = @($builder.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -match '^TaleWorlds\.' } | Select-Object -First 1)
        Check ($threadGuard.Count -eq 1 -and $firstGameCall.Count -eq 1 -and $threadGuard[0].Offset -lt $firstGameCall[0].Offset) ('Thread guard precedes game access in ' + $builder.Name)
    }

    $emptyCalls = @(InstructionsCalling $create 'GameEntity::CreateEmpty\(')
    $flags = @(PreviousIntegerConstants $emptyCalls[0] 3)
    Check ($emptyCalls.Count -eq 1 -and $flags.Count -eq 3 -and $flags[0] -eq 0 -and $flags[1] -eq 0 -and $flags[2] -eq 1) 'Visual child creation is modifiable for picking, without physics or initialization callbacks'
    Check ((Calls $create 'GameEntity::set_EntityFlags') -and @($create.Body.Instructions | Where-Object { $_.OpCode.Name -in @('ldc.i4', 'ldc.i4.s') -and [int]$_.Operand -eq 131072 }).Count -ge 1) 'Generated visual child explicitly stays out of scene serialization and clone-child traversal'
    $addChild = @(InstructionsCalling $create 'GameEntity::AddChild\(')
    $buildVisual = @(InstructionsCalling $create 'AgentVisuals::Create\(')
    Check ($addChild.Count -eq 1 -and $buildVisual.Count -eq 1 -and $addChild[0].Offset -lt $buildVisual[0].Offset) 'Template parent adopts visual child before generated mesh construction'
    $selectable = OneMethod $composer 'MakeVisualsSelectable'
    $selectableCall = @(InstructionsCalling $create 'EditorCharacterComposer::MakeVisualsSelectable')
    Check ($selectableCall.Count -eq 1 -and $selectableCall[0].Offset -gt $buildVisual[0].Offset) 'Picking flags are reapplied after the engine generates the equipped visual hierarchy'
    Check ((Calls $selectable 'GameEntity::set_EntityFlags') -and (Calls $selectable 'GameEntity::GetChild') -and @($selectable.Body.Instructions | Where-Object { $_.OpCode.Name -in @('ldc.i4', 'ldc.i4.s') -and [int]$_.Operand -eq 128 }).Count -ge 1) 'Picking flag update traverses generated children with a bounded 128-entity hierarchy'
    Check (@($selectable.Body.Instructions | Where-Object { $_.OpCode.Name -in @('ldc.i4', 'ldc.i4.s') -and [int]$_.Operand -eq 131072 }).Count -ge 1 -and @($selectable.Body.Instructions | Where-Object { $_.OpCode.Name -in @('ldc.i4', 'ldc.i4.s') -and [int]$_.Operand -eq -33554433 }).Count -ge 1) 'Picking flags preserve DontSave while clearing only NonModifiableFromEditor'
    $createCharacter = OneMethod $director 'CreateCharacter'
    Check (-not (Calls $createCharacter 'GameEntity::AddChild') -and (Calls $createCharacter 'Utilities::SelectEntities')) 'Created actor root stays independent of the control entity and is selected automatically'

    $tick = OneMethod $director 'OnEditorTick'; $applicationTick = OneMethod $module 'OnApplicationTick'
    Check ($tick.IsVirtual -and -not $tick.IsNewSlot -and $applicationTick.IsVirtual -and -not $applicationTick.IsNewSlot) 'Actual director and submodule lifecycle callbacks override official base methods'
    Check ((Calls $tick 'EditorDirectorBootstrap::ConfirmEditorThread') -and (Calls $tick 'Thread::get_ManagedThreadId')) 'Real editor callback records and validates the executing thread'
    $confirmCall = @(InstructionsCalling $tick 'EditorDirectorBootstrap::ConfirmEditorThread')
    $pumpCall = @(InstructionsCalling $tick 'EditorDirectorRuntime::Pump')
    Check ($confirmCall.Count -eq 1 -and $pumpCall.Count -eq 1 -and $confirmCall[0].Offset -lt $pumpCall[0].Offset) 'Application/editor thread confirmation precedes queued scene-command execution'
    Check ((Calls $tick 'Scene::IsEditorScene') -and (HasField $tick 'MBEditor::_editorScene')) 'Director callback confirms that its scene is the currently loaded editor scene'
    $appReferences = @(Reach $applicationTick)
    Check ([bool]($appReferences.DeclaringType.FullName -match '^BannerlordAnimationRender.EditorDirectorBootstrap$')) 'Official application tick reaches automatic controller bootstrap'
    $bootstrapReferences = @($bootstrap.Methods | ForEach-Object { References $_ })
    Check ([bool]($bootstrapReferences.FullName -match 'GameEntity::CreateAndAddScriptComponent') -and @($bootstrap.Methods | Where-Object HasBody | ForEach-Object { $_.Body.Instructions } | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'EditorDirectorScript' }).Count -ge 1) 'Bootstrap binds the director without requiring manual property-panel setup'
    $bootstrapTick = OneMethod $bootstrap 'Tick'
    $bootstrapReach = @(Reach $bootstrapTick)
    Check (@($bootstrapReach | Where-Object FullName -match 'GameEntity::Instantiate\(').Count -eq 1 -and @($bootstrapReach | Where-Object FullName -match 'GameEntity::CreateEmpty\(').Count -eq 0) 'Automatic director root follows the template path required by the native editor AddScript assertion'
    Check ((Calls $bootstrapTick 'GameEntity::PrefabExists') -and (Calls $bootstrapTick 'SubModule::get_CanUseEditorActors') -and @($bootstrapTick.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ldstr' -and $_.Operand -eq 'character_portrait_pose' }).Count -ge 1) 'Bootstrap checks exact native support and the inspected official portrait prefab'
    $bootstrapInstantiate = @(InstructionsCalling $bootstrapTick 'GameEntity::Instantiate\(')
    Check ($bootstrapInstantiate.Count -eq 1 -and $bootstrapInstantiate[0].Previous.OpCode.Name -eq 'ldstr' -and $bootstrapInstantiate[0].Previous.Operand -eq '' -and @(PreviousIntegerConstants $bootstrapInstantiate[0].Previous 2).Count -eq 2 -and @((PreviousIntegerConstants $bootstrapInstantiate[0].Previous 2) | Where-Object { $_ -ne 0 }).Count -eq 0) 'Automatic director prefab delays stock initialization callbacks and disables physics'
    $bootstrapBind = @(InstructionsCalling $bootstrapTick 'GameEntity::CreateAndAddScriptComponent')
    $bootstrapCallback = @(PreviousIntegerConstants $bootstrapBind[0] 1)
    Check ($bootstrapBind.Count -eq 1 -and $bootstrapCallback.Count -eq 1 -and $bootstrapCallback[0] -eq 1) 'Automatic director requests true initialization callbacks for actual editor tick registration'
    $bootstrapChildRemove = @(InstructionsCalling $bootstrapTick 'GameEntity::RemoveChild\(')
    $bootstrapScriptRemove = @(InstructionsCalling $bootstrapTick 'GameEntity::RemoveScriptComponent')
    Check ($bootstrapInstantiate[0].Offset -lt $bootstrapBind[0].Offset -and $bootstrapChildRemove.Count -eq 1 -and $bootstrapScriptRemove.Count -eq 1 -and $bootstrapChildRemove[0].Offset -lt $bootstrapBind[0].Offset -and $bootstrapScriptRemove[0].Offset -lt $bootstrapBind[0].Offset) 'Stock portrait scripts and children are removed before the new director callback can initialize'
    Check (@(PreviousIntegerConstants $bootstrapChildRemove[0] 4).Count -eq 4 -and @((PreviousIntegerConstants $bootstrapChildRemove[0] 4) | Where-Object { $_ -ne 0 }).Count -eq 0) 'Bootstrap removes stock child resources without callbacks or physics'
    Check (@($bootstrapReach | Where-Object FullName -match 'GameEntity::BreakPrefab|Marshal::Write|Unsafe::Write|MemoryMarshal::Write').Count -eq 0) 'Automatic director builder uses no explicit prefab break or managed raw-memory flag write'
    Check ([bool]($bootstrapReferences.FullName -match 'Thread::get_ManagedThreadId') -and [bool]($bootstrapReferences.FullName -match 'Scene::IsEditorScene')) 'Bootstrap code checks thread identity and native editor-scene status'
    Check (@(Reach (OneMethod $bootstrap 'Request') | Where-Object { $_.DeclaringType.FullName -match '^TaleWorlds\.' }).Count -eq 0) 'Panel bootstrap request records pure data without accessing a scene'

    $tickReferences = @(Reach $tick $true)
    Check ([bool]($tickReferences.FullName -match 'EditorCharacterComposer::CreateActorRoot') -and [bool]($tickReferences.FullName -match 'EditorCharacterComposer::Create\(')) 'Real editor tick dispatch reaches configured root and equipped visual creation'
    Check ([bool]($tickReferences.FullName -match 'EditorCharacterActorScript::Candidates') -and [bool]($tickReferences.FullName -match 'EditorCharacterActorScript::EquipmentIds')) 'Director resolves copied actor strings from the private marker registry'
    Check ([bool]($tickReferences.FullName -match 'EditorDirectorScript::AdoptCopiedCharacters') -and (Calls (OneMethod $director 'RebuildCharacter') 'EditorCharacterComposer::Create')) 'Copied marker configuration is rebuilt through the normal equipped-visual builder on an editor tick'
    Check (@($tickReferences + $appReferences | Where-Object { $_.DeclaringType.FullName -match '^TaleWorlds.MountAndBlade.(Mission|Agent)$' }).Count -eq 0) 'Automatic staging and editor dispatch have no simulated mission or agent execution'

    $uiReferences = @(Reach (OneMethod $module 'OnPanelDataRequested')) + @(Reach (OneMethod $service 'Handle'))
    Check (@($uiReferences | Where-Object { $_.DeclaringType.FullName -match '^TaleWorlds\.' -or $_.DeclaringType.FullName -eq 'BannerlordAnimationRender.IDirectorExecutor' }).Count -eq 0) 'Qt data callback and JSON service reach no game API or executor'
    Check (@(Reach (OneMethod $runtime 'ReadResources') | Where-Object { $_.DeclaringType.FullName -match '^TaleWorlds\.' }).Count -eq 0) 'Resource dropdown reads only published copied catalog data'
    $place = OneMethod $placement 'Beside'
    Check (@(Reach $place | Where-Object { $_.DeclaringType.FullName -match '^TaleWorlds\.' }).Count -eq 0) 'Numeric selected-object placement helper remains independent of the engine'
    Check ([bool]($tickReferences.FullName -match 'EditorSpawnPlacement::Beside')) 'Actual scene callback uses the tested selected-object placement math'
    $spawnWithPlacement = OneMethod $director 'SpawnFrame' 1
    Check ([bool](@(Reach $spawnWithPlacement).FullName -match 'Utilities::GetSelectedEntities|GameEntity::IsSelectedOnEditor|MBEditor::IsEntitySelected')) 'Placement reads actual editor selection while executing scene work'

    $result = [ordered]@{
        mode = 'read_only_production_cecil_il_no_game_native_or_ui_execution'
        managed_image = $path
        managed_sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        checks_passed = $checks.Count
        checks = $checks.ToArray()
        actual_editor_copy_drag_pick_undo_verified = $false
        callback_registration_evidence = 'compiled AddScript true flags; native 962370->71b1e0->2f24c0 and installed ManagedScriptHolder editor registration inspected offline'
        native_application_and_editor_thread_identity_verified = $false
        game_assemblies_loaded = $false
        windows_read = $false
        process_memory_read = $false
    }
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'actor-editing-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
    Write-Output ('ActorEditing: ' + $checks.Count + ' production IL checks passed; editor copy/drag/pick/undo and native thread identity unverified.')
}
finally { $image.Dispose() }
