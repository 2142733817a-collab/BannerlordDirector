param()
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$fixture = Join-Path $toolsRoot ('Build\FrameworkUpgradeFixture-' + [Guid]::NewGuid().ToString('N'))
$fixtureTools = Join-Path $fixture 'CodexTools'
$fixtureGame = Join-Path $fixture 'Game'
$modules = Join-Path $fixtureGame 'Modules'
New-Item -ItemType Directory -Force -Path (Join-Path $fixtureTools 'Scripts'),(Join-Path $fixtureTools 'Reports'),$modules | Out-Null
Copy-Item -LiteralPath (Join-Path $toolsRoot 'Scripts\Update-DirectorFrameworks.ps1') -Destination (Join-Path $fixtureTools 'Scripts')
$versions = @{ 'Bannerlord.ButterLib'='2.11.1'; 'Bannerlord.MBOptionScreen'='5.12.2' }
foreach ($id in $versions.Keys) {
    $directory = Join-Path $modules $id
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    [IO.File]::WriteAllText((Join-Path $directory 'SubModule.xml'),('<Module><Id value="' + $id + '"/><Version value="v' + $versions[$id] + '"/></Module>'))
    [IO.File]::WriteAllText((Join-Path $directory 'previous-user-file.txt'),'retain-in-backup')
}
$other = Join-Path $modules 'OtherModule'
New-Item -ItemType Directory -Force -Path $other | Out-Null
[IO.File]::WriteAllText((Join-Path $other 'keep.txt'),'unchanged-other-module')
$stage = Join-Path $toolsRoot 'External\Frameworks\Staging-Verified'
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$start.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $fixtureTools 'Scripts\Update-DirectorFrameworks.ps1') + '" -GameRoot "' + $fixtureGame + '" -StagingRoot "' + $stage + '"'
$start.UseShellExecute=$false; $start.CreateNoWindow=$true; $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
$start.EnvironmentVariables['PSModulePath'] = (Join-Path $env:USERPROFILE 'Documents\WindowsPowerShell\Modules') + ';' + (Join-Path $env:ProgramFiles 'WindowsPowerShell\Modules') + ';' + (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules')
$process = [Diagnostics.Process]::Start($start)
try {
    $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    if ($process.ExitCode) { throw ('Windows PowerShell 5.1 framework fixture failed: ' + $stderr.Result) }
} finally { $process.Dispose() }
$report = Get-Content -LiteralPath (Join-Path $fixtureTools 'Reports\framework-upgrade-v0.7.0.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($report.result -ne 'passed' -or !$report.all_installed_hashes_verified -or @($report.modules).Count -ne 2) { throw 'Fixture upgrade report is invalid.' }
foreach ($id in $versions.Keys) {
    $previous = Join-Path $report.backup ($id + '\previous-user-file.txt')
    if ([IO.File]::ReadAllText($previous) -ne 'retain-in-backup') { throw 'Complete old module was not backed up.' }
    [xml]$backupXml = Get-Content -LiteralPath (Join-Path $report.backup ($id + '\SubModule.xml')) -Raw
    if ($backupXml.Module.Version.value -ne ('v' + $versions[$id])) { throw 'Original module identity/version was not preserved.' }
}
if ([IO.File]::ReadAllText((Join-Path $other 'keep.txt')) -ne 'unchanged-other-module') { throw 'Upgrade changed an unrelated module.' }
# A held target file must block every module mutation before backups are made.
$lock = [IO.File]::Open((Join-Path $modules 'Bannerlord.MBOptionScreen\SubModule.xml'),'Open','ReadWrite','None')
try {
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync(); $process.WaitForExit()
        if (!$process.ExitCode) { throw 'A locked framework file did not refuse upgrading.' }
    } finally { $process.Dispose() }
} finally { $lock.Dispose() }
Write-Output 'Windows PowerShell 5.1 framework fixture passed: both official versions and hashes, complete old-module backups, unrelated module preserved, locked-file refusal. No actual installation changed.'
