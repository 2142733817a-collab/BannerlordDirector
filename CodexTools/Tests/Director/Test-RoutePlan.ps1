param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\RoutePlanTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\RoutePlanValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$plan = Join-Path $toolsRoot 'Source\Managed\EditorRoutePlan.cs'
$harness = Join-Path $PSScriptRoot 'RoutePlanHarness.cs'
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve installed SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'RoutePlanHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $plan, $harness
$utf8Bom = [Text.UTF8Encoding]::new($true)
$buildOutput = @(& $dotnet @compile 2>&1)
$buildCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'route-build-output.txt'), ($buildOutput -join [Environment]::NewLine), $utf8Bom)
if ($buildCode -ne 0) { throw 'Route plan compilation failed; see route-build-output.txt.' }
$output = @(& $exe 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'route-test-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Route plan checks failed; see route-test-output.txt.' }
$hashes = [ordered]@{}
foreach ($source in @($plan, $harness, $PSCommandPath)) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{
    mode = 'pure_existing_path_percentage_plan_clock_no_game_native_ui_or_navmesh'
    compiler = $compiler
    framework = $framework
    checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count
    source_sha256 = $hashes
    actual_engine_route_movement_verified = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'route-plan-result.json'), ($result | ConvertTo-Json -Depth 4), $utf8Bom)
Write-Output ('RoutePlan: ' + $result.checks_passed + ' checks passed; no game/Native/UI/NavMesh.')
