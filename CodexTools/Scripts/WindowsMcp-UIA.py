"""Project-local UIA MCP extension; this is not an upstream Windows-MCP tool.

Run with External/windows-mcp-env/Scripts/python.exe; stdio exposes UIAInspect
and UIAInvoke. No screenshots, input simulation, coordinate fallback or focus
changes are used. Each request gets its own COM process and a hard timeout.
"""
from __future__ import annotations

import asyncio
import ctypes
import json
import os
from pathlib import Path, PureWindowsPath
import secrets
import subprocess
import sys
import time
from typing import Literal

TOKEN_TTL = 60.0
BUTTON, MENU_ITEM = 50000, 50011
REPLAY_TITLES = {"Replay Editor", "回放编辑器"}
WARNING_TITLE = "Bannerlord Animation Render"
PATTERN_PROPERTIES = {
    "Invoke": 30031, "ExpandCollapse": 30028, "Toggle": 30041,
    "SelectionItem": 30036, "Value": 30043, "RangeValue": 30033,
    "Window": 30044,
}


def normalized_name(name: str) -> str:
    return name.split("\t", 1)[0].replace("&", "").strip()


def allowed_action(node: dict, window_title: str) -> bool:
    """Narrow task policy; names alone never authorize arbitrary editor commands."""
    name, control_type = normalized_name(node["name"]), node["typeId"]
    if control_type == MENU_ITEM:
        return name in {"Window", "Show Replay Editor", "File", "窗口", "显示回放编辑器", "文件"}
    if control_type == BUTTON:
        if name in {"Add Clip", "添加片段"}:
            return window_title in REPLAY_TITLES
        if name in {"OK", "确定"}:
            return window_title == WARNING_TITLE
    return False


def unique_node(elements: list[dict], runtime_id: list[int]) -> dict:
    if not runtime_id or len(runtime_id) > 32 or any(type(n) is not int for n in runtime_id):
        raise ValueError("runtime_id must be a nonempty integer UIA runtime ID")
    matches = [node for node in elements if node["runtimeId"] == runtime_id]
    if len(matches) != 1:
        raise ValueError("Runtime ID is missing or ambiguous in the inspected window")
    return matches[0]


def same_identity(before: dict, current: dict) -> bool:
    return all(before[key] == current[key] for key in
               ("name", "typeId", "automationId", "runtimeId", "processId"))


def _validate_host(process_id: int, window_handle: int) -> dict:
    """Win32 checks happen before importing UIA or reading any control tree."""
    from ctypes import wintypes as wt
    if type(process_id) is not int or type(window_handle) is not int or process_id <= 0 or window_handle <= 0:
        raise ValueError("Explicit positive process_id and top-level window_handle are required")
    user = ctypes.WinDLL("user32", use_last_error=True)
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    user.IsWindow.argtypes, user.IsWindow.restype = [wt.HWND], wt.BOOL
    user.GetAncestor.argtypes, user.GetAncestor.restype = [wt.HWND, wt.UINT], wt.HWND
    user.GetWindowThreadProcessId.argtypes = [wt.HWND, ctypes.POINTER(wt.DWORD)]
    user.GetWindowThreadProcessId.restype = wt.DWORD
    user.GetWindowTextW.argtypes = [wt.HWND, wt.LPWSTR, ctypes.c_int]
    user.GetWindowTextW.restype = ctypes.c_int
    kernel.OpenProcess.argtypes, kernel.OpenProcess.restype = [wt.DWORD, wt.BOOL, wt.DWORD], wt.HANDLE
    kernel.QueryFullProcessImageNameW.argtypes = [wt.HANDLE, wt.DWORD, wt.LPWSTR, ctypes.POINTER(wt.DWORD)]
    kernel.QueryFullProcessImageNameW.restype = wt.BOOL
    kernel.GetProcessTimes.argtypes = [wt.HANDLE] + [ctypes.POINTER(wt.FILETIME)] * 4
    kernel.GetProcessTimes.restype = wt.BOOL
    kernel.CloseHandle.argtypes, kernel.CloseHandle.restype = [wt.HANDLE], wt.BOOL
    if not user.IsWindow(window_handle) or user.GetAncestor(window_handle, 2) != window_handle:
        raise ValueError("Window handle does not identify an existing top-level window")
    actual_pid = wt.DWORD()
    user.GetWindowThreadProcessId(window_handle, ctypes.byref(actual_pid))
    if actual_pid.value != process_id:
        raise ValueError("Window belongs to a different process")
    handle = kernel.OpenProcess(0x1000, False, process_id)
    if not handle:
        raise ValueError("Cannot query target process")
    try:
        path_buffer, size = ctypes.create_unicode_buffer(32768), wt.DWORD(32768)
        if not kernel.QueryFullProcessImageNameW(handle, 0, path_buffer, ctypes.byref(size)):
            raise ValueError("Cannot read target executable path")
        path = PureWindowsPath(path_buffer.value)
        if path.name.casefold() != "taleworlds.mountandblade.launcher.exe" or path.parent.name.casefold() != "win64_shipping_weditor":
            raise ValueError("Target is not the Bannerlord wEditor launcher host")
        creation, exit_time, kernel_time, user_time = (wt.FILETIME() for _ in range(4))
        if not kernel.GetProcessTimes(handle, ctypes.byref(creation), ctypes.byref(exit_time), ctypes.byref(kernel_time), ctypes.byref(user_time)):
            raise ValueError("Cannot bind target process lifetime")
        creation_time = (creation.dwHighDateTime << 32) | creation.dwLowDateTime
    finally:
        kernel.CloseHandle(handle)
    title = ctypes.create_unicode_buffer(1024)
    user.GetWindowTextW(window_handle, title, len(title))
    return {"processId": process_id, "windowHandle": window_handle,
            "executable": str(path), "processCreationTime": creation_time,
            "windowTitle": title.value}


def _describe(control, process_id: int, path: list[int], depth: int) -> dict:
    if control.ProcessId != process_id:
        raise ValueError("UIA element belongs to a different process")
    rect = control.BoundingRectangle
    return {
        "name": "<password control>" if control.IsPassword else control.Name,
        "type": control.ControlTypeName, "typeId": control.ControlType,
        "automationId": control.AutomationId,
        "runtimeId": list(control.GetRuntimeId() or []),
        "processId": control.ProcessId,
        "nativeWindowHandle": int(control.NativeWindowHandle or 0),
        "enabled": bool(control.IsEnabled), "offscreen": bool(control.IsOffscreen),
        "rect": [rect.left, rect.top, rect.right, rect.bottom],
        "patterns": {name: bool(control.GetPropertyValue(property_id))
                     for name, property_id in PATTERN_PROPERTIES.items()},
        "path": path, "depth": depth,
    }


def _worker(request: dict) -> dict:
    pid, hwnd = request["process_id"], request["window_handle"]
    host = _validate_host(pid, hwnd)
    # Import and create every COM object in this process's single main thread.
    # No COM pointer or Control crosses a thread or process boundary.
    from windows_mcp import uia
    deadline = time.monotonic() + request["timeout_seconds"]
    with uia.UIAutomationInitializerInThread():
        root = uia.ControlFromHandle(hwnd)
        if root is None or root.ProcessId != pid or int(root.NativeWindowHandle or 0) != hwnd:
            raise ValueError("UIA root does not match the validated Win32 window")
        if request["operation"] == "inspect":
            elements, seen = [], set()
            truncated, errors = False, 0

            def visit(control, path, depth):
                nonlocal truncated, errors
                if time.monotonic() >= deadline or len(elements) >= request["max_nodes"]:
                    truncated = True
                    return
                try:
                    node = _describe(control, pid, path, depth)
                except Exception:
                    errors += 1
                    return
                key = tuple(node["runtimeId"])
                if key and key in seen:
                    errors += 1
                    return
                seen.add(key)
                node["allowedAction"] = allowed_action(node, host["windowTitle"])
                elements.append(node)
                try:
                    child = control.GetFirstChildControl()
                    if depth >= request["max_depth"]:
                        truncated |= child is not None
                        return
                    index = 0
                    while child is not None:
                        if time.monotonic() >= deadline or len(elements) >= request["max_nodes"]:
                            truncated = True
                            break
                        visit(child, path + [index], depth + 1)
                        child = child.GetNextSiblingControl()
                        index += 1
                except Exception:
                    errors += 1

            visit(root, [], 0)
            return {"ok": True, "status": "inspected", "host": host,
                    "elements": elements, "truncated": truncated, "readErrors": errors}

        expected_host = request["expected_host"]
        if host != expected_host:
            raise ValueError("Target process/window identity changed since inspection")
        expected = request["expected_node"]
        control = root
        for index in expected["path"]:
            if time.monotonic() >= deadline:
                raise TimeoutError("UIA navigation timed out before action")
            control = control.GetFirstChildControl()
            for _ in range(index):
                if control is None:
                    break
                control = control.GetNextSiblingControl()
            if control is None:
                raise ValueError("Inspected UIA path no longer exists; inspect again")
        current = _describe(control, pid, expected["path"], expected["depth"])
        if not same_identity(expected, current):
            raise ValueError("Control identity changed; inspect again")
        if not current["enabled"] or current["offscreen"]:
            raise ValueError("Target control is disabled or offscreen")
        if not allowed_action(current, host["windowTitle"]):
            raise ValueError("Control action is outside this project's allowlist")
        # Re-check window/process immediately before the first mutation.
        if _validate_host(pid, hwnd) != host:
            raise ValueError("Target identity changed before action")
        action = request["action"]
        if action == "auto":
            action = "expand" if current["typeId"] == MENU_ITEM and current["patterns"]["ExpandCollapse"] else "invoke"
        pattern_name = "Invoke" if action == "invoke" else "ExpandCollapse"
        pattern_id = 10000 if action == "invoke" else 10005
        pattern = control.GetPattern(pattern_id)
        if pattern is None:
            return {"ok": False, "status": "unsupported", "action": action,
                    "reason": f"Control does not expose {pattern_name}; no coordinate fallback"}
        try:
            if action == "invoke":
                succeeded = pattern.Invoke(waitTime=0)
            elif action == "expand":
                succeeded = pattern.Expand(waitTime=0)
            else:
                succeeded = pattern.Collapse(waitTime=0)
        except Exception as error:
            return {"ok": False, "status": "provider_error", "outcomeUnknown": True,
                    "action": action, "reason": str(error),
                    "note": "Action may have occurred. Inspect again; do not automatically retry."}
        return {"ok": bool(succeeded), "status": "invoked" if succeeded else "provider_reported_failure",
                "outcomeUnknown": not bool(succeeded),
                "action": action, "pattern": pattern_name, "host": host,
                "control": {key: current[key] for key in ("name", "type", "runtimeId", "automationId")},
                "note": "Provider return only; inspect again to verify the resulting UI state"}


async def _run_worker(request: dict) -> dict:
    environment = dict(os.environ, ANONYMIZED_TELEMETRY="false", PYTHONIOENCODING="utf-8")
    process = await asyncio.create_subprocess_exec(
        sys.executable, str(Path(__file__).resolve()), "--worker",
        stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE,
        stderr=asyncio.subprocess.PIPE, env=environment,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
    try:
        output, errors = await asyncio.wait_for(
            process.communicate(json.dumps(request, ensure_ascii=False).encode("utf-8")),
            request["timeout_seconds"])
    except asyncio.TimeoutError:
        if process.returncode is None:
            process.kill()
        await process.communicate()
        return {"ok": False, "status": "timeout", "outcomeUnknown": request["operation"] == "invoke",
                "reason": "Worker stopped at hard timeout. Inspect again; do not automatically retry an action."}
    except asyncio.CancelledError:
        if process.returncode is None:
            process.kill()
        await process.communicate()
        raise
    if process.returncode != 0:
        return {"ok": False, "status": "error", "reason": "UIA worker failed",
                "detail": errors.decode("utf-8", errors="replace")[-1000:]}
    try:
        return json.loads(output)
    except (json.JSONDecodeError, UnicodeDecodeError):
        return {"ok": False, "status": "error", "reason": "UIA worker returned an invalid response"}


def _bounded_timeout(value: float) -> float:
    if not 1.0 <= value <= 30.0:
        raise ValueError("timeout_seconds must be between 1 and 30")
    return value


def serve():
    from fastmcp import FastMCP
    mcp = FastMCP("Bannerlord project UIA extension")
    lock, snapshots = asyncio.Lock(), {}

    @mcp.tool()
    async def UIAInspect(process_id: int, window_handle: int, max_depth: int = 12,
                         max_nodes: int = 500, timeout_seconds: float = 15.0) -> dict:
        """Read only one explicit Bannerlord wEditor window, without screenshots.

        Returns real UIA identities and available patterns. Use token/runtimeId
        with UIAInvoke within 60 seconds; actions are narrowly allowlisted.
        """
        if not 0 <= max_depth <= 20 or not 1 <= max_nodes <= 1000:
            raise ValueError("max_depth must be 0..20 and max_nodes 1..1000")
        async with lock:
            result = await _run_worker({"operation": "inspect", "process_id": process_id,
                "window_handle": window_handle, "max_depth": max_depth,
                "max_nodes": max_nodes, "timeout_seconds": _bounded_timeout(timeout_seconds)})
            if result.get("ok"):
                snapshots.clear()  # Only the most recent observation is actionable.
                token = secrets.token_urlsafe(24)
                snapshots[token] = {"expires": time.monotonic() + TOKEN_TTL, "result": result}
                result = dict(result, token=token, tokenTtlSeconds=TOKEN_TTL,
                              extension="project-local; not upstream Windows-MCP")
            return result

    @mcp.tool()
    async def UIAInvoke(process_id: int, window_handle: int, token: str, runtime_id: list[int],
                        action: Literal["auto", "invoke", "expand", "collapse"] = "auto",
                        timeout_seconds: float = 15.0) -> dict:
        """Act through Invoke/ExpandCollapse on a previously inspected control.

        Requires the latest one-use token and an unambiguous runtime ID. Rechecks
        target identity, current state, and task allowlist. Never clicks coords.
        A timeout may mean the action happened: inspect instead of blind retry.
        """
        async with lock:
            saved = snapshots.pop(token, None)  # Consume even if rejected or timeout.
            if saved is None or saved["expires"] < time.monotonic():
                return {"ok": False, "status": "rejected", "reason": "Token missing, consumed, or expired; inspect again"}
            result = saved["result"]
            host = result["host"]
            if host["processId"] != process_id or host["windowHandle"] != window_handle:
                return {"ok": False, "status": "rejected", "reason": "Token belongs to a different process/window"}
            try:
                node = unique_node(result["elements"], runtime_id)
            except ValueError as error:
                return {"ok": False, "status": "rejected", "reason": str(error)}
            if not allowed_action(node, host["windowTitle"]):
                return {"ok": False, "status": "rejected", "reason": "Control action is outside this project's allowlist"}
            return await _run_worker({"operation": "invoke", "process_id": process_id,
                "window_handle": window_handle, "expected_host": host, "expected_node": node,
                "action": action, "timeout_seconds": _bounded_timeout(timeout_seconds)})

    mcp.run(transport="stdio", show_banner=False)


if __name__ == "__main__":
    if "--worker" in sys.argv:
        try:
            response = _worker(json.load(sys.stdin))
        except Exception as error:
            response = {"ok": False, "status": "rejected", "reason": str(error)}
        print(json.dumps(response, ensure_ascii=False), flush=True)
    else:
        serve()
