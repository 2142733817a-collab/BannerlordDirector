param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\DirectorPlacementTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\DirectorPlacementValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$sources = @(
    (Join-Path $toolsRoot 'Source\Managed\EditorDirectorRuntime.cs'),
    (Join-Path $toolsRoot 'Source\Managed\EditorDirectorService.cs'),
    (Join-Path $toolsRoot 'Source\Managed\EditorResourceCatalog.cs'),
    (Join-Path $toolsRoot 'Source\Managed\EditorRoutePlan.cs'),
    (Join-Path $PSScriptRoot 'DirectorPlacementHarness.cs')
)
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve installed SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'DirectorPlacementHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $sources
$utf8Bom = [Text.UTF8Encoding]::new($true)
$buildOutput = @(& $dotnet @compile 2>&1)
$buildCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'placement-build-output.txt'), ($buildOutput -join [Environment]::NewLine), $utf8Bom)
if ($buildCode -ne 0) { throw 'Placement pure-core compilation failed; see placement-build-output.txt.' }
$output = @(& $exe 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'placement-test-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Placement pure-core tests failed; see placement-test-output.txt.' }
$hashes = [ordered]@{}
foreach ($source in $sources + @($PSCommandPath)) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{ mode = 'pure_production_core_service_fake_placement_delivery_no_game_native_or_ui'; checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count; source_sha256 = $hashes; actual_editor_spawn_placement_verified = $false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'director-placement-result.json'), ($result | ConvertTo-Json -Depth 4), $utf8Bom)
Write-Output ('DirectorPlacement: ' + $result.checks_passed + ' checks passed; no game/Native/UI.')
