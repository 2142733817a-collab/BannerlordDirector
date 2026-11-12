param(
    [string]$QtRoot = (Join-Path $PSScriptRoot '..\..\Research\phase6-panel\menu\dependencies\5.11.2\msvc2017_64'),
    [string]$VcVars = 'C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat'
)
$ErrorActionPreference = 'Stop'
$QtRoot = [IO.Path]::GetFullPath($QtRoot)
$base = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$out = Join-Path $PSScriptRoot 'PanelBuild'
$evidence = Join-Path $base 'Research\phase6-panel\menu'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$rsp = @('/nologo','/std:c++17','/EHsc','/MD','/W4','/WX','/utf-8','/DBAR_MENU_TESTING',
    ('/external:I"'+$QtRoot+'\include"'),('/external:I"'+$QtRoot+'\include\QtCore"'),
    ('/external:I"'+$QtRoot+'\include\QtGui"'),('/external:I"'+$QtRoot+'\include\QtWidgets"'),'/external:W0',
    ('"'+$base+'\Source\Native\RenderMenuBridge.cpp"'),('"'+$base+'\Source\Native\RenderPanelBridge.cpp"'),
    ('"'+$PSScriptRoot+'\PanelBridgeTests.cpp"'),('/Fe:"'+$out+'\PanelBridgeTests.exe"'),
    '/link',('/LIBPATH:"'+$QtRoot+'\lib"'),'Qt5Core.lib','Qt5Gui.lib','Qt5Widgets.lib','bcrypt.lib')
$rspPath = Join-Path $out 'panel-tests.rsp'
[IO.File]::WriteAllText($rspPath, ($rsp -join ' '), [Text.Encoding]::Unicode)
Push-Location $out
try {
    & cmd.exe /d /s /c ('call "'+$VcVars+'" >nul && cl.exe @"'+$rspPath+'"')
    if ($LASTEXITCODE -ne 0) { throw "Panel harness compile failed: $LASTEXITCODE" }
    $oldPath = $env:PATH; $oldPlatform = $env:QT_QPA_PLATFORM; $oldPlugins = $env:QT_QPA_PLATFORM_PLUGIN_PATH
    try {
        $env:PATH = "$QtRoot\bin;$oldPath"
        $env:QT_QPA_PLATFORM = 'offscreen'
        $env:QT_QPA_PLATFORM_PLUGIN_PATH = "$QtRoot\plugins\platforms"
        $output = & (Join-Path $out 'PanelBridgeTests.exe') (Join-Path $evidence 'qt-panel-offscreen.png') 2>&1
        $exitCode = $LASTEXITCODE
        $output | Tee-Object -FilePath (Join-Path $evidence 'panel-offscreen-test-output.txt')
        if ($exitCode -ne 0) { throw "Panel harness failed: $exitCode" }
        $summary = $output | Where-Object { "$_" -match 'PanelBridgeTests: (\d+) checks passed' } | Select-Object -Last 1
        $count = 0
        if ("$summary" -match 'PanelBridgeTests: (\d+) checks passed') { $count = [int]$Matches[1] }
        [ordered]@{schema_version=1;native_loaded=$false;qt_version='5.11.2';platform='offscreen';
            compiler='MSVC x64 /MD /W4 /WX';checks_passed=$count;mock_file_service=$true;
            offline_font_fixture='C:/Windows/Fonts/msyh.ttc';
            screenshot=(Join-Path $evidence 'qt-panel-offscreen.png');actual_editor_verified=$false} |
            ConvertTo-Json | Set-Content -Encoding utf8 -LiteralPath (Join-Path $evidence 'panel-offscreen-result.json')
    } finally { $env:PATH=$oldPath; $env:QT_QPA_PLATFORM=$oldPlatform; $env:QT_QPA_PLATFORM_PLUGIN_PATH=$oldPlugins }
} finally { Pop-Location }
