#pragma once

#include <cstdint>
#include <cstring>
#include <limits>

namespace bar_menu_policy {
// The live EditWindow derived constructor replaces QEditWindow's base vtable.
// Its inherited Qt metaObject still reports QEditWindow. These offsets belong
// only to the complete SHA-gated Editor 1.4.8.119303 image.
inline constexpr std::uintptr_t MainWindowVtableRva = 0x13B9AA0;
inline constexpr std::uintptr_t NativeApplicationGlobalRva = 0x18DEFD8;
inline constexpr std::uintptr_t MainWindowOwnerOffset = 0xA0;

// Shared, side-effect-free identity rule for both discovery and panel ownership.
// All pointer values/className must have been read safely by the GUI-thread caller.
inline bool IsMainWindowIdentity(std::uintptr_t nativeBase, std::uintptr_t widget,
    std::uintptr_t vtable, std::uintptr_t nativeOwner, const char* metaClassName) noexcept {
    return nativeBase && widget &&
        nativeBase <= (std::numeric_limits<std::uintptr_t>::max)() - MainWindowVtableRva &&
        vtable == nativeBase + MainWindowVtableRva && nativeOwner == widget &&
        metaClassName && std::strcmp(metaClassName, "QEditWindow") == 0;
}
}

// This interface belongs to the separate BannerlordAnimationRender.Menu.dll.
// The host Qt DLLs must already be loaded before LoadLibraryEx loads this DLL.
// Keep this DLL and both managed callback delegates alive until process exit.
using BAR_MenuLogCallback = void(__cdecl*)(const wchar_t* message);
using BAR_MenuOpenPanelCallback = void(__cdecl*)();

#define BAR_MENU_API extern "C" __declspec(dllexport)

// 1 means accepted for GUI-thread installation, not already visible.
// 0 means rejected. A null callback or unsupported host is rejected.
BAR_MENU_API int __cdecl BAR_MenuInitialize(std::uintptr_t nativeBase,
    BAR_MenuLogCallback logCallback, BAR_MenuOpenPanelCallback openPanelCallback);

// Atomically readable without calling Qt: 0 inactive, 1 queued/waiting,
// 2 installed, -1 host/argument rejected, -2 GUI dispatch failed,
// -3 main-window/menu identification timed out, -4 name collision/install error.
BAR_MENU_API int __cdecl BAR_MenuGetStatus();

// Clear callbacks first; removal is queued on the Qt GUI thread. Does not unload.
BAR_MENU_API void __cdecl BAR_MenuShutdown();

class QMainWindow;
namespace bar_menu {
// Internal C++ integration, not an export. GUI-thread only, nullptr otherwise.
// Returns the exact fingerprinted owner of our currently installed menu.
QMainWindow* VerifiedMainWindow();
}

#ifdef BAR_MENU_TESTING
namespace bar_menu_testing {
// Offline harness only. Not exported and absent from production builds.
int InitializeForWindow(QMainWindow* window, BAR_MenuLogCallback logCallback,
    BAR_MenuOpenPanelCallback openPanelCallback);
void SetRetryLimit(int attempts);
}
#endif
