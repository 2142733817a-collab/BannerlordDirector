param(
    [Parameter(Mandatory=$true)][string]$ManagedAssembly,
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ReportPath = ''
)
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if (!$ReportPath) { $ReportPath = Join-Path $taskTools 'Reports\game-contracts-v0.9.4.json' }
$cecilPath = Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll'
Add-Type -Path $cecilPath
$checks = [Collections.Generic.List[string]]::new()
function Assert-Contract([bool]$condition,[string]$name) {
    if (-not $condition) { throw "Game contract failed: $name" }
    $checks.Add($name)
}
function Get-AllTypes($types) {
    foreach ($type in $types) {
        $type
        if ($type.HasNestedTypes) { Get-AllTypes $type.NestedTypes }
    }
}
function Get-Calls($methods) {
    foreach ($method in $methods) {
        if (-not $method.HasBody) { continue }
        foreach ($instruction in $method.Body.Instructions) {
            if ($instruction.Operand -is [Mono.Cecil.MethodReference]) { $instruction.Operand.FullName }
        }
    }
}
function Find-Type([string]$name) {
    $found = @($allTypes | Where-Object { $_.FullName -eq $name })
    if ($found.Count -ne 1) { throw "Missing/ambiguous built type: $name" }
    return $found[0]
}
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
try {
    $allTypes = @(Get-AllTypes $assembly.MainModule.Types)
    Assert-Contract ($assembly.Name.Name -eq 'BannerlordAnimationRender') 'Assembly identity'
    Assert-Contract ($assembly.Name.Version.ToString() -eq '0.9.4.0') 'Assembly version 0.9.4'
    Assert-Contract ($assembly.MainModule.Architecture.ToString() -eq 'AMD64') 'Client x64 architecture'
    Assert-Contract (@($allTypes | ForEach-Object { $_.Methods } | Where-Object { $_.IsPInvokeImpl }).Count -eq 0) 'No unmanaged patch or Qt entry points'
    Assert-Contract (@($assembly.MainModule.AssemblyReferences | Where-Object { $_.Name -match 'Editor|PresentationFramework' }).Count -eq 0) 'No editor or WPF UI dependencies'
    $desktopCalls = @(Get-Calls ($allTypes | ForEach-Object { $_.Methods }) | Where-Object { $_ -match 'System\.Windows\.Forms\.' })
    $dialogMethods = 'System\.Windows\.Forms\.(?:FolderBrowserDialog::(?:\.ctor|set_Description|set_SelectedPath|set_ShowNewFolderButton|get_SelectedPath)|OpenFileDialog::(?:\.ctor|set_Multiselect)|FileDialog::(?:set_Title|set_Filter|set_CheckFileExists|set_CheckPathExists|set_RestoreDirectory|set_DereferenceLinks|set_AddExtension|get_FileName)|CommonDialog::ShowDialog)\('
    Assert-Contract (@($desktopCalls | Where-Object { $_ -notmatch $dialogMethods }).Count -eq 0) 'Only explicit video-folder and preset-file selection APIs are allowed'
    $dialogs = @($allTypes | Where-Object { $_.FullName -like 'BannerlordAnimationRender.GameDirectorProjectStorage/*' } | ForEach-Object { $_.Methods } | Where-Object { $_.Name -match '^<Browse(Preset|Output)>' })
    $expectedDesktop = @(Get-Calls $dialogs | Where-Object { $_ -match 'System\.Windows\.Forms\.' })
    Assert-Contract ($expectedDesktop.Count -eq $desktopCalls.Count -and @($expectedDesktop | Where-Object { $_ -match 'CommonDialog::ShowDialog\(' }).Count -eq 2) 'Only the two project storage pickers open OS dialogs'
    $external = @($assembly.MainModule.AssemblyReferences | Where-Object { $_.Name -notmatch '^(mscorlib$|System(?:\.|$)|netstandard$|TaleWorlds\.|SandBox$)' })
    Assert-Contract ($external.Count -eq 0) ('Only game and system assemblies: ' + ($external.Name -join ', '))
    Assert-Contract (@($allTypes | Where-Object { $_.Name -match '^Editor(Character|Director|Bridge)|^NativeBridge$|^AnimationRenderRecord' }).Count -eq 0) 'Historical editor runtime excluded'
    $referenceEvidence = [ordered]@{}
    $referenceDirs = @((Join-Path $GameRoot 'bin\Win64_Shipping_Client'))
    foreach ($moduleName in @('Native','CustomBattle','SandBox','SandBoxCore')) {
        $referenceDirs += Join-Path $GameRoot "Modules\$moduleName\bin\Win64_Shipping_Client"
    }
    foreach ($reference in $assembly.MainModule.AssemblyReferences | Where-Object { $_.Name -like 'TaleWorlds.*' -or $_.Name -like 'SandBox*' -or $_.Name -eq 'System.Numerics.Vectors' }) {
        $path = $null
        foreach ($directory in $referenceDirs) {
            $candidate = Join-Path $directory ($reference.Name + '.dll')
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { $path = $candidate; break }
        }
        Assert-Contract ($null -ne $path) ('Installed Client dependency: ' + $reference.Name)
        $dependency = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
        try { Assert-Contract ($dependency.Name.Version -eq $reference.Version) ('Client dependency version: ' + $reference.Name) }
        finally { $dependency.Dispose() }
        $referenceEvidence[$reference.Name] = [ordered]@{path=$path; sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
    $entry = Find-Type 'BannerlordAnimationRender.GameDirectorEntry'
    $menuCalls = @(Get-Calls ($entry.Methods | Where-Object { $_.Name -eq 'InitializeMainMenu' }))
    Assert-Contract (@($menuCalls | Where-Object { $_ -like '*::AddInitialStateOption(*' }).Count -eq 1) 'Real initial menu option registration'
    $startCalls = @(Get-Calls ($entry.Methods | Where-Object { $_.Name -eq 'StartStandaloneScene' }))
    Assert-Contract (@($startCalls | Where-Object { $_ -like '*MBGameManager::StartNewGame(*' }).Count -eq 1) 'Standalone uses official game initialization'
    Assert-Contract (@($startCalls | Where-Object { $_ -like '*MissionState::OpenNew(*' }).Count -eq 0) 'No naked Mission creation from initial menu'
    Assert-Contract (@($allTypes | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorEscapeEntryView').Count -eq 0) 'Old per-frame private Esc VM polling removed'
    $escapeCalls = @(Get-Calls ($entry.Methods | Where-Object Name -eq 'OpenInExistingMission'))
    Assert-Contract (@($escapeCalls | Where-Object { $_ -like '*::OnEscape(*' }).Count -ge 1) 'Close original Esc pause/input before panel'
    Assert-Contract (@($escapeCalls | Where-Object { $_ -like '*GameDirectorMissionView::ShowFor(*' }).Count -eq 1) 'Esc attaches panel to its current Mission'
    Assert-Contract (@($escapeCalls | Where-Object { $_ -match '::(EndMission|EndGame|PopScreen|OpenNew|StartNewGame)\(' }).Count -eq 0) 'Esc route cannot end or replace the Mission'
    $integration = Find-Type 'BannerlordAnimationRender.GameDirectorMissionEntry'
    $integrationCalls = @(Get-Calls $integration.Methods)
    Assert-Contract (@($integrationCalls | Where-Object { $_ -like '*::GetMovieIdentifier(*' }).Count -eq 1) 'Esc integration uses the native movie API'
    Assert-Contract (@($integrationCalls | Where-Object { $_ -match '::(Patch|PatchAll|GetField|EndMission|EndGame)\(' }).Count -eq 0) 'No menu patch, private field polling or mission teardown'
    $view = Find-Type 'BannerlordAnimationRender.GameDirectorMissionView'
    $viewCalls = @(Get-Calls $view.Methods)
    Assert-Contract (@($viewCalls | Where-Object { $_ -like '*::RemoveLayer(*' }).Count -ge 1) 'Mission panel removes its own layer'
    Assert-Contract (@($viewCalls | Where-Object { $_ -like '*::SuspendDirector(*' }).Count -ge 1) 'Panel close restores gameplay without deleting actors'
    Assert-Contract (@($viewCalls | Where-Object { $_ -match '::(EndMission|EndGame|PopScreen|OpenNew|StartNewGame|TakeControlOfAgent|set_MainAgent)\(' }).Count -eq 0) 'Mission panel preserves game/Mission/main agent'
    $runtimeTypes = @($allTypes | Where-Object { $_.FullName -like 'BannerlordAnimationRender.GameDirectorRuntime*' -or $_.FullName -like 'BannerlordAnimationRender.GameDirectorActorOrigin*' })
    $runtimeCalls = @(Get-Calls ($runtimeTypes | ForEach-Object { $_.Methods }))
    Assert-Contract (@($runtimeCalls | Where-Object { $_ -match 'SimpleAgentOrigin::.ctor|KillCharacterAction::|::TakeControlOfAgent\(|::set_MainAgent\(' }).Count -eq 0) 'Director actors and cameras do not take over campaign agents'
    $logic = Find-Type 'BannerlordAnimationRender.GameDirectorMissionLogic'
    $logicCalls = @(Get-Calls $logic.Methods)
    Assert-Contract (@($logicCalls | Where-Object { $_ -like '*GameDirectorRuntime::For(*' }).Count -eq 0) 'Unopened Mission has no director session creation'
    Assert-Contract (@($logicCalls | Where-Object { $_ -like '*GameDirectorRuntime::TryGet(*' }).Count -ge 2) 'Tick/end only touch an existing director session'
    foreach ($movie in @('BARGameDirector','BARScenePicker')) {
        $prefab = Join-Path $taskTools "Source\GUI\Prefabs\$movie.xml"
        [xml]$xml = Get-Content -LiteralPath $prefab -Raw -Encoding UTF8
        Assert-Contract ($xml.DocumentElement.Name -eq 'Prefab') ('Gauntlet prefab XML: ' + $movie)
    }
    $report = [ordered]@{
        result='passed'; version='0.9.4'; checks_passed=$checks.Count; checks=$checks.ToArray()
        managed_sha256=(Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash.ToLowerInvariant()
        client_references=$referenceEvidence; evidence='compiled_client_assembly_metadata_and_IL'
        actual_game_load_verified=$false; visual_verified=$false; actual_mission_return_verified=$false; video_export_verified=$false
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    Write-Output ('GameContracts: ' + $checks.Count + ' Client metadata/IL checks passed; real gameplay not run.')
} finally { $assembly.Dispose() }
