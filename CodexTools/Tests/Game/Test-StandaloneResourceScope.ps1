param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
$taskTools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$nativeRoot = Join-Path $GameRoot 'Modules\Native'
[xml]$manifest = Get-Content -LiteralPath (Join-Path $nativeRoot 'SubModule.xml') -Raw -Encoding UTF8
[xml]$mpItems = Get-Content -LiteralPath (Join-Path $nativeRoot 'ModuleData\mpitems.xml') -Raw -Encoding UTF8
[xml]$mpPieces = Get-Content -LiteralPath (Join-Path $nativeRoot 'ModuleData\mp_crafting_pieces.xml') -Raw -Encoding UTF8
[xml]$spPieces = Get-Content -LiteralPath (Join-Path $nativeRoot 'ModuleData\crafting_pieces.xml') -Raw -Encoding UTF8
[xml]$templates = Get-Content -LiteralPath (Join-Path $nativeRoot 'ModuleData\crafting_templates.xml') -Raw -Encoding UTF8
$checks = [Collections.Generic.List[string]]::new()
function Check([bool]$condition,[string]$message) { if (-not $condition) { throw $message }; $checks.Add($message) }
foreach ($path in @('mpitems','mp_crafting_pieces')) {
    $nodes = @($manifest.Module.Xmls.XmlNode | Where-Object { $_.XmlName.path -ceq $path })
    $types = @($nodes[0].IncludedGameTypes.GameType.value)
    Check ($nodes.Count -eq 1 -and $types.Count -eq 1 -and $types[0] -ceq 'MultiplayerGame') ('Native XML is multiplayer-only: ' + $path)
}
$singleplayerNode = $manifest.Module.Xmls.XmlNode | Where-Object { $_.XmlName.path -ceq 'crafting_pieces' }
Check (@($singleplayerNode.IncludedGameTypes.GameType.value) -ccontains 'CustomGame') 'Original independent game loads singleplayer crafting pieces'
$known = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($node in $spPieces.DocumentElement.ChildNodes) { if ($node.NodeType -eq 'Element' -and $node.Attributes['id']) { [void]$known.Add($node.Attributes['id'].Value) } }
$affected = @()
foreach ($item in $mpItems.SelectNodes('//CraftedItem')) {
    $missing = @($item.SelectNodes('Pieces/Piece') | Where-Object { -not $known.Contains($_.Attributes['id'].Value) } | ForEach-Object { $_.Attributes['id'].Value })
    if ($missing.Count) { $affected += [pscustomobject]@{item=$item.id;template=$item.crafting_template;missing_singleplayer_pieces=$missing} }
}
Check ($affected.Count -gt 0) 'Real multiplayer crafted items cannot be deserialized with the original singleplayer piece registry'
$hatchet = @($affected | Where-Object item -CEQ 'mp_hatchet_axe')
Check ($hatchet.Count -eq 1) 'Real weapon from failure regression exists in the incompatible XML scope'
Check ($hatchet[0].missing_singleplayer_pieces -ccontains 'mp_hatchet_axe_head') 'Hatchet head is absent from the singleplayer registry'
Check ($hatchet[0].missing_singleplayer_pieces -ccontains 'mp_hatchet_axe_handle') 'Hatchet handle is absent from the singleplayer registry'
foreach ($id in $hatchet[0].missing_singleplayer_pieces) {
    Check ($mpPieces.SelectNodes("//*[@id='$id']").Count -eq 1) ('Missing dependency is provided only by the multiplayer piece XML: ' + $id)
}
Check ($templates.SelectNodes("/CraftingTemplates/CraftingTemplate[@id='OneHandedAxe']").Count -eq 1) 'Shared weapon template exists; missing multiplayer pieces explain the failed native design lookup'
[ordered]@{result='passed';checks_passed=$checks.Count;checks=$checks.ToArray();affected_multiplayer_weapon_count=$affected.Count;failure_fixture=$hatchet[0];game_started=$false;native_called=$false;actual_scene_entry_verified=$false} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskTools 'Reports\standalone-resource-scope-v0.8.11.json') -Encoding UTF8
Write-Output "Standalone resource scope: $($checks.Count) checks; $($affected.Count) incompatible multiplayer weapon records identified in actual Native XML; no game execution."
