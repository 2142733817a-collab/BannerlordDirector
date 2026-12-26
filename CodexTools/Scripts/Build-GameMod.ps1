param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord', [string]$ManagedIntermediateDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path -Parent $PSScriptRoot
$projectRoot = Split-Path -Parent $toolsRoot
$packageRoot = Join-Path $projectRoot 'ModulePackage\BannerlordAnimationRender'
$stagingRoot = Join-Path $toolsRoot 'Build\GamePackage'
$managedDll = Join-Path $toolsRoot 'Build\GameManaged\BannerlordAnimationRender.dll'
$intermediateArgs = @()
if ($ManagedIntermediateDirectory) {
    $intermediatePath = [IO.Path]::GetFullPath($ManagedIntermediateDirectory).TrimEnd('\','/') + '/'
    $intermediateArgs = @("-p:BaseIntermediateOutputPath=$intermediatePath")
}
& (Join-Path $toolsRoot 'Scripts\Build-WindowCapture.ps1')
if (!$?) { throw 'Game window capture helper build failed.' }
& (Join-Path $toolsRoot 'Tests\WindowCapture\Test-WindowCapture.ps1')
if (!$?) { throw 'Window capture native parameter checks failed.' }
& (Join-Path $toolsRoot 'Tests\WindowCapture\Test-WindowCaptureReceiver.ps1')
if (!$?) { throw 'Window capture protocol checks failed.' }
& dotnet build (Join-Path $toolsRoot 'Source\Managed\BannerlordAnimationRender.csproj') @intermediateArgs -c Release -m:1 -p:BuildInParallel=false -p:UseSharedCompilation=false -p:TreatWarningsAsErrors=true "-p:GameRoot=$GameRoot" --ignore-failed-sources
if ($LASTEXITCODE -ne 0) { throw 'Pure game managed build failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-LauncherDependencies.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Exact installed launcher dependency checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-StandaloneResourceScope.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Real singleplayer/multiplayer resource dependency checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-DirectorDisplayNames.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Chinese display names and real original resource metadata checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Test-ResourceCatalog.ps1')
if (!$?) { throw 'Reused resource catalog checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Test-RoutePlan.ps1')
if (!$?) { throw 'Reused route clock checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-GameDirectorEntry.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Game entry flow checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-FilmPreset.ps1') -GameRoot $GameRoot -ManagedAssembly $managedDll
if (!$?) { throw 'Film preset import, stock resources or shot timing failed.' }
& (Join-Path $toolsRoot 'Tests\GameUi\Build-GameUiTests.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Game UI binding/resource and model checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Test-EditHistory.ps1') -ReportDirectory (Join-Path $toolsRoot 'Reports\EditorGizmo-v0.9.4')
if (!$?) { throw 'Actor transform history checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-GizmoMath.ps1')
if (!$?) { throw 'Gizmo math checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Test-GizmoTransaction.ps1')
if (!$?) { throw 'Gizmo transaction checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Verify-GizmoRuntime.ps1') -ManagedAssembly $managedDll
if (!$?) { throw 'Gizmo runtime wiring checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-CameraBankSelection.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Selected camera recording isolation and preview projection checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Test-GameDirectorRuntime.ps1')
if (!$?) { throw 'Game command data checks failed.' }
& (Join-Path $toolsRoot 'Tests\Director\Verify-GameDirectorRuntime.ps1') -ManagedAssembly $managedDll
if (!$?) { throw 'Game runtime call boundary checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-GameContracts.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Game entry/lifecycle/UI checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-GameFramework.ps1') -AssemblyPath $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Native Esc integration, hotkey and settings checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-VanillaBuild.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Isolated official-only build failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-ScenarioContracts.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Scenario data and actual game API adapter checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-WallLevelSelection.ps1') -ManagedAssembly $managedDll
if (!$?) { throw 'Selected wall level and actor selection event checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-CameraHelpers.ps1')
if (!$?) { throw 'Camera helper FOV/aspect and clipping geometry checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-EnvironmentRefresh.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Environment atmosphere and existing mission isolation checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-NativeSceneLife.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Native arena and settlement activity checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-ActivityComponent.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Standalone activity component and native prop lifecycle checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-ScenarioLifecycle.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Standalone scene team initialization lifecycle checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-TeamTactics.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Director team tactics regression failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-ScenarioNpcHook.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Borrowed-NPC behavior ownership and restoration checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-ConversationGuard.ps1') -GameRoot $GameRoot -ManagedAssembly $managedDll
if (!$?) { throw 'Standalone activity isolation checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-ConversationIntegration.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Conversation lifecycle integration checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-CameraControls.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Camera spawn and editor input checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-CharacterComposer.ps1') -ManagedAssembly $managedDll -GameRoot $GameRoot
if (!$?) { throw 'Character composer data and native isolation checks failed.' }
& (Join-Path $toolsRoot 'Scripts\Test-GameDirectorRecording.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Recording code and synthetic MP4 encoding checks failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-RecordingAudio.ps1')
if (!$?) { throw 'Game audio mux checks failed.' }
$resolvedStage = [IO.Path]::GetFullPath($stagingRoot)
if (-not $resolvedStage.StartsWith([IO.Path]::GetFullPath((Join-Path $toolsRoot 'Build')) + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Staging path escapes build workspace.' }
if (Test-Path -LiteralPath $resolvedStage) {
    if ((Get-Item -LiteralPath $resolvedStage -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing a linked staging root.' }
    Remove-Item -LiteralPath $resolvedStage -Recurse -Force
}
$clientOutput = Join-Path $stagingRoot 'bin\Win64_Shipping_Client'
$guiOutput = Join-Path $stagingRoot 'GUI\Prefabs'
$helperOutput = Join-Path $stagingRoot 'tools'
New-Item -ItemType Directory -Force -Path $clientOutput,$guiOutput,$helperOutput | Out-Null
Copy-Item -LiteralPath $managedDll -Destination $clientOutput -Force
Copy-Item -LiteralPath (Join-Path $toolsRoot 'Source\SubModule.xml') -Destination $stagingRoot -Force
$guiFiles = @(Get-ChildItem -LiteralPath (Join-Path $toolsRoot 'Source\GUI\Prefabs') -Filter '*.xml' -File)
if ($guiFiles.Count -lt 1) { throw 'Missing native game GUI prefabs.' }
foreach ($guiFile in $guiFiles) { Copy-Item -LiteralPath $guiFile.FullName -Destination $guiOutput -Force }
$ffmpegRelease = Join-Path $toolsRoot 'External\FFmpeg\Release\ffmpeg-9.0.2-essentials_build'
Copy-Item -LiteralPath (Join-Path $ffmpegRelease 'bin\ffmpeg.exe') -Destination (Join-Path $helperOutput 'ffmpeg.exe') -Force
Copy-Item -LiteralPath (Join-Path $toolsRoot 'Build\WindowCapture\BarWindowCapture.exe') -Destination (Join-Path $helperOutput 'BarWindowCapture.exe') -Force
Copy-Item -LiteralPath (Join-Path $ffmpegRelease 'LICENSE') -Destination (Join-Path $helperOutput 'LICENSE.FFmpeg.txt') -Force
$ffmpegArchiveHash = (Get-FileHash -LiteralPath (Join-Path $toolsRoot 'External\FFmpeg\ffmpeg-release-essentials.zip') -Algorithm SHA256).Hash.ToLowerInvariant()
$ffmpegProvenance = @"
FFmpeg 9.0.2-essentials_build static helper.
Upstream: https://ffmpeg.org/
Windows build: https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip
Source snapshot: https://github.com/FFmpeg/FFmpeg/commit/946fcce07b
Archive SHA256: $ffmpegArchiveHash
License: GPL v3, reproduced in LICENSE.FFmpeg.txt.

Original distribution README and build configuration:

"@
$ffmpegProvenance += (Get-Content -LiteralPath (Join-Path $ffmpegRelease 'README.txt') -Raw)
[IO.File]::WriteAllText((Join-Path $helperOutput 'FFmpeg-SOURCE.txt'),$ffmpegProvenance,[Text.UTF8Encoding]::new($false))
& (Join-Path $PSScriptRoot 'Verify-Package.ps1') -GameRoot $GameRoot -PackageRoot $stagingRoot
if (!$?) { throw 'Staged package verification failed.' }
$resolvedPackage = [IO.Path]::GetFullPath($packageRoot)
if (-not $resolvedPackage.StartsWith([IO.Path]::GetFullPath((Join-Path $projectRoot 'ModulePackage')) + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Runtime path escapes distribution workspace.' }
if (Test-Path -LiteralPath $resolvedPackage) {
    if ((Get-Item -LiteralPath $resolvedPackage -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing a linked runtime root.' }
    [xml]$previousManifest = Get-Content -LiteralPath (Join-Path $resolvedPackage 'SubModule.xml') -Raw -Encoding UTF8
    if ($previousManifest.Module.Id.value -ne 'BannerlordAnimationRender') { throw 'Runtime root belongs to another module.' }
    Remove-Item -LiteralPath $resolvedPackage -Recurse -Force
}
Copy-Item -LiteralPath $stagingRoot -Destination $resolvedPackage -Recurse
& (Join-Path $PSScriptRoot 'Verify-Package.ps1') -GameRoot $GameRoot -PackageRoot $resolvedPackage
if (!$?) { throw 'Published package verification failed.' }
& (Join-Path $toolsRoot 'Tests\Game\Test-GameInstall.ps1')
if (!$?) { throw 'Windows PowerShell 5.1 installation fixture failed.' }
Write-Output "Built pure game runtime package: $resolvedPackage"
