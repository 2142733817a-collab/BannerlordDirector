# Read-only diagnostic. Invoke the guard in the exact managed binary, without
# starting a client, loading scene entities or changing game files.
param(
    [string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord',
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\GameManaged\BannerlordAnimationRender.dll'),
    [string[]]$Scene = @('empire_town_b','empire_town_a','empire_town_c','empire_town_d','aserai_town_c'),
    [string]$ReportPath,
    [switch]$AllOfficial
)
$ErrorActionPreference='Stop'
$dll=(Resolve-Path -LiteralPath $ManagedAssembly).Path
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
$inspect=$assembly.GetType('BannerlordAnimationRender.GameDirectorSceneFile',$true).GetMethod('Inspect',[Reflection.BindingFlags]'NonPublic,Static')
if (!$inspect) {throw 'Expected the compiled scene preflight method.'}
$files = if ($AllOfficial) {
    foreach ($module in @('Native','SandBoxCore','SandBox','StoryMode','CustomBattle')) {
        $root=Join-Path $GameRoot "Modules\$module\SceneObj"
        if (Test-Path -LiteralPath $root) {
            Get-ChildItem -LiteralPath $root -Directory | ForEach-Object {
                $file=Join-Path $_.FullName 'scene.xscene'
                if (Test-Path -LiteralPath $file -PathType Leaf) { $file }
            }
        }
    }
} else {
    foreach ($name in $Scene) {
        if ($name -notmatch '^[A-Za-z0-9_-]+$') { throw "Invalid scene ID: $name" }
        Join-Path $GameRoot "Modules\SandBoxCore\SceneObj\$name\scene.xscene"
    }
}
$results=@(foreach ($path in $files) {
    $name=Split-Path (Split-Path $path -Parent) -Leaf
    $result=[ordered]@{ scene=$name; module=(Split-Path (Split-Path (Split-Path (Split-Path $path))) -Leaf); accepted=$false; line=$null; column=$null; error=$null }
    $timer=[Diagnostics.Stopwatch]::StartNew()
    try {
        $stamp=$inspect.Invoke($null,[object[]]@($name.ToString(),$path.ToString(),$null))
        if (!$stamp) {throw 'Missing validation result.'}
        $result.accepted=$true
    } catch {
        $err=$_.Exception
        while ($err.InnerException) { $err=$err.InnerException }
        if ($err -is [Xml.XmlException]) { $result.line=$err.LineNumber; $result.column=$err.LinePosition }
        elseif ($err -isnot [IO.IOException] -and $err -isnot [UnauthorizedAccessException]) {throw}
        $result.error=$err.Message
    }
    $result.milliseconds=$timer.ElapsedMilliseconds
    [pscustomobject]$result
})
if (!$results.Count) { throw 'Found no scenes to check.' }
$rejected=@($results | Where-Object { !$_.accepted })
if ($ReportPath) {
    [ordered]@{
        binary_version=$assembly.GetName().Version.ToString()
        binary_sha256=(Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
        game_started=$false
        checked=$results.Count
        rejected=$rejected.Count
        scenes=$results
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
}
if ($AllOfficial) { $rejected } else { $results }
Write-Output ("Checked {0} scene files using {1}. Rejected {2}. No client started." -f $results.Count,$assembly.GetName().Version,$rejected.Count)
