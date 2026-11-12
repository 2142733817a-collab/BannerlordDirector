"""Protocol-only smoke test. Does not read the desktop or send UI input."""
import asyncio
import json
from pathlib import Path
from fastmcp import Client

ROOT = Path(__file__).resolve().parents[1]
EXE = ROOT / "External/windows-mcp-env/Scripts/windows-mcp.exe"
TOOLS = "App,Snapshot,Screenshot,Click,Type,Scroll,Move,Shortcut,Wait,WaitFor,DisplayInventory"

async def main():
    config = {"mcpServers": {"windows": {
        "command": str(EXE),
        "args": ["serve", "--transport", "stdio", "--tools", TOOLS],
        "env": {"ANONYMIZED_TELEMETRY": "false"},
    }}}
    async with Client(config, timeout=45, init_timeout=45) as client:
        result = await client.list_tools()
        report = {
            "package": "windows-mcp==0.8.7",
            "transport": "stdio",
            "initialize_and_list_tools": "passed",
            "tools": [{"name": t.name, "inputSchema": t.input_schema} for t in result],
            "desktop_snapshot": "not_exercised_by_this_protocol_only_test",
            "ui_actions": "not_exercised_by_this_protocol_only_test",
            "runtime_ui_report": "runtime-verification-20261008.json",
        }
        path = ROOT / "Reports/windows-mcp-protocol.json"
        path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({"result": "passed", "tools": [t.name for t in result], "report": str(path)}, ensure_ascii=False))

if __name__ == "__main__":
    asyncio.run(main())
