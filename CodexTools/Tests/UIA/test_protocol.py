"""Initialize stdio and inspect tool schemas only; never call either UIA tool."""
import asyncio
import json
from pathlib import Path
import sys
from fastmcp import Client


async def main():
    script = Path(__file__).resolve().parents[2] / "Scripts/WindowsMcp-UIA.py"
    async with Client({"mcpServers": {"uia": {
        "command": sys.executable, "args": [str(script)],
        "env": {"ANONYMIZED_TELEMETRY": "false", "PYTHONIOENCODING": "utf-8"},
    }}}, timeout=20) as client:
        tools = await client.list_tools()
        assert {tool.name for tool in tools} == {"UIAInspect", "UIAInvoke"}
        print(json.dumps({"protocol": "passed", "toolSchemas": [tool.model_dump() for tool in tools],
                          "uiToolsCalled": False}, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    asyncio.run(main())
