param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$PackageRoot
)
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($PackageRoot)) { $PackageRoot = Join-Path (Split-Path -Parent $toolsRoot) 'ModulePackage\BannerlordAnimationRender' }
$PackageRoot = [IO.Path]::GetFullPath($PackageRoot)
$allowed = @('SubModule.xml','bin/Win64_Shipping_Client/BannerlordAnimationRender.dll','GUI/Prefabs/BARGameDirector.xml','GUI/Prefabs/BARScenePicker.xml','tools/ffmpeg.exe','tools/BarWindowCapture.exe','tools/LICENSE.FFmpeg.txt','tools/FFmpeg-SOURCE.txt')
$files = @(Get-ChildItem -LiteralPath $PackageRoot -Recurse -File)
if ($files.Count -ne $allowed.Count) { throw 'Unexpected or missing pure game runtime package files.' }
$hashes = [ordered]@{}
foreach ($file in $files) {
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing linked package file.' }
    $relative = $file.FullName.Substring($PackageRoot.TrimEnd('\').Length + 1).Replace('\','/')
    if ($relative -notin $allowed) { throw "Unexpected runtime file: $relative" }
    $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
if ($hashes['tools/ffmpeg.exe'] -ne '3256173f3f8bffd7df12227c68adf68025edb1832273a9530688a7bb1ed8edec') { throw 'Unexpected FFmpeg 9.0.2 helper fingerprint.' }
$ffmpegLicense = Get-Content -LiteralPath (Join-Path $PackageRoot 'tools\LICENSE.FFmpeg.txt') -Raw -Encoding UTF8
$ffmpegSource = Get-Content -LiteralPath (Join-Path $PackageRoot 'tools\FFmpeg-SOURCE.txt') -Raw -Encoding UTF8
if ($ffmpegLicense -notmatch 'GNU GENERAL PUBLIC LICENSE' -or $ffmpegLicense -notmatch 'Version 3') { throw 'Missing original FFmpeg GPL v3 license.' }
if ($ffmpegSource -notmatch 'https://github.com/FFmpeg/FFmpeg/commit/946fcce07b' -or $ffmpegSource -notmatch '9\.0\.2-essentials_build') { throw 'Missing matching FFmpeg source and build attribution.' }
[xml]$descriptor = Get-Content -LiteralPath (Join-Path $PackageRoot 'SubModule.xml') -Raw -Encoding UTF8
if ($descriptor.Module.Id.value -ne 'BannerlordAnimationRender' -or $descriptor.Module.Version.value -ne 'v0.9.4') { throw 'Unexpected module identity/version.' }
if ($descriptor.Module.SingleplayerModule.value -ne 'true' -or $descriptor.Module.MultiplayerModule.value -ne 'false') { throw 'Wrong game scope.' }
$required = @('Native','SandBoxCore','CustomBattle','Sandbox')
$declared = @($descriptor.Module.DependedModules.DependedModule.Id)
if (($declared -join ',') -cne ($required -join ',') -or $descriptor.Module.DependedModuleMetadatas) {
    throw 'Only the four original singleplayer module IDs are permitted.'
}
$dependencyEvidence = @( & (Join-Path $PSScriptRoot 'Verify-LauncherDependencies.ps1') -GameRoot $GameRoot -ManifestPath (Join-Path $PackageRoot 'SubModule.xml') )
$managedFile = Join-Path $PackageRoot 'bin\Win64_Shipping_Client\BannerlordAnimationRender.dll'
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
Add-Type -Path (Join-Path $nuget 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($managedFile)
try {
    if ($assembly.Name.Name -cne $descriptor.Module.Id.value -or $assembly.Name.Version.ToString(3) -ne $descriptor.Module.Version.value.TrimStart('v')) { throw 'Managed DLL identity differs from the package.' }
    $references = @($assembly.MainModule.AssemblyReferences.Name)
    $extra = @($references | Where-Object { $_ -notmatch '^(mscorlib$|netstandard$|System(?:\.|$)|TaleWorlds\.|SandBox$)' })
    if ($extra.Count) { throw "Unexpected external runtime references: $extra" }
} finally { $assembly.Dispose() }
foreach ($relative in $allowed | Where-Object { $_ -like '*.xml' }) {
    [xml]$validXml = Get-Content -LiteralPath (Join-Path $PackageRoot $relative) -Raw -Encoding UTF8
    if ($null -eq $validXml.DocumentElement) { throw "Empty XML: $relative" }
}
[ordered]@{
    result='passed'; module='BannerlordAnimationRender'; version='0.9.4'; package=$PackageRoot
    hashes_sha256=$hashes; runtime='pure_singleplayer_client_managed_gauntlet'
    main_menu='independent_scene_after_game_loading'; mission_escape='attach_panel_same_mission_return'
    real_game_test=$false; video_export='single_game_window_wgc_bgra_requires_game_test'; managed_references=$references; third_party_mod_dependencies=@()
    launcher_dependencies_verified=$true; installed_dependency_ids=$dependencyEvidence
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $toolsRoot 'Reports\package-verification.json') -Encoding UTF8
Write-Output 'Pure game module identity, clean file set, XML and hashes verified.'
