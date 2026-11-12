"""Read PE files only: verify runtime imports against the installed editor Qt."""
import argparse
import hashlib
import json
from pathlib import Path

import pefile


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--menu", type=Path, required=True)
    parser.add_argument("--host-bin", type=Path, required=True)
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    menu = pefile.PE(str(args.menu))
    assert menu.FILE_HEADER.Machine == 0x8664, "menu must be AMD64"
    exports = {x.name.decode("ascii") for x in menu.DIRECTORY_ENTRY_EXPORT.symbols if x.name}
    assert exports == {"BAR_MenuInitialize", "BAR_MenuShutdown", "BAR_MenuGetStatus",
                       "BAR_PanelConfigure", "BAR_PanelShow", "BAR_PanelShutdown"}, exports
    qt = []
    imported_modules = []
    for dependency in menu.DIRECTORY_ENTRY_IMPORT:
        name = dependency.dll.decode("ascii")
        imported_modules.append(name)
        assert name.lower() != "taleworlds.native.dll", "no executable game dependency permitted"
        if not name.lower().startswith("qt5"):
            continue
        path = args.host_bin / name
        assert path.is_file(), f"host module missing: {path}"
        # Qt Widgets exports more than pefile's default 8192-name safety cap.
        # Raise the bounded cap and require complete named-export enumeration.
        host = pefile.PE(str(path), max_symbol_exports=65536)
        assert host.FILE_HEADER.Machine == 0x8664, f"host Qt architecture: {name}"
        symbols = {x.name for x in host.DIRECTORY_ENTRY_EXPORT.symbols if x.name}
        assert len(symbols) == host.DIRECTORY_ENTRY_EXPORT.struct.NumberOfNames, f"incomplete export parsing: {name}"
        ordinals = {x.ordinal for x in host.DIRECTORY_ENTRY_EXPORT.symbols}
        missing = []
        for item in dependency.imports:
            if item.name and item.name not in symbols:
                missing.append(item.name.decode("ascii"))
            if not item.name and item.ordinal not in ordinals:
                missing.append(f"ordinal {item.ordinal}")
        assert not missing, f"host Qt exports missing in {name}: {missing}"
        qt.append({"file": str(path), "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
                   "imports_verified": len(dependency.imports), "missing": missing})
    assert {"qt5core.dll", "qt5widgets.dll"}.issubset({Path(x["file"]).name.lower() for x in qt})
    report = {"result": "passed", "read_only": True, "game_or_native_loaded": False,
              "real_editor_ui_verified": False, "menu": str(args.menu),
              "menu_sha256": hashlib.sha256(args.menu.read_bytes()).hexdigest(),
              "production_exports": sorted(exports), "imported_modules": imported_modules,
              "host_qt": qt}
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({"result": "passed", "qt_imports_verified": sum(x["imports_verified"] for x in qt),
                      "report": str(args.report)}, ensure_ascii=False))


if __name__ == "__main__":
    main()
