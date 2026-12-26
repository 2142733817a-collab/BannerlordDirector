param()
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\GizmoMathTests'
$reports = Join-Path $taskTools 'Reports\EditorGizmo-v0.9.4'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($reports) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $build 'GizmoMathHarness.exe'
$source = Join-Path $taskTools 'Source\Managed\GameDirectorGizmoMath.cs'
$harness = Join-Path $PSScriptRoot 'GizmoMathHarness.cs'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$output = @(& $dotnet @compile $source $harness 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$output = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
[IO.File]::WriteAllText((Join-Path $reports 'gizmo-math-tests.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$checks = @($output | Where-Object { $_ -match '^PASS: ' }).Count
$report = [ordered]@{checks = $checks; result = 'passed'; native_called = $false; game_launched = $false; visual_verified = $false; windows_read = $false; source_sha256 = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant(); limitation = 'Pure ray/axis/ring/snap/projection math only; target-game drag behavior and visuals remain unverified.'}
[IO.File]::WriteAllText((Join-Path $reports 'gizmo-math-result.json'), ($report | ConvertTo-Json), [Text.UTF8Encoding]::new($true))
$output
