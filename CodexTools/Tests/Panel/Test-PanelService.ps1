$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $project 'Build\PanelServiceTests'
[IO.Directory]::CreateDirectory($build) | Out-Null
$dotnet = (Get-Command dotnet).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$output = Join-Path $build 'PanelServiceTests.exe'
$compilerArgs = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $output))
foreach ($assembly in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Runtime.Serialization.dll')) { $compilerArgs += '/reference:' + (Join-Path $framework $assembly) }
$compilerArgs += Join-Path $project 'Source\Managed\RenderPanelData.cs'
$compilerArgs += Join-Path $project 'Source\Managed\RenderPanelService.cs'
$compilerArgs += Join-Path $PSScriptRoot 'PanelServiceHarness.cs'
& $dotnet @compilerArgs
if ($LASTEXITCODE -ne 0) { throw 'Isolated panel-service .NET 4.7.2 / C# 7.3 compilation failed.' }
& $output $build
if ($LASTEXITCODE -ne 0) { throw 'Panel service focused checks failed.' }
