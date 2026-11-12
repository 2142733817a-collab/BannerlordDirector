param([string]$GameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord')
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build-GameMod.ps1') -GameRoot $GameRoot
if (!$?) { throw 'Pure game build failed.' }
