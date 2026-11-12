"""Synthetic, bounded fixtures: structural checks do not prove game playback."""
import importlib.util
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("inspect_cache", ROOT / "Scripts" / "Inspect-ReplayCache.py")
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)


def packed(kind, *values):
    return struct.pack("<" + kind, *values)


def literal_block(data):
    size = len(data)
    result = bytearray([min(size, 15) << 4])
    if size >= 15:
        extra = size - 15
        while extra >= 255:
            result.append(255)
            extra -= 255
        result.append(extra)
    return bytes(result) + data


def empty_chunk():
    return packed("6i", 0, 0, 0, 0, 0, 0)


def update_chunk(raw=b"a" * 80, offset=0, encoded=None):
    encoded = literal_block(raw) if encoded is None else encoded
    return (packed("7i", 0, 0, 0, 0, 1, 1, 0) + packed("3Q", offset, len(raw), len(encoded))
            + encoded + packed("i", 0))


def header(chunks, times=(0.0, 1.0 / 60.0), edf=(), gbf=(), sdb=(), apd=(), blobs=None, ends=None):
    if ends is None:
        ends = []
        position = 0
        for chunk in chunks:
            position += len(chunk)
            ends.append(position)
    data = b"ReplayVersion\x01" + packed("Q", len(chunks))
    data += packed(str(len(ends)) + "Q", *ends) + packed(str(len(times)) + "f", *times)
    for ids in (edf, gbf):
        data += packed("i", len(ids)) + packed(str(len(ids)) + "i", *ids)
    data += packed("i", len(sdb))
    for index, kind in enumerate("iiiQ"):
        data += packed(str(len(sdb)) + kind, *(record[index] for record in sdb))
    data += packed("i", len(apd))
    for index in range(2):
        data += packed(str(len(apd)) + "i", *(record[index] for record in apd))
    data += packed("i", 0)  # DDS table
    blobs = [packed("Q", 0)] * 3 if blobs is None else blobs
    for blob in blobs:
        data += packed("Q", len(blob)) + blob
    return data


class CacheFixtureTests(unittest.TestCase):
    def setUp(self):
        build = ROOT / "Build" / "CacheInspectionTests"
        build.mkdir(parents=True, exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(dir=build)
        self.cache = Path(self.temporary.name)
        self.addCleanup(self.temporary.cleanup)

    def write(self, chunks=None, **options):
        chunks = [empty_chunk(), empty_chunk()] if chunks is None else chunks
        (self.cache / "header_data.bin").write_bytes(header(chunks, **options))
        (self.cache / "ipo_data.bin").write_bytes(b"".join(chunks))
        (self.cache / "skinned_decal_buffers.sdb").write_bytes(b"")
        (self.cache / "agent_positions_data.apd").write_bytes(b"")

    def inspect(self, expected):
        result = audit.inspect_cache(self.cache)
        self.assertEqual(result["ok"], expected, result["errors"])
        self.assertFalse(result["engine_load_verified"])
        self.assertFalse(result["video_export_verified"])
        return result

    def test_valid_zero_apd_sdb_and_physical_chunk_boundaries(self):
        self.write()
        result = self.inspect(True)
        self.assertEqual(result["ipo"]["physical_chunks"], 2)
        self.assertEqual(result["ipo"]["last_end"], 48)
        self.assertTrue(result["sidecars"]["apd"]["empty_is_legal"])
        self.assertTrue(result["sidecars"]["sdb"]["empty_is_legal"])
        self.assertIsNone(result["timing"]["measured_cache_fps"])

    def test_bounded_lz4_decode_and_object_offsets(self):
        self.write([update_chunk(), update_chunk()])
        result = self.inspect(True)
        self.assertEqual(result["ipo"]["totals"]["decoded_bytes"], 160)
        self.assertEqual(result["ipo"]["totals"]["updated_objects"], 2)

    def test_lz4_overlapping_match(self):
        self.assertEqual(audit.decode_lz4_block(b"\x1ba\x01\x00\x50abcde", 21), b"a" * 16 + b"abcde")

    def test_lz4_zero_match_offset_rejected(self):
        with self.assertRaisesRegex(audit.InvalidCache, "match offset"):
            audit.decode_lz4_block(b"\x10a\x00\x00\x50abcde", 10)

    def test_lz4_declared_size_and_limit_rejected(self):
        for expected in (79, 81, audit.MAX_DECODED_BLOCK + 1):
            with self.subTest(expected=expected), self.assertRaises(audit.InvalidCache):
                audit.decode_lz4_block(literal_block(b"a" * 80), expected)

    def test_object_offset_outside_decoded_buffer(self):
        self.write([update_chunk(offset=80), empty_chunk()])
        self.assertIn("offset outside", self.inspect(False)["errors"][0])

    def test_first_object_offset_zero_and_nonempty_group_required(self):
        self.write([update_chunk(offset=1), empty_chunk()])
        self.assertIn("not zero", self.inspect(False)["errors"][0])
        malformed = packed("6i", 0, 0, 0, 0, 1, 0) + packed("2Q", 1, 2) + b"\x10a" + packed("i", 0)
        self.write([malformed, empty_chunk()])
        self.assertIn("empty compressed update group", self.inspect(False)["errors"][0])

    def assert_cross_file_mutation_rejected(self, name):
        self.write()
        real_inspect_ipo = audit.inspect_ipo
        real_stamp = audit.file_stamp
        parsing_finished = False

        def mutate_after_parsing(data, ends):
            nonlocal parsing_finished
            result = real_inspect_ipo(data, ends)
            parsing_finished = True
            return result

        def changed_stamp(path):
            size, mtime = real_stamp(path)
            # Model a writer changing mtime after the bytes were read, without
            # racing Windows scanner handles or altering unrelated fixture data.
            return (size, mtime + 1) if parsing_finished and path.name == name else (size, mtime)

        with patch.object(audit, "inspect_ipo", side_effect=mutate_after_parsing), patch.object(audit, "file_stamp", side_effect=changed_stamp):
            result = self.inspect(False)
        self.assertIn("source changed across inspection", result["errors"][0])
        self.assertFalse(result["source_stability"]["header_and_ipo_unchanged_across_inspection"])

    def test_header_mutation_after_read_is_rejected(self):
        self.assert_cross_file_mutation_rejected("header_data.bin")

    def test_ipo_mutation_after_read_is_rejected(self):
        self.assert_cross_file_mutation_rejected("ipo_data.bin")

    def test_missing_and_wrong_capacity_edf(self):
        self.write(edf=(7,))
        self.inspect(False)
        (self.cache / "7.edf").write_bytes(packed("Q", 8) + b"abc")
        self.assertIn("capacity prefix", self.inspect(False)["errors"][0])

    def test_edf_and_gbf_namespaces_and_nonzero_padding(self):
        self.write(edf=(7,), gbf=(7,))
        for extension in ("edf", "gbf"):
            (self.cache / ("7." + extension)).write_bytes(packed("Q", 8) + b"X" * 8)
        result = self.inspect(True)
        self.assertEqual(result["resources"]["edf"]["mapped_count"], 1)
        self.assertEqual(result["resources"]["gbf"]["mapped_count"], 1)

    def test_duplicate_resource_id_rejected(self):
        self.write(edf=(7, 7))
        self.assertIn("duplicate", self.inspect(False)["errors"][0])

    def test_header_truncation_and_unexplained_suffix(self):
        self.write()
        path = self.cache / "header_data.bin"
        original = path.read_bytes()
        for malformed in (original[:-1], original + b"x"):
            path.write_bytes(malformed)
            self.inspect(False)

    def test_offset_order_and_eof(self):
        for ends in ((24, 24), (24, 49), (25, 48)):
            with self.subTest(ends=ends):
                self.write(ends=ends)
                self.inspect(False)

    def test_chunk_trailing_byte_rejected(self):
        self.write([empty_chunk() + b"x", empty_chunk()])
        self.assertIn("unexplained", self.inspect(False)["errors"][0])

    def test_negative_table_count_rejected(self):
        self.write()
        path = self.cache / "header_data.bin"
        data = bytearray(path.read_bytes())
        struct.pack_into("<i", data, 22 + 2 * 12, -1)
        path.write_bytes(data)
        self.assertIn("invalid count", self.inspect(False)["errors"][0])

    def test_script_blob_bounds_rejected(self):
        bad = packed("4i", 0, 0, 1, 4) + b"ABCD" + packed("2i", 0, 0)
        self.write([bad, empty_chunk()])
        self.assertIn("script event count", self.inspect(False)["errors"][0])

    def test_valid_script_strings_not_emitted(self):
        secret = b"not-in-report"
        blob = packed("i4fi", 3, 0, 1, 2, 3, len(secret)) + secret + packed("i", 1)
        blob += packed("i", len(secret)) + secret + packed("2i", 9, 10)
        chunk = packed("4i", 0, 0, 1, len(blob)) + blob + packed("2i", 0, 0)
        self.write([chunk, empty_chunk()])
        result = self.inspect(True)
        self.assertEqual(result["ipo"]["totals"]["script_events"], 1)
        self.assertNotIn(secret.decode(), str(result))

    def test_sdb_rounding_and_capacity_padding(self):
        self.write(sdb=((0, 1, 1, 0x20000),))
        (self.cache / "skinned_decal_buffers.sdb").write_bytes(b"\0" * (0x20000 + 16))
        self.assertEqual(self.inspect(True)["sidecars"]["sdb"]["unused_capacity_bytes"], 16)
        self.write(sdb=((0, 4097, 1, 0x20000),))
        self.assertIn("ceil", self.inspect(False)["errors"][0])

    def test_sdb_byte_count_and_frame_id_checked(self):
        for record in ((0, 1, 1, 1), (2, 0, 0, 0)):
            self.write(sdb=(record,))
            self.inspect(False)

    def test_empty_sdb_rejects_unexplained_file_bytes(self):
        self.write(sdb=((0, 0, 0, 0), (1, 0, 0, 0)))
        (self.cache / "skinned_decal_buffers.sdb").write_bytes(b"x")
        self.inspect(False)

    def test_apd_exact_vec4_size(self):
        self.write(apd=((1, 2),))
        self.inspect(False)
        (self.cache / "agent_positions_data.apd").write_bytes(b"\0" * 32)
        self.assertEqual(self.inspect(True)["sidecars"]["apd"]["vec4_records"], 2)

    def test_metadata_capacity_padding_and_record_bounds(self):
        blob = packed("Qqi", 1, 2, 1) + packed("i", 3) + b"abc" + b"\0" * 64
        self.write(blobs=[blob + b"unused", packed("Q", 0), packed("Q", 0)])
        self.assertEqual(self.inspect(True)["metadata_blobs"][0]["unused_capacity_bytes"], 6)
        self.write(blobs=[blob[:-1], packed("Q", 0), packed("Q", 0)])
        self.inspect(False)

    def test_repeated_and_backward_scene_times_reported_not_inferred_fps(self):
        for times, key in (((1.0, 1.0), "zero_delta_count"), ((2.0, 1.0), "negative_delta_count")):
            self.write(times=times)
            result = self.inspect(True)
            self.assertEqual(result["timing"][key], 1)
            self.assertTrue(result["warnings"])
            self.assertFalse(result["timing"]["uniform_source_fps_verified"])

    def test_nonfinite_scene_time_rejected(self):
        self.write(times=(0.0, float("nan")))
        self.assertIn("nonfinite", self.inspect(False)["errors"][0])


if __name__ == "__main__":
    unittest.main()
