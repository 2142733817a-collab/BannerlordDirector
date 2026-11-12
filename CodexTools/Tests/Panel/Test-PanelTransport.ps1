param([switch]$ProbeOnly, [string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $project 'Reports\PanelTransportValidation' }
$build = Join-Path $project 'Build\PanelTransportTests'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine installed .NET SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$baseArgs = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+')
foreach ($assembly in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) {
    $baseArgs += '/reference:' + (Join-Path $framework $assembly)
}
$transport = Join-Path $project 'Source\Managed\PanelDataTransport.cs'
$harness = Join-Path $PSScriptRoot 'PanelTransportHarness.cs'
$probe = Join-Path $build 'PanelTransportProbe.exe'
& $dotnet @baseArgs ('/out:' + $probe) '/define:PANEL_TRANSPORT_PROBE' $transport $harness
if ($LASTEXITCODE -ne 0) { throw 'Isolated production transport/probe compilation failed.' }
& $probe $ReportDirectory
if ($LASTEXITCODE -ne 0) { throw 'Panel transport probe checks failed.' }
$sources = @($transport)
if (-not $ProbeOnly) {
    $data = Join-Path $project 'Source\Managed\RenderPanelData.cs'
    $service = Join-Path $project 'Source\Managed\RenderPanelService.cs'
    if (-not (Test-Path -LiteralPath $service)) { throw 'RenderPanelService.cs is not available yet; use -ProbeOnly for the isolated transport gates.' }
    $real = Join-Path $build 'PanelTransportService.exe'
    & $dotnet @baseArgs ('/out:' + $real) $data $service $transport $harness
    if ($LASTEXITCODE -ne 0) { throw 'Isolated production file-service/transport compilation failed.' }
    & $real $ReportDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Panel transport real-service checks failed.' }
    $sources += $data, $service
}
$sourceHashes = [ordered]@{}
foreach ($source in $sources) { $sourceHashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
[ordered]@{mode='isolated_no_native_no_game_no_ui'; probe_only=[bool]$ProbeOnly; compiler=$compiler; framework=$framework; sources_sha256=$sourceHashes; qt_ui_verified=$false} |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $ReportDirectory 'panel-transport-build.json') -Encoding UTF8
