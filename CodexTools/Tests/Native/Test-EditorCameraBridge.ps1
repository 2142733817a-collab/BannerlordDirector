param([string]$ReportDirectory)
$ErrorActionPreference='Stop'
$toolsRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build=Join-Path $toolsRoot 'Build\EditorCameraBridgeTests'
if([string]::IsNullOrWhiteSpace($ReportDirectory)){$ReportDirectory=Join-Path $toolsRoot 'Reports\EditorCameraBridgeValidation'}
[IO.Directory]::CreateDirectory($build)|Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory)|Out-Null
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsRoot=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(-not $vsRoot){throw 'MSVC x64 tools required.'}
$vcvars=Join-Path $vsRoot 'VC\Auxiliary\Build\vcvars64.bat'
$toolset=Get-ChildItem -LiteralPath (Join-Path $vsRoot 'VC\Tools\MSVC') -Directory|Sort-Object Name -Descending|Select-Object -First 1
$compiler=Join-Path $toolset.FullName 'bin\Hostx64\x64\cl.exe'
# Full Build-Mod already initializes this exact x64 toolset. Repeating vcvars
# expands PATH and can exceed cmd.exe's 8191-character line limit.
$alreadyConfigured = $env:VSCMD_ARG_TGT_ARCH -eq 'x64' -and $env:VCINSTALLDIR -and $env:INCLUDE -and $env:LIB -and ($env:VCINSTALLDIR.TrimEnd('\') -eq (Join-Path $vsRoot 'VC'))
if (-not $alreadyConfigured) {
$environmentLines=& $env:ComSpec /d /c "call `"$vcvars`" >nul && set"
if($LASTEXITCODE-ne 0){throw 'MSVC environment initialization failed.'}
foreach($line in $environmentLines){
 $separator=$line.IndexOf('=');if($separator-le 0){continue}
 $name=$line.Substring(0,$separator)
 if($name-match '^(PATH|INCLUDE|LIB|LIBPATH)$' -or $name-match '^(VC|VS|WindowsSdk|WindowsSDK|UniversalCRT|UCRT|ExtensionSdk|Framework)'){
  [Environment]::SetEnvironmentVariable($name,$line.Substring($separator+1),'Process')
 }
}
}
$harness=Join-Path $PSScriptRoot 'EditorCameraBridgeTests.cpp'
$source=Join-Path $toolsRoot 'Source\Native\EditorCameraBridge.inl'
$exe=Join-Path $build 'EditorCameraBridgeTests.exe'
$compileArgs=@('/nologo','/std:c++17','/EHsc','/utf-8','/W4','/WX','/O2','/MT',$harness,('/Fo:'+(Join-Path $build 'EditorCameraBridgeTests.obj')),('/Fe:'+$exe),'/link','/INCREMENTAL:NO','/DYNAMICBASE','/NXCOMPAT')
$compileOutput=@(& $compiler @compileArgs 2>&1);$code=$LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $ReportDirectory 'build-output.txt'),[string[]]$compileOutput,[Text.UTF8Encoding]::new($false))
if($code-ne 0){throw 'Camera synthetic focused compilation failed; see build-output.txt.'}
$testOutput=@(& $exe 2>&1);$code=$LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $ReportDirectory 'test-output.txt'),[string[]]$testOutput,[Text.UTF8Encoding]::new($false))
if($code-ne 0){throw 'Camera synthetic checks failed; see test-output.txt.'}
$report=[ordered]@{
 mode='synthetic_memory_only_no_game_no_qt_no_runtime_process_inspection'
 checks_passed=@($testOutput|Where-Object{$_-match '^PASS: '}).Count
 compiler=$compiler
 source_sha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
 test_sha256=(Get-FileHash -LiteralPath $harness -Algorithm SHA256).Hash.ToLowerInvariant()
 actual_editor_camera_verified=$false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'camera-bridge-result.json'),($report|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
Write-Output ($testOutput|Select-Object -Last 1)
