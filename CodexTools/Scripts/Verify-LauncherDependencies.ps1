param(
    [Parameter(Mandatory=$true)][string]$ManifestPath,
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord'
)
$ErrorActionPreference = 'Stop'
[xml]$requested = Get-Content -LiteralPath $ManifestPath -Raw -Encoding UTF8
# Module IDs are identifiers, not Windows folder names. The installed Sandbox
# ID differs from its SandBox folder/DLL spelling; match IDs with Ordinal rules.
$installed = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
foreach ($directory in Get-ChildItem -LiteralPath (Join-Path $GameRoot 'Modules') -Directory) {
    $path = Join-Path $directory.FullName 'SubModule.xml'
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    try { [xml]$module = Get-Content -LiteralPath $path -Raw -Encoding UTF8 }
    catch { continue } # An unrelated malformed mod must not invalidate this one.
    $id = [string]$module.Module.Id.value
    if ([string]::IsNullOrWhiteSpace($id)) { continue }
    if (-not $installed.ContainsKey($id)) { $installed.Add($id,[Collections.Generic.List[object]]::new()) }
    $installed[$id].Add([pscustomobject]@{id=$id;version=[string]$module.Module.Version.value;manifest=$path})
}
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($dependency in $requested.Module.DependedModules.DependedModule) {
    $id = [string]$dependency.Id
    if ([string]::IsNullOrWhiteSpace($id) -or -not $seen.Add($id)) { throw "Empty or duplicate dependency ID: $id" }
    if (-not $installed.ContainsKey($id)) {
        $similar = @($installed.Keys | Where-Object { [string]::Equals($_,$id,[StringComparison]::OrdinalIgnoreCase) })
        throw "Unresolved exact launcher dependency ID: '$id'. Installed matching spellings: $($similar -join ', ')"
    }
    $matches = $installed[$id]
    if ($matches.Count -ne 1) { throw "Ambiguous installed module ID: $id" }
    $match = $matches[0]
    $minimum = [string]$dependency.DependentVersion
    if ($minimum) {
        $actualVersion = [version]($match.version.TrimStart('v','e','a','b'))
        $minimumVersion = [version]($minimum.TrimStart('v','e','a','b'))
        if ($actualVersion -lt $minimumVersion) { throw "Launcher dependency version too old: $id $($match.version), required $minimum" }
    }
    [pscustomobject]@{id=$id;installed_id=$match.id;installed_manifest=$match.manifest;installed_version=$match.version;required_version=$minimum;exact_id_verified=$true}
}
