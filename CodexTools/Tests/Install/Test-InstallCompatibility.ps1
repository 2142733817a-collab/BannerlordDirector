param()
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$toolsRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scriptsRoot = Join-Path $toolsRoot 'Scripts'
$parseResults = foreach ($file in (Get-ChildItem -LiteralPath $scriptsRoot -Filter '*.ps1' -File)) {
    $parseTokens = $null
    $parseErrors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($file.FullName,[ref]$parseTokens,[ref]$parseErrors)
    if (@($parseErrors).Count) { throw ($file.Name + ': ' + (($parseErrors | ForEach-Object Message) -join '; ')) }
    [pscustomobject]@{file=$file.Name; parse_errors=0}
}

# Run the real installer in a disposable Chinese-path fixture. Synthetic DLL
# bytes are never loaded; the sole process-query dependency is stubbed locally.
$fixtureRoot = Join-Path $toolsRoot ('Build\InstallCompatibility\中文 路径-' + [Guid]::NewGuid().ToString('N'))
$fixtureTools = Join-Path $fixtureRoot 'CodexTools'
$fixtureScripts = Join-Path $fixtureTools 'Scripts'
$fixtureReports = Join-Path $fixtureTools 'Reports'
$fixtureSource = Join-Path $fixtureRoot 'ModulePackage\BannerlordAnimationRender'
$fixtureGame = Join-Path $fixtureRoot '测试 游戏'
$fixtureDestination = Join-Path $fixtureGame 'Modules\BannerlordAnimationRender'
New-Item -ItemType Directory -Force -Path $fixtureScripts,$fixtureReports,$fixtureSource,$fixtureDestination | Out-Null
$fixtureInstaller = Join-Path $fixtureScripts 'Install-Mod.ps1'
Copy-Item -LiteralPath (Join-Path $scriptsRoot 'Install-Mod.ps1') -Destination $fixtureInstaller
$utf8Bom = New-Object System.Text.UTF8Encoding($true)
$files = @('SubModule.xml','bin/Win64_Shipping_Client/BannerlordAnimationRender.dll','bin/Win64_Shipping_wEditor/BannerlordAnimationRender.dll','bin/Win64_Shipping_wEditor/BannerlordAnimationRender.Native.dll','bin/Win64_Shipping_wEditor/BannerlordAnimationRender.Menu.dll')
$hashes = [ordered]@{}
foreach ($relative in $files) {
    $source = Join-Path $fixtureSource $relative
    $destination = Join-Path $fixtureDestination $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $source),(Split-Path -Parent $destination) | Out-Null
    if ($relative -eq 'SubModule.xml') {
        [IO.File]::WriteAllText($source,'<Module><Name value="动画渲染测试"/><Id value="BannerlordAnimationRender"/><Version value="v0.5.1"/></Module>',$utf8Bom)
        [IO.File]::WriteAllText($destination,'<Module><Id value="BannerlordAnimationRender"/><Version value="v0.1.0"/></Module>',$utf8Bom)
    } else {
        [IO.File]::WriteAllText($source,('synthetic-new-' + $relative),$utf8Bom)
        [IO.File]::WriteAllText($destination,'synthetic-old',$utf8Bom)
    }
    $hashes[$relative] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
}
$fixturePackageReport = [ordered]@{result='passed'; version='0.5.1'; package=$fixtureSource; hashes_sha256=$hashes}
# A BOM-less UTF-8 report exercises explicit JSON decoding in Windows PS 5.1.
[IO.File]::WriteAllText((Join-Path $fixtureReports 'package-verification.json'),($fixturePackageReport | ConvertTo-Json -Depth 5),(New-Object System.Text.UTF8Encoding($false)))
function Get-CimInstance {
    param([string]$ClassName,[string]$Filter)
}
& $fixtureInstaller -GameRoot $fixtureGame | Out-Null
$installedReport = Get-Content -LiteralPath (Join-Path $fixtureReports 'installation-verification.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($installedReport.destination -ne $fixtureDestination -or $installedReport.version -ne '0.5.1' -or $installedReport.file_count -ne 5) {
    throw 'Installer report did not preserve the Chinese destination/version/file count.'
}
foreach ($relative in $files) {
    if ((Get-FileHash -LiteralPath (Join-Path $fixtureDestination $relative) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hashes[$relative]) {
        throw ('Fixture replacement hash mismatch: ' + $relative)
    }
}
[xml]$installedManifest = Get-Content -LiteralPath (Join-Path $fixtureDestination 'SubModule.xml') -Raw -Encoding UTF8
if ($installedManifest.Module.Name.value -ne '动画渲染测试') { throw 'Chinese XML content changed.' }
function Get-CimInstance {
    param([string]$ClassName,[string]$Filter)
    [pscustomobject]@{ExecutablePath='C:\fixture\bin\Win64_Shipping_wEditor\TaleWorlds.MountAndBlade.Launcher.exe'}
}
$editorRejected = $false
try { & $fixtureInstaller -GameRoot $fixtureGame | Out-Null }
catch { $editorRejected = $_.Exception.Message.Contains('请先保存场景并关闭编辑器') }
if (!$editorRejected) { throw 'Running-editor guard did not reject installation with a readable Chinese error.' }
$result = [ordered]@{
    passed=$true
    time=[DateTimeOffset]::Now.ToString('O')
    powershell_version=$PSVersionTable.PSVersion.ToString()
    default_codepage=[Text.Encoding]::Default.CodePage
    script_parse_checks=@($parseResults)
    fixture_root=$fixtureRoot
    checks=@('Chinese path installation and existing-file replacement','Five installed hashes match','BOM-less UTF-8 JSON decoding','Chinese XML preserved','Running-editor guard retains Chinese error')
    synthetic_only=$true
    real_game_installation=$false
    window_operations=$false
}
$result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $toolsRoot ('Reports\installer-compatibility-ps' + $PSVersionTable.PSVersion.Major + '.json')) -Encoding UTF8
Write-Output ('PASS: installer compatibility under PowerShell ' + $PSVersionTable.PSVersion.ToString())
