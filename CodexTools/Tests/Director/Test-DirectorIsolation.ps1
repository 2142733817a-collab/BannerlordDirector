param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\DirectorIsolationTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\DirectorIsolationValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$runtime = Join-Path $toolsRoot 'Source\Managed\EditorDirectorRuntime.cs'
$service = Join-Path $toolsRoot 'Source\Managed\EditorDirectorService.cs'
$catalog = Join-Path $toolsRoot 'Source\Managed\EditorResourceCatalog.cs'
$route = Join-Path $toolsRoot 'Source\Managed\EditorRoutePlan.cs'
$harness = Join-Path $PSScriptRoot 'DirectorIsolationHarness.cs'
foreach ($source in @($runtime, $service, $catalog, $route, $harness)) { if (-not (Test-Path -LiteralPath $source)) { throw ('Required source missing: ' + $source) } }
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve installed SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'DirectorIsolationHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $runtime, $service, $catalog, $route, $harness
$utf8Bom = [Text.UTF8Encoding]::new($true)
$buildOutput = @(& $dotnet @compile 2>&1)
$buildCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'isolation-build-output.txt'), ($buildOutput -join [Environment]::NewLine), $utf8Bom)
if ($buildCode -ne 0) { throw 'Isolated director compilation failed; see isolation-build-output.txt.' }
$output = @(& $exe 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'isolation-test-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Director isolation checks failed; see isolation-test-output.txt.' }

# Reproduce the previous long snapshot-lock design in an isolated source copy.
# This must compile successfully and fail the actual responsive-reader assertion.
$runtimeText = [IO.File]::ReadAllText($runtime)
$oldLockText = $runtimeText.Replace('lock (DispatchSync) return PumpCore', 'lock (Sync) return PumpCore')
if ($oldLockText -eq $runtimeText) { throw 'Cannot construct the long-lock regression from the production dispatch seam.' }
$oldRuntime = Join-Path $build 'OldSnapshotLockRuntime.cs'
[IO.File]::WriteAllText($oldRuntime, $oldLockText, $utf8Bom)
$oldExe = Join-Path $build 'OldSnapshotLockHarness.exe'
$mutationCompile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $oldExe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $mutationCompile += '/reference:' + (Join-Path $framework $name) }
$mutationCompile += $oldRuntime, $service, $catalog, $route, $harness
$mutationBuildOutput = @(& $dotnet @mutationCompile 2>&1)
$mutationBuildCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'long-lock-mutation-build-output.txt'), ($mutationBuildOutput -join [Environment]::NewLine), $utf8Bom)
if ($mutationBuildCode -ne 0) { throw 'Old long-lock mutation did not compile and cannot prove this regression.' }
$mutationOutput = @(& $oldExe 2>&1)
$mutationCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'long-lock-mutation-output.txt'), ($mutationOutput -join [Environment]::NewLine), $utf8Bom)
if ($mutationCode -eq 0 -or -not (($mutationOutput -join "`n") -match 'FAIL: Snapshot stays responsive within 200ms')) { throw 'Long-lock mutation was not caught by the responsiveness regression.' }
$hashes = [ordered]@{}
foreach ($source in @($runtime, $service, $catalog, $route, $harness, $PSCommandPath)) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{
    mode = 'production_pure_core_service_fake_executor_no_game_native_or_ui'
    compiler = $compiler
    framework = $framework
    checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count
    old_long_lock_mutation_rejected = $true
    mutation_exit_code = $mutationCode
    source_sha256 = $hashes
    actual_scene_cleanup_animation_audio_camera_verified = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'director-isolation-result.json'), ($result | ConvertTo-Json -Depth 4), $utf8Bom)
Write-Output ('DirectorIsolation: ' + $result.checks_passed + ' checks passed; old long-lock mutation rejected; no game/Native/UI.')
