"""Validate the updated Sage through real stdio without touching the game."""
import asyncio
import json
from pathlib import Path
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

TOOLS = Path(__file__).resolve().parents[1]
REPO = TOOLS / "External" / "BannerlordSage"
BUN = TOOLS / "External" / "Bun-1.4.3" / "package" / "bin" / "bun.exe"
REPORT = TOOLS / "Reports" / "BannerlordSage-update-20261010.json"

async def verify(mode):
    entry = "bannerlord-full-stdio.ts" if mode == "full" else "bannerlord-stdio.ts"
    params = StdioServerParameters(command=str(BUN), args=["run", f"src/entrypoints/{entry}"], cwd=str(REPO))
    async with stdio_client(params) as (reader, writer):
        async with ClientSession(reader, writer, read_timeout_seconds=60) as session:
            init = await session.initialize()
            names = [t.name for t in (await session.list_tools()).tools]
            assert len(names) == (43 if mode == "full" else 36), names
            assert len(set(names)) == len(names)
            result = {"mode": mode, "server": init.server_info.model_dump(), "tools": names}
            for name, args in [
                ("project_memory_wakeup", {"workspace": str(REPO)}),
                ("bannerlord_editor_status", {}),
                ("bannerlord_index_status", {}),
                ("search_source", {"query": "class Agent", "filePattern": "*Win64_Shipping_wEditor*/*.cs"}),
            ]:
                reply = await session.call_tool(name, args)
                assert not reply.is_error, (name, reply)
                body = "\n".join(c.text for c in reply.content if c.type == "text")
                assert body.strip(), name
                if name == "bannerlord_editor_status":
                    assert json.loads(body)["state"] == "not_configured", body
                if name == "bannerlord_index_status":
                    assert "db_present: true" in body, body
                if name == "search_source":
                    assert "class Agent" in body and "Win64_Shipping_wEditor" in body, body
                result[name] = {"is_error": False, "characters": len(body)}
                if name == "bannerlord_index_status":
                    result[name]["report"] = body
            return result

async def main():
    results = [await verify("query-first"), await verify("full")]
    REPORT.parent.mkdir(parents=True, exist_ok=True)
    REPORT.write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({"passed": True, "tool_counts": [len(r["tools"]) for r in results], "report": str(REPORT)}, ensure_ascii=False))

if __name__ == "__main__":
    asyncio.run(main())
