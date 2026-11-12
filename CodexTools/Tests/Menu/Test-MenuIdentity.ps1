param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\MenuIdentityTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\MenuIdentityValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$header = Join-Path $toolsRoot 'Source\Native\RenderMenuBridge.h'
$production = Join-Path $toolsRoot 'Source\Native\RenderMenuBridge.cpp'
$harness = Join-Path $PSScriptRoot 'MenuIdentityRegression.cpp'
$utf8Bom = [Text.UTF8Encoding]::new($true)

# Check both actual production paths use the tested policy. The old Qt harness's
# injected testWindow branches are deliberately removed from this source check.
$source = [IO.File]::ReadAllText($production)
$withoutTesting = [regex]::Replace($source, '(?ms)^\s*#ifdef BAR_MENU_TESTING\b.*?^\s*#endif\s*$', '')
$verified = [regex]::Match($withoutTesting, '(?s)QMainWindow\*\s+VerifiedWindow\(\)\s+const\s*\{(?<body>.*?)\n\s*private:')
$find = [regex]::Match($withoutTesting, '(?s)QMainWindow\*\s+FindMainWindow\([^)]*\)\s+const\s*\{(?<body>.*?)\n\s*void\s+RemoveAction\(')
$integrationChecks = [ordered]@{}
$integrationChecks['VerifiedWindow calls tested production policy'] = $verified.Success -and $verified.Groups['body'].Value.Contains('bar_menu_policy::IsMainWindowIdentity(')
$integrationChecks['FindMainWindow calls tested production policy'] = $find.Success -and $find.Groups['body'].Value.Contains('bar_menu_policy::IsMainWindowIdentity(')
$integrationChecks['VerifiedWindow re-reads native application owner'] = $verified.Success -and $verified.Groups['body'].Value.Contains('ReadMainWindowOwner(base_, nativeOwner)')
$integrationChecks['FindMainWindow reads native application owner'] = $find.Success -and $find.Groups['body'].Value.Contains('ReadMainWindowOwner(base_, nativeOwner)')
$integrationChecks['FindMainWindow rejects ambiguous exact derived candidates'] = $find.Success -and ($find.Groups['body'].Value -match 'return\s+diagnostic\.exactVtable\s*==\s*1\s*&&\s*diagnostic\.identities\s*==\s*1\s*\?\s*found\s*:\s*nullptr')
$integrationChecks['Regression does not enable injected-window test API'] = -not ([IO.File]::ReadAllText($harness) -match '(?m)^\s*#define\s+BAR_MENU_TESTING\b')
foreach ($entry in $integrationChecks.GetEnumerator()) {
    if (-not $entry.Value) { throw ('Menu identity integration check failed: ' + $entry.Key) }
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsRoot = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsRoot) { throw 'MSVC x64 tools are required for this isolated pure C++ test.' }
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
$exe = Join-Path $build 'MenuIdentityRegression.exe'
$obj = Join-Path $build 'MenuIdentityRegression.obj'
$compileArgs = @('/nologo', '/std:c++17', '/EHsc', '/utf-8', '/W4', '/WX', '/O2', '/MT', $harness, ('/Fo:' + $obj), ('/Fe:' + $exe), '/link', '/INCREMENTAL:NO', '/DYNAMICBASE', '/NXCOMPAT')
$compileOutput = @(& $compiler @compileArgs 2>&1)
$compileCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'build-output.txt'), ($compileOutput -join [Environment]::NewLine), $utf8Bom)
if ($compileCode -ne 0) { throw 'Menu identity pure-policy compilation failed; see build-output.txt.' }
$testOutput = @(& $exe 2>&1)
$testCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'test-output.txt'), ($testOutput -join [Environment]::NewLine), $utf8Bom)
if ($testCode -ne 0) { throw 'Menu identity pure-policy regression failed; see test-output.txt.' }
$passed = @($testOutput | Where-Object { $_ -match '^PASS: ' }).Count

# This deliberate reproduction of the old RVA proves the added regression would
# have caught the actual defect. It changes only an isolated copy, never source.
$headerText = [IO.File]::ReadAllText($header)
$oldHeaderText = [regex]::Replace($headerText, '(?i)0x13B9AA0', '0x13C6F20')
if ($oldHeaderText -eq $headerText) { throw 'Cannot construct old-vtable regression mutation from the current shared policy.' }
$mutatedHeader = Join-Path $build 'OldBaseVtablePolicy.h'
[IO.File]::WriteAllText($mutatedHeader, $oldHeaderText, $utf8Bom)
$mutatedHarness = Join-Path $build 'OldBaseVtableRegression.cpp'
$harnessText = [IO.File]::ReadAllText($harness)
$oldHarnessText = $harnessText.Replace('"../../Source/Native/RenderMenuBridge.h"', '"OldBaseVtablePolicy.h"')
if ($oldHarnessText -eq $harnessText) { throw 'Cannot isolate the mutation test include.' }
[IO.File]::WriteAllText($mutatedHarness, $oldHarnessText, $utf8Bom)
$mutatedExe = Join-Path $build 'OldBaseVtableRegression.exe'
$mutationCompile = @(& $compiler /nologo /std:c++17 /EHsc /utf-8 /W4 /WX /O2 /MT $mutatedHarness ('/Fo:' + (Join-Path $build 'OldBaseVtableRegression.obj')) ('/Fe:' + $mutatedExe) /link /INCREMENTAL:NO 2>&1)
$mutationCompileCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'mutation-build-output.txt'), ($mutationCompile -join [Environment]::NewLine), $utf8Bom)
if ($mutationCompileCode -ne 0) { throw 'Old-vtable mutation did not compile; it is not a valid regression check.' }
$mutationOutput = @(& $mutatedExe 2>&1)
$mutationCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'mutation-output.txt'), ($mutationOutput -join [Environment]::NewLine), $utf8Bom)
if ($mutationCode -eq 0 -or -not (($mutationOutput -join "`n") -match '^FAIL: policy uses constructed EditWindow')) { throw 'Old base-vtable policy was not caught by the regression.' }

$hashes = [ordered]@{}
foreach ($file in @($header, $production, $harness, $PSCommandPath)) {
    $hashes[[IO.Path]::GetFileName($file)] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
}
$report = [ordered]@{
    mode = 'isolated_pure_production_policy_no_qt_no_native_no_game_no_ui'
    compiler = $compiler
    checks_passed = $passed
    integration_checks = $integrationChecks
    old_vtable_mutation_rejected = $true
    mutated_exit_code = $mutationCode
    source_sha256 = $hashes
    actual_editor_menu_verified = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'menu-identity-result.json'), ($report | ConvertTo-Json -Depth 5), $utf8Bom)
Write-Output ('MenuIdentityRegression: ' + $passed + ' policy checks, ' + $integrationChecks.Count + ' integration checks, old-vtable mutation rejected. No Qt/game/UI.')
