"""Bounded, read-only disk dump inspection. No live process or heap export."""
import argparse
import bisect
import json
import mmap
import struct
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("dump", type=Path)
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
with args.dump.open("rb") as src, mmap.mmap(src.fileno(), 0, access=mmap.ACCESS_READ) as data:
    def unpack(fmt, offset):
        size = struct.calcsize(fmt)
        if offset < 0 or offset + size > len(data):
            raise ValueError("Dump range out of bounds")
        return struct.unpack_from(fmt, data, offset)

    def u32(p): return unpack("<I", p)[0]
    def u64(p): return unpack("<Q", p)[0]
    if data[:4] != b"MDMP": raise ValueError("Not a minidump")
    count, directory = u32(8), u32(12)
    if count > 1000: raise ValueError("Stream count exceeds bound")
    streams = {}
    for i in range(count):
        kind, size, rva = unpack("<III", directory + i * 12)
        if rva + size > len(data): raise ValueError("Stream exceeds dump size")
        streams[kind] = (rva, size)
    p, size = streams[4]
    count = u32(p)
    if count > 10000 or size != 4 + 108 * count: raise ValueError("Module stream mismatch")
    modules = []
    for i in range(count):
        q = p + 4 + i * 108
        n = u32(q + 20)
        length = u32(n)
        if length > 32768 or n + 4 + length > len(data): raise ValueError("Module name range")
        name = Path(data[n + 4:n + 4 + length].decode("utf-16le")).name
        modules.append(dict(name=name, base=u64(q), size=u32(q + 8), timestamp=u32(q + 16)))
    modules.sort(key=lambda m: m["base"])
    bases = [m["base"] for m in modules]

    def owner(addr):
        i = bisect.bisect_right(bases, addr) - 1
        if i < 0 or addr >= modules[i]["base"] + modules[i]["size"]: return None
        return dict(module=modules[i]["name"], rva=hex(addr - modules[i]["base"]))

    ranges = []
    if 5 in streams:
        p, size = streams[5]
        count = u32(p)
        if count > 1000000 or size != 4 + 16 * count: raise ValueError("Memory stream mismatch")
        ranges.extend(unpack("<QII", p + 4 + i * 16) for i in range(count))
    if 9 in streams:
        p, size = streams[9]
        count, file_offset = unpack("<QQ", p)
        if count > 1000000 or size != 16 + 16 * count: raise ValueError("Memory64 mismatch")
        for i in range(count):
            addr, length = unpack("<QQ", p + 16 + i * 16)
            ranges.append((addr, length, file_offset))
            file_offset += length
    ranges.sort()
    starts = [r[0] for r in ranges]

    def read(addr, length):
        i = bisect.bisect_right(starts, addr) - 1
        if i < 0: return None
        start, extent, file_offset = ranges[i]
        offset = file_offset + addr - start
        if addr + length > start + extent or offset + length > len(data): return None
        return bytes(data[offset:offset + length])

    p, size = streams[6]
    if size != 168: raise ValueError("Exception stream mismatch")
    thread_id, code, address = u32(p), u32(p + 8), u64(p + 24)
    num = u32(p + 32)
    if num > 15: raise ValueError("Exception information count")
    params = [u64(p + 40 + i * 8) for i in range(num)]
    context_size, context_rva = unpack("<II", p + 160)
    if context_size < 256 or u32(context_rva + 48) & 0x100003 != 0x100003:
        raise ValueError("Missing AMD64 integer/control context")
    names = "rax rcx rdx rbx rsp rbp rsi rdi r8 r9 r10 r11 r12 r13 r14 r15 rip".split()
    registers = {name: u64(context_rva + 120 + i * 8) for i, name in enumerate(names)}
    raw = read(address, 16)
    candidates = []
    stack_fields = {}
    for offset in (0x30, 0x50, 0x58, 0x70, 0x78, 0x658):
        value = read(registers["rsp"] + offset, 8)
        stack_fields[hex(offset)] = hex(struct.unpack("<Q", value)[0]) if value else None
    # These are module-address candidates, not a proven unwind/call stack.
    for offset in range(0, 4096, 8):
        value = read(registers["rsp"] + offset, 8)
        if value is None: break
        pointer = struct.unpack("<Q", value)[0]
        target = owner(pointer)
        if target is not None:
            candidates.append(dict(stack_offset=hex(offset), address=hex(pointer), **target))
    relevant = [dict(name=m["name"], base=hex(m["base"]), size=hex(m["size"]), timestamp=hex(m["timestamp"]))
                for m in modules if any(x in m["name"].lower() for x in ("taleworlds.native", "qt5", "animationrender", "clr.dll", "editorchinese"))]
    result = dict(dump=args.dump.name, dump_size=len(data), read_only=True, live_process_read=False,
                  exception=dict(thread_id=thread_id, code=hex(code), address=hex(address), owner=owner(address),
                                 parameters=[hex(x) for x in params], access_kind={0:"read",1:"write",8:"execute"}.get(params[0]) if params else None,
                                 fault_address=hex(params[1]) if len(params) > 1 else None,
                                 instruction_bytes=raw.hex() if raw else None),
                  registers={k:hex(v) for k,v in registers.items()}, relevant_modules=relevant,
                  stack_fields_note="Named offsets for the independently decoded crash function frame; not a generic stack unwind", stack_fields=stack_fields,
                  stack_candidates_note="Bounded module-address scan only; not a proven call stack", stack_candidates=candidates)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(result, ensure_ascii=False, indent=2))
