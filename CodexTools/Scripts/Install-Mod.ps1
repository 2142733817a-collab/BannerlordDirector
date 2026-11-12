param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path -Parent $PSScriptRoot
$sourceRoot = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $toolsRoot) 'ModulePackage\BannerlordAnimationRender'))
$modulesRoot = (Resolve-Path -LiteralPath (Join-Path $GameRoot 'Modules')).Path
$destinationRoot = [IO.Path]::GetFullPath((Join-Path $modulesRoot 'BannerlordAnimationRender'))
if (-not $destinationRoot.StartsWith($modulesRoot.TrimEnd('\') + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Destination escapes Modules.' }
$report = Get-Content -LiteralPath (Join-Path $toolsRoot 'Reports\package-verification.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($report.result -ne 'passed' -or $report.version -ne '0.8.11' -or $report.package -ne $sourceRoot) { throw 'Build and verify the published package first.' }
$gameBinPrefix = [IO.Path]::GetFullPath((Join-Path $GameRoot 'bin')) + '\'
$runningHosts = @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($gameBinPrefix,[StringComparison]::OrdinalIgnoreCase) })
if ($runningHosts.Count) { throw '请关闭游戏、启动器和编辑器后再安装；不会关闭窗口或替换正在运行的 DLL。' }
$allowed = @('SubModule.xml','bin/Win64_Shipping_Client/BannerlordAnimationRender.dll','GUI/Prefabs/BARGameDirector.xml','GUI/Prefabs/BARScenePicker.xml','tools/ffmpeg.exe','tools/BarWindowCapture.exe','tools/LICENSE.FFmpeg.txt','tools/FFmpeg-SOURCE.txt')
$obsolete = @('bin/Win64_Shipping_wEditor/BannerlordAnimationRender.dll','bin/Win64_Shipping_wEditor/BannerlordAnimationRender.Native.dll','bin/Win64_Shipping_wEditor/BannerlordAnimationRender.Menu.dll')
if (@($report.hashes_sha256.PSObject.Properties).Count -ne $allowed.Count) { throw 'Invalid package manifest file count.' }
foreach ($relative in $allowed) {
    $expected = $report.hashes_sha256.PSObject.Properties[$relative].Value
    if (-not $expected -or (Get-FileHash -LiteralPath (Join-Path $sourceRoot $relative) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) { throw "Package changed after verification: $relative" }
}
if (Test-Path -LiteralPath $destinationRoot) {
    if ((Get-Item -LiteralPath $destinationRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing linked destination.' }
    [xml]$existing = Get-Content -LiteralPath (Join-Path $destinationRoot 'SubModule.xml') -Raw -Encoding UTF8
    if ($existing.Module.Id.value -ne 'BannerlordAnimationRender') { throw 'Destination belongs to another module.' }
}
foreach ($relative in @($allowed + $obsolete)) {
    $target = [IO.Path]::GetFullPath((Join-Path $destinationRoot $relative))
    if (-not $target.StartsWith($destinationRoot + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Target escapes module.' }
    $inspect = $target
    while ($inspect.StartsWith($destinationRoot,[StringComparison]::OrdinalIgnoreCase)) {
        if ((Test-Path -LiteralPath $inspect) -and ((Get-Item -LiteralPath $inspect -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Refusing linked path: $inspect" }
        if ($inspect -eq $destinationRoot) { break }
        $inspect = Split-Path -Parent $inspect
    }
    if (Test-Path -LiteralPath $target -PathType Leaf) {
        $stream = $null
        try { $stream = [IO.File]::Open($target,'Open','ReadWrite','None') }
        finally { if ($null -ne $stream) { $stream.Dispose() } }
    }
}
$backupRoot = Join-Path $toolsRoot ('Releases\installed-before-v0.8.11-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss'))
$existed = @{}
foreach ($relative in @($allowed + $obsolete)) {
    $target = Join-Path $destinationRoot $relative
    $existed[$relative] = Test-Path -LiteralPath $target -PathType Leaf
    if ($existed[$relative]) {
        $backup = Join-Path $backupRoot $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $backup) | Out-Null
        Copy-Item -LiteralPath $target -Destination $backup -Force
    }
}
try {
    foreach ($relative in $allowed) {
        $target = Join-Path $destinationRoot $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Copy-Item -LiteralPath (Join-Path $sourceRoot $relative) -Destination $target -Force
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -ne $report.hashes_sha256.PSObject.Properties[$relative].Value) { throw "Installed hash mismatch: $relative" }
    }
    foreach ($relative in $obsolete) {
        $target = [IO.Path]::GetFullPath((Join-Path $destinationRoot $relative))
        if (-not $target.StartsWith($destinationRoot + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Obsolete target escapes module.' }
        if (Test-Path -LiteralPath $target -PathType Leaf) { Remove-Item -LiteralPath $target -Force }
    }
} catch {
    $installFailure = $_
    foreach ($relative in @($allowed + $obsolete)) {
        $target = Join-Path $destinationRoot $relative
        if ($existed[$relative]) { Copy-Item -LiteralPath (Join-Path $backupRoot $relative) -Destination $target -Force }
        elseif (Test-Path -LiteralPath $target -PathType Leaf) { Remove-Item -LiteralPath $target -Force }
    }
    throw $installFailure
}
[ordered]@{ module='BannerlordAnimationRender'; version=$report.version; destination=$destinationRoot; hashes_verified=$true; file_count=$allowed.Count; obsolete_editor_files_removed=$true; previous_runtime_backup=$backupRoot; time=[DateTimeOffset]::Now.ToString('O') } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $toolsRoot 'Reports\installation-verification.json') -Encoding UTF8
Write-Output "Installed pure game v0.8.11: $destinationRoot"
