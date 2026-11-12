param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord', [string]$ManagedAssembly)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$reportRoot = Join-Path $toolsRoot 'Reports\CharacterComposerReview'
$buildRoot = Join-Path $toolsRoot 'Build\CharacterComposerTests'
[IO.Directory]::CreateDirectory($reportRoot) | Out-Null
[IO.Directory]::CreateDirectory($buildRoot) | Out-Null
if (!$ManagedAssembly) { $ManagedAssembly = Join-Path $toolsRoot 'Build\GameManaged\BannerlordAnimationRender.dll' }
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdk = (& $dotnet --version).Trim()
$compiler = Join-Path (Split-Path $dotnet) ('sdk\' + $sdk + '\Roslyn\bincore\csc.dll')
$framework = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$exe = Join-Path $buildRoot 'CharacterComposerTests.exe'
$args = @($compiler, '/nologo', '/noconfig', '/nostdlib+', '/target:exe', '/platform:x64', '/langversion:7.3', '/warnaserror+', ('/out:' + $exe))
foreach ($reference in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Runtime.Serialization.dll')) { $args += '/reference:' + (Join-Path $framework $reference) }
$args += @((Join-Path $toolsRoot 'Source\Managed\GameDirectorRuntime.Data.cs'), (Join-Path $toolsRoot 'Source\Managed\EditorRoutePlan.cs'), (Join-Path $toolsRoot 'Source\Managed\EditorResourceCatalog.cs'), (Join-Path $PSScriptRoot 'CharacterComposerHarness.cs'))
$output = @(& $dotnet @args 2>&1); if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
$output = @(& $exe 2>&1); if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
[IO.File]::WriteAllText((Join-Path $reportRoot 'data-checks.txt'), ($output -join [Environment]::NewLine), [Text.UTF8Encoding]::new($true))
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($ManagedAssembly)
$nativePath = Join-Path $GameRoot 'Modules\Native\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.GauntletUI.dll'
$native = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($nativePath)
$checks = New-Object 'System.Collections.Generic.List[string]'
function Check($value, [string]$label) { if (!$value) { throw $label }; $checks.Add($label) }
function Calls($method) { @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand.FullName }) }
try {
    $view = $assembly.MainModule.Types | Where-Object Name -eq 'GameDirectorCharacterBodyView'
    Check ($view.BaseType.FullName -eq 'TaleWorlds.MountAndBlade.GauntletUI.BodyGenerator.BodyGeneratorView') 'Uses original native face UI view'
    Check (@($view.Interfaces | Where-Object { $_.InterfaceType.Name -eq 'IFaceGeneratorHandler' }).Count -eq 1) 'Explicitly reimplements native handler interface'
    foreach ($action in @('Done', 'Cancel')) {
        $method = @($view.Methods | Where-Object { $_.Name.EndsWith('.' + $action) })
        Check ($method.Count -eq 1 -and $method[0].IsVirtual -and $method[0].IsFinal -and $method[0].IsPrivate) ($action + ' has final interface dispatch')
        Check (@($method[0].Overrides | Where-Object { $_.DeclaringType.Name -eq 'IFaceGeneratorHandler' -and $_.Name -eq $action }).Count -eq 1) ($action + ' overrides exact interface slot')
        $calls = @(Calls $method[0])
        Check ($calls.Count -eq 1 -and $calls[0] -match 'System.Action`1<System.Boolean>::Invoke') ($action + ' only requests deferred exit, no base handler')
    }
    $nativeView = $native.MainModule.Types | Where-Object Name -eq 'BodyGeneratorView'
    $nativeDone = $nativeView.Methods | Where-Object { $_.Name.EndsWith('.Done') }
    Check (@((Calls $nativeDone) | Where-Object { $_ -match 'Agent::UpdateBodyProperties' }).Count -eq 1) 'Installed stock Done would mutate MainAgent; override remains necessary'
    $nativeInputs = $nativeView.Methods | Where-Object Name -eq 'TickLayerInputs'
    Check (@((Calls $nativeInputs) | Where-Object { $_ -match 'IFaceGeneratorHandler::Done' }).Count -eq 1) 'Installed keyboard confirm dispatches overridden interface'
    $nativeConstructor = $nativeView.Methods | Where-Object { $_.IsConstructor -and !$_.IsStatic }
    Check (@((Calls $nativeConstructor) | Where-Object { $_ -match 'FaceGenVM::.ctor' }).Count -ge 1) 'Native button VM uses constructor handler contract'
    $types = @($assembly.MainModule.Types | Where-Object { $_.Name -in @('GameDirectorCharacterScreen', 'GameDirectorCharacterDraft', 'GameDirectorCharacterBodyView') })
    foreach ($type in $types) { foreach ($method in $type.Methods | Where-Object HasBody) {
        Check (@((Calls $method) | Where-Object { $_ -match '::(set_MainAgent|set_PlayerTroop|UpdateBodyProperties|EquipItemsFromSpawnEquipment|RegisterObject|SetPlayerCharacter|EndMission)\(' -or $_ -match 'TaleWorlds.CampaignSystem.CharacterObject::|TaleWorlds.CampaignSystem.Hero::' }).Count -eq 0) ('No player/hero/equipment mutation in ' + $type.Name + '.' + $method.Name)
    } }
    $screen = $assembly.MainModule.Types | Where-Object Name -eq 'GameDirectorCharacterScreen'
    Check (@((Calls ($screen.Methods | Where-Object Name -eq 'OnInitialize')) | Where-Object { $_ -match '::RegisterActiveStateDisableRequest' }).Count -eq 1) 'Native face editor pauses underlying game state'
    Check (@((Calls ($screen.Methods | Where-Object Name -eq 'OnFinalize')) | Where-Object { $_ -match '::UnregisterActiveStateDisableRequest' }).Count -eq 1) 'Native face editor releases its own game state request'
    $screenTick = $screen.Methods | Where-Object Name -eq 'OnFrameTick'
    Check (@((Calls $screenTick) | Where-Object { $_ -match 'ScreenManager::get_TopScreen' }).Count -eq 2) 'Native editor checks top-screen identity before ticking and before closing'
    # Release Roslyn lowers ReferenceEquals(reference, this) into beq.s rather
    # than a method call. Verify both complete identity guards, including the
    # immediate return when the native top screen belongs to someone else.
    $topScreenReads = @($screenTick.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -match 'ScreenManager::get_TopScreen' })
    $identityGuards = @($topScreenReads | Where-Object {
        $_.Next.OpCode.Name -eq 'ldarg.0' -and $_.Next.Next.OpCode.Name -in @('beq','beq.s') -and
        $_.Next.Next.Next.OpCode.Name -eq 'ret' -and
        $_.Next.Next.Operand.Offset -eq $_.Next.Next.Next.Next.Offset
    })
    Check ($identityGuards.Count -eq 2) 'Native editor returns on foreign top screen before tick and pop'
    $finalizeView = $screen.Methods | Where-Object Name -eq 'FinalizeView'
    $cleanupCalls = @($finalizeView.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] })
    $nativeFinalize = @($cleanupCalls | Where-Object { $_.Operand.FullName -match 'BodyGeneratorView::OnFinalize' })
    $removeLayers = @($cleanupCalls | Where-Object { $_.Operand.FullName -match 'ScreenBase::RemoveLayer' })
    Check ($nativeFinalize.Count -eq 1 -and $removeLayers.Count -eq 2 -and $nativeFinalize[0].Offset -lt $removeLayers[0].Offset -and $nativeFinalize[0].Offset -lt $removeLayers[1].Offset) 'Native face visuals finalize before SceneLayer destroys its scene'
    $draft = $assembly.MainModule.Types | Where-Object Name -eq 'GameDirectorCharacterDraft'
    $save = $draft.Methods | Where-Object Name -eq 'UpdatePlayerCharacterBodyProperties'
    Check (@($save.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'stfld' -and $_.Operand.DeclaringType.Name -eq 'GameDirectorCharacterDraft' }).Count -eq 1) 'Face save writes only draft body field'
    $runtime = $assembly.MainModule.Types | Where-Object Name -eq 'GameDirectorRuntime'
    $spawn = $runtime.Methods | Where-Object Name -eq 'SpawnActor'
    Check (@((Calls $spawn) | Where-Object { $_ -match 'GameDirectorCharacterBody::Restore' }).Count -eq 1) 'Spawn uses validated draft face data'
    Check (@((Calls $spawn) | Where-Object { $_ -match 'AgentBuildData::(Age|IsFemale|Race)' }).Count -eq 3) 'Spawn explicitly applies age gender and race'
    Check (@((Calls $spawn) | Where-Object { $_ -match 'AgentBuildData::Monster' }).Count -eq 1) 'Changed race uses the corresponding native monster skeleton'
} finally { $assembly.Dispose(); $native.Dispose() }
$result = [ordered]@{ data_checks = @($output | Where-Object { $_ -like 'PASS:*' }).Count; native_contract_checks = $checks.Count; checks = $checks.ToArray(); managed_sha256 = (Get-FileHash -LiteralPath $ManagedAssembly -Algorithm SHA256).Hash; native_ui_sha256 = (Get-FileHash -LiteralPath $nativePath -Algorithm SHA256).Hash; native_ui_executed = $false; game_visuals_verified = $false }
[IO.File]::WriteAllText((Join-Path $reportRoot 'character-composer-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
Write-Output ('Character composer: ' + $result.data_checks + ' pure data checks + ' + $result.native_contract_checks + ' native API / mutation checks passed. No game UI execution.')
