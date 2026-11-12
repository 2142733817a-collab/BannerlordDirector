"""Focused plans and a real synthetic encode/decode. Never reads a screen."""
import argparse
from fractions import Fraction
import importlib.util
import json
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest import mock
import wave

ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "Scripts/Encode-ReplayVideo.py"
SPEC = importlib.util.spec_from_file_location("replay_video", SCRIPT)
video = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(video)


def files(directory, *names):
    directory.mkdir(parents=True, exist_ok=True)
    for name in names:
        (directory / name).write_bytes(b"test placeholder")


class PlanTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.directory = Path(self.temporary.name)

    def tearDown(self):
        self.temporary.cleanup()

    def test_offset_sequence_and_fraction_fps(self):
        files(self.directory, "frame_010.bmp", "frame_011.bmp", "frame_012.bmp")
        plan = video.sequence_plan(self.directory, video.parse_fps("30000/1001"))
        self.assertEqual((plan["prefix"], plan["startNumber"], plan["frameCount"]), ("frame_", 10, 3))
        self.assertEqual(Fraction(plan["expectedDurationFraction"]), Fraction(1001, 10000))

    def test_invalid_sequence_layouts(self):
        cases = {
            "gap": ("f_001.png", "f_003.png"),
            "duplicate": ("f_1.png", "f_01.png"),
            "mixed_width": ("f_01.png", "f_2.png"),
            "mixed_prefix": ("a_01.png", "b_02.png"),
            "mixed_extension": ("f_01.png", "f_02.tga"),
            "unnumbered_image": ("f_01.png", "cover.png"),
            "single_frame": ("f_01.png",),
            "empty": (),
        }
        for name, names in cases.items():
            with self.subTest(name=name):
                directory = self.directory / name
                files(directory, *names)
                with self.assertRaises(ValueError):
                    video.sequence_plan(directory, Fraction(60))

    def test_fps_limits_and_invalid_values(self):
        for value in ("0", "241", "-30", "1/0", "NaN", "bad"):
            with self.subTest(value=value), self.assertRaises(ValueError):
                video.parse_fps(value)
        for value in ("1", "240", "60", "30000/1001"):
            self.assertGreaterEqual(video.parse_fps(value), 1)

    def test_audio_discovery_and_no_audio(self):
        directory = self.directory / "frames"
        files(directory, "f_01.tga", "f_02.tga")
        parent_audio = self.directory / "sound_output.wav"
        parent_audio.write_bytes(b"test placeholder")
        self.assertEqual(video.sequence_plan(directory, Fraction(60))["audio"]["path"], str(parent_audio))
        local_audio = directory / "sound_output.wav"
        local_audio.write_bytes(b"test placeholder")
        self.assertEqual(video.sequence_plan(directory, Fraction(60))["audio"]["path"], str(local_audio))
        self.assertIsNone(video.sequence_plan(directory, Fraction(60), no_audio=True)["audio"]["path"])
        with self.assertRaises(ValueError):
            video.sequence_plan(directory, Fraction(60), parent_audio, True)
        with self.assertRaises(FileNotFoundError):
            video.sequence_plan(directory, Fraction(60), self.directory / "missing.wav")

    def test_existing_output_is_preserved(self):
        files(self.directory, "f_01.bmp", "f_02.bmp")
        plan = video.sequence_plan(self.directory, Fraction(60), no_audio=True)
        output = self.directory / "existing.mp4"
        output.write_bytes(b"preserve")
        with self.assertRaises(FileExistsError):
            video.encode(plan, output, Path("unused-ffmpeg"))
        self.assertEqual(output.read_bytes(), b"preserve")

    def test_encoder_failure_cleans_temporary_files_and_preserves_input(self):
        files(self.directory, "f_01.bmp", "f_02.bmp")
        before = {path.name: path.read_bytes() for path in self.directory.iterdir()}
        plan = video.sequence_plan(self.directory, Fraction(60), no_audio=True)
        with mock.patch.object(video, "run_command", side_effect=RuntimeError("synthetic failure")):
            with self.assertRaises(RuntimeError):
                video.encode(plan, self.directory / "failed.mp4", Path("unused-ffmpeg"))
        self.assertEqual({path.name: path.read_bytes() for path in self.directory.iterdir()}, before)

    def test_progress_requires_completion_and_microseconds(self):
        self.assertEqual(video.parse_progress("frame=12\nout_time_us=400400\nprogress=end\n")["frame"], "12")
        for text in ("frame=12\nprogress=continue", "frame=12\nprogress=end"):
            with self.assertRaises(RuntimeError):
                video.parse_progress(text)


def make_bmp(path, frame, width=65, height=49):
    stride = (width * 3 + 3) & ~3
    pixels = bytearray()
    for y in range(height):
        row = bytearray()
        for x in range(width):
            row.extend(((x * 4 + frame * 11) % 256, (y * 5 + frame * 17) % 256, (frame * 21) % 256))
        row.extend(b"\0" * (stride - width * 3))
        pixels.extend(row)
    header = struct.pack("<2sIHHI", b"BM", 54 + len(pixels), 0, 0, 54)
    dib = struct.pack("<IiiHHIIiiII", 40, width, height, 1, 24, 0, len(pixels), 2835, 2835, 0, 0)
    path.write_bytes(header + dib + pixels)


def integration(ffmpeg, report_directory):
    report_directory.mkdir(parents=True, exist_ok=True)
    # Keep tiny synthetic inputs and outputs so the recorded commands remain
    # independently reproducible. Each run gets new paths; existing evidence stays.
    source_root = Path(tempfile.mkdtemp(prefix="合成 帧_", dir=report_directory))
    frame_directory = source_root / "帧 输入"
    frame_directory.mkdir()
    for frame in range(12):
        make_bmp(frame_directory / f"合成_{frame + 10:06d}.bmp", frame)
    audio = source_root / "sound_output.wav"
    with wave.open(str(audio), "wb") as stream:
        stream.setnchannels(1)
        stream.setsampwidth(2)
        stream.setframerate(48000)
        stream.writeframes(b"\0\0" * 1920)  # 40 ms: must be padded to the 400.4 ms video.
    plan = video.sequence_plan(frame_directory, video.parse_fps("30000/1001"))
    original_frames = {path.name: path.read_bytes() for path in frame_directory.iterdir()}
    output = source_root / "synthetic-12-frames-30000_1001.mp4"
    result = video.encode(plan, output, video.find_ffmpeg(str(ffmpeg)))
    assert result["validation"]["frameCount"] == 12
    assert result["validation"]["audio"]["passed"]
    assert original_frames == {path.name: path.read_bytes() for path in frame_directory.iterdir()}
    assert not list(source_root.glob("*.tmp.*"))
    return {"passed": True, "syntheticOnly": True, "nativeBannerlordFramesTested": False,
            "sourceDimensions": [65, 49], "paddingExpectedDimensions": [66, 50],
            "frameCount": 12, "fps": "30000/1001", "audioSourceDurationSeconds": 0.04,
            "inputDirectory": str(frame_directory), "audio": str(audio),
            "validation": result["validation"], "output": str(output),
            "report": str(output) + ".json"}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--ffmpeg", type=Path)
    parser.add_argument("--report-directory", type=Path, default=Path(__file__).parent / "Evidence")
    arguments = parser.parse_args()
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(PlanTests)
    result = unittest.TextTestRunner(verbosity=2).run(suite)
    report = {"planTestsPassed": result.wasSuccessful(), "planTestCount": result.testsRun,
              "failures": len(result.failures), "errors": len(result.errors)}
    if not result.wasSuccessful():
        return 1
    if arguments.ffmpeg:
        report["integration"] = integration(arguments.ffmpeg, arguments.report_directory)
    arguments.report_directory.mkdir(parents=True, exist_ok=True)
    (arguments.report_directory / "verification.json").write_text(
        json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
