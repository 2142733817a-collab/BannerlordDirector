"""Persistent official MCP SDK client for the user-requested Windows-MCP.

One JSON tool request per input line. Tool images are saved as local evidence;
the caller must inspect the response before issuing the next UI action.
"""
import asyncio
import base64
import json
import sys
from datetime import datetime
from pathlib import Path
from fastmcp import Client

ROOT = Path(__file__).resolve().parents[1]
EXE = ROOT / "External/windows-mcp-env/Scripts/windows-mcp.exe"
PYTHON = ROOT / "External/windows-mcp-env/Scripts/python.exe"
UIA_SERVER = ROOT / "Scripts/WindowsMcp-UIA.py"
TOOLS = "App,Snapshot,Screenshot,Click,Type,Scroll,Move,Shortcut,Wait,WaitFor,DisplayInventory"
EVIDENCE = ROOT / "Reports/WindowValidation"

async def main():
    EVIDENCE.mkdir(parents=True, exist_ok=True)
    config = {"mcpServers": {"windows": {
        "command": str(EXE), "args": ["serve", "--transport", "stdio", "--tools", TOOLS],
        "env": {"ANONYMIZED_TELEMETRY": "false", "WINDOWS_MCP_SCREENSHOT_BACKEND": "pillow"},
    }}}
    if UIA_SERVER.is_file():
        config["mcpServers"]["uia"] = {
            "command": str(PYTHON), "args": [str(UIA_SERVER)],
            "env": {"ANONYMIZED_TELEMETRY": "false"},
        }
    async with Client(config, timeout=50, init_timeout=45) as client:
        tools = await client.list_tools()
        names = {t.name for t in tools}
        print(json.dumps({"ready": True, "tools": sorted(names)}, ensure_ascii=False), flush=True)
        seq = max((int(p.name.split("-", 1)[0]) for p in EVIDENCE.glob("[0-9]*-*.json")), default=0)
        while True:
            line = await asyncio.to_thread(sys.stdin.readline)
            if not line:
                break
            try:
                req = json.loads(line)
                if req.get("exit"):
                    break
                tool_name = req["tool"]
                if tool_name not in names:
                    tool_name = f"{req.get('server', 'windows')}_{tool_name}"
                if tool_name not in names:
                    raise ValueError("Tool is not enabled")
                result = await client.call_tool(tool_name, req.get("arguments", {}))
                seq += 1
                out = {"seq": seq, "tool": tool_name, "time": datetime.now().isoformat(), "content": []}
                for i, content in enumerate(result.content):
                    if content.type == "text":
                        out["content"].append({"type": "text", "text": content.text})
                    elif content.type == "image":
                        path = EVIDENCE / f"{seq:03d}-{tool_name}-{i}.png"
                        path.write_bytes(base64.b64decode(content.data))
                        out["content"].append({"type": "image", "path": str(path)})
                structured = getattr(result, "structured_content", None)
                if structured is not None:
                    out["structured_content"] = structured
                report = EVIDENCE / f"{seq:03d}-{tool_name}.json"
                report.write_text(json.dumps(out, ensure_ascii=False, indent=2), encoding="utf-8")
                preview = "\n".join(c["text"] for c in out["content"] if c["type"] == "text")
                print(json.dumps({"seq": seq, "tool": tool_name, "report": str(report),
                                  "preview": preview[:700], "image_count": sum(c["type"] == "image" for c in out["content"])}, ensure_ascii=False), flush=True)
            except Exception as ex:
                print(json.dumps({"error": str(ex)}, ensure_ascii=False), flush=True)

if __name__ == "__main__":
    asyncio.run(main())
