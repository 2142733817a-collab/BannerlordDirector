"""Read-only Ghidra MCP requests with explicit program selection and saved receipts."""

import argparse
import asyncio
import json
from datetime import timedelta
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


READ_TOOLS = {
    "analysis_status",
    "decompile_function",
    "get_function_by_address",
    "get_metadata",
    "get_xrefs_to",
    "get_xrefs_from",
    "list_open_programs",
    "list_project_files",
    "read_memory",
}


def backend_error(result):
    if result.isError:
        return True
    # Some Ghidra endpoints return an error object as text with isError=false.
    for block in result.content:
        if block.type != "text":
            continue
        try:
            payload = json.loads(block.text)
        except (TypeError, ValueError):
            continue
        if isinstance(payload, dict) and (
            payload.get("error") or payload.get("success") is False
        ):
            return True
    return False


async def run(args):
    requests = json.loads(args.requests.read_text(encoding="utf-8-sig"))
    if not isinstance(requests, list) or not requests:
        raise ValueError("Expected a nonempty request list")
    for request in requests:
        if request.get("name") not in READ_TOOLS:
            raise ValueError("Only allowlisted read tools can be called")
        if request["name"] not in {"list_open_programs", "list_project_files"}:
            if not request.get("arguments", {}).get("program"):
                raise ValueError("An explicit program is required")
    args.output.mkdir(parents=True, exist_ok=True)
    params = StdioServerParameters(
        command=str(args.python), args=[str(args.launcher)]
    )
    failed = False
    async with stdio_client(params) as (reader, writer):
        async with ClientSession(
            reader, writer, read_timeout_seconds=timedelta(seconds=args.timeout)
        ) as session:
            init = await session.initialize()
            listing = await session.list_tools()
            available = {tool.name for tool in listing.tools}
            for index, request in enumerate(requests):
                if request["name"] not in available:
                    raise ValueError(f"Unavailable MCP tool: {request['name']}")
                result = await session.call_tool(
                    request["name"], request.get("arguments", {}),
                    read_timeout_seconds=timedelta(seconds=args.timeout),
                )
                receipt = {
                    "server": init.serverInfo.model_dump(),
                    "request": request,
                    "response": result.model_dump(),
                    "backend_error": backend_error(result),
                }
                stem = f"{index:02d}-{request['name']}"
                (args.output / f"{stem}.json").write_text(
                    json.dumps(receipt, ensure_ascii=False, indent=2), encoding="utf-8"
                )
                body = "\n".join(
                    block.text for block in result.content if block.type == "text"
                )
                (args.output / f"{stem}.txt").write_text(body, encoding="utf-8")
                failed = failed or backend_error(result)
                print(json.dumps({
                    "request": index,
                    "name": request["name"],
                    "is_error": bool(result.isError),
                    "backend_error": backend_error(result),
                    "characters": len(body),
                    "receipt": str(args.output / f"{stem}.json"),
                }), flush=True)
    return 1 if failed else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--requests", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--python", type=Path, default=Path(
        r"E:\web\tools\ghidra\venv\Scripts\python.exe"
    ))
    parser.add_argument("--launcher", type=Path, default=Path(
        r"E:\web\tools\ghidra\launch_mcp.py"
    ))
    parser.add_argument("--timeout", type=int, default=45)
    args = parser.parse_args()
    if not 1 <= args.timeout <= 300:
        parser.error("Timeout must be between 1 and 300 seconds")
    return asyncio.run(run(args))


if __name__ == "__main__":
    raise SystemExit(main())
