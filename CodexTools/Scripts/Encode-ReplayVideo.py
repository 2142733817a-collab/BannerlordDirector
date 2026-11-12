"""Encode an already rendered, complete frame sequence to a verified MP4.

This tool does not render Bannerlord scenes or capture the screen. Only Python's
standard library is required; an existing FFmpeg with libx264 is required.
"""
from __future__ import annotations

import argparse
from decimal import Decimal, localcontext
from fractions import Fraction
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from datetime import datetime, timezone

IMAGE_EXTENSIONS = {".tga", ".png", ".bmp"}


def parse_fps(value: str) -> Fraction:
    try:
        fps = Fraction(value)
    except (ValueError, ZeroDivisionError):
        raise ValueError("FPS must be a number or fraction, such as 60 or 30000/1001") from None
    if not 1 <= fps <= 240:
        raise ValueError("FPS must be between 1 and 240")
    return fps


def decimal_duration(duration: Fraction) -> str:
    with localcontext() as context:
        context.prec = 30
        return format(Decimal(duration.numerator) / Decimal(duration.denominator), ".12f").rstrip("0").rstrip(".")


def sequence_plan(directory: Path, fps: Fraction, audio: Path | None = None,
                  no_audio: bool = False) -> dict:
    directory = directory.resolve(strict=True)
    if not directory.is_dir():
        raise ValueError("Input must be a frame directory")
    files = sorted(path for path in directory.iterdir()
                   if path.is_file() and path.suffix.lower() in IMAGE_EXTENSIONS)
    if len(files) < 2:
        raise ValueError("At least two numbered TGA, PNG, or BMP frames are required")
    if len({path.suffix.lower() for path in files}) != 1:
        raise ValueError("Mixed image extensions are ambiguous; use one sequence per directory")
    parsed = []
    for path in files:
        match = re.fullmatch(r"(.*?)([0-9]+)", path.stem)
        if not match:
            raise ValueError(f"Image filename has no trailing frame number: {path.name}")
        parsed.append((match[1], match[2], int(match[2]), path))
    if len({entry[0] for entry in parsed}) != 1:
        raise ValueError("Multiple filename prefixes are ambiguous; use one sequence per directory")
    indices = [entry[2] for entry in parsed]
    if len(set(indices)) != len(indices):
        raise ValueError("Duplicate frame numbers detected")
    if len({len(entry[1]) for entry in parsed}) != 1:
        raise ValueError("Mixed frame-number digit widths detected; use fixed-width numbering")
    parsed.sort(key=lambda entry: entry[2])
    first, last = parsed[0][2], parsed[-1][2]
    if last - first + 1 != len(parsed):
        existing = set(indices)
        missing = next(index for index in range(first, last + 1) if index not in existing)
        raise ValueError(f"Frame sequence has a gap at {missing}")
    if no_audio and audio is not None:
        raise ValueError("Explicit audio and no_audio are mutually exclusive")
    audio_source = "disabled" if no_audio else "absent"
    if not no_audio:
        if audio is not None:
            audio = audio.resolve(strict=True)
            audio_source = "explicit"
        else:
            for candidate in (directory / "sound_output.wav", directory.parent / "sound_output.wav"):
                if candidate.is_file():
                    audio, audio_source = candidate.resolve(), "automatic"
                    break
        if audio is not None and (not audio.is_file() or audio.suffix.lower() != ".wav"):
            raise ValueError("Audio must be an existing WAV file")
    prefix, digits = parsed[0][0], len(parsed[0][1])
    extension = parsed[0][3].suffix
    # FFmpeg's image2 parser interprets percent signs across the complete path.
    pattern = str(directory / prefix).replace("%", "%%") + f"%0{digits}d" + extension
    duration = Fraction(len(parsed), 1) / fps
    return {
        "inputDirectory": str(directory), "prefix": prefix, "digits": digits,
        "extension": extension, "startNumber": first, "lastNumber": last,
        "firstFrame": str(parsed[0][3]), "lastFrame": str(parsed[-1][3]),
        "inputPattern": pattern, "frameCount": len(parsed), "fps": str(fps),
        "expectedDurationSeconds": float(duration), "durationArgument": decimal_duration(duration),
        "expectedDurationFraction": str(duration),
        "audio": {"path": str(audio) if audio is not None else None, "source": audio_source},
        "_inputState": [(path.name, path.stat().st_size, path.stat().st_mtime_ns) for _, _, _, path in parsed],
        "_audioState": (audio.stat().st_size, audio.stat().st_mtime_ns) if audio is not None else None,
    }


def public_plan(plan: dict) -> dict:
    return {key: value for key, value in plan.items() if not key.startswith("_")}


def find_ffmpeg(explicit: str | None) -> Path:
    if explicit:
        candidate = Path(explicit).expanduser()
        if not candidate.is_file():
            located = shutil.which(explicit)
            if not located:
                raise ValueError("Explicit FFmpeg executable was not found")
            candidate = Path(located)
    else:
        located = shutil.which("ffmpeg")
        external = Path(__file__).resolve().parents[1] / "External/ffmpeg/bin"
        candidate = Path(located) if located else next(
            (path for path in (external / "ffmpeg.exe", external / "ffmpeg") if path.is_file()), None)
        if candidate is None:
            raise ValueError("FFmpeg was not found. Pass --ffmpeg, add it to PATH, or put it in CodexTools/External/ffmpeg/bin")
    if not candidate.is_file():
        raise ValueError("FFmpeg executable was not found")
    return candidate.resolve()


def run_command(arguments: list[str]) -> subprocess.CompletedProcess:
    result = subprocess.run(arguments, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                            stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace",
                            shell=False, creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
    if result.returncode:
        raise RuntimeError(f"FFmpeg exited with code {result.returncode}: {result.stderr[-5000:]}")
    return result


def parse_progress(text: str) -> dict:
    values = {}
    for line in text.splitlines():
        if "=" in line:
            key, value = line.split("=", 1)
            values[key] = value.strip()
    if values.get("progress") != "end" or "out_time_us" not in values:
        raise RuntimeError("FFmpeg did not report complete decode progress/out_time_us")
    return values


def decode_verify(ffmpeg: Path, temporary: Path, plan: dict, commands: list[list[str]]) -> dict:
    video_command = [str(ffmpeg), "-v", "error", "-xerror", "-nostdin", "-i", str(temporary),
                     "-map", "0:v:0", "-an", "-progress", "pipe:1", "-f", "null", "-"]
    commands.append(video_command)
    progress = parse_progress(run_command(video_command).stdout)
    decoded_frames, out_time_us = int(progress["frame"]), int(progress["out_time_us"])
    if decoded_frames != plan["frameCount"]:
        raise RuntimeError(f"Decoded frame count mismatch: expected {plan['frameCount']}, got {decoded_frames}")
    fps, duration = Fraction(plan["fps"]), Fraction(plan["expectedDurationFraction"])
    expected_us = float(duration * 1_000_000)
    tolerance_us = max(2000.0, float(Fraction(500_000, 1) / fps))
    if abs(out_time_us - expected_us) > tolerance_us:
        raise RuntimeError(f"Decoded duration mismatch: expected {expected_us} us, got {out_time_us} us")
    verified = {"method": "full FFmpeg video decode to null", "frameCount": decoded_frames,
                "outTimeUs": out_time_us, "durationToleranceUs": tolerance_us, "passed": True}
    if plan["audio"]["path"]:
        audio_command = [str(ffmpeg), "-v", "error", "-xerror", "-nostdin", "-i", str(temporary),
                         "-map", "0:a:0", "-vn", "-ar", "48000", "-progress", "pipe:1", "-f", "null", "-"]
        commands.append(audio_command)
        audio_progress = parse_progress(run_command(audio_command).stdout)
        audio_time_us = int(audio_progress["out_time_us"])
        if audio_time_us < expected_us - 2000:
            raise RuntimeError("Decoded audio is shorter than the expected video duration")
        # Fixed 48 kHz AAC: allow at most two 1024-sample frames plus 5 ms
        # for encoder priming/container timestamp rounding, not arbitrary excess.
        audio_upper_tolerance_us = 2 * 1024 / 48000 * 1_000_000 + 5000
        if audio_time_us > expected_us + audio_upper_tolerance_us:
            raise RuntimeError("Decoded audio extends beyond the expected duration and AAC padding allowance")
        verified["audio"] = {"method": "full FFmpeg audio decode to null", "outTimeUs": audio_time_us,
                             "sampleRate": 48000, "lowerToleranceUs": 2000,
                             "upperToleranceUs": audio_upper_tolerance_us, "passed": True}
    return verified


def encode(plan: dict, output: Path, ffmpeg: Path) -> dict:
    output = output.expanduser().resolve()
    sidecar = output.with_name(output.name + ".json")
    if output.suffix.lower() != ".mp4":
        raise ValueError("Output filename must end in .mp4")
    if output.exists() or sidecar.exists():
        raise FileExistsError("Output MP4 or its JSON report already exists; choose a new filename")
    output.parent.mkdir(parents=True, exist_ok=True)
    descriptor, temp_name = tempfile.mkstemp(prefix=f".{output.stem}.", suffix=".tmp.mp4", dir=output.parent)
    os.close(descriptor)
    temporary = Path(temp_name)
    temp_json = None
    published = []
    commands = []
    try:
        version_command = [str(ffmpeg), "-version"]
        commands.append(version_command)
        encoder_version = run_command(version_command).stdout.splitlines()[0]
        command = [str(ffmpeg), "-hide_banner", "-loglevel", "error", "-xerror", "-nostdin", "-y",
                   "-framerate", plan["fps"], "-start_number", str(plan["startNumber"]),
                   "-i", plan["inputPattern"]]
        if plan["audio"]["path"]:
            command += ["-i", plan["audio"]["path"], "-map", "0:v:0", "-map", "1:a:0",
                        "-af", "apad", "-c:a", "aac", "-b:a", "192k", "-ar", "48000"]
        else:
            command += ["-map", "0:v:0", "-an"]
        command += ["-frames:v", str(plan["frameCount"]), "-t", plan["durationArgument"],
                    "-c:v", "libx264", "-preset", "medium", "-crf", "18",
                    "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2", "-pix_fmt", "yuv420p",
                    "-movflags", "+faststart", str(temporary)]
        commands.append(command)
        run_command(command)
        validation = decode_verify(ffmpeg, temporary, plan, commands)
        # A live render still writing the sequence must not produce an accepted export.
        current = sequence_plan(Path(plan["inputDirectory"]), Fraction(plan["fps"]),
                                Path(plan["audio"]["path"]) if plan["audio"]["path"] else None,
                                no_audio=plan["audio"]["source"] == "disabled")
        if current["_inputState"] != plan["_inputState"] or current["_audioState"] != plan["_audioState"]:
            raise RuntimeError("Input frames/audio changed during encoding; wait for rendering to finish")
        report = {"status": "verified", "createdAtUtc": datetime.now(timezone.utc).isoformat(),
                  "output": str(output), "report": str(sidecar), "input": public_plan(plan),
                  "encoder": {"executable": str(ffmpeg), "version": encoder_version,
                              "codec": "libx264", "crf": 18, "pixelFormat": "yuv420p",
                              "padding": "next even width/height", "faststart": True,
                              "audioCodec": "aac" if plan["audio"]["path"] else None,
                              "audioSampleRate": 48000 if plan["audio"]["path"] else None},
                  "validation": validation, "commands": commands,
                  "scope": "Encoded existing input frames. No Bannerlord rendering or screen capture was performed."}
        json_descriptor, json_name = tempfile.mkstemp(prefix=f".{output.stem}.", suffix=".tmp.json", dir=output.parent)
        os.close(json_descriptor)
        temp_json = Path(json_name)
        with temp_json.open("w", encoding="utf-8", newline="\n") as stream:
            json.dump(report, stream, ensure_ascii=False, indent=2)
            stream.write("\n")
            stream.flush()
            os.fsync(stream.fileno())
        # Same-directory hard links publish without overwriting, including races.
        # Both original temporary files remain available for rollback until done.
        for source, destination in ((temporary, output), (temp_json, sidecar)):
            os.link(source, destination)
            published.append((source, destination))
        return report
    except BaseException:
        for source, destination in reversed(published):
            if destination.exists() and source.exists() and os.path.samefile(source, destination):
                destination.unlink()
        raise
    finally:
        temporary.unlink(missing_ok=True)
        if temp_json is not None:
            temp_json.unlink(missing_ok=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input_directory", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--fps", default="60", help="1..240, including fractions such as 30000/1001")
    parser.add_argument("--ffmpeg", help="Existing FFmpeg executable; no installation or download")
    audio_options = parser.add_mutually_exclusive_group()
    audio_options.add_argument("--audio", type=Path)
    audio_options.add_argument("--no-audio", action="store_true")
    parser.add_argument("--plan-only", action="store_true", help="Validate inputs and print plan; do not encode or create files")
    arguments = parser.parse_args()
    try:
        plan = sequence_plan(arguments.input_directory, parse_fps(arguments.fps), arguments.audio, arguments.no_audio)
        if arguments.plan_only:
            report = {"status": "plan_only", "input": public_plan(plan), "output": str(arguments.output.resolve()),
                      "scope": "Input validation only. No encoding or Bannerlord rendering was performed."}
        else:
            report = encode(plan, arguments.output, find_ffmpeg(arguments.ffmpeg))
        print(json.dumps(report, ensure_ascii=False, indent=2))
        return 0
    except (ValueError, OSError, RuntimeError) as error:
        print(json.dumps({"status": "failed", "error": str(error)}, ensure_ascii=False), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
