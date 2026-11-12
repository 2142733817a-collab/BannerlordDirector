"""Read-only byte/fingerprint verification; never loads or patches the game DLL."""
import argparse
import hashlib
from pathlib import Path
import re
import struct

parser = argparse.ArgumentParser()
parser.add_argument("native_dll", type=Path)
args = parser.parse_args()
source = (Path(__file__).resolve().parents[2] / "Source/Native/ReplayPatchPolicy.h").read_text(encoding="utf-8")
image = args.native_dll.read_bytes()
assert hashlib.sha256(image).hexdigest() == re.search(r'NativeSha256\[\] = "([0-9a-f]+)"', source)[1], "Unsupported SHA256"
assert len(image) == 26269144
assert image[:2] == b"MZ"
pe = struct.unpack_from("<I", image, 0x3C)[0]
assert image[pe:pe+4] == b"PE\0\0"
machine, sections, timestamp = struct.unpack_from("<HHI", image, pe+4)
optional_size = struct.unpack_from("<H", image, pe+20)[0]
optional = pe+24
assert (machine, timestamp, struct.unpack_from("<H",image,optional)[0], struct.unpack_from("<I",image,optional+56)[0]) == (0x8664,0x6A73251D,0x20B,0x01A57000)
rows = []
for index in range(sections):
    position = optional+optional_size+index*40
    name = image[position:position+8].rstrip(b"\0")
    virtual_size, rva, raw_size, raw = struct.unpack_from("<IIII",image,position+8)
    rows.append((name,rva,raw_size,raw))
def data(rva, length):
    for _, start, size, raw in rows:
        if start <= rva and rva+length <= start+size:
            return image[raw+rva-start:raw+rva-start+length]
    raise AssertionError(f"Unmapped RVA {rva:x}")
def array(name):
    body = re.search(rf'\b{name}\{{\{{([^}}]+)\}}\}}',source)[1]
    return bytes(int(value,16) for value in re.findall(r'0x([0-9A-Fa-f]+)',body))
for rva, name in [(0xEA5380,"AddClipPrologue"),(0xEA554F,"FrameReads"),(0xEA5B42,"SceneRead"),(0xEA0BB1,"SlotCalls")]:
    expected = array(name)
    assert data(rva,len(expected)) == expected, f"Critical bytes differ: {name}"
for rva,name in [(0x60B80E,"RecordingStartStateRead"),(0xEA32D1,"ReplayManagerOwnership"),
                 (0xEA51DC,"RecordingRateWriter"),(0xB23569,"RecordingRateSampler"),
                 (0x60B843,"RecordingStartReset"),(0x616C05,"RecordingAccumulatorReset"),
                 (0x619C50,"WriterPrologue"),(0x619FD9,"WriterResultCtor"),(0xE09FF3,"StringCopyInit"),
                 (0x37185F,"StringRelease"),(0xE098C0,"AllocatorFreePrologue"),(0xBC83E9,"StopFlag"),
                 (0xBC8453,"StopFlush"),(0xBC854D,"StopState"),(0x29DDA6,"ManagerGetter")]:
    expected=array(name)
    assert data(rva,len(expected))==expected, f"Recording ABI bytes differ: {name}"
assert 0x60B846+5+struct.unpack("<i",data(0x60B847,4))[0]==0x616BA0, "Recording start must use audited manager reset"
assert data(0x14A3FB8,4)==struct.pack("<f",1.0), "Sampling interval writer's numerator is float32 one"
assert data(0xDE78E0,16).hex()=="ff488bcee8e70adeff488bcee8efffdd"
assert 0xDE78E4+5+struct.unpack("<i",data(0xDE78E5,4))[0]==0xBC83D0
assert 0xDE78EC+5+struct.unpack("<i",data(0xDE78ED,4))[0]==0xBC78E0
update_site = re.search(r'\bCallSite\s+ReplayUpdateSite\s*\{\s*(0x[0-9A-Fa-f]+)\s*,\s*(0x[0-9A-Fa-f]+)\s*,\s*\{([^}]+)\}\s*\}',source)
assert update_site is not None, "Missing audited periodic ReplayEditor update site"
update_call, update_block = (int(update_site[index],16) for index in (1,2))
update_expected = bytes(int(value,16) for value in re.findall(r'0x([0-9A-Fa-f]+)',update_site[3]))
update_target = int(re.search(r'\bReplayUpdateRva\s*=\s*(0x[0-9A-Fa-f]+)',source)[1],16)
assert (update_call,update_block,update_target)==(0xB0D07,0xB0D00,0xEA3370), "Guard must use the actual crash's periodic editor caller"
assert update_expected.hex()=="85c974080f28cee86426df00488b8f80" and len(update_expected)==16, "Update block or float ABI neighborhood changed"
assert data(update_block,16)==update_expected, "Periodic update neighborhood differs from exact supported DLL"
assert data(update_call,1)==b"\xe8" and update_call+5+struct.unpack("<i",data(update_call+1,4))[0]==update_target
# Preserve both the float dt transfer before the replaced CALL and the next
# application-object load. The guard replaces this caller, never a prologue.
assert data(update_call-3,3)==bytes.fromhex("0f28ce"), "Expected movaps xmm1,xmm6 float argument setup"
assert data(update_call+5,4)==bytes.fromhex("488b8f80"), "Following application instruction must remain intact"
# The exact image still contains the observed incompatible preview seek path.
# These are static proof points, not a claim that the patched game ran safely.
assert data(0xEA3B5A,7)==bytes.fromhex("488d8f580c0000"), "Preview seek must use embedded ReplayEditor+C58 manager"
assert data(0xEA3B61,1)==b"\xe8" and 0xEA3B66+struct.unpack("<i",data(0xEA3B62,4))[0]==0x60BCE0
assert data(0x60BDB4,1)==b"\xe8" and 0x60BDB9+struct.unpack("<i",data(0x60BDB5,4))[0]==0x60ED60
assert data(0x60F596,5)==bytes.fromhex("f30f104304"), "Crash instruction must remain original movss [rbx+4]"
for call, block, expected in [(0xE84B1A,0xE84B10,"0200e980070000498bcee861080200e9"),
                               (0xEA39C7,0xEA39C0,"24fb3e00488bcfe8b4190000488d8fb8")]:
    assert data(block,16).hex() == expected
    assert data(call,1) == b"\xe8"
    assert call+5+struct.unpack("<i",data(call+1,4))[0] == 0xEA5380
assert data(0x1373BD0+(14+34*5)*4,20) == struct.pack("<5I",57,4,299,2,10)
assert data(0x1373BD0+299*4,20) == struct.pack("<5I",43,38,38,38,38)
for rva, expected in [(0x14796E0,b"1on_keyframe_added(float, float, float, float, bool)\0"),
                      (0x1479660,b"2keyframe_added_internal(float, float, float, float, bool)\0")]:
    assert data(rva,len(expected)) == expected
# Exact SHA establishes instruction boundaries from the previously disassembled
# image. This scan detects any additional raw relative CALL/JMP target pattern;
# do not use the pattern alone to infer instruction boundaries in another image.
text_row = next(row for row in rows if row[0] == b".text")
_, text_rva, text_size, text_raw = text_row
code = image[text_raw:text_raw+text_size]
branches = []
for match in re.finditer(b"[\xe8\xe9]",code):
    pos = match.start()
    if pos+5 <= len(code) and text_rva+pos+5+struct.unpack_from("<i",code,pos+1)[0] == 0xEA5380:
        branches.append(text_rva+pos)
assert branches == [0xE84B1A,0xEA39C7], branches
assert struct.pack("<Q",0x180000000+0xEA5380) not in image
print("PASS: full DLL SHA256/PE, critical code and Qt metadata, both AddClip branches, exact finalize-stop and periodic ReplayEditor update sites/float ABI, observed seek-crash proof points, recording/string ABI and sampling writer/sampler/reset proof points, no absolute pointer reference")
