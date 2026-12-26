param([string]$ManagedAssembly = '')
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$build = Join-Path $taskTools 'Build\WallLevelSelection'
$reports = Join-Path $taskTools 'Reports\WallLevelSelection'
[IO.Directory]::CreateDirectory($build) | Out-Null
[IO.Directory]::CreateDirectory($reports) | Out-Null
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = if ($env:FrameworkPathOverride) { $env:FrameworkPathOverride } else { 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2' }
$exe = Join-Path $build 'WallLevelSelectionHarness.exe'
$compile = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll','System.Runtime.Serialization.dll','System.Xml.dll')) { $compile += '/reference:' + (Join-Path $framework $name) }
$source = Join-Path $taskTools 'Source\Managed\GameDirectorScenarioOptions.cs'
$harness = Join-Path $PSScriptRoot 'WallLevelSelectionHarness.cs'
$output = @(& $dotnet @compile $source (Join-Path $taskTools "Source\Managed\GameDirectorFilmPreset.cs") $harness 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$output = @(& $exe 2>&1)
if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
[IO.File]::WriteAllText((Join-Path $reports 'test-output.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
$checks = @($output | Where-Object { $_ -match '^PASS: ' }).Count
$ilChecks = 0
if ($ManagedAssembly) {
    Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
    try {
        $runtime=$assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorRuntime'
        $state=$assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorState'
        $click=$runtime.Methods | Where-Object Name -eq 'TryGroundClick'
        $revisionWrites=@($click.Body.Instructions | Where-Object { $_.OpCode.Code.ToString() -eq 'Stfld' -and $_.Operand.Name -eq '_selectedActorRevision' })
        if ($revisionWrites.Count -ne 1) { throw 'A successful actor click must publish one fresh selection event.' }; $ilChecks++
        if ($revisionWrites[0].Previous.OpCode.Code.ToString() -ne 'Add') { throw 'Selection revision must advance rather than reset.' }; $ilChecks++
        foreach ($check in @(@($runtime,'Publish','set_SelectedActorRevision'),@($state,'Copy','get_SelectedActorRevision'),@($state,'Copy','set_SelectedActorRevision'))) {
            $method=$check[0].Methods | Where-Object Name -eq $check[1]
            if (!@($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq $check[2] }).Count) { throw ('Selection event snapshot missing: '+$check[1]+'/'+$check[2]) }; $ilChecks++
        }
        $adapter=$assembly.MainModule.Types | Where-Object FullName -eq 'BannerlordAnimationRender.GameDirectorScenarioAdapter'
        $initializer=$adapter.Methods | Where-Object Name -eq 'CreateInitializer'
        if (!@($initializer.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'EffectiveWallLevel' }).Count) { throw 'Initializer numeric level is inconsistent with selected tags.' }; $ilChecks++
    } finally { $assembly.Dispose() }
}
$result=[ordered]@{ pure_checks=$checks; il_checks=$ilChecks; native_executed=$false; actual_game_wall_visibility_verified=$false; actual_game_selection_ui_verified=$false }
[IO.File]::WriteAllText((Join-Path $reports 'result.json'),($result|ConvertTo-Json),[Text.UTF8Encoding]::new($true))
Write-Output ('Wall levels and selection: '+$checks+' pure checks, '+$ilChecks+' IL contracts. No game execution.')
