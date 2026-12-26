param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$fixture = Join-Path $toolsRoot ('Build\Vanilla-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$project = Join-Path $toolsRoot 'Source\Managed\BannerlordAnimationRender.csproj'
$manifest = Join-Path $toolsRoot 'Source\SubModule.xml'
$game = Join-Path $fixture 'Game'
$modules = Join-Path $game 'Modules'
$bin = 'bin\Win64_Shipping_Client'
# Copy individual managed references to a fresh local directory. Never link or
# rename the user's installed modules. No game files enter the runtime package.
foreach ($name in @('Native','SandBoxCore','CustomBattle','SandBox')) {
    $folder = Join-Path $modules $name
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $GameRoot "Modules\$name\SubModule.xml") -Destination $folder
}
[xml]$projectXml = Get-Content -LiteralPath $project -Raw -Encoding UTF8
$assemblies = @()
foreach ($reference in $projectXml.Project.ItemGroup.Reference) {
    if (!$reference -or $reference.Include -eq 'netstandard' -or !$reference.HintPath) { continue }
    $relative = ([string]$reference.HintPath).Replace('$(GameBin)', $bin).Replace('$(GameRoot)\','')
    if ($relative -notmatch '^(Modules\\(Native|CustomBattle|SandBoxCore|SandBox)\\)?bin\\Win64_Shipping_Client\\(TaleWorlds\.[\w.]+|SandBox|System.Numerics.Vectors)\.dll$') {
        throw "Unapproved reference in client project: $relative"
    }
    $target = Join-Path $game $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath (Join-Path $GameRoot $relative) -Destination $target
    $assemblies += $relative
}
if ($assemblies.Count -lt 10) { throw 'Missing game API references.' }
$resolved = @(& (Join-Path $toolsRoot 'Scripts\Verify-LauncherDependencies.ps1') -GameRoot $game -ManifestPath $manifest)
if (($resolved.id -join ',') -cne 'Native,SandBoxCore,CustomBattle,Sandbox') { throw 'Unexpected module dependency set.' }
$newObj = (Join-Path $fixture 'obj') + '/'
$newBin = (Join-Path $fixture 'bin') + '/'
& dotnet build $project -c Release --nologo -m:1 -p:UseSharedCompilation=false -p:TreatWarningsAsErrors=true "-p:GameRoot=$game" "-p:BaseIntermediateOutputPath=$newObj" "-p:OutputPath=$newBin" --ignore-failed-sources
if ($LASTEXITCODE) { throw 'Cannot compile against isolated official assemblies.' }
$built = Join-Path $newBin 'BannerlordAnimationRender.dll'
$reports = Join-Path $toolsRoot 'Reports'
New-Item -ItemType Directory -Path $reports -Force | Out-Null
& (Join-Path $PSScriptRoot 'Test-GameContracts.ps1') -GameRoot $game -ManagedAssembly $built -ReportPath (Join-Path $reports 'vanilla-contracts.json')
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + (& $dotnet --version).Trim() + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $fixture 'VanillaLoadHarness.exe'
$compile = @($compiler,'/nologo','/noconfig','/nostdlib+','/target:exe','/platform:x64','/langversion:7.3','/warnaserror+',('/out:'+$exe))
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
& $dotnet @compile (Join-Path $PSScriptRoot 'VanillaLoadHarness.cs')
if ($LASTEXITCODE) { throw 'Cannot compile the vanilla CLR fixture.' }
# The CLR also resolves a platform-service interface inherited from the game.
# Keep this transitive dependency out of the compilation reference set.
$platform = "$bin\TaleWorlds.PlatformService.dll"
Copy-Item -LiteralPath (Join-Path $GameRoot $platform) -Destination (Join-Path $game $platform)
$metadata = & $exe $game $built
if ($LASTEXITCODE) { throw 'Vanilla CLR metadata load failed.' }
Write-Output $metadata
[ordered]@{
    result='passed'; reflection_only_load=$metadata; isolated_root=$game; original_modules=$resolved.id; copied_references=$assemblies; metadata_only_references=@($platform)
    sha256=(Get-FileHash -LiteralPath $built -Algorithm SHA256).Hash; real_game_launched=$false
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $reports 'vanilla-build.json') -Encoding UTF8
Write-Output "Vanilla build passed with $($assemblies.Count) local client references, four original manifests, no third-party modules."
