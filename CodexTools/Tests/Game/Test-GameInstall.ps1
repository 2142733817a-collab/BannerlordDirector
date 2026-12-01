param([string]$PackageRoot = '', [string]$VerificationReport = '')
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$fixtureRoot = Join-Path $toolsRoot ('Build\GameInstallFixture-' + [Guid]::NewGuid().ToString('N'))
$fixtureModules = Join-Path $fixtureRoot 'Game\Modules'
$fixtureTools = Join-Path $fixtureRoot 'Project\CodexTools'
$fixtureRuntime = Join-Path $fixtureRoot 'Project\ModulePackage\BannerlordAnimationRender'
New-Item -ItemType Directory -Force -Path $fixtureModules,(Join-Path $fixtureTools 'Scripts'),(Join-Path $fixtureTools 'Reports') | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $fixtureRuntime) | Out-Null
Copy-Item -LiteralPath (Join-Path $toolsRoot 'Scripts\Install-Mod.ps1') -Destination (Join-Path $fixtureTools 'Scripts')
if (!$PackageRoot) { $PackageRoot = Join-Path (Split-Path -Parent $toolsRoot) 'ModulePackage\BannerlordAnimationRender' }
if (!$VerificationReport) { $VerificationReport = Join-Path $toolsRoot 'Reports\package-verification.json' }
Copy-Item -LiteralPath $PackageRoot -Destination $fixtureRuntime -Recurse
$report = Get-Content -LiteralPath $VerificationReport -Raw -Encoding UTF8 | ConvertFrom-Json
$report.package = $fixtureRuntime
[IO.File]::WriteAllText((Join-Path $fixtureTools 'Reports\package-verification.json'),($report | ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($true))
$oldModule = Join-Path $fixtureModules 'BannerlordAnimationRender'
$oldEditorBin = Join-Path $oldModule 'bin\Win64_Shipping_wEditor'
New-Item -ItemType Directory -Force -Path $oldEditorBin | Out-Null
[IO.File]::WriteAllText((Join-Path $oldModule 'SubModule.xml'),'<Module><Id value="BannerlordAnimationRender"/><Version value="v0.5.1"/></Module>')
foreach ($obsoleteName in @('BannerlordAnimationRender.dll','BannerlordAnimationRender.Native.dll','BannerlordAnimationRender.Menu.dll')) {
    [IO.File]::WriteAllText((Join-Path $oldEditorBin $obsoleteName),'old-owned-editor-binary')
}
[IO.File]::WriteAllText((Join-Path $oldModule 'user-scene.txt'),'preserve-user-file')
$otherModule = Join-Path $fixtureModules 'OtherModule'
New-Item -ItemType Directory -Force -Path $otherModule | Out-Null
[IO.File]::WriteAllText((Join-Path $otherModule 'keep.txt'),'other-module-must-not-change')
$powershell51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
function Invoke-FixtureInstaller {
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $powershell51
    $startInfo.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $fixtureTools 'Scripts\Install-Mod.ps1') + '" -GameRoot "' + (Join-Path $fixtureRoot 'Game') + '"'
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    # Direct Process.Start bypasses pwsh's native-command WindowsPowerShell
    # PSModulePath compatibility adjustment. Give this child its Desktop modules.
    $startInfo.EnvironmentVariables['PSModulePath'] = (Join-Path $env:USERPROFILE 'Documents\WindowsPowerShell\Modules') + ';' + (Join-Path $env:ProgramFiles 'WindowsPowerShell\Modules') + ';' + (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules')
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        return [pscustomobject]@{code=$process.ExitCode; output=$stdout.Result; error=$stderr.Result}
    } finally { $process.Dispose() }
}
$installResult = Invoke-FixtureInstaller
if ($installResult.code -ne 0) { throw ('Windows PowerShell 5.1 fixture installation failed: ' + $installResult.error) }
foreach ($relative in $report.hashes_sha256.PSObject.Properties.Name) {
    if ((Get-FileHash -LiteralPath (Join-Path $oldModule $relative)).Hash.ToLowerInvariant() -ne $report.hashes_sha256.PSObject.Properties[$relative].Value) { throw "Fixture hash mismatch: $relative" }
}
if ((Get-ChildItem -LiteralPath $oldEditorBin -File).Count) { throw 'Owned obsolete editor DLLs were retained.' }
if ([IO.File]::ReadAllText((Join-Path $oldModule 'user-scene.txt')) -ne 'preserve-user-file') { throw 'Unowned user file was changed.' }
if ([IO.File]::ReadAllText((Join-Path $otherModule 'keep.txt')) -ne 'other-module-must-not-change') { throw 'Another module was changed.' }
$clientDll = Join-Path $oldModule 'bin\Win64_Shipping_Client\BannerlordAnimationRender.dll'
foreach ($lockTarget in @($clientDll,(Join-Path $oldModule 'tools\ffmpeg.exe'),(Join-Path $oldModule 'tools\BarWindowCapture.exe'))) {
    $fileLock = [IO.File]::Open($lockTarget,'Open','ReadWrite','None')
    try {
        $lockedResult = Invoke-FixtureInstaller
        if ($lockedResult.code -eq 0) { throw "Locked runtime/helper did not block installation: $lockTarget" }
    } finally { $fileLock.Dispose() }
}
$sourceLicense = Join-Path $fixtureRuntime 'tools\LICENSE.FFmpeg.txt'
$licenseBytes = [IO.File]::ReadAllBytes($sourceLicense)
try {
    [IO.File]::WriteAllText($sourceLicense,'changed-after-verification')
    $changedResult = Invoke-FixtureInstaller
    if ($changedResult.code -eq 0) { throw 'Changed helper package was not refused.' }
    foreach ($relative in $report.hashes_sha256.PSObject.Properties.Name) {
        if ((Get-FileHash -LiteralPath (Join-Path $oldModule $relative)).Hash.ToLowerInvariant() -ne $report.hashes_sha256.PSObject.Properties[$relative].Value) { throw 'Refused package modified an installed file.' }
    }
} finally { [IO.File]::WriteAllBytes($sourceLicense,$licenseBytes) }
[ordered]@{result='passed'; powershell='WindowsPowerShell5.1'; fixture=$fixtureRoot; new_file_hashes_verified=$true; file_count=@($report.hashes_sha256.PSObject.Properties).Count; obsolete_editor_cleanup=$true; unowned_user_file_preserved=$true; other_module_preserved=$true; locked_dll_and_ffmpeg_refused=$true; changed_helper_refused=$true; real_game_execution=$false} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $toolsRoot 'Reports\game-install-fixture-v0.8.12.json') -Encoding UTF8
Write-Output 'Windows PowerShell 5.1 install fixture passed: all package hashes, obsolete cleanup, user/other-module preservation, DLL/helper locks and changed-helper refusal.'
