param(
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\Managed\BannerlordAnimationRender.dll'),
    [string]$ReportDirectory
)
$ErrorActionPreference = 'Stop'
$toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if ([string]::IsNullOrWhiteSpace($ReportDirectory)) { $ReportDirectory = Join-Path $toolsRoot 'Reports\DirectorIsolationValidation' }
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
Add-Type -Path (Join-Path $(if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) { Join-Path $env:USERPROFILE '.nuget\packages' } else { $env:NUGET_PACKAGES }) 'mono.cecil\0.11.6\lib\net40\Mono.Cecil.dll')
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$condition, [string]$message) {
    if (-not $condition) { throw ('FAIL: ' + $message) }
    $checks.Add($message)
}
function All-Types($types) {
    foreach ($type in $types) { $type; All-Types $type.NestedTypes }
}
function Method-Refs($method) {
    if ($method.HasBody) { @($method.Body.Instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] } | ForEach-Object { $_.Operand }) }
}
function Reachable-Refs($entry, $methodsByName) {
    $pending = [Collections.Generic.Stack[object]]::new()
    $visited = [Collections.Generic.HashSet[string]]::new()
    $pending.Push($entry)
    while ($pending.Count -gt 0) {
        $method = $pending.Pop()
        if (-not $visited.Add($method.FullName)) { continue }
        foreach ($reference in @(Method-Refs $method)) {
            $reference
            $name = $reference.FullName
            if ($reference -is [Mono.Cecil.GenericInstanceMethod]) { $name = $reference.ElementMethod.FullName }
            if ($methodsByName.ContainsKey($name)) { $pending.Push($methodsByName[$name]) }
        }
    }
}
$assemblyPath = [IO.Path]::GetFullPath($ManagedAssembly)
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($assemblyPath)
try {
    $types = @(All-Types $assembly.MainModule.Types)
    $runtime = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorRuntime'
    $service = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorService'
    $script = $types | Where-Object FullName -eq 'BannerlordAnimationRender.EditorDirectorScript'
    $subModule = $types | Where-Object FullName -eq 'BannerlordAnimationRender.SubModule'
    Check ($null -ne $runtime -and $null -ne $service -and $null -ne $script) 'All production director types exist in the reviewed image'
    Check ($script.BaseType.FullName -eq 'TaleWorlds.Engine.ScriptComponentBehavior') 'Director connects through the official editor script component'

    foreach ($pure in @($runtime, $service)) {
        $ownedTypes = @(All-Types @($pure))
        $signatureTypes = @($ownedTypes.Fields.FieldType.FullName) + @($ownedTypes.Methods.ReturnType.FullName) + @($ownedTypes.Methods.Parameters.ParameterType.FullName)
        Check (-not ($signatureTypes -match 'TaleWorlds\.|System\.Windows\.Forms|Qt')) ($pure.Name + ' fields/signatures contain no engine or UI object')
        Check (@($ownedTypes.Methods | Where-Object HasPInvokeInfo).Count -eq 0) ($pure.Name + ' has no PInvoke')
        $references = @($ownedTypes.Methods | ForEach-Object { Method-Refs $_ })
        Check (-not ($references.DeclaringType.FullName -match '^TaleWorlds\.')) ($pure.Name + ' has no direct engine getter/call')
    }

    # Traverse local IL method references, including ldftn delegates/lambdas. This
    # checks the real data callback and service route, not just source keywords.
    $methodsByName = @{}
    foreach ($method in $types.Methods) { $methodsByName[$method.FullName] = $method }
    $dataCallback = $subModule.Methods | Where-Object Name -eq 'OnPanelDataRequested'
    $handle = $service.Methods | Where-Object Name -eq 'Handle'
    Check ($null -ne $dataCallback -and $null -ne $handle) 'Actual panel data callback and director JSON route exist'
    $pending = [Collections.Generic.Stack[object]]::new()
    $visited = [Collections.Generic.HashSet[string]]::new()
    $forbidden = [Collections.Generic.List[string]]::new()
    foreach ($entry in @($dataCallback, $handle)) { $pending.Push($entry) }
    while ($pending.Count -gt 0) {
        $method = $pending.Pop()
        if (-not $visited.Add($method.FullName)) { continue }
        foreach ($reference in @(Method-Refs $method)) {
            $name = $reference.FullName
            $declaring = $reference.DeclaringType.FullName
            if ($declaring -match '^TaleWorlds\.(Engine|MountAndBlade|DotNet)\.' -or
                $declaring -match '(^|[.+/])IDirectorExecutor$') { $forbidden.Add($method.FullName + ' -> ' + $name) }
            if ($reference -is [Mono.Cecil.GenericInstanceMethod]) { $name = $reference.ElementMethod.FullName }
            if ($methodsByName.ContainsKey($name)) { $pending.Push($methodsByName[$name]) }
        }
    }
    Check ($forbidden.Count -eq 0) ('Panel/service reachable IL does not execute engine getters or executor: ' + ($forbidden -join '; '))

    $init = $script.Methods | Where-Object Name -eq 'OnEditorInit'
    $tick = $script.Methods | Where-Object Name -eq 'OnEditorTick'
    $removed = $script.Methods | Where-Object Name -eq 'OnRemoved'
    Check ($null -ne $tick -and $tick.IsVirtual -and -not $tick.IsNewSlot) 'OnEditorTick is an actual engine callback override'
    Check ([bool]((Method-Refs $tick).FullName -match 'EditorDirectorRuntime::Pump\(')) 'Actual OnEditorTick calls the director Pump'
    Check ($null -ne $init -and [bool]((Reachable-Refs $init $methodsByName).FullName -match 'EditorDirectorRuntime::Register\(')) 'Editor initialization explicitly registers the scene owner through its safe helper'
    Check ($null -ne $removed -and [bool]((Method-Refs $removed).FullName -match 'EditorDirectorRuntime::Unregister\(')) 'Removal explicitly unregisters the scene owner'

    $result = [ordered]@{
        mode = 'read_only_cecil_il_no_game_native_or_ui_execution'
        managed_image = $assemblyPath
        managed_sha256 = (Get-FileHash -LiteralPath $assemblyPath -Algorithm SHA256).Hash.ToLowerInvariant()
        checks_passed = $checks.Count
        checks = $checks.ToArray()
        reachable_local_methods = @($visited | Sort-Object)
        actual_editor_behavior_verified = $false
    }
    [IO.File]::WriteAllText((Join-Path $ReportDirectory 'director-contracts-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
    Write-Output ('DirectorContracts: ' + $checks.Count + ' static IL checks passed; no game/Native/UI executed.')
} finally { $assembly.Dispose() }
