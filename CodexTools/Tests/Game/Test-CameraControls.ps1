param([string]$ManagedAssembly = '')
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\CameraControlsTests'
$reports = Join-Path $taskTools 'Reports\CameraSpawnReview'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($reports) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $build 'CameraControlsHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$source = Join-Path $taskTools 'Source\Managed\GameDirectorCameraPolicy.cs'
$inputPolicy = Join-Path $taskTools 'Source\Managed\GameDirectorUiInputPolicy.cs'
$harness = Join-Path $PSScriptRoot 'CameraControlsHarness.cs'
$output = @(& $dotnet @compile $source $inputPolicy $harness 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$output = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$checks = @($output | Where-Object { $_ -match '^PASS: ' }).Count
$ilChecks = 0
if ($ManagedAssembly) {
    Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
    try {
        $runtime = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorRuntime'
        $view = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorMissionView'
        $init = $runtime.Methods | Where-Object Name -eq 'InitializeStandaloneCamera'
        $tick = $view.Methods | Where-Object Name -eq 'OnMissionScreenTick'
        if (!$init -or !$tick) { throw 'Camera runtime methods not found.' }
        $initCalls = @($init.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -in @('Call','Callvirt') } | ForEach-Object { $_.Operand.Name })
        foreach ($name in @('get_IsStandalone','get_MainAgent','PlayerSpawnTags','GetSpawnPathFrame','get_IsValid')) {
            if ($initCalls -notcontains $name) { throw ('Camera entry missing native/scope contract: ' + $name) }; $ilChecks++
        }
        foreach ($name in @('get_EditorFovRadians','SetFovVertical')) {
            if ($initCalls -notcontains $name) { throw ('Missing normal standalone lens: ' + $name) }; $ilChecks++
        }
        function Get-DirectorCallsForLens([string] $method) {
            $definition = $runtime.Methods | Where-Object Name -eq $method
            if (!$definition) { throw ('Missing lens lifecycle method ' + $method) }
            @($definition.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.Name })
        }
        $opening = @(Get-DirectorCallsForLens 'TrySetFilmOpening')
        $sample = @(Get-DirectorCallsForLens 'SampleFilmFrame')
        if ($opening -notcontains 'SampleFilmFrame' -or $opening -contains 'ApplyFilmCamera' -or
            $opening -contains 'SetFovVertical' -or $sample -contains 'SetFovVertical') { throw 'Film setup must borrow only the frame.' }; $ilChecks++
        foreach ($method in @('TryApplyStudioCameraPreview','ApplyFilmCamera','TryApplyRecordingCamera')) {
            $calls = @(Get-DirectorCallsForLens $method)
            if ($calls -notcontains 'SetFovVertical' -or $calls -notcontains 'VerticalFovRadians') { throw ('Missing authored lens: ' + $method) }; $ilChecks++
        }
        foreach ($method in @('EndStudioCameraPreview','RestoreRecordingCamera')) {
            $calls = @(Get-DirectorCallsForLens $method)
            if ($calls -notcontains 'FillParametersFrom' -or $calls -notcontains 'set_Frame' -or $calls -notcontains 'ReleaseCamera') { throw ('Missing editor lens restore: ' + $method) }; $ilChecks++
        }
        $tickCalls = @($tick.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -in @('Call','Callvirt') } | ForEach-Object { $_.Operand.Name })
        foreach ($name in @('Movement','get_CharacterComposerVisible','IsMouseOverDirectorUi','IsFocusedOnInput','AllowsGroundInput','CaptureCamera','HandleEditorShortcut','RefreshSelection','AdjustSpeed','get_DeltaMouseScroll','ClearFocus','ExecuteFinishRoute','ExecuteUndoRoutePoint','UpdateRouteOverlay')) {
            if ($tickCalls -notcontains $name) { throw ('Camera input missing modal contract: ' + $name) }; $ilChecks++
        }
        if ($tickCalls -contains 'SetFovVertical' -or $tickCalls -contains 'SetFovHorizontal') { throw 'Navigation modifiers cannot change the lens.' }; $ilChecks++
        $clearFocusCall = $tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'ClearFocus' } | Select-Object -First 1
        $focusedCall = $tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'IsFocusedOnInput' } | Select-Object -First 1
        if ($clearFocusCall.Offset -ge $focusedCall.Offset) { throw 'Scene RMB must clear stale text focus before deciding whether input is editable.' }; $ilChecks++
        $renderCall = $tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'RenderStudio' } | Select-Object -First 1
        $captureResets = @($tick.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stfld' -and $_.Operand.Name -eq '_cameraDragging' -and $_.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0' })
        if (!($captureResets | Where-Object { $_.Offset -lt $renderCall.Offset })) { throw 'Leaving MissionScreen must release camera capture before runtime render.' }; $ilChecks++
        $close = $view.Methods | Where-Object Name -eq 'Close'
        if (!($close.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stfld' -and $_.Operand.Name -eq '_cameraDragging' -and $_.Previous.OpCode.Code.ToString() -eq 'Ldc_I4_0' })) { throw 'Closing director must release camera capture.' }; $ilChecks++
        $movementCall = $tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq 'BannerlordAnimationRender.GameDirectorCameraPolicy' -and $_.Operand.Name -eq 'Movement' }
        $keyCodes = [Collections.Generic.List[int]]::new()
        for ($instruction = $movementCall.Previous; $null -ne $instruction -and $keyCodes.Count -lt 6; $instruction = $instruction.Previous) {
            if ($instruction.Operand -is [Mono.Cecil.MethodReference] -and $instruction.Operand.Name -eq 'IsKeyDown') {
                if ($instruction.Previous.OpCode.Code.ToString() -notin @('Ldc_I4','Ldc_I4_S')) { throw 'Review camera key enum IL before accepting.' }
                $keyCodes.Insert(0,[int]$instruction.Previous.Operand)
            }
        }
        if (($keyCodes -join ',') -ne '17,31,30,32,18,16') { throw 'Movement must be wired to W/S/A/D/E(up)/Q(down).' }; $ilChecks++
        $escape = $view.Methods | Where-Object Name -eq 'OnEscape'
        if (!($escape.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'ExecuteCancelRoute' })) { throw 'Escape must cancel route drawing before closing the director.' }; $ilChecks++
        $routePressedKeys = @($tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'IsKeyPressed' } | ForEach-Object { $_.Previous.Operand })
        if ($routePressedKeys -notcontains 28 -or $routePressedKeys -notcontains 14) { throw 'Drawing requires Enter/Backspace controls.' }; $ilChecks++
        $finishRouteCalls = @($tick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'ExecuteFinishRoute' })
        if ($finishRouteCalls.Count -ne 1) { throw 'Review route termination: exactly one keyboard finish site is expected.' }; $ilChecks++
        $finishPressedKeys = [Collections.Generic.List[int]]::new()
        for ($instruction = $finishRouteCalls[0].Previous; $null -ne $instruction -and $finishPressedKeys.Count -lt 2; $instruction = $instruction.Previous) {
            if ($instruction.Operand -is [Mono.Cecil.MethodReference] -and $instruction.Operand.Name -eq 'IsKeyPressed') {
                $finishPressedKeys.Insert(0,[int]$instruction.Previous.Operand)
            }
        }
        if ($finishPressedKeys.Count -ne 2 -or $finishPressedKeys[0] -ne 28 -or $finishPressedKeys -contains 161) { throw 'Route finish must follow Enter/NumpadEnter, never RMB; RMB elsewhere is allowed for camera focus.' }; $ilChecks++
        $hitTest = $view.Methods | Where-Object Name -eq 'IsMouseOverDirectorUi'
        $hitCalls = @($hitTest.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.Name })
        foreach ($name in @('get_Movie','get_RootWidget','BlocksSceneInput','get_RealScreenResolutionWidth','get_RealScreenResolutionHeight')) { if ($hitCalls -notcontains $name) { throw ('Missing scaled movie-root hit-test contract: ' + $name) }; $ilChecks++ }
        if ($hitCalls -contains 'get_Root') { throw 'Director hit test must never start at the event-accepting engine Root.' }; $ilChecks++
        $bounds = $view.Methods | Where-Object Name -eq 'ReadUiHitState'
        $boundsCalls = @($bounds.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.Name })
        if ($boundsCalls -notcontains 'get_GlobalPosition' -or $boundsCalls -notcontains 'get_Size' -or $boundsCalls -contains 'get_Left') { throw 'UI hits must use global coordinates.' }; $ilChecks++
        if ($initCalls -contains 'set_MainAgent' -or $initCalls -contains 'SpawnAgent' -or $initCalls -contains 'set_PlayerTeam') { throw 'Camera entry must not alter player/team identity.' }; $ilChecks++
        $apply = $runtime.Methods | Where-Object Name -eq 'ApplyCamera'
        $applyCalls = @($apply.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.Name })
        foreach ($name in @('PanScale','ZoomDistance','GetEyeGlobalPosition','RotateEditorView')) {
            if ($applyCalls -notcontains $name) { throw ('Missing navigation math: ' + $name) }; $ilChecks++
        }
        if (!($apply.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'InitializeStandaloneCamera' })) { throw 'Camera initialization is not wired.' }; $ilChecks++
    } finally { $assembly.Dispose() }
}
[IO.File]::WriteAllText((Join-Path $reports 'camera-controls-test.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$hashes = [ordered]@{}
foreach ($file in @($source,$inputPolicy,$harness,$PSCommandPath,(Join-Path $taskTools 'Source\Managed\GameDirectorRuntime.Camera.cs'),(Join-Path $taskTools 'Source\Managed\GameDirectorMissionView.cs'))) { $hashes[[IO.Path]::GetFileName($file)] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{checks_passed=$checks+$ilChecks; pure_checks=$checks; production_il_checks=$ilChecks; source_sha256=$hashes; game_assemblies_executed=$false; native_called=$false; ui_visual_verified=$false; windows_read=$false}
[IO.File]::WriteAllText((Join-Path $reports 'camera-controls-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Camera controls: ' + $checks + ' pure checks, ' + $ilChecks + ' compiled IL contracts passed; no native game or window execution.')
