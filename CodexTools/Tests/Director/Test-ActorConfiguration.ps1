param([string]$ReportDirectory)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $toolsRoot 'Build\ActorConfigurationTests'
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\ActorConfigurationValidation' }
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$sources = @(
    (Join-Path $toolsRoot 'Source\Managed\EditorCharacterActorScript.cs'),
    (Join-Path $toolsRoot 'Source\Managed\EditorSpawnPlacement.cs'),
    (Join-Path $PSScriptRoot 'ActorConfigurationHarness.cs')
)
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve installed SDK.' }
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'ActorConfigurationHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$compile += $sources
$utf8Bom = [Text.UTF8Encoding]::new($true)
$buildOutput = @(& $dotnet @compile 2>&1)
$buildCode = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'actor-build-output.txt'), ($buildOutput -join [Environment]::NewLine), $utf8Bom)
if ($buildCode -ne 0) { throw 'Actor configuration fixture compilation failed; see actor-build-output.txt.' }
$output = @(& $exe 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'actor-test-output.txt'), ($output -join [Environment]::NewLine), $utf8Bom)
if ($code -ne 0) { throw 'Actor configuration pure checks failed; see actor-test-output.txt.' }
$hashes = [ordered]@{}
foreach ($source in $sources + @($PSCommandPath)) { $hashes[[IO.Path]::GetFileName($source)] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{
    mode = 'production_actor_strings_and_placement_compiled_with_fake_script_callback_base'
    compiler = $compiler
    framework = $framework
    checks_passed = @($output | Where-Object { $_ -match '^PASS: ' }).Count
    source_sha256 = $hashes
    harness_sha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    actual_editor_copy_drag_pick_undo_verified = $false
    game_assemblies_loaded = $false
    windows_read = $false
    process_memory_read = $false
}
[IO.File]::WriteAllText((Join-Path $ReportDirectory 'actor-configuration-result.json'), ($result | ConvertTo-Json -Depth 4), $utf8Bom)
Write-Output ('ActorConfiguration: ' + $result.checks_passed + ' checks passed; fake callbacks and pure placement, no game/Native/UI.')
