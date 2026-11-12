"""Read-only disk/PE checks. Never loads Native.dll or Qt or observes windows."""
import argparse
import hashlib
import json
import pathlib
import re
import struct
import pefile

ROOT = pathlib.Path(__file__).resolve().parents[2]
DEFAULT_NATIVE = pathlib.Path(r"F:\steam\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_wEditor\TaleWorlds.Native.dll")
SHA = "b87f2439e0869945e6aa4a0ada3d8ee735d6e12276aecfea84dce44379243413"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--native", type=pathlib.Path, default=DEFAULT_NATIVE)
    parser.add_argument("--menu", type=pathlib.Path)
    args = parser.parse_args()
    data = args.native.read_bytes()
    pe = pefile.PE(data=data)
    checks = []

    def check(value, name):
        assert value, name
        checks.append(name)

    check(hashlib.sha256(data).hexdigest() == SHA, "Native complete SHA256")
    check(len(data) == 26269144, "Native file size")
    check(pe.FILE_HEADER.TimeDateStamp == 0x6A73251D, "Native PE timestamp")
    check(pe.OPTIONAL_HEADER.SizeOfImage == 0x01A57000, "Native PE image size")
    source = (ROOT / "Source/Native/RenderMenuBridge.cpp").read_text(encoding="utf-8")
    for name, rva in [("constructorBytes", 0x50A072), ("helpBytes", 0x509AC4),
                      ("derivedConstructorBytes", 0x4A8287),
                      ("applicationGlobalBytes", 0xB0476),
                      ("ownerAssignmentBytes", 0xB06AA), ("metaObjectBytes", 0x8F8F00)]:
        match = re.search(r"\b" + name + r"\{([^}]+)\}", source)
        assert match, name
        expected = bytes(int(x, 16) for x in re.findall(r"0x([0-9A-Fa-f]+)", match[1]))
        check(pe.get_data(rva, len(expected)) == expected, name + " aligned original instructions")
    check(pe.get_data(0x13C5A78, 18) == "menuHelp\0".encode("utf-16le"), "Help invariant objectName")
    check(pe.get_data(0x13C5B18, 16) == "menuBar\0".encode("utf-16le"), "menubar invariant objectName")
    image_base = pe.OPTIONAL_HEADER.ImageBase
    header = (ROOT / "Source/Native/RenderMenuBridge.h").read_text(encoding="utf-8")
    check(re.search(r"MainWindowVtableRva\s*=\s*0x13B9AA0", header),
          "shared policy identifies live derived EditWindow vtable")
    vtable = 0x13B9AA0
    col = struct.unpack("<Q", pe.get_data(vtable - 8, 8))[0] - image_base
    col_fields = struct.unpack("<6I", pe.get_data(col, 24))
    check(col_fields[0] == 1 and col_fields[1] == 0 and col_fields[5] == col,
          "EditWindow primary RTTI CompleteObjectLocator")
    check(pe.get_data(col_fields[3] + 16, 18).startswith(b".?AVEditWindow@@\0"),
          "EditWindow exact derived RTTI type")
    check(struct.unpack("<Q", pe.get_data(vtable, 8))[0] == image_base + 0x8F8F00,
          "EditWindow inherits QEditWindow metaObject entry")
    meta_object = 0x182EE20
    pointers = struct.unpack("<6Q", pe.get_data(meta_object, 48))
    string_rva = pointers[1] - image_base
    metadata_rva = pointers[2] - image_base
    string_size = struct.unpack("<i", pe.get_data(string_rva + 4, 4))[0]
    string_offset = struct.unpack("<q", pe.get_data(string_rva + 16, 8))[0]
    check(struct.unpack("<2I", pe.get_data(metadata_rva, 8)) == (7, 0),
          "QEditWindow QMetaObject revision/classname index")
    check(pe.get_data(string_rva + string_offset, string_size + 1) == b"QEditWindow\0",
          "inherited Qt metaObject actual className QEditWindow")
    check(0xB0476 + 7 + struct.unpack("<i", pe.get_data(0xB0479, 4))[0] == 0x18DEFD8,
          "native application ownership global exact RIP target")
    check(0xB06AA + 5 + struct.unpack("<i", pe.get_data(0xB06AB, 4))[0] == 0x4A8220,
          "native owner is result of derived EditWindow constructor")
    if args.menu:
        menu = pefile.PE(str(args.menu))
        names = {symbol.name.decode() for symbol in menu.DIRECTORY_ENTRY_EXPORT.symbols if symbol.name}
        check(names == {"BAR_MenuInitialize", "BAR_MenuGetStatus", "BAR_MenuShutdown",
                        "BAR_PanelConfigure", "BAR_PanelShow", "BAR_PanelShutdown"},
              "production exports contain no testing bypass")
        imports = {item.dll.decode().lower() for item in menu.DIRECTORY_ENTRY_IMPORT}
        check("taleworlds.native.dll" not in imports, "no Native.dll import/execution dependency")
        check({"qt5core.dll", "qt5widgets.dll"}.issubset(imports),
              "separate menu DLL owns Qt dependencies")
    print(json.dumps({"readOnly": True, "nativeLoaded": False, "checksPassed": len(checks),
                      "checks": checks}, indent=2))


if __name__ == "__main__":
    main()
