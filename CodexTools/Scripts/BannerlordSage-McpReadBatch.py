"""Read editor C# source through BannerlordSage MCP and retain exact receipts."""

import argparse
import asyncio
import json
from datetime import timedelta
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


READ_TOOLS = {"bannerlord_index_status", "search_source", "read_file"}


async def run(args):
    requests = json.loads(args.requests.read_text(encoding="utf-8-sig"))
    if not isinstance(requests, list) or not requests:
        raise ValueError("Expected a nonempty request list")
    for request in requests:
        name = request.get("name")
        values = request.get("arguments", {})
        if name not in READ_TOOLS:
            raise ValueError("Only allowlisted read tools can be called")
        if name == "search_source":
            if "Win64_Shipping_wEditor" not in values.get("filePattern", ""):
                raise ValueError("Source searches must explicitly select editor files")
        if name == "read_file":
            parts = values.get("path", "").replace("\\", "/").split("/")
            if parts[0] != "Source" or "Win64_Shipping_wEditor" not in parts or ".." in parts:
                raise ValueError("Read an exact editor Source path inside Sage assets")
    args.output.mkdir(parents=True, exist_ok=True)
    params = StdioServerParameters(
        command=str(args.bun),
        args=["run", "src/entrypoints/bannerlord-stdio.ts"],
        cwd=str(args.sage),
    )
    failed = False
    async with stdio_client(params) as (reader, writer):
        async with ClientSession(
            reader, writer, read_timeout_seconds=timedelta(seconds=args.timeout)
        ) as session:
            init = await session.initialize()
            listing = await session.list_tools()
            available = {tool.name for tool in listing.tools}
            (args.output / "server.json").write_text(json.dumps({
                "server": init.serverInfo.model_dump(),
                "tools": [tool.name for tool in listing.tools],
            }, ensure_ascii=False, indent=2), encoding="utf-8")
            for index, request in enumerate(requests):
                if request["name"] not in available:
                    raise ValueError(f"Unavailable MCP tool: {request['name']}")
                result = await session.call_tool(
                    request["name"], request.get("arguments", {}),
                    read_timeout_seconds=timedelta(seconds=args.timeout),
                )
                stem = f"{index:02d}-{request['name']}"
                body = "\n".join(b.text for b in result.content if b.type == "text")
                receipt = {"request": request, "response": result.model_dump()}
                (args.output / f"{stem}.json").write_text(
                    json.dumps(receipt, ensure_ascii=False, indent=2), encoding="utf-8"
                )
                (args.output / f"{stem}.txt").write_text(body, encoding="utf-8")
                failed = failed or bool(result.isError)
                print(json.dumps({"request": index, "tool": request["name"],
                                  "is_error": bool(result.isError),
                                  "characters": len(body)}), flush=True)
    return 1 if failed else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--requests", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--sage", type=Path, default=Path(__file__).resolve().parents[1]
                        / "External" / "BannerlordSage")
    parser.add_argument("--bun", type=Path, default=Path.home() / ".bun/bin/bun.exe")
    parser.add_argument("--timeout", type=int, default=45)
    args = parser.parse_args()
    if not 1 <= args.timeout <= 300:
        parser.error("Timeout must be between 1 and 300 seconds")
    return asyncio.run(run(args))


if __name__ == "__main__":
    raise SystemExit(main())
