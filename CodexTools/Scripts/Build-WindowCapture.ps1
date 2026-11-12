param([switch]$SkipSelfTest)
$ErrorActionPreference = 'Stop'
$toolsRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $toolsRoot 'Source\WindowCapture\BarWindowCapture.cpp'
$outputRoot = Join-Path $toolsRoot 'Build\WindowCapture'
$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio locator is missing.' }
$vsRoot = (& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1)
if (!$vsRoot) { throw 'Visual Studio C++ x64 build tools are required.' }
$msvcRoot = Get-ChildItem -LiteralPath (Join-Path $vsRoot 'VC\Tools\MSVC') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$msvcRoot) { throw 'MSVC compiler directory not found.' }
$sdkRoot = Join-Path $programFilesX86 'Windows Kits\10'
$sdkVersion = '10.0.26100.0'
$sdkInclude = Join-Path $sdkRoot "Include\$sdkVersion"
foreach ($part in @('cppwinrt','um','shared','ucrt','winrt')) {
    if (!(Test-Path -LiteralPath (Join-Path $sdkInclude $part))) { throw "Windows SDK $sdkVersion ($part) is required." }
}
New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
$exePath = Join-Path $outputRoot 'BarWindowCapture.exe'
$objPath = Join-Path $outputRoot 'BarWindowCapture.obj'
$clPath = Join-Path $msvcRoot.FullName 'bin\Hostx64\x64\cl.exe'
$compilerArgs = @('/nologo','/std:c++20','/EHsc','/W4','/WX','/MT','/O2','/permissive-','/utf-8','/Zc:__cplusplus',
    '/DUNICODE','/D_UNICODE','/D_WIN32_WINNT=0x0A00','/DWINVER=0x0A00',('/I' + (Join-Path $msvcRoot.FullName 'include')))
foreach ($part in @('cppwinrt','um','shared','ucrt','winrt')) { $compilerArgs += '/I' + (Join-Path $sdkInclude $part) }
$compilerArgs += @("/Fo$objPath", "/Fe$exePath", $source, '/link', '/SUBSYSTEM:CONSOLE', '/INCREMENTAL:NO',
    ('/LIBPATH:' + (Join-Path $msvcRoot.FullName 'lib\x64')),
    ('/LIBPATH:' + (Join-Path $sdkRoot "Lib\$sdkVersion\um\x64")),
    ('/LIBPATH:' + (Join-Path $sdkRoot "Lib\$sdkVersion\ucrt\x64")),
    'windowsapp.lib','d3d11.lib','dxgi.lib','dwmapi.lib','runtimeobject.lib','user32.lib')
& $clPath @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "Window capture helper compilation failed ($LASTEXITCODE)." }
$dumpbin = Join-Path $msvcRoot.FullName 'bin\Hostx64\x64\dumpbin.exe'
$dependencies = (& $dumpbin /nologo /dependents $exePath | Out-String)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect helper dependencies.' }
if ($dependencies -match '(?im)^\s*(VCRUNTIME|MSVCP|MSVCR|CONCRT)\w*\.dll\s*$') { throw 'Unexpected dynamic MSVC runtime dependency.' }
if (!$SkipSelfTest) {
    & $exePath --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Window capture pure self-tests failed.' }
}
[pscustomobject]@{
    Path = $exePath
    Sha256 = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash
    Protocol = 'BARC v2; little-endian header, timestamped top-down BGRA8, zero-payload idle heartbeat'
    Runtime = 'Static CRT (/MT); Windows SDK / D3D11 dependencies'
    SelfTestsRun = !$SkipSelfTest
    LiveCaptureTested = $false
}
