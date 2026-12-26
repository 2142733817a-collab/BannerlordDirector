param()
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\WindowCaptureReceiverTests'
$report = Join-Path $taskTools 'Reports\RecordingQuality-v0.9.4\receiver-tests.txt'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory((Split-Path $report)) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$common = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+')
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $common += '/reference:' + (Join-Path $framework $name) }
$helper = Join-Path $build 'FakeCaptureHelper.exe'
$exe = Join-Path $build 'WindowCaptureReceiverHarness.exe'
$compile = $common + @(('/out:' + $helper), (Join-Path $PSScriptRoot 'FakeCaptureHelper.cs'))
$output = @(& $dotnet @compile 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$compile = $common + @(('/out:' + $exe), (Join-Path $PSScriptRoot 'WindowCaptureReceiverHarness.cs'), (Join-Path $taskTools 'Source\Managed\GameDirectorWindowCapture.cs'))
$output = @(& $dotnet @compile 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$output = @(& $exe $helper 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
[IO.File]::WriteAllText($report, ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$output
