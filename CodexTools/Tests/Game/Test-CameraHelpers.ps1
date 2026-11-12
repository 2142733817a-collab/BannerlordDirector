param()
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\CameraHelpersTests'
$reports = Join-Path $taskTools 'Reports\CameraHelpers'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($reports) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'CameraHelpersHarness.exe'
$source = Join-Path $taskTools 'Source\Managed\GameDirectorCameraHelpers.cs'
$harness = Join-Path $PSScriptRoot 'CameraHelpersHarness.cs'
$compile = @($compiler,'/nologo','/noconfig','/nostdlib+','/target:exe','/platform:x64','/langversion:7.3','/warnaserror+',('/out:'+$exe))
foreach($name in @('mscorlib.dll','System.dll','System.Core.dll')) {$compile += '/reference:'+(Join-Path $framework $name)}
$output=@(& $dotnet @compile $source $harness 2>&1)
if($LASTEXITCODE -ne 0) {throw ($output -join [Environment]::NewLine)}
$output=@(& $exe 2>&1)
if($LASTEXITCODE -ne 0) {throw ($output -join [Environment]::NewLine)}
[IO.File]::WriteAllText((Join-Path $reports 'geometry-tests.txt'),($output -join [Environment]::NewLine),[Text.UTF8Encoding]::new($true))
$checks=@($output | Where-Object {$_ -match '^PASS: '}).Count
$result=[ordered]@{checks=$checks;native_called=$false;visual_verified=$false;windows_read=$false;source_sha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()}
[IO.File]::WriteAllText((Join-Path $reports 'geometry-result.json'),($result | ConvertTo-Json),[Text.UTF8Encoding]::new($true))
Write-Output ('Camera helper geometry: '+$checks+' pure checks passed; actual in-game visuals unverified.')
