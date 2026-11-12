param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\NestedMenuOwnershipRegression'
if (-not $ReportDirectory) { $ReportDirectory = Join-Path $toolsRoot 'Research\phase7-menu-parent-fix\policy-tests' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$utf8Bom = [Text.UTF8Encoding]::new($true)
$qtRoot = Join-Path $toolsRoot 'Research\phase6-panel\menu\dependencies\5.11.2\msvc2017_64'
$source = Join-Path $PSScriptRoot 'NestedMenuOwnershipRegression.cpp'
$header = Join-Path $toolsRoot 'Source\Native\MenuBarOwnership.h'
$bridge = Join-Path $toolsRoot 'Source\Native\RenderMenuBridge.cpp'
$bridgeText = [IO.File]::ReadAllText($bridge)
if (([regex]::Matches($bridgeText, 'bar_menu_policy::OwnsMenuBar\(')).Count -lt 2) { throw 'Production discovery and validation must call tested ownership helper.' }
if ($bridgeText -notmatch 'diagnostic\.ownedMenuBars\s*!=\s*1') { throw 'Production discovery must reject ambiguous/unowned menus.' }
$availableCompiler = Get-Command cl.exe -ErrorAction SilentlyContinue
if ($availableCompiler -and $env:VCINSTALLDIR -and $env:INCLUDE -and $env:LIB) {
    $compiler = $availableCompiler.Source
} else {
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsRoot = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsRoot) { throw 'MSVC x64 tools required.' }
$vcvars = Join-Path $vsRoot 'VC\Auxiliary\Build\vcvars64.bat'
$toolset = Get-ChildItem -LiteralPath (Join-Path $vsRoot 'VC\Tools\MSVC') -Directory | Sort-Object Name -Descending | Select-Object -First 1
$compiler = Join-Path $toolset.FullName 'bin\Hostx64\x64\cl.exe'
$environmentLines = & $env:ComSpec /d /c "call `"$vcvars`" >nul && set"
if ($LASTEXITCODE -ne 0) { throw 'MSVC environment initialization failed.' }
foreach ($line in $environmentLines) {
    $separator = $line.IndexOf('=')
    if ($separator -le 0) { continue }
    $name = $line.Substring(0, $separator)
    if ($name -match '^(PATH|INCLUDE|LIB|LIBPATH)$' -or $name -match '^(VC|VS|WindowsSdk|WindowsSDK|UniversalCRT|UCRT|ExtensionSdk|Framework)') {
        [Environment]::SetEnvironmentVariable($name, $line.Substring($separator + 1), 'Process')
    }
}
}
$commonArgs = @('/nologo','/std:c++17','/EHsc','/utf-8','/W4','/WX','/O2','/MD',('/external:I' + $qtRoot + '\include'),('/external:I' + $qtRoot + '\include\QtCore'),('/external:I' + $qtRoot + '\include\QtGui'),('/external:I' + $qtRoot + '\include\QtWidgets'),'/external:W0')
$linkArgs = @('/link','/INCREMENTAL:NO',('/LIBPATH:' + $qtRoot + '\lib'),'Qt5Core.lib','Qt5Gui.lib','Qt5Widgets.lib')
function Build-TestBinary([string]$InputFile,[string]$Name) {
    $exe = Join-Path $build ($Name + '.exe')
    $output = @(& $compiler @commonArgs $InputFile ('/Fo:' + (Join-Path $build ($Name + '.obj'))) ('/Fe:' + $exe) @linkArgs 2>&1)
    $code = $LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $ReportDirectory ($Name + '-build.txt')), ($output -join [Environment]::NewLine), $utf8Bom)
    if ($code -ne 0) { throw ('Ownership test compile failed: ' + $Name) }
    return $exe
}
$exe = Build-TestBinary $source 'NestedMenuOwnershipRegression'
$mutantHeader = '#pragma once' + [Environment]::NewLine + '#include <QtWidgets/QMainWindow>' + [Environment]::NewLine + '#include <QtWidgets/QMenuBar>' + [Environment]::NewLine + 'namespace bar_menu_policy { inline bool OwnsMenuBar(const QMainWindow* w, const QMenuBar* b) { return w && b && b->parentWidget()==w; } }'
[IO.File]::WriteAllText((Join-Path $build 'OldDirectParentPolicy.h'),$mutantHeader,$utf8Bom)
$mutantSource = [IO.File]::ReadAllText($source).Replace('"../../Source/Native/MenuBarOwnership.h"','"OldDirectParentPolicy.h"')
if ($mutantSource -eq [IO.File]::ReadAllText($source)) { throw 'Mutation include not isolated.' }
$mutantPath = Join-Path $build 'OldDirectParentRegression.cpp'
[IO.File]::WriteAllText($mutantPath,$mutantSource,$utf8Bom)
$mutantExe = Build-TestBinary $mutantPath 'OldDirectParentRegression'
$oldPath = $env:PATH
$oldPlatform = $env:QT_QPA_PLATFORM
$oldPlugins = $env:QT_QPA_PLATFORM_PLUGIN_PATH
try {
    $env:PATH = "$qtRoot\bin;$oldPath"
    $env:QT_QPA_PLATFORM = 'offscreen'
    $env:QT_QPA_PLATFORM_PLUGIN_PATH = "$qtRoot\plugins\platforms"
    $output = @(& $exe 2>&1)
    $code = $LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'production-policy-test.txt'),($output -join [Environment]::NewLine),$utf8Bom)
    if ($code -ne 0) { throw 'Production ownership regression failed.' }
    $mutantOutput = @(& $mutantExe 2>&1)
    $mutantCode = $LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'old-direct-parent-test.txt'),($mutantOutput -join [Environment]::NewLine),$utf8Bom)
    if ($mutantCode -eq 0 -or ($mutantOutput -join "`n") -notmatch 'FAIL: native nested menu accepted by production policy') { throw 'Old parent restriction not detected by regression.' }
} finally {
    $env:PATH = $oldPath
    $env:QT_QPA_PLATFORM = $oldPlatform
    $env:QT_QPA_PLATFORM_PLUGIN_PATH = $oldPlugins
}
$hashes = [ordered]@{}
foreach ($file in @($header,$bridge,$source,$PSCommandPath)) { $hashes[[IO.Path]::GetFileName($file)] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }
$report = [ordered]@{ mode='isolated_actual_production_header_qt5112_offscreen'; checks_passed=@($output | Where-Object { $_ -match '^PASS: ' }).Count; production_wiring_checks=2; old_direct_parent_mutation_rejected=$true; source_sha256=$hashes; editor_loaded=$false; existing_windows_read=$false; actual_editor_menu_verified=$false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'nested-menu-ownership-result.json'),($report | ConvertTo-Json -Depth 5),$utf8Bom)
Write-Output ('NestedMenuOwnershipRegression: ' + $report.checks_passed + ' checks; production helper, integration wiring, old parent mutation rejected. Editor not loaded.')
