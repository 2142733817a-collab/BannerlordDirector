# Use the exact production assembly in Windows PowerShell 5.1.
# Only three solid synthetic frames and a tone. No desktop or live audio.
param(
    [string]$ManagedAssembly = (Join-Path $PSScriptRoot '..\..\Build\GameManaged\BannerlordAnimationRender.dll'),
    [string]$FfmpegPath, [string]$FfprobePath, [string]$ReportDirectory
)
$ErrorActionPreference = 'Stop'
$tools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$bin = Join-Path $tools 'External\FFmpeg\Release\ffmpeg-9.0.2-essentials_build\bin'
if (!$FfmpegPath) { $FfmpegPath = Join-Path $bin 'ffmpeg.exe' }
if (!$FfprobePath) { $FfprobePath = Join-Path $bin 'ffprobe.exe' }
if (!$ReportDirectory) { $ReportDirectory = Join-Path $tools 'Reports\Director-v0.9.4' }
$ffmpeg = (Resolve-Path -LiteralPath $FfmpegPath).Path
$probe = (Resolve-Path -LiteralPath $FfprobePath).Path
$dll = (Resolve-Path -LiteralPath $ManagedAssembly).Path
$run = Join-Path $tools ('Build\FilmOutput\' + [Guid]::NewGuid().ToString('N').Substring(0, 10))
[IO.Directory]::CreateDirectory($run) | Out-Null
[IO.Directory]::CreateDirectory($ReportDirectory) | Out-Null
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
$encoderType = $assembly.GetType('BannerlordAnimationRender.GameDirectorRecordingEncoder', $true)
$reader = [IO.StreamReader]::new($assembly.GetManifestResourceStream('BannerlordAnimationRender.SeaRaid.json'))
try { $film = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
$times = @(0, [double]$film.Shots[0].Seconds, ([double]$film.Shots[0].Seconds + $film.Shots[1].Seconds))
$end = [double]$times[2] + $film.Shots[2].Seconds
if (($times -join ',') -ne '0,7,15' -or $end -ne 30) { throw 'Unexpected embedded shot timing.' }
$pcm = Join-Path $run 'test-tone.pcm'
$out = Join-Path $run 'synthetic-film-1080p.mp4'
& $ffmpeg -v error -nostdin -n -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=30.25' -ac 2 -f s16le $pcm
if ($LASTEXITCODE) { throw 'Failed to synthesize the tone.' }
$frames = @('red','lime','blue')
foreach ($color in $frames) {
    & $ffmpeg -v error -nostdin -n -f lavfi -i ("color=c=" + $color + ":s=1920x1080:r=30") -frames:v 1 -pix_fmt bgra -f rawvideo (Join-Path $run "$color.bgra")
    if ($LASTEXITCODE) { throw "Failed to synthesize $color." }
}
$encoder = [BannerlordAnimationRender.GameDirectorRecordingEncoder]::new($ffmpeg,$out,1920,1080,30,$false,$false,$null,1920,1080)
if ($encoder.GetType() -ne $encoderType) { throw 'Incorrect assembly under test.' }
try {
    for ($i = 0; $i -lt $frames.Count; $i++) {
        $pixels = [IO.File]::ReadAllBytes((Join-Path $run ($frames[$i]+'.bgra')))
        if (!$encoder.TrySubmit($pixels,[double]$times[$i])) { throw $encoder.Error }
    }
    $encoder.CompleteWithAudio($end,$pcm,.25)
    if (!$encoder.WaitForCompletion(120000) -or !$encoder.Success -or !$encoder.HasAudio) {
        throw ("No completed H.264/AAC test file. " + $encoder.Error + ' ' + $encoder.AudioWarning)
    }
    if ($encoder.EncodedFrames -ne 900 -or $encoder.SourceFrames -ne 3) { throw 'Unexpected frame counts.' }
} finally { $encoder.Dispose() }
$info = & $probe -v error -show_entries stream=codec_name,width,height,sample_rate,channels,nb_frames,duration,r_frame_rate -of json $out
if ($LASTEXITCODE) { throw 'ffprobe failed.' }
$metadata = ($info -join [Environment]::NewLine) | ConvertFrom-Json
$video,$audio = $metadata.streams
if ($metadata.streams.Count -ne 2 -or $video.codec_name -ne 'h264' -or $video.width -ne 1920 -or $video.height -ne 1080 -or $video.nb_frames -ne 900 -or $video.r_frame_rate -ne '30/1' -or [double]$video.duration -ne 30 -or $audio.codec_name -ne 'aac' -or $audio.channels -ne 2 -or $audio.sample_rate -ne 48000 -or [double]$audio.duration -ne 30) {
    throw ('Invalid streams ' + ($info -join ' '))
}
$decoded = Join-Path $run 'cuts.rgb'
$filter = "select='eq(n,0)+eq(n,209)+eq(n,210)+eq(n,449)+eq(n,450)+eq(n,899)',scale=2:2"
& $ffmpeg -v error -nostdin -n -xerror -i $out -map 0:v:0 -vf $filter -fps_mode passthrough -pix_fmt rgb24 -f rawvideo $decoded
if ($LASTEXITCODE) { throw 'Decoding failed.' }
$rgb = [IO.File]::ReadAllBytes($decoded)
if ($rgb.Length -ne 72) { throw 'Expected six samples at the cuts.' }
for ($i=0; $i -lt 6; $i++) {
    $channel = [int][Math]::Floor($i / 2)
    if ($rgb[12*$i+$channel] -lt 220 -or $rgb[12*$i+(($channel+1)%3)] -gt 35 -or $rgb[12*$i+(($channel+2)%3)] -gt 35) { throw "Unexpected color at sample $i." }
}
$audioSample = Join-Path $run 'decoded-audio.pcm'
& $ffmpeg -v error -nostdin -n -xerror -ss 15 -i $out -map 0:a:0 -t 0.01 -f s16le $audioSample
if ($LASTEXITCODE -or !([IO.File]::ReadAllBytes($audioSample) | Where-Object { $_ -ne 0 } | Select-Object -First 1)) { throw 'Decoded audio was empty.' }
[ordered]@{
    result='passed'; version=$assembly.GetName().Version.ToString()
    assembly_sha256=(Get-FileHash -LiteralPath $dll).Hash; ffmpeg_sha256=(Get-FileHash -LiteralPath $ffmpeg).Hash
    synthetic_input=$true; game_started=$false; device_accessed=$false
    source_frames=3; decoded_video_samples=@(0,209,210,449,450,899); decoded_nonzero_audio=$true
    sample=$out; sha256=(Get-FileHash -LiteralPath $out).Hash; streams=$metadata.streams
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $ReportDirectory 'film-output-1080p.json') -Encoding UTF8
Write-Output 'PASS 1080p30 H.264 / 48 kHz stereo AAC, 30s, 900 frames. Verified decoded cuts at 7s and 15s and nonzero audio. Only synthetic colors and a test tone.'
