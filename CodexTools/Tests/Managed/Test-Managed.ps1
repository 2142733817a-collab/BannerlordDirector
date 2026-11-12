param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\Managed\BannerlordAnimationRender.dll')
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$passed = 0
function Assert-Check([bool]$condition, [string]$description) {
    if (-not $condition) { throw ('FAIL: ' + $description) }
    $script:passed++
    'PASS: ' + $description
}
function Get-Calls($method) {
    @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName })
}
function Test-InstructionReachable($start, $target) {
    # Normal IL paths only: no Bannerlord code, delegates or UI are executed.
    $pending = [Collections.Generic.Stack[object]]::new()
    $visited = [Collections.Generic.HashSet[int]]::new()
    $pending.Push($start)
    while ($pending.Count -gt 0) {
        $instruction = $pending.Pop()
        if ($null -eq $instruction -or -not $visited.Add($instruction.Offset)) { continue }
        if ($instruction.Offset -eq $target.Offset) { return $true }
        switch ($instruction.OpCode.FlowControl.ToString()) {
            'Return' { continue }
            'Throw' { continue }
            'Branch' { $pending.Push($instruction.Operand); continue }
            'Cond_Branch' {
                foreach ($destination in @($instruction.Operand)) { $pending.Push($destination) }
                $pending.Push($instruction.Next)
                continue
            }
            default { $pending.Push($instruction.Next) }
        }
    }
    return $false
}
$moduleRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
[xml]$manifest = Get-Content -LiteralPath (Join-Path $moduleRoot 'Source\SubModule.xml') -Raw
$built = [Mono.Cecil.AssemblyDefinition]::ReadAssembly([IO.Path]::GetFullPath($ManagedAssembly))
try {
    Assert-Check ($built.Name.Name -eq 'BannerlordAnimationRender') 'Managed module identity'
    Assert-Check ($built.Name.Version.ToString() -eq '0.5.1.0') 'Managed version 0.5.1.0'
    Assert-Check ($built.MainModule.Architecture.ToString() -eq 'AMD64') 'Managed image targets x64'
    $framework = $built.CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'TargetFrameworkAttribute' }
    Assert-Check ($framework.ConstructorArguments[0].Value -eq '.NETFramework,Version=v4.7.2') '.NET Framework 4.7.2 contract'
    $subModule = $built.MainModule.Types | Where-Object { $_.FullName -eq 'BannerlordAnimationRender.SubModule' }
    Assert-Check ($subModule.BaseType.FullName -eq 'TaleWorlds.MountAndBlade.MBSubModuleBase') 'Bannerlord entry type'
    Assert-Check ($manifest.Module.Id.value -eq $built.Name.Name) 'Manifest id matches assembly'
    Assert-Check ($manifest.Module.Version.value -eq 'v0.5.1') 'Manifest version'
    Assert-Check ($manifest.Module.SubModules.SubModule.SubModuleClassType.value -eq $subModule.FullName) 'Manifest entry type matches assembly'
    Assert-Check ($manifest.Module.DependedModules.DependedModule.Id -eq 'Native') 'Only required Native module dependency'
    Assert-Check (-not ($built.MainModule.AssemblyReferences.Name -match 'EditorChinese|Harmony')) 'No localization or Harmony dependency'
    $imports = @($subModule.Methods | Where-Object { $_.HasPInvokeInfo })
    Assert-Check (($imports.PInvokeInfo.EntryPoint -contains 'LoadLibraryExW') -and ($imports.PInvokeInfo.EntryPoint -contains 'GetProcAddress')) 'Expected Windows loader entry points'
    Assert-Check (-not ($imports.PInvokeInfo.EntryPoint -match 'FreeLibrary|SetDllDirectory')) 'No unloading or global search-directory API'
    $messageBox = $imports | Where-Object {$_.PInvokeInfo.EntryPoint -eq 'MessageBoxW'}
    Assert-Check ($messageBox.PInvokeInfo.Module.Name -eq 'user32.dll' -and $messageBox.PInvokeInfo.IsCharSetUnicode -and $messageBox.PInvokeInfo.IsNoMangle) 'Refusal uses the exact Unicode MessageBoxW entry point'
    $refusal = $subModule.Methods | Where-Object Name -eq 'ShowRecordingRefusal'
    $noticeCall = @($refusal.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'MessageBox'})[0]
    $noticeHostGate = @($refusal.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_isEditorHost'})[0]
    Assert-Check ($noticeHostGate.Offset -lt $noticeCall.Offset -and $noticeHostGate.Next.OpCode.Code.ToString() -match '^Brtrue' -and $noticeHostGate.Next.Next.OpCode.Code.ToString() -eq 'Ret') 'Ordinary client returns before any refusal dialog'
    Assert-Check ([bool]((Get-Calls $refusal) -match 'RecordingRefusalText::Build') -and -not ((Get-Calls $refusal) -match 'InformationManager::DisplayMessage') -and $refusal.Body.ExceptionHandlers.Count -ge 2) 'Refusal includes composed native reason with safe owner/dialog failure handling'
    $load = $subModule.Methods | Where-Object { $_.Name -eq 'OnSubModuleLoad' }
    $strings = @($load.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Ldstr' } | ForEach-Object { $_.Operand })
    Assert-Check (($strings -contains 'BAR_Initialize') -and ($strings -contains 'BAR_GetStatus')) 'Formal native ABI export names'
    Assert-Check (($strings -contains 'BAR_BindRecordingOwner') -and ($strings -contains 'BAR_GetRecordingResult')) 'Recording owner/result ABI export names'
    Assert-Check ($strings -contains 'BAR_CheckRecordingReady') 'Read-only recording readiness ABI export'
    Assert-Check ($strings -contains 'BAR_PrepareRecording') 'Explicit recording FPS preparation ABI export'
    $bridgeGate = $subModule.Methods | Where-Object Name -eq 'get_CanStartRecording'
    Assert-Check (@($bridgeGate.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_checkRecordingReady'}).Count -eq 1) 'Older native DLL without readiness export cannot enable recording'
    Assert-Check (@($bridgeGate.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_prepareRecording'}).Count -eq 1) 'Older native DLL without FPS preparation export cannot enable recording'
    $prepareField = $subModule.Fields | Where-Object Name -eq '_prepareRecording'
    $prepareDelegate = $subModule.NestedTypes | Where-Object FullName -eq $prepareField.FieldType.FullName
    $prepareInvoke = $prepareDelegate.Methods | Where-Object Name -eq 'Invoke'
    Assert-Check ($prepareInvoke.ReturnType.FullName -eq 'System.Int32' -and $prepareInvoke.Parameters.Count -eq 3 -and
        $prepareInvoke.Parameters[0].ParameterType.FullName -eq 'System.Single' -and
        $prepareInvoke.Parameters[1].ParameterType.FullName -eq 'System.Text.StringBuilder' -and
        $prepareInvoke.Parameters[1].IsOut -and $prepareInvoke.Parameters[1].HasMarshalInfo -and
        $prepareInvoke.Parameters[1].MarshalInfo.NativeType.ToString() -eq 'LPWStr' -and
        $prepareInvoke.Parameters[2].ParameterType.FullName -eq 'System.Int32') 'FPS preparation ABI is int(float, Unicode output buffer, int capacity)'
    $prepareAbi = $prepareDelegate.CustomAttributes | Where-Object {$_.AttributeType.Name -eq 'UnmanagedFunctionPointerAttribute'}
    Assert-Check ([int]($prepareAbi.Fields | Where-Object Name -eq 'CharSet').Argument.Value -eq 3) 'FPS preparation delegate uses Unicode characters'
    $rateConstant = $subModule.Fields | Where-Object Name -eq 'RecordingFps'
    Assert-Check ($rateConstant.IsLiteral -and $rateConstant.FieldType.FullName -eq 'System.Single' -and [single]$rateConstant.Constant -eq [single]60) 'Recording FPS is an explicit 60 fps single-precision configuration'
    $prepareStore = @($load.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Stsfld' -and $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_prepareRecording'})
    Assert-Check ($prepareStore.Count -eq 1 -and $prepareStore[0].Previous.Operand -is [Mono.Cecil.MethodReference] -and
        $prepareStore[0].Previous.Operand.Name -eq 'ResolveOptional' -and
        $prepareStore[0].Previous.Previous.OpCode.Code.ToString() -eq 'Ldstr' -and
        $prepareStore[0].Previous.Previous.Operand -eq 'BAR_PrepareRecording') 'Preparation delegate is resolved from the exact optional native export'
    Assert-Check ($strings -contains 'BAR_RecordingPreviewGuardReady') 'Recording requires the new preview-guard capability export'
    $previewField = $subModule.Fields | Where-Object Name -eq '_recordingPreviewGuardReady'
    $previewDelegate = $subModule.NestedTypes | Where-Object FullName -eq $previewField.FieldType.FullName
    $previewInvoke = $previewDelegate.Methods | Where-Object Name -eq 'Invoke'
    Assert-Check ($previewInvoke.ReturnType.FullName -eq 'System.Int32' -and $previewInvoke.Parameters.Count -eq 0) 'Preview-guard capability ABI is int()'
    $previewResolve = @($load.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Stsfld' -and $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_recordingPreviewGuardReady'})
    Assert-Check ($previewResolve.Count -eq 1 -and $previewResolve[0].Previous.Operand -is [Mono.Cecil.MethodReference] -and
        $previewResolve[0].Previous.Operand.Name -eq 'ResolveOptional' -and
        $previewResolve[0].Previous.Previous.OpCode.Code.ToString() -eq 'Ldstr' -and
        $previewResolve[0].Previous.Previous.Operand -eq 'BAR_RecordingPreviewGuardReady') 'Missing preview-guard export is optional for editor bootstrap, not recording'
    $previewQueries = @($load.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Invoke' -and $_.Operand.DeclaringType.FullName -eq $previewDelegate.FullName})
    $allPreviewQueries = @($subModule.Methods | Where-Object HasBody | ForEach-Object {$_.Body.Instructions} | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Invoke' -and $_.Operand.DeclaringType.FullName -eq $previewDelegate.FullName})
    Assert-Check ($previewQueries.Count -eq 1 -and $allPreviewQueries.Count -eq 1) 'Preview-guard capability is queried once during bootstrap, not on status or start paths'
    $initializeCalls = @($load.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Invoke' -and $_.Operand.DeclaringType.Name -eq 'InitializeDelegate'})
    Assert-Check ($initializeCalls.Count -eq 1 -and $initializeCalls[0].Offset -lt $previewResolve[0].Offset -and
        $previewResolve[0].Offset -lt $previewQueries[0].Offset) 'Capability resolution and query follow native initialization'
    Assert-Check ($previewQueries[0].Next.OpCode.Code.ToString() -eq 'Ldc_I4_1' -and
        $previewQueries[0].Next.Next.OpCode.Code.ToString() -eq 'Ceq') 'Only capability result 1 enables the guard; zero and invalid results stay refused'
    $previewNativeGate = @($load.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldsfld' -and $_.Operand.Name -eq '_nativeActive' -and
        $_.Offset -gt $previewResolve[0].Offset -and $_.Offset -lt $previewQueries[0].Offset})
    Assert-Check ($previewNativeGate.Count -eq 1 -and $previewNativeGate[0].Next.OpCode.Code.ToString() -match '^Brfalse' -and
        -not (Test-InstructionReachable $previewNativeGate[0].Next.Operand $previewQueries[0])) 'Inactive native initialization cannot reach the capability delegate'
    $previewNullGate = @($load.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldsfld' -and $_.Operand.Name -eq '_recordingPreviewGuardReady' -and
        $_.Offset -gt $previewResolve[0].Offset -and $_.Offset -lt $previewQueries[0].Offset -and $_.Next.OpCode.Code.ToString() -match '^Brfalse'})
    Assert-Check ($previewNullGate.Count -eq 1 -and -not (Test-InstructionReachable $previewNullGate[0].Next.Operand $previewQueries[0])) 'Old native DLL without the capability export cannot invoke a null delegate'
    $previewTry = @($load.Body.ExceptionHandlers | Where-Object {$_.HandlerType.ToString() -eq 'Catch' -and $_.CatchType.FullName -eq 'System.Exception' -and
        $_.TryStart.Offset -le $previewQueries[0].Offset -and $_.TryEnd.Offset -gt $previewQueries[0].Offset})
    Assert-Check ($previewTry.Count -eq 1) 'Capability failures are isolated by the existing native-bootstrap exception handler'
    $previewFailureReset = @($load.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Stsfld' -and $_.Operand.Name -eq '_recordingPreviewGuardActive' -and
        $_.Offset -ge $previewTry[0].HandlerStart.Offset -and $_.Offset -lt $previewTry[0].HandlerEnd.Offset -and $_.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0'})
    Assert-Check ($previewFailureReset.Count -eq 1) 'Bootstrap failure explicitly clears the cached capability'
    $previewStartGate = @($bridgeGate.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldsfld' -and $_.Operand.Name -eq '_recordingPreviewGuardActive'})
    $ownerStartGate = @($bridgeGate.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldsfld' -and $_.Operand.Name -eq '_bindRecordingOwner'})
    Assert-Check ($previewStartGate.Count -eq 1 -and $previewStartGate[0].Next.OpCode.Code.ToString() -match '^Brfalse' -and
        -not (Test-InstructionReachable $previewStartGate[0].Next.Operand $ownerStartGate[0]) -and
        (Test-InstructionReachable $previewStartGate[0].Next.Next $ownerStartGate[0])) 'Missing/inactive preview guard exits CanStartRecording before owner APIs can enable recording'
    $prepare = $subModule.Methods | Where-Object Name -eq 'PrepareRecording'
    $preparationReadyCalls = @($prepare.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'CheckRecordingReady'})
    $preparationNativeCalls = @($prepare.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Invoke' -and $_.Operand.DeclaringType.FullName -eq $prepareDelegate.FullName})
    Assert-Check ($preparationReadyCalls.Count -eq 1 -and $preparationNativeCalls.Count -eq 1 -and
        $preparationReadyCalls[0].Offset -lt $preparationNativeCalls[0].Offset -and
        $prepare.Body.ExceptionHandlers.Count -gt 0) 'Preparation checks readiness before FPS configuration and isolates native-call failures'
    $readinessBranch = $preparationReadyCalls[0].Next
    Assert-Check ($readinessBranch.OpCode.Code.ToString() -match '^Br(true|false)') 'Preparation branches on the actual readiness result'
    if ($readinessBranch.OpCode.Code.ToString() -match '^Brtrue') {
        $refusedPreparation = $readinessBranch.Next
        $readyPreparation = $readinessBranch.Operand
    } else {
        $refusedPreparation = $readinessBranch.Operand
        $readyPreparation = $readinessBranch.Next
    }
    Assert-Check (-not (Test-InstructionReachable $refusedPreparation $preparationNativeCalls[0]) -and
        (Test-InstructionReachable $readyPreparation $preparationNativeCalls[0])) 'Refused readiness cannot reach native FPS configuration'
    $readOnlyReady = $subModule.Methods | Where-Object Name -eq 'CheckRecordingReady'
    Assert-Check (-not ((Get-Calls $readOnlyReady) -match 'PrepareRecording') -and
        -not @($readOnlyReady.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_prepareRecording'}).Count) 'Read-only readiness never mutates recorder FPS'
    Assert-Check ($strings -contains 'Win64_Shipping_wEditor') 'Explicit editor host gate'
    $loadCall = @($load.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'LoadLibraryEx' })[0]
    $hostGate = @($load.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Ldsfld' -and $_.Operand.Name -eq '_isEditorHost' })[0]
    $hostBranch = $hostGate.Next
    Assert-Check ($hostBranch.OpCode.Code.ToString() -match '^Brtrue' -and $hostBranch.Operand.Offset -lt $loadCall.Offset) 'Native loading path requires a true editor-host gate'
    $clientLeaves = @($load.Body.Instructions | Where-Object { $_.Offset -gt $hostBranch.Offset -and $_.Offset -lt $hostBranch.Operand.Offset -and $_.OpCode.Code.ToString() -match '^Leave' -and $_.Operand.Offset -gt $loadCall.Offset })
    Assert-Check ($clientLeaves.Count -eq 1) 'Non-editor host path exits past all native loading'
    $commandMethods = @($subModule.Methods | Where-Object { $_.CustomAttributes.AttributeType.Name -contains 'CommandLineArgumentFunction' })
    Assert-Check ($commandMethods.Count -eq 3) 'Status, staging-panel and explicit menu-retry commands are exposed'
    $commandAttribute = ($commandMethods | Where-Object Name -eq 'StatusCommand').CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'CommandLineArgumentFunction' }
    Assert-Check (($commandAttribute.ConstructorArguments[0].Value -eq 'status') -and ($commandAttribute.ConstructorArguments[1].Value -eq 'animation_render')) 'animation_render.status command identity'
    $panelAttribute = ($commandMethods | Where-Object Name -eq 'PanelCommand').CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'CommandLineArgumentFunction' }
    Assert-Check (($panelAttribute.ConstructorArguments[0].Value -eq 'panel') -and ($panelAttribute.ConstructorArguments[1].Value -eq 'animation_render')) 'animation_render.panel fallback command identity'
    $retryAttribute = ($commandMethods | Where-Object Name -eq 'RetryMenuCommand').CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'CommandLineArgumentFunction' }
    Assert-Check (($retryAttribute.ConstructorArguments[0].Value -eq 'retry_menu') -and ($retryAttribute.ConstructorArguments[1].Value -eq 'animation_render')) 'animation_render.retry_menu recovery command identity'
    $menuInstall = $subModule.Methods | Where-Object Name -eq 'TryInitializeRenderMenu'
    $menuStrings = @($menuInstall.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldstr'} | ForEach-Object Operand)
    Assert-Check (($menuStrings -contains 'BAR_MenuInitialize') -and ($menuStrings -contains 'BAR_MenuShutdown') -and ($menuStrings -contains 'BAR_MenuGetStatus')) 'Separate Qt menu bridge has exact public ABI names'
    Assert-Check ($menuInstall.Body.ExceptionHandlers.Count -gt 0 -and -not @($menuInstall.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Stsfld' -and $_.Operand.Name -eq '_nativeActive'}).Count) 'Menu failure does not revoke the existing native recording bridge'
    $openPanel = $subModule.Methods | Where-Object Name -eq 'OnRenderPanelRequested'
    Assert-Check ([bool]((Get-Calls $openPanel) -match 'RequestRenderPanel') -and -not ((Get-Calls $openPanel) -match 'ReadNativeStatus|ReadRecordingResult|CheckRecordingReady|PrepareRecording')) 'Qt panel callback only dispatches a local UI request'
    $unload = $subModule.Methods | Where-Object Name -eq 'OnSubModuleUnloaded'
    $stopPanel = @($unload.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Invoke' -and $_.Operand.DeclaringType.Name -eq 'PanelShutdownDelegate'})
    $revokePanel = @($unload.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Stsfld' -and $_.Operand.Name -eq '_panelAccepting'})
    Assert-Check ($stopPanel.Count -eq 1 -and $revokePanel.Count -eq 1 -and $revokePanel[0].Offset -lt $stopPanel[0].Offset) 'Unload revokes late panel requests before asynchronous UI close'
    Assert-Check (-not ($built.MainModule.AssemblyReferences.Name -contains 'System.Windows.Forms') -and -not ($built.MainModule.Types.Name -contains 'RenderPanelForm')) 'Runtime panel uses host Qt rather than a WinForms window'
    Assert-Check (($menuStrings -contains 'BAR_PanelConfigure') -and ($menuStrings -contains 'BAR_PanelShow') -and ($menuStrings -contains 'BAR_PanelShutdown')) 'Qt panel bridge has exact public ABI names'
    $panelDataInvoke = ($subModule.NestedTypes | Where-Object Name -eq 'PanelDataDelegate').Methods | Where-Object Name -eq 'Invoke'
    Assert-Check ($panelDataInvoke.ReturnType.FullName -eq 'System.Int32' -and $panelDataInvoke.Parameters.Count -eq 3 -and
        $panelDataInvoke.Parameters[0].ParameterType.FullName -eq 'System.String' -and $panelDataInvoke.Parameters[0].MarshalInfo.NativeType.ToString() -eq 'LPWStr' -and
        $panelDataInvoke.Parameters[1].ParameterType.FullName -eq 'System.IntPtr' -and $panelDataInvoke.Parameters[2].ParameterType.FullName -eq 'System.Int32') 'Panel data ABI matches Unicode request, pointer and wchar capacity'
    $uiTypes = @($built.MainModule.Types | Where-Object {$_.Name -in @('RenderPanelService','PanelDataTransport','RenderPanelData')})
    $uiMethods = @($uiTypes | ForEach-Object { @($_.Methods) + @($_.NestedTypes | ForEach-Object Methods) } | Where-Object HasBody)
    $uiCalls = @($uiMethods | ForEach-Object { Get-Calls $_ })
    Assert-Check (-not ($uiCalls -match 'TaleWorlds\.|SubModule::(ReadNativeStatus|ReadRecordingResult|CheckRecordingReady|PrepareRecording)|MenuInitializeDelegate::Invoke')) 'Panel and planning layer make no game or native calls'
    Assert-Check (-not ($subModule.Methods.Name -match '^(OnBeforeMissionBehaviorInitialize|RecordNext|StartRecord)')) 'No global or late recording-flag trigger'
    $allStrings = @($subModule.Methods | Where-Object { $_.HasBody } | ForEach-Object { $_.Body.Instructions } | Where-Object { $_.OpCode.Code.ToString() -eq 'Ldstr' } | ForEach-Object { $_.Operand })
    Assert-Check (@($allStrings | Where-Object { $_ -match 'recording=experimental_scene_cache; cache_output=requires_native_confirmation; video_export=unverified' }).Count -gt 0) 'Diagnostics distinguish experimental recording and unverified export'
    $factoryType = $built.MainModule.Types | Where-Object Name -eq 'AnimationRenderMissions'
    Assert-Check ($factoryType.CustomAttributes.AttributeType.Name -contains 'MissionManager') 'Official mission manager registration'
    $factory = $factoryType.Methods | Where-Object Name -eq 'OpenAnimationRenderRecordMission'
    $missionAttribute = $factory.CustomAttributes | Where-Object {$_.AttributeType.Name -eq 'MissionMethod'}
    Assert-Check ($factory.IsPublic -and $factory.IsStatic -and $missionAttribute.Fields[0].Name -eq 'UsableByEditor' -and $missionAttribute.Fields[0].Argument.Value) 'Official editor-usable public static mission method'
    Assert-Check ($factory.Parameters.Count -eq 2 -and $factory.Parameters[0].ParameterType.FullName -eq 'System.String' -and $factory.Parameters[1].ParameterType.FullName -eq 'System.String' -and $factory.ReturnType.FullName -eq 'TaleWorlds.MountAndBlade.Mission') 'Official scene/levels factory signature'
    $displayName = ($factory.Name -replace '^Open','' -replace 'Mission$','') + '[' + $factoryType.Name + ']'
    Assert-Check ($displayName -eq 'AnimationRenderRecord[AnimationRenderMissions]' -and ($factoryType.Fields | Where-Object Name -eq 'MenuName').Constant -eq $displayName) 'Menu name agrees with current engine naming rule'
    $recordStore = @($factory.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq 'EnableSceneRecording' -and $_.OpCode.Code.ToString() -eq 'Stfld'})
    $open = @($factory.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'OpenNew'})
    Assert-Check ($recordStore.Count -eq 1 -and $open.Count -eq 1 -and $recordStore[0].Offset -lt $open[0].Offset) 'Scene recording flag is stored before OpenNew copies the record'
    Assert-Check ([bool]((Get-Calls $factory) -match 'SubModule::PrepareRecording') -and -not ((Get-Calls $factory) -match '::RecordMission\(|Utilities::SetFixedDt\(')) 'Scene recorder prepares native FPS without network recording or global fixed dt'
    $prepareChecks = @($factory.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'PrepareRecording'})
    Assert-Check ($prepareChecks.Count -eq 1 -and $prepareChecks[0].Offset -lt $recordStore[0].Offset -and
        $prepareChecks[0].Offset -lt $open[0].Offset) 'Factory FPS preparation precedes recording flag and OpenNew'
    Assert-Check ($prepareChecks[0].Next.OpCode.Code.ToString() -eq 'Stfld' -and
        $prepareChecks[0].Next.Operand.FieldType.FullName -eq 'System.Boolean' -and
        $recordStore[0].Previous.OpCode.Code.ToString() -eq 'Ldfld' -and
        $recordStore[0].Previous.Operand.FullName -eq $prepareChecks[0].Next.Operand.FullName) 'Recording flag receives the actual preparation result instead of an unconditional true'
    $factoryRefusal = @($factory.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'ShowRecordingRefusal'})
    $factoryReturns = @($factory.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ret'})
    Assert-Check ($factoryRefusal.Count -eq 1 -and $factoryRefusal[0].Previous.OpCode.Code.ToString() -eq 'Ldc_I4_1' -and
        $factoryRefusal[0].Offset -lt $recordStore[0].Offset) 'Factory refusal explicitly identifies preview before opening with recording disabled'
    Assert-Check ($factoryReturns.Count -eq 1 -and $factoryReturns[0].Previous.Operand -is [Mono.Cecil.MethodReference] -and
        $factoryReturns[0].Previous.Operand.FullName -eq $open[0].Operand.FullName -and
        -not @($factory.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -match '^(Throw|Rethrow)$'}).Count) 'Factory always returns OpenNew on its normal paths, including preview fallback, with no null return or explicit throw'
    $guard = $built.MainModule.Types | Where-Object Name -eq 'EditorRecordingMissionTester'
    Assert-Check ($guard.Interfaces.InterfaceType.FullName -contains 'TaleWorlds.MountAndBlade.IEditorMissionTester') 'Start guard implements official tester interface'
    $guardStart = $guard.Methods | Where-Object Name -eq 'StartMissionForEditor'
    Assert-Check (-not ((Get-Calls $guardStart) -match 'StartNewGame|OpenNew|CreateGame')) 'Guard does not create a game before its readiness decision'
    $guardPrepare = @($guardStart.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'PrepareRecording'})
    $guardOriginal = @($guardStart.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'StartMissionForEditor'})
    Assert-Check ($guardPrepare.Count -eq 1 -and $guardOriginal.Count -eq 1 -and
        $guardPrepare[0].Offset -lt $guardOriginal[0].Offset) 'Wrapper prepares FPS before the original tester can create a GameManager'
    $beforeInitial = $subModule.Methods | Where-Object Name -eq 'OnBeforeInitialModuleScreenSetAsRoot'
    Assert-Check ([bool]((Get-Calls $load) -match 'EditorRecordingMissionTester::TryInstall') -and [bool]((Get-Calls $beforeInitial) -match 'EditorRecordingMissionTester::TryInstall')) 'Guard installs at module load and checks again before initial screen'
    $logic = $built.MainModule.Types | Where-Object Name -eq 'RecordingMissionLogic'
    $behaviorInit = $logic.Methods | Where-Object Name -eq 'OnBehaviorInitialize'
    $bindOffset = @($behaviorInit.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'TryBindRecordingOwner'})[0].Offset
    $markOffset = @($behaviorInit.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'MarkRuntimeTargets'})[0].Offset
    Assert-Check ($bindOffset -lt $markOffset) 'Save owner is bound before optional entity processing'
    $timingOffset = @($behaviorInit.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'LogTimeConfiguration'})[0].Offset
    $timing = $logic.Methods | Where-Object Name -eq 'LogTimeConfiguration'
    Assert-Check ($bindOffset -lt $timingOffset -and $timing.Body.ExceptionHandlers.Count -gt 0 -and -not ((Get-Calls $timing) -match '::set_|BindRecordingOwner')) 'Timing diagnostics run after binding, read only and isolate getter failures'
    Assert-Check ([bool]((Get-Calls $behaviorInit) -match 'Mission::set_FixedDeltaTime\(') -and [bool]((Get-Calls $behaviorInit) -match 'Mission::set_FixedDeltaTimeMode\(')) 'Fixed timestep is configured only on the custom mission'
    $mark = $logic.Methods | Where-Object Name -eq 'MarkRuntimeTargets'
    Assert-Check ($mark.Body.ExceptionHandlers.Count -gt 0 -and [bool]((Get-Calls $mark) -match 'GameEntity::set_EntityFlags')) 'Entity marking handles individual failures'
    $originalSceneReads = @($mark.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_originalEditorScene'})
    Assert-Check ($originalSceneReads.Count -gt 0) 'Captured original editor scene identity protects runtime flag mutation'
    $ending = $logic.Methods | Where-Object Name -eq 'OnEndMissionInternal'
    Assert-Check (-not ((Get-Calls $ending) -match 'Cancel|BindRecordingOwner')) 'End callback leaves owner bound until native finalization flush'
    $finalized = $logic.Methods | Where-Object Name -eq 'OnMissionStateFinalized'
    Assert-Check ([bool]((Get-Calls $finalized) -match 'SubModule::ReadRecordingResult') -and [bool]((Get-Calls $finalized) -match 'RecordingSessionMetadata::Save')) 'Finalization reads actual native result and writes configuration evidence'
    $nativeText = $subModule.Methods | Where-Object Name -eq 'ReadNativeText'
    $textErrors = @($nativeText.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldstr'} | ForEach-Object Operand)
    Assert-Check ([bool]($textErrors -match 'outside the supported range') -and [bool]($textErrors -match 'beyond the allocated buffer')) 'Invalid or growing native text lengths fail explicitly'
    foreach ($delegateType in $subModule.NestedTypes | Where-Object { $_.Name -match 'Delegate$' }) {
        $abi = $delegateType.CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'UnmanagedFunctionPointerAttribute' }
        Assert-Check ([int]$abi.ConstructorArguments[0].Value -eq 2) ($delegateType.Name + ' uses Cdecl')
    }
} finally { $built.Dispose() }

# Validate the real game lifecycle that rules out recording in the misleadingly
# named OnBeforeMissionBehaviorInitialize callback. Do not execute game code.
$gameAssembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'bin\Win64_Shipping_wEditor\TaleWorlds.MountAndBlade.dll'))
try {
    $missionType = $gameAssembly.MainModule.Types | Where-Object { $_.Name -eq 'Mission' }
    $stateType = $gameAssembly.MainModule.Types | Where-Object { $_.Name -eq 'MissionState' }
    $initial = $missionType.Methods | Where-Object { $_.Name -eq 'InitializeStartingBehaviors' }
    Assert-Check (-not ((Get-Calls $initial) -match 'MBSubModuleBase::OnBeforeMissionBehaviorInitialize')) 'Initial behavior creation does not dispatch the submodule callback'
    $afterStart = $missionType.Methods | Where-Object { $_.Name -eq 'AfterStart' }
    Assert-Check ([bool]((Get-Calls $afterStart) -match 'MBSubModuleBase::OnBeforeMissionBehaviorInitialize')) 'OnBeforeMissionBehaviorInitialize is dispatched by AfterStart'
    $initialize = $missionType.Methods | Where-Object { $_.Name -eq 'Initialize' }
    Assert-Check ([bool]((Get-Calls $initialize) -match 'IMBMission::InitializeMission')) 'Mission.Initialize invokes native initialization'
    $loadMission = $stateType.Methods | Where-Object { $_.Name -eq 'LoadMission' }
    Assert-Check ([bool]((Get-Calls $loadMission) -match 'Mission::Initialize\(')) 'LoadMission performs mission initialization'
    $finish = $stateType.Methods | Where-Object { $_.Name -eq 'FinishMissionLoading' }
    Assert-Check ([bool]((Get-Calls $finish) -match 'Mission::AfterStart\(')) 'FinishMissionLoading invokes AfterStart later'
    $tick = $stateType.Methods | Where-Object { $_.Name -eq 'TickLoading' }
    $loadOffset = @($tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'LoadMission' })[0].Offset
    $finishOffset = @($tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'FinishMissionLoading' })[0].Offset
    Assert-Check ($loadOffset -lt $finishOffset) 'Loading dispatch precedes finish dispatch in TickLoading'
    $pointer = $missionType.Properties | Where-Object Name -eq 'Pointer'
    Assert-Check ($pointer.GetMethod.IsAssembly -and $pointer.PropertyType.FullName -eq 'System.UIntPtr') 'Current mission native pointer contract is internal UIntPtr'
    $afterBehavior = @($afterStart.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'MissionBehavior::OnBehaviorInitialize'})
    Assert-Check ($afterBehavior.Count -eq 1) 'AfterStart dispatches the owner-binding behavior callback'
    $endInternal = $missionType.Methods | Where-Object Name -eq 'EndMissionInternal'
    $endDispatch = @($endInternal.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'MissionBehavior::OnEndMissionInternal'})[0].Offset
    $finalizeDispatch = @($endInternal.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'FinalizeMission'})[0].Offset
    Assert-Check ($endDispatch -lt $finalizeDispatch) 'Behavior end callback precedes native-finalization path'
    $finalizeMission = $missionType.Methods | Where-Object Name -eq 'FinalizeMission'
    Assert-Check ([bool]((Get-Calls $finalizeMission) -match 'IMBMission::FinalizeMission')) 'Mission finalization reaches the native flush hook target'
    $stateFinalize = $missionType.Methods | Where-Object Name -eq 'OnMissionStateFinalize'
    Assert-Check ([bool]((Get-Calls $stateFinalize) -match 'MissionBehavior::OnMissionStateFinalized')) 'State finalization dispatches final result logging'
    $findMissions = ($gameAssembly.MainModule.Types | Where-Object Name -eq 'Module').Methods | Where-Object Name -eq 'FindMissions'
    $findStrings = @($findMissions.Body.Instructions | Where-Object {$_.OpCode.Code.ToString() -eq 'Ldstr'} | ForEach-Object Operand)
    Assert-Check (($findStrings -contains 'Open') -and ($findStrings -contains 'Mission') -and ($findStrings -contains '[') -and ($findStrings -contains ']')) 'Current engine still applies the audited menu naming rule'
    $evidence = [Text.StringBuilder]::new()
    [void]$evidence.AppendLine('Current game SHA256 ' + (Get-FileHash -LiteralPath $gameAssembly.MainModule.FileName -Algorithm SHA256).Hash)
    foreach ($method in @($initial,$initialize,$loadMission,$finish,$afterStart,$tick,$pointer.GetMethod,$endInternal,$finalizeMission,$stateFinalize,$findMissions)) {
        [void]$evidence.AppendLine('METHOD ' + $method.FullName + ' TOKEN 0x' + $method.MetadataToken.ToUInt32().ToString('X8'))
        foreach ($instruction in $method.Body.Instructions) { [void]$evidence.AppendLine($instruction.ToString()) }
    }
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'managed-lifecycle.txt'),$evidence.ToString(),[Text.UTF8Encoding]::new($false))
} finally { $gameAssembly.Dispose() }

# Execute only the standalone metadata DTO/serializer; no engine types or game
# callbacks are instantiated, and no files are written into the Documents log folder.
Add-Type -AssemblyName System.Runtime.Serialization
$runtimeAssembly = [Reflection.Assembly]::LoadFile([IO.Path]::GetFullPath($ManagedAssembly))
$refusalTextType = $runtimeAssembly.GetType('BannerlordAnimationRender.RecordingRefusalText', $true)
$buildRefusalText = $refusalTextType.GetMethod('Build',[Reflection.BindingFlags]'Static,NonPublic')
$instruction = '请先打开 Show Replay Editor（显示回放编辑器），保持窗口打开，再按 Alt+5 选择录制任务。'
$busyReason = '回放管理器忙：state=3；任务 "other" 拥有缓存。'
$refusalText = $buildRefusalText.Invoke($null,[object[]]@($busyReason,$instruction,$false))
Assert-Check ($refusalText.Contains($busyReason) -and $refusalText.Contains($instruction) -and $refusalText.Contains('任务未启动，当前编辑器保持不变。')) 'Early refusal notice retains specific native reason, Unicode instruction and no-start outcome'
$previewText = $buildRefusalText.Invoke($null,[object[]]@('manager missing',$instruction,$true))
Assert-Check ($previewText.Contains('manager missing') -and $previewText.Contains('本次将以预览运行，不会录制场景缓存。') -and -not $previewText.Contains('当前编辑器保持不变')) 'Bypass refusal notice explicitly identifies non-recording preview fallback'
$emptyReasonText = $buildRefusalText.Invoke($null,[object[]]@($null,$instruction,$false))
Assert-Check ($emptyReasonText.Contains('原生检查未提供详细原因。')) 'Missing reason produces an explicit diagnostic without UI execution'
$metadataType = $runtimeAssembly.GetType('BannerlordAnimationRender.RecordingSessionMetadata', $true)
$metadata = [Activator]::CreateInstance($metadataType, [Reflection.BindingFlags]'Instance,NonPublic', $null, [object[]]@('测试场景"\','level_1'), $null)
$metadataType.GetField('ConfiguredDeltaTime').SetValue($metadata,[double](1.0 / 60.0))
$nativeJson = '{"state":"saved","cache_path":"C:\\测试\\cache","frame_count":12,"fps":null,"error":"","diagnostics":{"before":{"frame_count":720},"after":{"frame_count":721},"failed_conditions":["frame_count_changed"]}}'
$metadataType.GetField('NativeResultJson').SetValue($metadata,$nativeJson)
$buffer = [IO.MemoryStream]::new()
try {
    $serializer = [Runtime.Serialization.Json.DataContractJsonSerializer]::new($metadataType)
    $serializer.WriteObject($buffer,$metadata)
    $json = [Text.Encoding]::UTF8.GetString($buffer.ToArray()) | ConvertFrom-Json
    Assert-Check ($json.scene_name -ceq '测试场景"\' -and $json.scene_levels -ceq 'level_1') 'Metadata safely round-trips Chinese, quotes and backslashes'
    Assert-Check ($null -eq $json.cache_fps -and $null -eq $json.camera_initial_position -and $null -eq $json.camera_initial_rotation) 'Metadata leaves unmeasured FPS/camera explicitly null'
    Assert-Check ([Math]::Abs($json.configured_dt - (1.0/60.0)) -lt 0.0000001 -and $json.video_export -eq 'unverified') 'Configured dt is separate from export success'
    Assert-Check (($json.native_result_json | ConvertFrom-Json).frame_count -eq 12 -and $json.native_result_json -ceq $nativeJson) 'Native result JSON survives the metadata layer without truncation'
    Assert-Check (($json.native_result_json | ConvertFrom-Json).diagnostics.after.frame_count -eq 721 -and ($json.native_result_json | ConvertFrom-Json).diagnostics.failed_conditions[0] -eq 'frame_count_changed') 'Unknown structured native diagnostics survive without managed schema assumptions'
} finally { $buffer.Dispose() }

# Exercise the production tester wrapper with an inert implementation of the
# official dispatch contract. The fake original records a GameManager-start
# boundary; native readiness/FPS preparation are injected independently and no
# engine/game assembly is executed. Production helper ordering is checked in IL.
$wrapperSource = Get-Content -LiteralPath (Join-Path $moduleRoot 'Source\Managed\EditorRecordingMissionTester.cs') -Raw
$harnessSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'EditorGuardHarness.cs') -Raw
Add-Type -TypeDefinition ($wrapperSource + [Environment]::NewLine + $harnessSource)
foreach ($check in [BannerlordAnimationRender.Tests.EditorGuardHarness]::Run()) {
    Assert-Check $true $check
}
'Managed focused validation: ' + $passed + ' passed; no game/editor UI was started.'
