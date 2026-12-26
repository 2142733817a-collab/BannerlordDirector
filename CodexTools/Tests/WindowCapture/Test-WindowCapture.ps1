param([string]$Executable)
$ErrorActionPreference = 'Stop'
if (!$Executable) { $Executable = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'Build\WindowCapture\BarWindowCapture.exe' }
if (!(Test-Path -LiteralPath $Executable)) { throw 'Build BarWindowCapture first.' }
function Invoke-HelperCase([string]$Arguments, [int]$ExpectedExit, [string]$ExpectedText) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $Executable
    $start.Arguments = $Arguments
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardInput = $true
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    try {
        if (!$process.Start()) { throw 'Helper did not start.' }
        $process.StandardInput.Close()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(5000)) { $process.Kill(); throw "Helper failed to exit for argument test: $Arguments" }
        $text = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne $ExpectedExit -or $text -notmatch $ExpectedText) {
            throw "Unexpected helper result [$($process.ExitCode)] for [$Arguments]: $text"
        }
        if ($ExpectedExit -ne 0 -and $stdout.Result.Length -ne 0) { throw 'Argument failure polluted binary stdout.' }
    } finally { $process.Dispose() }
}
Invoke-HelperCase '--self-test' 0 '78 checks passed; no windows or capture APIs accessed'
Invoke-HelperCase '' 2 'expected nonzero'
Invoke-HelperCase '--hwnd 0 --pid 42 --fps 30' 2 'expected nonzero'
Invoke-HelperCase '--hwnd -1 --pid 42 --fps 30' 2 'unsigned decimal'
Invoke-HelperCase '--hwnd 1 --pid 42 --fps 0' 2 'FPS must be'
Invoke-HelperCase '--hwnd 1 --pid 42 --fps 121' 2 'FPS must be'
Invoke-HelperCase '--hwnd 1 --pid 4294967296 --fps 30' 2 'PID out of range'
Invoke-HelperCase '--monitor 1 --pid 42 --fps 30' 2 'unknown argument'
Invoke-HelperCase '--hwnd 1 --pid 42 --fps 30 --hwnd 2' 2 'duplicate argument'
Invoke-HelperCase '--hwnd 1 --pid 42 --fps 30 --audio-pcm a.pcm --audio-pcm b.pcm' 2 'duplicate argument'
Invoke-HelperCase '--hwnd 1 --pid 42 --fps 30 --audio-pcm ""' 2 'missing --audio-pcm'
Write-Output 'WindowCapture checks: 78 host and algorithm checks + 10 command failure cases passed. No capture was started.'
