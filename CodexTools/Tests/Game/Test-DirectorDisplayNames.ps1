param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord', [string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\DisplayNamesTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\DisplayNamesValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$source = Join-Path $toolsRoot 'Source\Managed\GameDirectorDisplayNames.cs'
$harness = Join-Path $PSScriptRoot 'DirectorDisplayNamesHarness.cs'
$catalog = Join-Path $toolsRoot 'Source\Managed\EditorResourceCatalog.cs'
$exe = Join-Path $build 'DirectorDisplayNamesHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$output = @(& $dotnet @compile $source $harness $catalog 2>&1); $code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'display-names-build.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($code -ne 0) { throw 'Chinese display catalog fixture compilation failed.' }
$output = @(& $exe $GameRoot (Join-Path $build ('fixture-' + [Guid]::NewGuid().ToString('N'))) 2>&1); $code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'display-names-test.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($code -ne 0) { throw 'Chinese display catalog checks failed.' }
$api = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + (Join-Path $build 'DirectorDisplayNamesApi.dll')))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'Facades\netstandard.dll')) { $api += '/reference:' + (Join-Path $framework $name) }
foreach ($name in @('TaleWorlds.ModuleManager.dll', 'TaleWorlds.Library.dll', 'TaleWorlds.Localization.dll')) { $api += '/reference:' + (Join-Path $GameRoot ('bin\Win64_Shipping_Client\' + $name)) }
$apiOutput = @(& $dotnet @api $source 2>&1); $apiCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'display-names-api-build.txt'), ($apiOutput -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
if ($apiCode -ne 0) { throw 'Chinese display catalog does not compile against actual game module API.' }
$hashes = [ordered]@{}
foreach ($file in @($source, $harness, $catalog, $PSCommandPath)) { $hashes[[IO.Path]::GetFileName($file)] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{ checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count; production_api_compile = $true; summary = @($output | Where-Object { $_ -match '^SUMMARY: ' }); source_sha256 = $hashes; game_assemblies_executed = $false; native_called = $false; ui_visual_verified = $false; windows_read = $false }
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'display-names-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Chinese display names: ' + $result.checks_passed + ' pure checks passed; actual game API metadata compilation passed. No native/UI execution.')
