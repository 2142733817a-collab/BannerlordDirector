param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$projectPath = Join-Path $PSScriptRoot 'GameUiTests.csproj'
& dotnet build $projectPath --nologo --verbosity minimal "-p:GameRoot=$GameRoot"
if ($LASTEXITCODE -ne 0) { throw 'Game UI focused compilation failed.' }
$testExe = Join-Path $toolsRoot 'Build\GameUiTests\GameUiTests.exe'
$testOutput = @(& $testExe $toolsRoot $GameRoot 2>&1)
$testExit = $LASTEXITCODE
$testOutput | ForEach-Object { Write-Output $_ }
if ($testExit -ne 0) { throw 'Game UI focused offline checks failed.' }
$countMatch = [regex]::Match(($testOutput -join "`n"), 'Game UI offline checks passed: (\d+)')
if (!$countMatch.Success) { throw 'Game UI check count was not reported.' }
$layoutMatch = [regex]::Match(($testOutput -join "`n"), 'XML layout geometry passed: (\d+)')
if (!$layoutMatch.Success) { throw 'Game UI layout matrix count was not reported.' }
$reportDirectory = Join-Path $toolsRoot 'Reports\GameUi'
$null = New-Item -ItemType Directory -Path $reportDirectory -Force
$hashes = [ordered]@{}
foreach ($relative in @('Source\Managed\GameDirectorFilmPreset.cs','Source\Presets\SeaRaid.json','Source\Managed\GameDirectorSettings.cs','Source\Managed\GameDirectorUiPreferences.cs','Source\Managed\GameDirectorUiViewModel.cs','Source\Managed\GameDirectorUiStudio.cs','Source\Managed\GameDirectorUiWorkspace.cs','Source\Managed\GameDirectorUiWorkflow.cs','Source\Managed\GameDirectorUiFilm.cs','Source\Managed\GameDirectorUiCharacter.cs','Source\Managed\GameDirectorCharacterEditor.cs','Source\Managed\GameDirectorDisplayNames.cs','Source\Managed\GameDirectorProjectStorage.cs','Source\Managed\GameDirectorRecordingPaths.cs','Source\Managed\GameDirectorUiInputPolicy.cs','Source\Managed\GameDirectorCameraPolicy.cs','Source\Managed\GameDirectorScreen.cs','Source\Managed\GameDirectorMissionView.cs','Source\GUI\Prefabs\BARGameDirector.xml','Source\GUI\Prefabs\BARScenePicker.xml')) {
    $hashes[$relative] = (Get-FileHash -LiteralPath (Join-Path $toolsRoot $relative) -Algorithm SHA256).Hash
}
$report = [ordered]@{
    checked_at_utc = [DateTime]::UtcNow.ToString('o')
    result = 'passed'
    offline_checks = [int]$countMatch.Groups[1].Value
    native_client_widget_properties = $true
    native_brush_and_sprite_resources = $true
    ui_api_compile = $true
    layout_geometry_matrix_cases = [int]$layoutMatch.Groups[1].Value
    layout_geometry_windows = @('960x540','1024x576','1024x768','1280x720','1280x1024','1366x768','1920x1080','2560x1440','3440x1440','3840x2160')
    layout_geometry_scales = @(0.75,1.0,1.25,1.5)
    layout_geometry_limit = 'Pure XML geometry contracts based on installed Widget/StackLayout sizing rules; not native font measurement or a rendered UI.'
    runtime_peers = 'Compile-only stubs; full production build separately verifies real runtime contracts.'
    game_launched = $false
    real_visual_or_gameplay_verified = $false
    limitation = 'Pure view model tests and XML/API checks do not demonstrate real game display, placement, camera or audio behavior.'
    sha256 = $hashes
}
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $reportDirectory 'offline-checks.json') -Encoding UTF8
