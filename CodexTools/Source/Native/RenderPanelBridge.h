#pragma once

// All UTF-16 counts include room for a trailing NUL. No size-query/retry call:
// each operation, particularly save_task, invokes the callback exactly once.
// 1 = complete response JSON delivered; 0 = transport failure. Inspect JSON.ok
// separately for business success. Schema2 reads managed snapshots or queues
// editor-script commands; the callback must not call engine/UI APIs.
using BAR_PanelDataCallback = int(__cdecl*)(const wchar_t* requestJson,
    wchar_t* responseJson, int responseCapacityChars);
inline constexpr int BAR_PanelResponseCapacity = 262144;
inline constexpr int BAR_PanelMaxRequestChars = 65536;

#define BAR_PANEL_API extern "C" __declspec(dllexport)

// MenuInitialize must already be accepted (status 1 or 2). Delegates and the
// Menu DLL remain resident until process exit. Configuration revokes old work.
BAR_PANEL_API int __cdecl BAR_PanelConfigure(BAR_PanelDataCallback callback);
// 1 = accepted/queued; 0 = unavailable. Only an installed, verified editor menu
// may own the modeless dialog. Repeated calls show/raise the same dialog.
BAR_PANEL_API int __cdecl BAR_PanelShow();
// Revoke callback/generation first, then queue destruction on Qt's GUI thread.
BAR_PANEL_API void __cdecl BAR_PanelShutdown();
