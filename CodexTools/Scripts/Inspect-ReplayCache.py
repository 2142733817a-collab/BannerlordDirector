"""Read-only structural inspection of native 1.4.8 ReplayVersion-1 caches.

Does not load the game, execute a DLL, edit a cache, or claim engine/video success.
Layout evidence: Research/phase5-offline-export/cache-integrity/findings.txt.
Only mapped EDF/GBF prefixes are read, not their potentially huge padded bodies.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
import math
from pathlib import Path
import statistics
import struct

MAX_METADATA_BYTES = 128 * 1024 * 1024
MAX_IPO_BYTES = 512 * 1024 * 1024
MAX_DECODED_BLOCK = 64 * 1024 * 1024


class InvalidCache(ValueError):
    pass


def require(condition, message):
    if not condition:
        raise InvalidCache(message)


class Reader:
    def __init__(self, data, name):
        self.data = data
        self.name = name
        self.pos = 0

    @property
    def remaining(self):
        return len(self.data) - self.pos

    def take(self, size):
        require(0 <= size <= self.remaining, f"{self.name}: truncated field at byte {self.pos}, need {size}")
        start = self.pos
        self.pos += size
        return self.data[start:self.pos]

    def value(self, kind):
        return struct.unpack("<" + kind, self.take(struct.calcsize("<" + kind)))[0]

    def count(self, width=1):
        value = self.value("i")
        require(0 <= value <= self.remaining // width, f"{self.name}: invalid count {value} at byte {self.pos-4}")
        return value

    def array(self, kind, count):
        width = struct.calcsize("<" + kind)
        return list(struct.unpack("<" + str(count) + kind, self.take(width * count)))

    def string_bytes(self):
        # Strings are bounds checked but never emitted in the report.
        return self.take(self.count())


def bounded_file(path, limit):
    before = path.stat()
    require(before.st_size <= limit, f"{path.name}: size exceeds offline inspection limit {limit}")
    with path.open("rb") as source:
        data = source.read(limit + 1)
    after = path.stat()
    require(len(data) == before.st_size and (before.st_size, before.st_mtime_ns) ==
            (after.st_size, after.st_mtime_ns), f"{path.name}: source changed during inspection")
    return data


def file_stamp(path):
    value = path.stat()
    return value.st_size, value.st_mtime_ns


def decode_lz4_block(data, expected):
    """Bounded raw LZ4 block decoder; native compression is rglCompression_lz4hc.

    This checks token/literal/match bounds and exact decoded length, not a checksum.
    It never treats raw native payloads as executable data.
    """
    require(0 < expected <= MAX_DECODED_BLOCK, "LZ4: invalid/over-limit decoded length")
    source = Reader(data, "LZ4")
    output = bytearray()

    def length(initial):
        result = initial
        if initial == 15:
            while True:
                extra = source.value("B")
                result += extra
                require(result <= expected, "LZ4: length exceeds declared output")
                if extra != 255:
                    break
        return result

    while source.remaining:
        token = source.value("B")
        literals = length(token >> 4)
        require(len(output) + literals <= expected, "LZ4: literal output overflow")
        output.extend(source.take(literals))
        if not source.remaining:
            break
        offset = source.value("H")
        require(0 < offset <= len(output), "LZ4: invalid match offset")
        match = length(token & 15) + 4
        require(len(output) + match <= expected, "LZ4: match output overflow")
        pattern = output[-offset:]
        output.extend((pattern * ((match + offset - 1) // offset))[:match])
    require(len(output) == expected, "LZ4: decoded length does not match header")
    return bytes(output)


def compressed_block(reader):
    raw_size, encoded_size = reader.value("Q"), reader.value("Q")
    require(0 < encoded_size <= reader.remaining, f"{reader.name}: invalid compressed size")
    decode_lz4_block(reader.take(encoded_size), raw_size)
    return raw_size, encoded_size


def unique_ids(values, name):
    require(all(0 <= value <= 0x7FFFFFFF for value in values), f"{name}: invalid negative/reserved resource id")
    require(len(set(values)) == len(values), f"{name}: duplicate resource id")


def parse_script_blob(data, count):
    reader = Reader(data, "IPO script events")
    require(count <= len(data) // 28, "IPO: script event count exceeds minimum record capacity")
    for _ in range(count):
        reader.take(4 + 16)  # event id + float4
        reader.string_bytes()
        arguments = reader.count(12)
        for _ in range(arguments):
            reader.string_bytes()
            reader.take(8)
    require(reader.remaining == 0, "IPO: script blob has unexplained trailing bytes")


def inspect_ipo(data, ends):
    start = 0
    totals = Counter()
    sizes = []
    for index, end in enumerate(ends):
        reader = Reader(memoryview(data)[start:end], f"IPO physical chunk {index}")
        for name in ("id_list_0", "id_list_1"):
            count = reader.count(4)
            reader.take(count * 4)
            totals[name] += count
        event_count = reader.count()
        blob_size = reader.count()
        parse_script_blob(reader.take(blob_size), event_count)
        totals["script_events"] += event_count
        groups = reader.count(20)
        for _ in range(groups):
            members = reader.count(12)
            require(members > 0, f"{reader.name}: empty compressed update group")
            ids = reader.array("i", members)
            unique_ids(ids, reader.name + " update-object ids")
            offsets = reader.array("Q", members)
            raw_size, encoded_size = compressed_block(reader)
            require(all(offset < raw_size for offset in offsets), f"{reader.name}: decoded-object offset outside block")
            require(offsets[0] == 0, f"{reader.name}: first decoded-object offset is not zero")
            require(all(a < b for a, b in zip(offsets, offsets[1:])), f"{reader.name}: decoded-object offsets are not increasing")
            totals["compressed_groups"] += 1
            totals["updated_objects"] += members
            totals["decoded_bytes"] += raw_size
            totals["compressed_bytes"] += encoded_size
        auxiliary = reader.count(4)
        if auxiliary:
            ids = reader.array("i", auxiliary)
            unique_ids(ids, reader.name + " auxiliary-object ids")
            raw_size, encoded_size = compressed_block(reader)
            totals["auxiliary_objects"] += auxiliary
            totals["decoded_bytes"] += raw_size
            totals["compressed_bytes"] += encoded_size
        require(reader.remaining == 0, f"{reader.name}: frame boundary leaves {reader.remaining} unexplained bytes")
        sizes.append(end - start)
        start = end
    return {"physical_chunks": len(ends), "all_chunk_boundaries_consumed": True,
            "all_compressed_blocks_decoded": True, "chunk_bytes_min": min(sizes),
            "chunk_bytes_max": max(sizes), "totals": dict(totals),
            "index_note": "Writer stores END positions. Reader uses offset[i] as its seek position; physical chunk numbering is not asserted to equal engine logical frame numbering."}


def metadata_blob(reader, index):
    start = reader.pos
    capacity = reader.value("Q")
    blob = Reader(reader.take(capacity), f"header metadata blob {index}")
    entries = blob.value("Q")
    require(entries <= blob.remaining // 12, f"{blob.name}: invalid map count")
    records = 0
    for _ in range(entries):
        blob.value("q")  # map key; semantics intentionally not guessed
        count = blob.count(4 + (32 if index == 2 else 64))
        for _ in range(count):
            blob.string_bytes()
            blob.take(32 if index == 2 else 64)
        records += count
    return {"offset": start, "capacity_bytes": capacity, "map_entries": entries,
            "records": records, "logical_bytes": blob.pos, "unused_capacity_bytes": blob.remaining}


def inspect_mapped_files(cache, ids, extension):
    total = 0
    capacities = Counter()
    for identity in ids:
        path = cache / f"{identity}.{extension}"
        size = path.stat().st_size
        with path.open("rb") as source:
            prefix = source.read(128 if extension == "dds" else 8)
        if extension in ("edf", "gbf"):
            require(len(prefix) == 8, f"{path.name}: truncated capacity prefix")
            capacity = struct.unpack("<Q", prefix)[0]
            require(capacity >= 4 and capacity + 8 == size,
                    f"{path.name}: capacity prefix does not match exact serialized file size")
            capacities[capacity] += 1
        else:
            require(len(prefix) == 128 and prefix[:4] == b"DDS " and struct.unpack_from("<I", prefix, 4)[0] == 124,
                    f"{path.name}: invalid/truncated DDS header")
        total += size
    return {"mapped_count": len(ids), "all_mapped_files_present": True, "file_bytes": total,
            "capacity_histogram": dict(sorted(capacities.items())), "payload_semantics_verified": False}


def timing_stats(times):
    deltas = [b - a for a, b in zip(times, times[1:])]
    require(all(math.isfinite(value) for value in times), "header: nonfinite scene time")
    span = times[-1] - times[0]
    positive = [value for value in deltas if value > 0]
    histogram = Counter(round(value, 6) for value in deltas)
    return {"source": "header frame_to_time_map float32 scene times; not configured FPS or wall time",
            "first_scene_time": times[0], "last_scene_time": times[-1], "scene_time_span": span,
            "delta_min": min(deltas), "delta_max": max(deltas), "delta_mean": statistics.mean(deltas),
            "delta_median": statistics.median(deltas), "positive_delta_count": len(positive),
            "zero_delta_count": sum(value == 0 for value in deltas),
            "negative_delta_count": sum(value < 0 for value in deltas),
            "positive_delta_mean": statistics.mean(positive) if positive else None,
            "scene_time_sample_density": (len(times) - 1) / span if span > 0 else None,
            "most_common_deltas_rounded_6dp": [{"delta": value, "count": count} for value, count in histogram.most_common(12)],
            "measured_cache_fps": None, "uniform_source_fps_verified": False}


def inspect_cache(cache):
    cache = Path(cache)
    report = {"schema_version": 1, "cache_path": str(cache.resolve()), "ok": False,
              "scope": "native 1.4.8 ReplayVersion-1 structural integrity; read-only",
              "errors": [], "warnings": [], "engine_load_verified": False, "video_export_verified": False,
              "limitations": ["EDF/GBF inner geometry/bone payloads and DDS pixels are not decoded.",
                              "IPO object payload semantics and their engine-resource references are not verified.",
                              "LZ4 blocks have no independent checksum; decoding and length checks do not authenticate content.",
                              "Header/IPO size and mtime are checked across the run; other mapped files are not locked and no atomic filesystem snapshot is acquired. Inspect completed caches only.",
                              "Offline structural success does not prove Replay Editor load, visual content, or video rendering."]}
    try:
        source_paths = [cache / name for name in ("header_data.bin", "ipo_data.bin")]
        source_stamps = [file_stamp(path) for path in source_paths]
        report["source_stability"] = {"header_and_ipo_unchanged_across_inspection": False,
                                      "method": "file size and mtime_ns before reading either file and after all structural/resource checks; no filesystem lock"}
        header = bounded_file(cache / "header_data.bin", MAX_METADATA_BYTES)
        ipo = bounded_file(cache / "ipo_data.bin", MAX_IPO_BYTES)
        reader = Reader(header, "header")
        require(reader.take(13) == b"ReplayVersion", "header: unsupported magic")
        require(reader.value("B") == 1, "header: unsupported cache version")
        frames = reader.value("Q")
        require(2 <= frames <= 0x7FFFFFFF and frames <= reader.remaining // 12,
                "header: frame count invalid or frame tables truncated")
        ends = reader.array("Q", frames)
        require(ends[0] > 0 and all(a < b for a, b in zip(ends, ends[1:])), "header: IPO end positions are not strictly increasing")
        require(ends[-1] == len(ipo), "header: final IPO end position must equal IPO file size")
        times = reader.array("f", frames)
        report["frame_count"] = frames
        report["timing"] = timing_stats(times)
        if report["timing"]["negative_delta_count"]:
            report["warnings"].append("Scene time moves backward; offline timing cannot be treated as a uniform movie timebase.")
        if report["timing"]["zero_delta_count"]:
            report["warnings"].append("Repeated scene times exist; configured sampling FPS does not establish distinct uniform scene-time samples.")
        tables = {}
        for name, widths in (("edit_data", "i"), ("global_bone_frames", "i"),
                             ("skinned_decal_buffers", "iiiQ"), ("agent_positions", "ii"), ("textures", "i")):
            start = reader.pos
            count = reader.count(sum(struct.calcsize("<" + kind) for kind in widths))
            arrays = [reader.array(kind, count) for kind in widths]
            unique_ids(arrays[0], name)
            tables[name] = {"offset": start, "end": reader.pos, "count": count, "arrays": arrays}
        report["metadata_blobs"] = [metadata_blob(reader, index) for index in range(3)]
        require(reader.remaining == 0, "header: unexplained trailing bytes after all eight resource sections")
        report["header"] = {"bytes": len(header), "sha256": hashlib.sha256(header).hexdigest(),
                            "fully_consumed": True, "resource_sections":
                            {name: {key: value for key, value in table.items() if key != "arrays"} for name, table in tables.items()}}
        report["ipo"] = inspect_ipo(ipo, ends)
        report["ipo"].update({"bytes": len(ipo), "sha256": hashlib.sha256(ipo).hexdigest(),
                              "first_end": ends[0], "last_end": ends[-1]})
        report["resources"] = {extension: inspect_mapped_files(cache, tables[name]["arrays"][0], extension)
                               for name, extension in (("edit_data", "edf"), ("global_bone_frames", "gbf"), ("textures", "dds"))}
        ids, elements, blocks, byte_counts = tables["skinned_decal_buffers"]["arrays"]
        require(all(identity < frames for identity in ids), "SDB: frame id outside recorded range")
        require(all(value >= 0 for value in elements + blocks), "SDB: negative element/block count")
        require(all(block == (count + 4095) // 4096 for count, block in zip(elements, blocks)), "SDB: block count is not ceil(elements/4096)")
        require(all(size == block * 0x20000 for size, block in zip(byte_counts, blocks)), "SDB: segment byte count does not match block count")
        sdb_size = (cache / "skinned_decal_buffers.sdb").stat().st_size
        logical_sdb = sum(byte_counts)
        require(sdb_size >= logical_sdb and (logical_sdb != 0 or sdb_size == 0), "SDB: file truncated or unexpected bytes for an empty writer buffer")
        apd_counts = tables["agent_positions"]["arrays"][1]
        require(all(count >= 0 for count in apd_counts), "APD: negative Vec4 count")
        logical_apd = sum(apd_counts) * 16
        apd_size = (cache / "agent_positions_data.apd").stat().st_size
        require(apd_size == logical_apd, "APD: file size does not match sequential Vec4 records")
        report["sidecars"] = {"sdb": {"bytes": sdb_size, "segments": len(ids), "logical_bytes": logical_sdb,
                                           "unused_capacity_bytes": sdb_size - logical_sdb, "empty_is_legal": logical_sdb == 0},
                                "apd": {"bytes": apd_size, "entries": len(apd_counts), "vec4_records": sum(apd_counts),
                                        "empty_is_legal": logical_apd == 0}}
        for path, before in zip(source_paths, source_stamps):
            require(file_stamp(path) == before, f"{path.name}: source changed across inspection; no consistent header/IPO snapshot")
        report["source_stability"]["header_and_ipo_unchanged_across_inspection"] = True
        report["ok"] = True
    except (InvalidCache, OSError, struct.error, OverflowError) as error:
        report["errors"].append(str(error))
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cache", type=Path)
    parser.add_argument("--output", type=Path, help="Explicit JSON report path; the cache is never modified")
    args = parser.parse_args()
    report = inspect_cache(args.cache)
    payload = json.dumps(report, ensure_ascii=False, indent=2, allow_nan=False) + "\n"
    if args.output:
        require(args.output.resolve().parent != args.cache.resolve() and args.cache.resolve() not in args.output.resolve().parents,
                "Report output must be outside the read-only cache folder")
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(payload, encoding="utf-8")
    print(payload, end="")
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
