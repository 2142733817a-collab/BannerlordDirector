param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ResourceCatalogTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ResourceCatalogValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$catalog = Join-Path $toolsRoot 'Source\Managed\EditorResourceCatalog.cs'
$reader = Join-Path $toolsRoot 'Source\Managed\EditorAnimationCatalogReader.cs'
$harness = Join-Path $PSScriptRoot 'ResourceCatalogHarness.cs'
foreach ($source in @($catalog, $reader, $harness)) { if (-not (Test-Path -LiteralPath $source)) { throw ('Required source missing: ' + $source) } }
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve installed SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'ResourceCatalogHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $catalog, $reader, $harness
$utf8Bom = [Text.UTF8Encoding]::new($true)
$buildOutput = @(& $dotnet @compile 2>&1)
$buildCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'catalog-build-output.txt'), ($buildOutput -join [Environment]::NewLine), $utf8Bom)
if ($buildCode -ne 0) { throw 'Resource catalog compilation failed; see catalog-build-output.txt.' }
$output = @(& $exe 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'catalog-test-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Resource catalog checks failed; see catalog-test-output.txt.' }
$hashes = [ordered]@{}
foreach ($source in @($catalog, $reader, $harness, $PSCommandPath)) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{
    mode = 'production_catalog_reader_injected_values_and_exact_shape_stub_bridge_no_game_native_or_ui'
    compiler = $compiler
    framework = $framework
    checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count
    source_sha256 = $hashes
    actual_engine_animation_enumeration_verified = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'resource-catalog-result.json'), ($result | ConvertTo-Json -Depth 4), $utf8Bom)
Write-Output ('ResourceCatalog: ' + $result.checks_passed + ' checks passed; no game/Native/UI.')
