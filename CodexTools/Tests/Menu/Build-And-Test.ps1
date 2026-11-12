param(
    [string]$QtRoot = (Join-Path $PSScriptRoot '..\..\Research\phase6-panel\menu\dependencies\5.11.2\msvc2017_64'),
    [string]$VcVars = 'C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat'
)
$ErrorActionPreference = 'Stop'
$QtRoot = [IO.Path]::GetFullPath($QtRoot)
$out = Join-Path $PSScriptRoot 'Build'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\Source\Native\RenderMenuBridge.cpp'))
$rsp = @(
    '/nologo', '/std:c++17', '/EHsc', '/MD', '/W4', '/WX', '/utf-8', '/DBAR_MENU_TESTING',
    ('/external:I"' + $QtRoot + '\include"'),
    ('/external:I"' + $QtRoot + '\include\QtCore"'),
    ('/external:I"' + $QtRoot + '\include\QtGui"'),
    ('/external:I"' + $QtRoot + '\include\QtWidgets"'), '/external:W0',
    ('"' + $source + '"'), ('"' + (Join-Path $PSScriptRoot 'MenuBridgeTests.cpp') + '"'),
    ('/Fe:"' + (Join-Path $out 'MenuBridgeTests.exe') + '"'),
    '/link', ('/LIBPATH:"' + $QtRoot + '\lib"'), 'Qt5Core.lib', 'Qt5Gui.lib', 'Qt5Widgets.lib', 'bcrypt.lib'
)
$rspPath = Join-Path $out 'tests.rsp'
[IO.File]::WriteAllText($rspPath, ($rsp -join ' '), [Text.Encoding]::Unicode)
Push-Location $out
try {
    $availableCompiler = Get-Command cl.exe -ErrorAction SilentlyContinue
    if ($availableCompiler -and $env:VCINSTALLDIR -and $env:INCLUDE -and $env:LIB) {
        & $availableCompiler.Source ('@' + $rspPath)
    } else {
        & cmd.exe /d /s /c ('call "' + $VcVars + '" >nul && cl.exe @"' + $rspPath + '"')
    }
    if ($LASTEXITCODE -ne 0) { throw "Menu harness compile failed: $LASTEXITCODE" }
    $oldPath = $env:PATH
    $oldPlatform = $env:QT_QPA_PLATFORM
    $oldPlugins = $env:QT_QPA_PLATFORM_PLUGIN_PATH
    try {
        $env:PATH = "$QtRoot\bin;$oldPath"
        $env:QT_QPA_PLATFORM = 'offscreen'
        $env:QT_QPA_PLATFORM_PLUGIN_PATH = "$QtRoot\plugins\platforms"
        & (Join-Path $out 'MenuBridgeTests.exe')
        if ($LASTEXITCODE -ne 0) { throw "Menu harness failed: $LASTEXITCODE" }
    } finally {
        $env:PATH = $oldPath
        $env:QT_QPA_PLATFORM = $oldPlatform
        $env:QT_QPA_PLATFORM_PLUGIN_PATH = $oldPlugins
    }
} finally { Pop-Location }
