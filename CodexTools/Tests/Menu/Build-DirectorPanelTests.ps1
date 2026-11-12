param(
    [string]$QtRoot = (Join-Path $PSScriptRoot '..\..\Research\phase6-panel\menu\dependencies\5.11.2\msvc2017_64'),
    [string]$VcVars = 'C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat'
)
$ErrorActionPreference = 'Stop'
$QtRoot = [IO.Path]::GetFullPath($QtRoot)
$base = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$out = Join-Path $PSScriptRoot 'DirectorBuild'
$evidence = Join-Path $base 'Research\phase7-director\qt-panel'
[IO.Directory]::CreateDirectory($out) | Out-Null
[IO.Directory]::CreateDirectory($evidence) | Out-Null
$rsp = @('/nologo','/std:c++17','/EHsc','/MD','/W4','/WX','/utf-8','/DBAR_MENU_TESTING',
    ('/external:I"'+$QtRoot+'\include"'),('/external:I"'+$QtRoot+'\include\QtCore"'),
    ('/external:I"'+$QtRoot+'\include\QtGui"'),('/external:I"'+$QtRoot+'\include\QtWidgets"'),'/external:W0',
    ('"'+$base+'\Source\Native\RenderMenuBridge.cpp"'),('"'+$base+'\Source\Native\RenderPanelBridge.cpp"'),
    ('"'+$PSScriptRoot+'\DirectorPanelTests.cpp"'),('/Fe:"'+$out+'\DirectorPanelTests.exe"'),
    '/link',('/LIBPATH:"'+$QtRoot+'\lib"'),'Qt5Core.lib','Qt5Gui.lib','Qt5Widgets.lib','bcrypt.lib')
$rspPath = Join-Path $out 'director-tests.rsp'
[IO.File]::WriteAllText($rspPath, ($rsp -join ' '), [Text.Encoding]::Unicode)
Push-Location $out
try {
    # An integrated build already has the x64 compiler environment. Repeating
    # vcvars appends PATH entries and can exceed cmd.exe's 8191-character limit.
    $availableCompiler = Get-Command cl.exe -ErrorAction SilentlyContinue
    if ($availableCompiler -and $env:VCINSTALLDIR -and $env:INCLUDE -and $env:LIB) {
        & $availableCompiler.Source ('@' + $rspPath)
    } else {
        & cmd.exe /d /s /c ('call "'+$VcVars+'" >nul && cl.exe @"'+$rspPath+'"')
    }
    if ($LASTEXITCODE -ne 0) { throw "Director panel harness compile failed: $LASTEXITCODE" }
    $oldPath = $env:PATH; $oldPlatform = $env:QT_QPA_PLATFORM; $oldPlugins = $env:QT_QPA_PLATFORM_PLUGIN_PATH
    try {
        $env:PATH = "$QtRoot\bin;$oldPath"
        $env:QT_QPA_PLATFORM = 'offscreen'
        $env:QT_QPA_PLATFORM_PLUGIN_PATH = "$QtRoot\plugins\platforms"
        $output = & (Join-Path $out 'DirectorPanelTests.exe') (Join-Path $evidence 'qt-director-offscreen.png') 2>&1
        $exitCode = $LASTEXITCODE
        $output | Tee-Object -FilePath (Join-Path $evidence 'director-offscreen-test-output.txt')
        if ($exitCode -ne 0) { throw "Director panel harness failed: $exitCode" }
        $summary = $output | Where-Object { "$_" -match 'DirectorPanelTests: (\d+) checks passed' } | Select-Object -Last 1
        $count = 0
        if ("$summary" -match 'DirectorPanelTests: (\d+) checks passed') { $count = [int]$Matches[1] }
        [ordered]@{schema_version=2;native_loaded=$false;qt_version='5.11.2';platform='offscreen';
            compiler='MSVC x64 /MD /W4 /WX';checks_passed=$count;mock_director_queue=$true;
            offline_font_fixture='C:/Windows/Fonts/msyh.ttc';
            screenshot=(Join-Path $evidence 'qt-director-offscreen.png');actual_editor_verified=$false} |
            ConvertTo-Json | Set-Content -Encoding utf8 -LiteralPath (Join-Path $evidence 'director-offscreen-result.json')
    } finally { $env:PATH=$oldPath; $env:QT_QPA_PLATFORM=$oldPlatform; $env:QT_QPA_PLATFORM_PLUGIN_PATH=$oldPlugins }
} finally { Pop-Location }
