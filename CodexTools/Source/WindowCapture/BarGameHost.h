#pragma once
#include <windows.h>
#include <tlhelp32.h>
#include <algorithm>
#include <stdexcept>
#include <string>

// Some Steam launches keep the single-player engine inside the official
// launcher. Accept that host only when its own client engine is loaded.
namespace bar_host {
inline bool Equal(std::wstring const& a, std::wstring const& b) {
    return CompareStringOrdinal(a.c_str(), -1, b.c_str(), -1, TRUE) == CSTR_EQUAL;
}

inline std::wstring ProcessImage(HANDLE process) {
    std::wstring image(32768, L'\0');
    DWORD count = static_cast<DWORD>(image.size());
    if (!QueryFullProcessImageNameW(process, 0, image.data(), &count))
        throw std::runtime_error("cannot read target process image");
    image.resize(count);
    return image;
}

inline bool HasLoadedModule(DWORD pid, std::wstring const& expected) {
    // Inspect modules of this one PID only. A snapshot can race DLL loading.
    if (!pid) return false;
    for (int attempt = 0; attempt < 3; ++attempt) {
        HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE, pid);
        if (snapshot == INVALID_HANDLE_VALUE) {
            if (GetLastError() == ERROR_BAD_LENGTH) continue;
            throw std::runtime_error("cannot verify launcher engine modules");
        }
        MODULEENTRY32W entry{};
        entry.dwSize = sizeof(entry);
        bool found = false;
        for (BOOL ok = Module32FirstW(snapshot, &entry); ok; ok = Module32NextW(snapshot, &entry)) {
            if (entry.th32ProcessID == pid &&
                CompareStringOrdinal(entry.szExePath, -1, expected.c_str(), -1, TRUE) == CSTR_EQUAL) {
                found = true;
                break;
            }
        }
        CloseHandle(snapshot);
        return found;
    }
    throw std::runtime_error("cannot verify launcher engine modules");
}

enum class Host { Direct, Launcher };

template <typename Loaded>
Host Identify(std::wstring image, DWORD pid, Loaded loaded) {
    std::replace(image.begin(), image.end(), L'/', L'\\');
    auto slash = image.find_last_of(L'\\');
    auto name = slash == std::wstring::npos ? image : image.substr(slash + 1);
    if (pid && (Equal(name, L"Bannerlord.exe") || Equal(name, L"Bannerlord.Native.exe")))
        return Host::Direct;
    if (pid && Equal(name, L"TaleWorlds.MountAndBlade.Launcher.exe") && slash != std::wstring::npos) {
        auto directory = image.substr(0, slash + 1);
        const std::wstring suffix = L"\\bin\\Win64_Shipping_Client\\";
        if (directory.size() >= suffix.size() && Equal(directory.substr(directory.size() - suffix.size()), suffix)) {
            if (loaded(pid, directory + L"TaleWorlds.Native.dll")) return Host::Launcher;
            throw std::runtime_error("launcher game engine is not loaded");
        }
    }
    throw std::runtime_error("target PID is not a Bannerlord game process");
}
} // namespace bar_host
