param([string]$ReportDirectory = '', [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$recordToolsRoot = Split-Path -Parent $PSScriptRoot
$recordBuildRoot = Join-Path $recordToolsRoot 'Build\RecordingOffline'
$recordSourceRoot = Join-Path $recordToolsRoot 'Source\Managed'
$recordTestRoot = Join-Path $recordToolsRoot 'Tests'
$recordFfmpegRoot = Join-Path $recordToolsRoot 'External\FFmpeg\Release\ffmpeg-9.0.2-essentials_build\bin'
if (-not $ReportDirectory) { $ReportDirectory = Join-Path $recordToolsRoot ('Reports\RecordingOffline\run-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
New-Item -ItemType Directory -Path $recordBuildRoot -Force | Out-Null
New-Item -ItemType Directory -Path $ReportDirectory -Force | Out-Null
$recordCommon = '<PropertyGroup><TargetFramework>net472</TargetFramework><LangVersion>7.3</LangVersion><OutputType>Exe</OutputType><PlatformTarget>x64</PlatformTarget><EnableDefaultCompileItems>false</EnableDefaultCompileItems><AutomaticallyUseReferenceAssemblyPackages>false</AutomaticallyUseReferenceAssemblyPackages><AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath></PropertyGroup>'
$recordGameBin = Join-Path $GameRoot 'bin\Win64_Shipping_Client'
$recordGameLibrary = [Security.SecurityElement]::Escape((Join-Path $recordGameBin 'TaleWorlds.Library.dll'))
$recordGameDotNet = [Security.SecurityElement]::Escape((Join-Path $recordGameBin 'TaleWorlds.DotNet.dll'))
$recordSourceFiles = @(
    (Join-Path $recordSourceRoot 'GameDirectorRecordingData.cs'),
    (Join-Path $recordSourceRoot 'GameDirectorRecordingEncoder.cs'),
    (Join-Path $recordSourceRoot 'GameDirectorRecordingPng.cs'),
    (Join-Path $recordSourceRoot 'GameDirectorRecordingLifecycle.cs'),
    (Join-Path $recordSourceRoot 'GameDirectorRecordingPaths.cs'),
    (Join-Path $recordSourceRoot 'GameDirectorCameraBankMath.cs'),
    (Join-Path $recordTestRoot 'GameDirectorRecordingOfflineTest.cs')
)
$recordSourceIncludes = (@($recordSourceFiles | ForEach-Object { [Security.SecurityElement]::Escape($_) }) -join ';')
$recordProject = '<Project Sdk="Microsoft.NET.Sdk">' + $recordCommon + '<ItemGroup><Reference Include="System.Runtime.Serialization"/><Reference Include="System.Web.Extensions"/><Reference Include="System.Drawing"/><Reference Include="TaleWorlds.Library"><HintPath>' + $recordGameLibrary + '</HintPath></Reference><Reference Include="TaleWorlds.DotNet"><HintPath>' + $recordGameDotNet + '</HintPath></Reference><Compile Include="' + $recordSourceIncludes + '"/></ItemGroup></Project>'
[IO.File]::WriteAllText((Join-Path $recordBuildRoot 'RecordingTest.csproj'),$recordProject,[Text.Encoding]::UTF8)
$recordFixtureRoot = Join-Path $recordBuildRoot 'Fixture'
New-Item -ItemType Directory -Path $recordFixtureRoot -Force | Out-Null
$recordFixtureProject = '<Project Sdk="Microsoft.NET.Sdk">' + $recordCommon + '<ItemGroup><Compile Include="' + ([Security.SecurityElement]::Escape((Join-Path $recordTestRoot 'GameDirectorRecordingSlowFixture.cs'))) + '"/></ItemGroup></Project>'
[IO.File]::WriteAllText((Join-Path $recordFixtureRoot 'SlowFixture.csproj'),$recordFixtureProject,[Text.Encoding]::UTF8)
dotnet build (Join-Path $recordFixtureRoot 'SlowFixture.csproj') -c Release --nologo
if ($LASTEXITCODE) { throw 'Fixture build failed' }
dotnet build (Join-Path $recordBuildRoot 'RecordingTest.csproj') -c Release --nologo
if ($LASTEXITCODE) { throw 'Recording test build failed' }
& (Join-Path $recordBuildRoot 'bin\Release\RecordingTest.exe') (Join-Path $recordFfmpegRoot 'ffmpeg.exe') (Join-Path $recordFfmpegRoot 'ffprobe.exe') (Join-Path $recordFixtureRoot 'bin\Release\SlowFixture.exe') $ReportDirectory
if ($LASTEXITCODE) { throw 'Recording offline verification failed' }
$recordOfflineReport = Get-Content -LiteralPath (Join-Path $ReportDirectory 'recording-offline.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Output ('Recording evidence: ' + $ReportDirectory + '; checks=' + $recordOfflineReport.Count + '; synthetic_videos=' + $recordOfflineReport.Media.Count + '; engine_verified=' + $recordOfflineReport.EngineRenderingVerified)
