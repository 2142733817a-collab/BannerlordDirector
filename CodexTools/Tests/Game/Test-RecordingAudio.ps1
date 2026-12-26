param(
    [string]$FfmpegPath,
    [string]$FfprobePath,
    [string]$ReportDirectory,
    [switch]$IncludeSlowChecks
)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$managed = Join-Path $toolsRoot 'Source\Managed'
$build = Join-Path $toolsRoot 'Build\RecordingAudio'
$bin = Join-Path $toolsRoot 'External\FFmpeg\Release\ffmpeg-9.0.2-essentials_build\bin'
if (!$FfmpegPath) { $FfmpegPath = Join-Path $bin 'ffmpeg.exe' }
if (!$FfprobePath) { $FfprobePath = Join-Path $bin 'ffprobe.exe' }
if (!$ReportDirectory) { $ReportDirectory = Join-Path $toolsRoot 'Reports\RecordingAudio' }
$FfmpegPath = (Resolve-Path -LiteralPath $FfmpegPath).Path
$FfprobePath = (Resolve-Path -LiteralPath $FfprobePath).Path
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$run = Join-Path $build ('r' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
[IO.Directory]::CreateDirectory($run) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $run 'RecordingAudioTests.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Runtime.Serialization.dll', 'System.Web.Extensions.dll')) {
    $compile += '/reference:' + (Join-Path $framework $name)
}
foreach ($file in @('GameDirectorRecordingData.cs', 'GameDirectorRecordingPng.cs', 'GameDirectorRecordingEncoder.cs')) {
    $compile += Join-Path $managed $file
}
$compile += Join-Path $PSScriptRoot 'RecordingAudioHarness.cs'
$output = @(& $dotnet @compile 2>&1)
if ($LASTEXITCODE) { throw ($output -join [Environment]::NewLine) }
$tests = @($FfmpegPath, $FfprobePath, $run)
if ($IncludeSlowChecks) { $tests += 'slow' }
$output = @(& $exe @tests 2>&1)
$result = $LASTEXITCODE
$output | Set-Content -LiteralPath (Join-Path $ReportDirectory 'audio-checks.txt') -Encoding UTF8
if ($result) { throw ($output -join [Environment]::NewLine) }
Copy-Item -LiteralPath (Join-Path $run 'recording-audio.json') -Destination $ReportDirectory -Force
$report = Get-Content -LiteralPath (Join-Path $ReportDirectory 'recording-audio.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Output ("Game audio: {0} checks PASS. Synthetic 30s H.264/AAC, timeline, fallback and cleanup. No client or device used." -f $report.checks)
