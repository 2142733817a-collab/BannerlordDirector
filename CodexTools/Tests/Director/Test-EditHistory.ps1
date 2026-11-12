param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\EditHistoryTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\EditorWorkspace-v0.8.6' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$sources = @((Join-Path $toolsRoot 'Source\Managed\GameDirectorEditHistory.cs'), (Join-Path $PSScriptRoot 'EditHistoryHarness.cs'))
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve installed SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'EditHistoryHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $sources
$utf8Bom = [Text.UTF8Encoding]::new($true)
$output = @(& $dotnet @compile 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'edit-history-build-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Pure runtime contract fixture compilation failed.' }
$output = @(& $exe 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'edit-history-test-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Pure runtime contract checks failed.' }
$hashes = [ordered]@{}
foreach ($source in $sources + @($PSCommandPath)) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{ mode = 'production_transform_history_only'; checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count; source_sha256 = $hashes; harness_sha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant(); game_assemblies_loaded = $false; native_called = $false; actual_gameplay_verified = $false; windows_read = $false; process_memory_read = $false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'edit-history-result.json'), ($result | ConvertTo-Json -Depth 5), $utf8Bom)
Write-Output ('EditHistory: ' + $result.checks_passed + ' pure checks passed; no game DLLs or Native execution.')
