param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$verifier = Join-Path $taskTools 'Scripts\Verify-LauncherDependencies.ps1'
$source = Join-Path $taskTools 'Source\SubModule.xml'
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$condition,[string]$message) {
    if (-not $condition) { throw $message }
    $checks.Add($message)
}
$resolved = @(& $verifier -GameRoot $GameRoot -ManifestPath $source)
Check (($resolved.id -join ',') -ceq 'Native,SandBoxCore,CustomBattle,Sandbox') 'The declared dependencies are exactly the four original game modules'
[xml]$module = Get-Content -LiteralPath $source -Raw -Encoding UTF8
Check (!$module.Module.DependedModuleMetadatas) 'No hidden third-party load order constraints remain'
foreach ($item in $resolved) { Check ([string]::Equals($item.id,$item.installed_id,[StringComparison]::Ordinal)) ('Exact installed ID: ' + $item.id) }
$sandbox = @($resolved | Where-Object id -CEQ 'Sandbox')
Check ($sandbox.Count -eq 1 -and (Split-Path -Leaf (Split-Path -Parent $sandbox[0].installed_manifest)) -ceq 'SandBox') 'Sandbox ID is checked independently from its SandBox directory'
$fixtureRoot = Join-Path $taskTools ('Build\LauncherDependencyFixture-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixtureRoot | Out-Null
$fixture = Join-Path $fixtureRoot 'SubModule.xml'
foreach ($case in @('wrong_case','missing_id','future_version','duplicate_id')) {
    [xml]$bad = Get-Content -LiteralPath $source -Raw -Encoding UTF8
    $node = $bad.Module.DependedModules.DependedModule | Where-Object Id -CEQ 'Sandbox'
    switch ($case) {
        'wrong_case' { $node.SetAttribute('Id','SandBox') }
        'missing_id' { $node.SetAttribute('Id','DirectorMissingDependency') }
        'future_version' { $node.SetAttribute('DependentVersion','v999.0.0') }
        'duplicate_id' { [void]$node.ParentNode.AppendChild($node.CloneNode($true)) }
    }
    $bad.Save($fixture)
    $rejected = $false
    try { $null = @(& $verifier -GameRoot $GameRoot -ManifestPath $fixture) }
    catch {
        $expected = switch ($case) { 'wrong_case' {'Unresolved exact launcher dependency ID'} 'missing_id' {'Unresolved exact launcher dependency ID'} 'future_version' {'Launcher dependency version too old'} 'duplicate_id' {'Empty or duplicate dependency ID'} }
        if ($_.Exception.Message -notlike ($expected + '*')) { throw }
        $rejected = $true
    }
    Check $rejected ('Invalid dependency rejected: ' + $case)
}
[ordered]@{
    result='passed';checks_passed=$checks.Count;checks=$checks.ToArray();installed_dependency_ids=$resolved
    source_manifest_sha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
    verifier_sha256=(Get-FileHash -LiteralPath $verifier -Algorithm SHA256).Hash.ToLowerInvariant()
    actual_launcher_started=$false;actual_ui_checkbox_verified=$false
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskTools 'Reports\launcher-dependencies-v0.9.4.json') -Encoding UTF8
Write-Output "Launcher dependency checks passed: $($checks.Count); incorrect ID case, missing module, too-old version and duplicate declarations rejected."
