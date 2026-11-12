"""Disk-only exact Editor PE/bridge checks. Never loads or executes game code."""
import argparse
import hashlib
import json
import re
import struct
import sys
from pathlib import Path
import pefile

TOOLS_ROOT = Path(__file__).resolve().parents[2]
EXPECTED_SHA256 = "b87f2439e0869945e6aa4a0ada3d8ee735d6e12276aecfea84dce44379243413"
DEFAULT_NATIVE = Path(r"F:\steam\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_wEditor\TaleWorlds.Native.dll")

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--native", type=Path, default=DEFAULT_NATIVE)
    parser.add_argument("--source", type=Path, default=TOOLS_ROOT / "Source/Native/EditorCameraBridge.inl")
    parser.add_argument("--report", type=Path, default=TOOLS_ROOT / "Reports/EditorCameraBridgeValidation/camera-native-image.json")
    args = parser.parse_args()
    data = args.native.read_bytes()
    source = args.source.read_text(encoding="utf-8-sig")
    pe = pefile.PE(data=data)
    checks = []
    def check(value, name):
        if not value:
            raise AssertionError(name)
        checks.append(name)
    check(hashlib.sha256(data).hexdigest() == EXPECTED_SHA256, "exact Editor Native SHA256")
    check(pe.FILE_HEADER.TimeDateStamp == 0x6A73251D and pe.OPTIONAL_HEADER.SizeOfImage == 0x1A57000,
          "exact Editor Native PE metadata")
    check(pe.FILE_HEADER.Machine == 0x8664 and pe.OPTIONAL_HEADER.ImageBase == 0x180000000,
          "x64 PE and expected preferred image base")
    arrays = {}
    for match in re.finditer(r"constexpr\s+std::array<std::uint8_t,(\d+)>\s+(\w+)\{\{(.*?)\}\};", source, re.S):
        values = bytes(int(value, 16) for value in re.findall(r"0x([0-9A-Fa-f]{2})\b", match[3]))
        check(len(values) == int(match[1]), "explicit array length " + match[2])
        arrays[match[2]] = values
    sites = [(int(rva, 16), name) for rva, name in re.findall(r"CheckBytes\(0x([0-9A-Fa-f]+),(\w+)\)", source)]
    check(len(sites) == 7 and len(arrays) == 7, "all seven camera instruction gates present")
    for rva, name in sites:
        check(pe.get_data(rva, len(arrays[name])) == arrays[name], "disk bytes match production gate " + name)
    def signed32(rva):
        return struct.unpack("<i", pe.get_data(rva, 4))[0]
    def unsigned32(rva):
        return struct.unpack("<I", pe.get_data(rva, 4))[0]
    check(0x6B2788 + 7 + signed32(0x6B278B) == 0x94C310 and unsigned32(0x6B2790) == 14,
          "ICamera.GetFrame id14 registration resolves to 94C310")
    check(0x6B711F + 7 + signed32(0x6B7122) == 0x9C8500 and unsigned32(0x6B7127) == 1160,
          "ISceneView.SetCamera id1160 registration resolves to 9C8500")
    check(0xD0B710 + 7 + signed32(0xD0B713) == 0xCFF2B0 and unsigned32(0xD0B718) == 373,
          "IMBEditor.GetEditorSceneView id373 registration resolves to CFF2B0")
    check(pe.get_data(0xCFF2E4, 1) == b"\xe8" and 0xCFF2E9 + signed32(0xCFF2E5) == 0xCFF9C0,
          "GetEditorSceneView wrapper calls owner accessor CFF9C0")
    check(0xCFF9DE + 7 + signed32(0xCFF9E1) == 0x18EADE8 and pe.get_data(0xCFF9E5, 3) == b"\x48\x8b\x08",
          "current editor view comes from global18EADE8 then holder first pointer")
    check(0x64728B + 7 + signed32(0x64728E) == 0x13D6128,
          "SceneView constructor assigns exact vtable13D6128")
    check(struct.unpack("<Q", pe.get_data(0x13D6128, 8))[0] == pe.OPTIONAL_HEADER.ImageBase + 0x647710,
          "SceneView vtable first entry identifies destructor647710")
    get_frame = pe.get_data(0x94C310, 44)
    offsets = [struct.unpack_from("<I", get_frame, index)[0] for index in (3, 13, 24, 35)]
    check(offsets == [0xD0, 0xE0, 0xF0, 0x100] and get_frame[-1] == 0xC3,
          "GetFrame copies complete 64-byte frame from Camera+D0")
    check(pe.get_data(0x9C85A3, 7) == bytes.fromhex("488d8720080000") and
          pe.get_data(0x9C85AA, 4) == bytes.fromhex("488d4b10") and
          pe.get_data(0x9C85AE, 5) == bytes.fromhex("ba02000000"),
          "SetCamera by-value copy starts View+820 from Camera+10 with two128-byte iterations")
    position = 0x820 + offsets[3] - 0x10
    up = 0x820 + offsets[2] - 0x10
    check(position == 0x910 and up == 0x900, "frame-copy mapping yields position910 and rotation.u900")
    check("CameraPositionOffset=0x910" in source and "CameraUpOffset=0x900" in source and
          "result[index+3]=-first.up[index]" in source, "reader uses proved XYZ fields and managed Direction sign")
    layout = TOOLS_ROOT / "Research/phase8-resource-composer/native-camera/managed-camera-layout-and-getters.txt"
    il = layout.read_text(encoding="utf-8-sig")
    direction = il.split("METHOD TaleWorlds.Library.Vec3 TaleWorlds.Engine.Camera::get_Direction()", 1)[1]
    check("TaleWorlds.Library.Mat3::u" in direction and "Vec3::op_UnaryNegation" in direction,
          "current managed Camera.Direction is negative rotation.u")
    report = {"mode": "disk_only_no_game_execution_no_process_reads_no_ui", "native": str(args.native),
              "native_sha256": EXPECTED_SHA256, "source_sha256": hashlib.sha256(args.source.read_bytes()).hexdigest(),
              "checks_passed": len(checks), "checks": checks,
              "frame_offset": "0x8e0", "position_xyz_offset": hex(position), "forward_xyz_offset": hex(up),
              "forward_sign": -1, "editor_owner_global": "0x18eade8", "actual_editor_camera_verified": False}
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"Camera exact disk checks={len(checks)} PASS; no game/UI execution")

if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print("FAIL:", error, file=sys.stderr)
        sys.exit(1)
