param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord'
)

$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path -Parent $PSScriptRoot
$sageRoot = Join-Path $toolsRoot 'External\BannerlordSage'
$bunPath = Join-Path $env:USERPROFILE '.bun\bin\bun.exe'
$ilspyPath = Join-Path $toolsRoot 'External\ILSpyCmd\ilspycmd.exe'
$selectedDlls = @(
    'bin\Win64_Shipping_wEditor\TaleWorlds.Engine.dll',
    'bin\Win64_Shipping_wEditor\TaleWorlds.MountAndBlade.dll',
    'Modules\Native\bin\Win64_Shipping_wEditor\TaleWorlds.MountAndBlade.View.dll'
)

foreach ($required in @($bunPath, $ilspyPath, (Join-Path $sageRoot 'package.json'))) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw ('Missing local tool: ' + $required)
    }
}

# BannerlordSage can fall back to basename matching for a missing DLL path.
# Validate every exact editor path ourselves before invoking its setup.
$setupArgs = @(
    'run', 'src/entrypoints/bannerlord-setup.ts',
    '--game-dir', (Get-Item -LiteralPath $GameRoot).FullName,
    '--ilspycmd', $ilspyPath,
    '--xml-scope', 'official',
    '--skip-docs', '--no-index', '--accept-disclaimer', '--decompile-jobs', '2'
)
foreach ($relative in $selectedDlls) {
    $absolute = Join-Path $GameRoot $relative
    if (-not (Test-Path -LiteralPath $absolute -PathType Leaf)) {
        throw ('Required editor DLL is missing; no client fallback allowed: ' + $absolute)
    }
    $setupArgs += @('--dll', (Get-Item -LiteralPath $absolute).FullName)
}

# Only local extracted/indexed files under External/BannerlordSage are written.
# No --clean, game installation, window control, or project-memory calls.
Push-Location -LiteralPath $sageRoot
try {
    & $bunPath @setupArgs
    if ($LASTEXITCODE -ne 0) { throw ('BannerlordSage setup failed: ' + $LASTEXITCODE) }
    # Keep writers in separate processes. An incremental setup failed with
    # SQLITE_READONLY after its schema probes, and its retry skipped the index
    # because extraction fingerprints had already been saved. Always run the
    # incremental indexers explicitly, including after a previous partial setup.
    foreach ($indexer in @('index-csharp.ts', 'index-xml.ts', 'index-bannerlord-gameplay.ts')) {
        & $bunPath run ('src/scripts/' + $indexer)
        if ($LASTEXITCODE -ne 0) { throw ($indexer + ' failed: ' + $LASTEXITCODE) }
    }
}
finally { Pop-Location }
