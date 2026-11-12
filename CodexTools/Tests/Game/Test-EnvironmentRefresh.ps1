param([string]$ManagedAssembly = '', [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\EnvironmentRefreshTests'
$reports = Join-Path $taskTools 'Reports\EnvironmentRefresh'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($reports) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $build 'EnvironmentRefreshHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$source = Join-Path $taskTools 'Source\Managed\GameDirectorEnvironmentPolicy.cs'
$harness = Join-Path $PSScriptRoot 'EnvironmentRefreshHarness.cs'
$output = @(& $dotnet @compile $source $harness 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$output = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$checks = @($output | Where-Object { $_ -match '^PASS: ' }).Count
$ilChecks = 0
if ($ManagedAssembly) {
    Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
    try {
        $environment = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorEnvironment'
        $native = $environment.NestedTypes | Where-Object Name -eq 'NativeScene'
        $expected = @{ SetAtmosphere='SetAtmosphereWithName'; SetWinter='SetWinterTimeFactor'; SetDryness='SetDrynessFactor'; SetForcedSnow='SetForcedSnow'; get_IsIndoor='get_IsAtmosphereIndoor'; set_TimeOfDay='set_TimeOfDay' }
        foreach ($name in $expected.Keys) {
            $method = $native.Methods | Where-Object Name -eq $name
            if (!($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq 'TaleWorlds.Engine.Scene' -and $_.Operand.Name -eq $expected[$name] })) { throw ('Native scene environment write missing: ' + $name) }
            $ilChecks++
        }
        $scenario = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioLogic'
        $apply = $scenario.Methods | Where-Object Name -eq 'ApplyEnvironment'
        if (!($apply.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq $environment.FullName -and $_.Operand.Name -eq 'Apply' })) { throw 'Scenario environment apply is not wired to graphics helper.' }; $ilChecks++
        $start = $scenario.Methods | Where-Object Name -eq 'AfterStart'
        if (!($start.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'ApplyEnvironment' })) { throw 'Initial environment must run after scene load.' }; $ilChecks++
        $adapter = $assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioAdapter'
        $init = $adapter.Methods | Where-Object Name -eq 'CreateInitializer'
        if ($init.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq 'AtmosphereOnCampaign' -and $_.OpCode.Code.ToString() -eq 'Stfld' }) { throw 'Initializer must preserve authored indoor atmosphere before classifying it.' }; $ilChecks++
        $restore = $scenario.Methods | Where-Object Name -eq 'RestoreExistingEnvironment'
        if ($restore.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.FullName -eq 'TaleWorlds.Engine.Scene' }) { throw 'Existing mission cannot restore a guessed atmosphere.' }; $ilChecks++
        $create = $environment.Methods | Where-Object Name -eq 'CreateAtmosphere'
        if (!($create.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'CreateAtmosphereInfoForMission' })) { throw 'Atmosphere selection must use original game presets.' }; $ilChecks++
    } finally { $assembly.Dispose() }
}
$atmosphereRoot = Join-Path $GameRoot 'Modules\Native\Atmospheres'
[xml]$night = [IO.File]::ReadAllText((Join-Path $atmosphereRoot 'TOD_01_00_SemiCloudy.xml'))
[xml]$day = [IO.File]::ReadAllText((Join-Path $atmosphereRoot 'TOD_12_00_SemiCloudy.xml'))
$nightSky = @($night.atmosphere.values.value | Where-Object name -eq 'skybox_background_texture_name')[0].value
$daySky = @($day.atmosphere.values.value | Where-Object name -eq 'skybox_background_texture_name')[0].value
if ($nightSky -ne 'sky_night' -or $daySky -eq $nightSky) { throw 'Installed day/night presets must have distinct sky assets.' }
$assetChecks = 1
[IO.File]::WriteAllText((Join-Path $reports 'environment-policy-test.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$hashes = [ordered]@{}
foreach ($file in @($source,$harness,$PSCommandPath,(Join-Path $taskTools 'Source\Managed\GameDirectorEnvironment.cs'))) { $hashes[[IO.Path]::GetFileName($file)] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }
$result = [ordered]@{checks_passed=$checks+$ilChecks+$assetChecks; pure_checks=$checks; production_il_checks=$ilChecks; installed_asset_checks=$assetChecks; source_sha256=$hashes; game_assemblies_executed=$false; native_called=$false; ui_visual_verified=$false; windows_read=$false}
[IO.File]::WriteAllText((Join-Path $reports 'environment-refresh-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Environment refresh: ' + $checks + ' pure checks, ' + $ilChecks + ' compiled IL contracts, ' + $assetChecks + ' installed asset checks passed; no native game execution.')
