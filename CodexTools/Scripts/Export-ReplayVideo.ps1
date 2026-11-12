param(
    [Parameter(Mandatory=$true)][string]$InputDirectory,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$Fps = '60',
    [string]$Ffmpeg,
    [string]$Audio,
    [switch]$NoAudio,
    [switch]$PlanOnly,
    [string]$Python
)
$ErrorActionPreference = 'Stop'
if ($Audio -and $NoAudio) { throw 'Audio and NoAudio are mutually exclusive.' }
if (-not $Python) {
    $bundledPython = Join-Path (Split-Path -Parent $PSScriptRoot) 'External\windows-mcp-env\Scripts\python.exe'
    if (Test-Path -LiteralPath $bundledPython -PathType Leaf) { $Python = $bundledPython }
    else { $Python = (Get-Command python -ErrorAction Stop).Source }
}
$encodeScript = Join-Path $PSScriptRoot 'Encode-ReplayVideo.py'
$encodeArguments = @($encodeScript, $InputDirectory, $Output, '--fps', $Fps)
if ($Ffmpeg) { $encodeArguments += @('--ffmpeg', $Ffmpeg) }
if ($Audio) { $encodeArguments += @('--audio', $Audio) }
if ($NoAudio) { $encodeArguments += '--no-audio' }
if ($PlanOnly) { $encodeArguments += '--plan-only' }
$env:PYTHONIOENCODING = 'utf-8'
& $Python @encodeArguments
if ($LASTEXITCODE -ne 0) { throw "Replay video export failed with exit code $LASTEXITCODE" }
