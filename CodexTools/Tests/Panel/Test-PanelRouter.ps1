$ErrorActionPreference='Stop'
$animationToolsRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$animationBuild=Join-Path $animationToolsRoot 'Build\PanelRouterTests'
[IO.Directory]::CreateDirectory($animationBuild) | Out-Null
$animationDotnet=(Get-Command dotnet -ErrorAction Stop).Source
$animationSdk=(& $animationDotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine SDK.' }
$animationCompiler=Join-Path (Split-Path $animationDotnet) ('sdk\' + $animationSdk + '\Roslyn\bincore\csc.dll')
$animationFramework='C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$animationArgs=@($animationCompiler,'/nologo','/noconfig','/nostdlib+','/target:exe','/platform:x64','/langversion:7.3','/warnaserror+')
foreach($animationAssembly in @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll')) { $animationArgs+='/reference:'+(Join-Path $animationFramework $animationAssembly) }
$animationExe=Join-Path $animationBuild 'PanelRouterTests.exe'
& $animationDotnet @animationArgs ('/out:'+$animationExe) (Join-Path $animationToolsRoot 'Source\Managed\PanelDataTransport.cs') (Join-Path $animationToolsRoot 'Source\Managed\PanelServiceRouter.cs') (Join-Path $PSScriptRoot 'PanelRouterHarness.cs')
if($LASTEXITCODE -ne 0) { throw 'Router harness compile failed.' }
& $animationExe
if($LASTEXITCODE -ne 0) { throw 'Router harness failed.' }
