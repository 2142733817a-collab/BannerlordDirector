param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$CachePath = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Mount and Blade II Bannerlord\Recordings\Replays\3'),
    [string]$SavedScenePath,
    [string]$ReportDirectory
)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if ([string]::IsNullOrWhiteSpace($SavedScenePath)) { $SavedScenePath = Join-Path $GameRoot 'Modules\Native\SceneObj\temp_mission_scene\scene.xscene' }
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $project 'Reports\PanelValidation' }
$build = Join-Path $project 'Build\PanelViewTests'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine installed .NET SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$output = Join-Path $build 'RenderPanelViewTests.exe'
$compilerArgs = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $output))
foreach ($assembly in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll')) {
    $compilerArgs += '/reference:' + (Join-Path $framework $assembly)
}
$sourcePaths = @('RenderPanelData.cs', 'RenderPanelForm.cs', 'RenderPanelHost.cs') | ForEach-Object { Join-Path $project ('Source\Managed\' + $_) }
$compilerArgs += $sourcePaths
$compilerArgs += Join-Path $PSScriptRoot 'RenderPanelViewHarness.cs'
& $dotnet @compilerArgs
if ($LASTEXITCODE -ne 0) { throw 'Isolated .NET 4.7.2 / C# 7.3 form compilation failed.' }
$sourceHashes = [ordered]@{}
foreach ($path in $sourcePaths) { $sourceHashes[[IO.Path]::GetFileName($path)] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
[ordered]@{ mode = 'isolated_offscreen_no_game_no_native'; compiler = $compiler; framework = $framework; sources_sha256 = $sourceHashes; test_exe = $output } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $ReportDirectory 'panel-view-build.json') -Encoding UTF8
& $output $ReportDirectory $CachePath $SavedScenePath $GameRoot
if ($LASTEXITCODE -ne 0) { throw 'Panel view focused checks failed; inspect panel-view-validation.json and the offscreen PNG files.' }
