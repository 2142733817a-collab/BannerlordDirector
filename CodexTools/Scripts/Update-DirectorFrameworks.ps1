param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$StagingRoot = ''
)
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path -Parent $PSScriptRoot
if (!$StagingRoot) { $StagingRoot = Join-Path $toolsRoot 'External\Frameworks\Staging-Verified' }
$StagingRoot = (Resolve-Path -LiteralPath $StagingRoot).Path
$modulesRoot = (Resolve-Path -LiteralPath (Join-Path $GameRoot 'Modules')).Path
$gameBinPrefix = [IO.Path]::GetFullPath((Join-Path $GameRoot 'bin')).TrimEnd('\') + '\'
$hosts = @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($gameBinPrefix,[StringComparison]::OrdinalIgnoreCase) })
if ($hosts.Count) { throw 'Close Bannerlord, its launcher and the editor before upgrading frameworks. No process will be stopped.' }
$required = @{ 'Bannerlord.ButterLib'='2.12.0'; 'Bannerlord.MBOptionScreen'='5.12.3' }
$expectedArchiveDigests = @{ 'Bannerlord.ButterLib'='78ce51c40918e891585eec04b3141b4cacd2cdd3c573d953773813e5e0d1ba4b'; 'Bannerlord.MBOptionScreen'='4ae69f7d56c99264a2d52cea4fe809cf77e41d332598bcb32e84577e06f29769' }
$manifest = Get-Content -LiteralPath (Join-Path $StagingRoot 'verified-frameworks.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if (@($manifest.modules).Count -ne 2) { throw 'Expected exactly the two verified framework modules.' }
if (@($manifest.modules | Select-Object -ExpandProperty id -Unique).Count -ne 2) { throw 'Duplicate framework manifest IDs refused.' }
if ((Get-Item -LiteralPath $modulesRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked Modules root refused.' }
function Assert-Tree([string]$Root) {
    foreach ($item in @((Get-Item -LiteralPath $Root -Force)) + @(Get-ChildItem -LiteralPath $Root -Recurse -Force)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked framework path refused: $($item.FullName)" }
    }
}
function Assert-Target([string]$Target) {
    $absolute = [IO.Path]::GetFullPath($Target)
    if ((Split-Path -Parent $absolute) -ne $modulesRoot -or (Split-Path -Leaf $absolute) -notin @($required.Keys)) { throw "Unexpected upgrade target: $absolute" }
}
$plans = @()
foreach ($module in $manifest.modules) {
    $moduleId = [string]$module.id
    if (!$required.ContainsKey($moduleId) -or [string]$module.version -ne $required[$moduleId] -or $module.archive_sha256 -ne $expectedArchiveDigests[$moduleId]) { throw "Unexpected framework identity/version/digest: $moduleId" }
    $source = [IO.Path]::GetFullPath((Join-Path $StagingRoot "Modules\$moduleId"))
    $target = [IO.Path]::GetFullPath((Join-Path $modulesRoot $moduleId))
    Assert-Target $target
    if (!(Test-Path -LiteralPath $target -PathType Container)) { throw "Expected installed module missing: $moduleId" }
    Assert-Tree $source
    Assert-Tree $target
    [xml]$sourceXml = Get-Content -LiteralPath (Join-Path $source 'SubModule.xml') -Raw -Encoding UTF8
    [xml]$targetXml = Get-Content -LiteralPath (Join-Path $target 'SubModule.xml') -Raw -Encoding UTF8
    if ($sourceXml.Module.Id.value -ne $moduleId -or $sourceXml.Module.Version.value -ne ('v' + $required[$moduleId]) -or $targetXml.Module.Id.value -ne $moduleId) { throw "Framework descriptor mismatch: $moduleId" }
    $sourceFiles = @(Get-ChildItem -LiteralPath $source -Recurse -File -Force)
    if ($sourceFiles.Count -ne @($module.files_sha256.PSObject.Properties).Count) { throw "Verified source file count changed: $moduleId" }
    foreach ($file in $sourceFiles) {
        $relative = $file.FullName.Substring($source.Length + 1).Replace('\','/')
        $expected = $module.files_sha256.PSObject.Properties[$relative].Value
        if (!$expected -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) { throw "Framework staging changed: $moduleId/$relative" }
    }
    foreach ($file in Get-ChildItem -LiteralPath $target -Recurse -File -Force) {
        $lockProbe = $null
        try { $lockProbe = [IO.File]::Open($file.FullName,'Open','ReadWrite','None') }
        finally { if ($null -ne $lockProbe) { $lockProbe.Dispose() } }
    }
    $plans += [pscustomobject]@{id=$moduleId; source=$source; target=$target; old_version=[string]$targetXml.Module.Version.value; new_version=[string]$sourceXml.Module.Version.value; hashes=$module.files_sha256}
}
$releaseRoot = [IO.Path]::GetFullPath((Join-Path $toolsRoot 'Releases'))
$backupRoot = [IO.Path]::GetFullPath((Join-Path $releaseRoot ('frameworks-before-v0.7.0-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N'))))
if ((Split-Path -Parent $backupRoot) -ne $releaseRoot) { throw 'Backup escapes release workspace.' }
New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
$moved = @()
try {
    foreach ($plan in $plans) {
        Assert-Target $plan.target
        $backup = [IO.Path]::GetFullPath((Join-Path $backupRoot $plan.id))
        if ((Split-Path -Parent $backup) -ne $backupRoot) { throw 'Framework backup escapes its root.' }
        Move-Item -LiteralPath $plan.target -Destination $backup
        $moved += $plan
        Copy-Item -LiteralPath $plan.source -Destination $plan.target -Recurse
        foreach ($property in $plan.hashes.PSObject.Properties) {
            if ((Get-FileHash -LiteralPath (Join-Path $plan.target $property.Name) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $property.Value) { throw "Installed framework hash mismatch: $($plan.id)/$($property.Name)" }
        }
    }
} catch {
    $upgradeFailure = $_
    foreach ($plan in $moved) {
        Assert-Target $plan.target
        $failedCopy = [IO.Path]::GetFullPath((Join-Path $backupRoot ('failed-copy-' + $plan.id)))
        if ((Split-Path -Parent $failedCopy) -ne $backupRoot) { throw 'Rollback quarantine escapes backup.' }
        if (Test-Path -LiteralPath $plan.target) { Move-Item -LiteralPath $plan.target -Destination $failedCopy }
        Move-Item -LiteralPath (Join-Path $backupRoot $plan.id) -Destination $plan.target
    }
    throw $upgradeFailure
}
$report = [ordered]@{ result='passed'; game=$GameRoot; backup=$backupRoot; modules=@($plans | Select-Object id,old_version,new_version); all_installed_hashes_verified=$true; game_started=$false; time=[DateTimeOffset]::Now.ToString('O') }
$report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $toolsRoot 'Reports\framework-upgrade-v0.7.0.json') -Encoding UTF8
Write-Output "Upgraded only ButterLib 2.12.0 and MCM 5.12.3; originals preserved at $backupRoot"
